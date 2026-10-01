using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Aqua.Core;
using Aqua.Data;
using Aqua.Input;
using Aqua.Player;
using Aqua.SceneFlow;
using UnityEngine;

namespace Aqua.S1
{
    public static class S1Session
    {
        private static S1SaveData pending;
        private static bool hasPending;
        public static void PrepareNewGame() { pending = null; hasPending = false; }
        public static void PrepareContinue(S1SaveData data) { pending = data; hasPending = data != null; }
        public static bool TryTake(out S1SaveData data) { data = pending; pending = null; var result = hasPending; hasPending = false; return result; }
    }

    public sealed class S1Enemy : MonoBehaviour
    {
        private S1GameManager manager;
        private float health;
        private float windup;
        private bool attacking;
        private bool dead;
        private Renderer bodyRenderer;
        private Color bodyColor;
        private float hitFlashRemaining;
        public bool IsDead => dead;
        public float Health => health;
        public void Configure(S1GameManager owner)
        {
            manager = owner;
            var enemy = S1ConfigRuntime.Current.enemies.FirstOrDefault(x => x.id == "mutant_shark");
            health = enemy == null ? 40f : enemy.health;
            bodyRenderer = GetComponentInChildren<Renderer>();
            if (bodyRenderer != null) bodyColor = bodyRenderer.material.color;
        }

        private void Update()
        {
            if (dead || manager == null || !manager.CanAct) return;
            if (manager.IsDead) { attacking = false; return; }
            hitFlashRemaining = Mathf.Max(0f, hitFlashRemaining - Time.deltaTime);
            if (bodyRenderer != null)
                bodyRenderer.material.color = hitFlashRemaining > 0f ? Color.white :
                    attacking ? Color.Lerp(bodyColor, Color.yellow, Mathf.PingPong(Time.time * 6f, 1f)) : bodyColor;
            var definition = S1ConfigRuntime.Current.enemies.FirstOrDefault(x => x.id == "mutant_shark");
            if (definition == null) return;
            var playerPosition = manager.Player.Position;
            var delta = playerPosition - transform.position;
            delta.y = 0f;
            var distance = delta.magnitude;
            if (!attacking && distance > definition.attackRange)
            {
                transform.position += (distance < 0.001f ? Vector3.forward : delta.normalized) * definition.moveSpeed * Time.deltaTime;
                transform.forward = delta.sqrMagnitude > 0.01f ? delta.normalized : transform.forward;
            }
            else if (!attacking)
            {
                attacking = true;
                windup = definition.attackWindup;
                manager.SetCombatStatus("鲨鱼攻击前摇");
            }
            else
            {
                windup -= Time.deltaTime;
                if (windup <= 0f)
                {
                    if (distance <= definition.attackRange) manager.ApplyEnemyDamage(definition.attackDamage);
                    attacking = false;
                }
            }
        }

        public void ApplyDamage(float amount)
        {
            if (dead || amount <= 0f) return;
            health = Mathf.Max(0f, health - amount);
            hitFlashRemaining = 0.12f;
            if (health <= 0f)
            {
                dead = true;
                manager.OnEnemyDefeated(this);
                Destroy(gameObject);
            }
            else if (manager != null)
            {
                manager.SetCombatStatus("命中敌人 · 剩余 HP " + health.ToString("0"));
            }
        }

        private IEnumerator Flash()
        {
            var old = bodyRenderer.material.color;
            bodyRenderer.material.color = Color.white;
            yield return new WaitForSeconds(0.08f);
            if (bodyRenderer != null) bodyRenderer.material.color = old;
        }
    }

    public sealed class S1Facility : MonoBehaviour
    {
        public string FacilityId { get; private set; }
        public void Configure(string id) { FacilityId = id; }
    }

    public sealed class S1GameManager : MonoBehaviour
    {
        public static Func<bool> PrimaryActionOverride, InteractOverride, BuildActionOverride, WorldPointerBlocked;
        public static Action<S1SaveData> SaveExtender, RestoreNotifier;
        public static Func<S1SaveData, Action> PrepareRestoreExtension;
        public static Action CancelPreparedRestore;
        public static Func<bool> SaveReady;
        public static Action<List<S1InventoryEntry>> DeathExtender;
        [SerializeField] private TextAsset configAsset;
        [SerializeField] private S0PlayerController player;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private Transform raftRoot, facilityRoot, enemyRoot;
        [SerializeField] private S1HudController hud;
        [SerializeField] private Material facilityMaterial, enemyMaterial;
        private S1Inventory inventory, storage;
        private S1SaveService saveService;
        private S1ClockRuntime clock;
        private S1SurvivalRuntime survival;
        private S1ProductionRuntime production;
        private S1SalvageRuntime salvage;
        private S0InputService input;
        private List<S1FacilityState> facilities = new List<S1FacilityState>();
        private List<S1InventoryEntry> recoveryItems = new List<S1InventoryEntry>();
        private Vector3 recoveryPosition;
        private GameObject recoveryMarker;
        private S1Enemy enemy;
        private int salvageCount, returnCount, deathCount, nightDeaths;
        private bool dead, paused, restoreRejected, firstNightSurvived, enemySpawned, enemyResolved, returnedAtCurrentBase, observedNight, hasObtainedPollutedWater;
        private bool nightEncountered;
        private string status = "S1 初始化";
        private float attackCooldown;
        private LineRenderer hookLine;
        private S1ConfigData Config => S1ConfigRuntime.Current;
        public IS1Inventory InventoryService => inventory;
        public IS1SurvivalState SurvivalService => survival;
        public IS1SalvageService SalvageService => salvage;
        public IS1ProductionService ProductionService => production;
        public IS1Clock Clock => clock;
        public IS1SaveService SaveService => saveService;
        public S0PlayerController Player => player;
        public S1Inventory Inventory => inventory;
        public S1VitalsData Vitals => survival?.Data;
        public double GameSeconds => clock?.GameSeconds ?? 0;
        public bool IsNight => clock != null && clock.IsNight;
        public bool IsDead => dead;
        public bool IsPaused => paused;
        public bool IsAtBase => IsNearBase();
        public bool CanAct => !dead && !paused && !restoreRejected && S0WorldState.Current == GameStateId.Gameplay && player != null;
        public string Status => status;
        public int SalvageCount => salvageCount;
        public int ReturnCount => returnCount;
        public int DeathCount => deathCount;
        public int RecoveryItemCount => recoveryItems.Sum(x => x.quantity);
        public Vector3 RecoveryPosition => recoveryPosition;
        public Vector3 PlayerBirthPosition => Config.playerSpawnPosition;
        public bool FirstNightSurvived => firstNightSurvived;
        public bool EnemyEncountered => enemySpawned;
        public bool EnemyResolved => enemyResolved;
        public double FirstCleanWaterTime { get; private set; } = -1;
        public double FirstInjuryTime { get; private set; } = -1;
        public double FirstDeathTime { get; private set; } = -1;
        public float ProductionRemaining => production?.State.active == true ? production.State.remainingSeconds : -1;
        public string ProductionId => production?.State.productionId;
        public float SalvageChannelRemaining => salvage?.Remaining ?? -1;
        public string ChannelTargetId => salvage?.TargetId ?? string.Empty;
        public IReadOnlyList<S1InventoryEntry> StorageEntries => storage?.ToEntries() ?? new List<S1InventoryEntry>();
        public bool InventoryPanelOpen { get; private set; }
        public string CurrentObjective => recoveryItems.Count > 0 ? "返回回收标记按 E；背包满时先在仓库存放物资" :
            production?.State.active == true ? (production.State.readyToClaim ? "产物已就绪：靠近设施并留出背包空间领取" : "正在生产：可在设施附近等待完成") :
            salvageCount < 3 ? "指向漂浮物并左键，完成三次打捞，获得木材、金属、塑料和污染水" :
            !HasFacility("purifier_basic") ? "返回木筏按 B 建净水器；靠近净水器按 E 净水，按 G 饮用" :
            !HasFacility("workbench_basic") ? "净水器旁按 E 净水；补充木材和金属，返回按 B 建工作台" :
            inventory.Count("basic_tool") == 0 ? "靠近工作台按 E 制作工具，需要木材、金属、纤维" :
            !enemyResolved ? "带工具离开木筏探索；左键攻击鲨鱼或拉开距离脱离追击" :
            !HasFacility("storage_basic") ? "收集木材和塑料，返回木筏按 B 建仓库；Tab 打开存取面板" :
            !firstNightSurvived ? "夜间视野缩小，基地灯提供照明；备好食物和净水，等待天亮" :
            "首夜已度过：Esc 保存并退出，可在标题继续游戏";
        public int ActiveEnemyCount => enemy != null && !enemy.IsDead ? 1 : 0;
        public bool HasFacility(string id) => facilities.Any(x => x.facilityId == id && x.active);

        public void Configure(TextAsset asset, S0PlayerController playerController, S1HudController hudController,
            Transform raft, Transform facilityParent, Transform enemyParent, S1SaveService saveOverride = null)
        {
            configAsset = asset; player = playerController; hud = hudController; raftRoot = raft;
            facilityRoot = facilityParent; enemyRoot = enemyParent; if (saveOverride != null) saveService = saveOverride;
        }
        private void Awake()
        {
            if (!S1ConfigRuntime.IsReady && !S1ConfigRuntime.Initialize(configAsset, out var error))
            { status = "S1_CONFIG_ERROR · " + error; enabled = false; return; }
            inventory = new S1Inventory(Config); storage = new S1Inventory(Config, Config.storageCapacity);
            clock = new S1ClockRuntime(Config); survival = new S1SurvivalRuntime(Config, inventory, OnDamage, () => CanAct);
            production = new S1ProductionRuntime(this, Config, inventory); salvage = new S1SalvageRuntime(this, Config);
            production.Completed += OnProductionCompleted; salvage.Completed += OnSalvageCompleted;
            saveService ??= new S1SaveService(); input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();
        }
        private void Start()
        {
            Application.targetFrameRate = S0NumericConstants.TargetFrameRate; Application.runInBackground = true;
            Time.timeScale = 1; paused = false; dead = false; S0WorldState.Current = GameStateId.Gameplay; input?.SetWorldInputEnabled(true);
            InventoryService.TryAdd("hook", 1, out _);
            if (S1Session.TryTake(out var restore)) { Restore(restore); if (restoreRejected) restore = null; }
            else { player?.SetSpawnState(Config.playerSpawnPosition, Vector3.forward); status = "新游戏 · 指向漂浮物并左键打捞"; }
            if (restore == null && !restoreRejected) RestoreNotifier?.Invoke(null);
            returnedAtCurrentBase = IsNearBase();
            if (S1StageOptions.OnlyS1)
                gameObject.AddComponent<S1VisionController>().Configure(this, player, targetCamera != null ? targetCamera : Camera.main, raftRoot, Config);
            if (hud != null) { hud.Configure(this); hud.ConfigurePauseActions(Resume, SaveFromPause, LoadFromPause, ReturnToTitle, QuitGame); }
            hookLine = gameObject.AddComponent<LineRenderer>(); hookLine.positionCount = 2; hookLine.startWidth = .045f; hookLine.endWidth = .045f;
            hookLine.sharedMaterial = facilityMaterial; hookLine.enabled = false;
        }
        private void Update()
        {
            if (input == null || clock == null) return;
            if (input.WasPressed(InputActionId.Pause)) { if (paused) Resume(); else Pause(); return; }
            if (paused || S0WorldState.Current != GameStateId.Gameplay || restoreRejected) return;
            if (Vitals.hp <= 0 && !dead) Die();
            if (!IsNearBase()) returnedAtCurrentBase = false;
            clock.Tick(Time.deltaTime); SurvivalService.Tick(Time.deltaTime); production.Tick(Time.deltaTime); salvage.Tick(Time.deltaTime);
            attackCooldown = Mathf.Max(0, attackCooldown - Time.deltaTime);
            if (input.WasPressed(InputActionId.Inventory)) InventoryPanelOpen = !InventoryPanelOpen;
            player.InputSuppressed = InventoryPanelOpen;
            if (input.WasPressed(InputActionId.UseFood)) TryUseItem("canned_food");
            if (input.WasPressed(InputActionId.UseWater)) TryUseItem("clean_water");
            if (input.WasPressed(InputActionId.UseMedicine)) TryUseItem("medkit_basic");
            if (!InventoryPanelOpen) HandleActions();
            HandleNightTransition(); UpdateEncounter(); UpdateHook();
        }
        private void HandleActions()
        {
            if (!CanAct) return;
            player.ApplyAim(input.Aim);
            if (input.WasPressed(InputActionId.PrimaryAction) && !(WorldPointerBlocked?.Invoke() ?? false))
            {
                if (PrimaryActionOverride?.Invoke() != true)
                {
                    var delta = enemy == null ? Vector3.zero : enemy.transform.position - player.Position; delta.y = 0;
                    if (enemy != null && !enemy.IsDead && delta.magnitude <= Config.weaponRange && Vector3.Angle(player.Facing, delta) <= 60)
                    {
                        if (InventoryService.Count("basic_tool") == 0) status = "需要先制作基础工具";
                        else if (attackCooldown <= 0) { enemy.ApplyDamage(Config.weaponDamage); attackCooldown = Config.weaponCooldown; }
                    }
                    else TrySalvageNearest();
                }
            }
            if (input.WasPressed(InputActionId.Interact))
            {
                if (TryClaimRecoveryForTest()) return;
                if (IsNearFacility("purifier_basic") && InventoryService.Count("polluted_water") > 0 && TryStartPurification()) return;
                if (IsNearFacility("workbench_basic") && InventoryService.Count("basic_tool") == 0 && TryCraftTool()) return;
                if (IsNearFacility("workbench_basic") && InventoryService.Count("enemy_scrap") > 0 && TryCraftRecipe("scrap_metal")) return;
                if (InteractOverride?.Invoke() == true) return;
                if (TryReturnToRaft()) return;
                TrySalvageNearest();
            }
            if (input.WasPressed(InputActionId.Build) && BuildActionOverride?.Invoke() != true) TryBuildNextFacility();
        }
        public bool TrySalvageNearest()
        {
            string pointedTarget = null;
            var camera = targetCamera != null ? targetCamera : Camera.main;
            if (input != null && input.Aim.HasScreenPosition && camera != null)
            {
                var ray = camera.ScreenPointToRay(input.Aim.ScreenPosition);
                foreach (var hit in Physics.RaycastAll(ray, 100f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
                {
                    if (hit.transform == player.transform || hit.transform.IsChildOf(player.transform)) continue;
                    var target = hit.transform.GetComponentInParent<S1SalvageTarget>();
                    if (target != null && target.IsAvailable) pointedTarget = target.TargetId;
                    break;
                }
            }
            var ok = SalvageService.TryStartSalvage(pointedTarget, player.Position, player.Facing, out var error);
            status = ok ? "抓钩命中 · 拉回中" : error; return ok;
        }
        private void OnSalvageCompleted(S1SalvageResult result)
        {
            if (result.Succeeded) { salvageCount++; status = "打捞完成 · " + string.Join(" ", result.Granted.Select(x => x.itemId + "×" + x.quantity)); }
            else status = result.Code;
        }
        public bool TryGrantSalvage(IEnumerable<S1Amount> amounts)
        {
            if (amounts == null) return false;
            var candidate = amounts?.Select(x => new S1Amount { itemId = x.itemId, quantity = x.quantity }).ToList() ?? new List<S1Amount>();
            if (!hasObtainedPollutedWater && salvageCount >= 2 && !candidate.Any(x => x.itemId == "polluted_water"))
                candidate.Add(new S1Amount { itemId = "polluted_water", quantity = 1 });
            var granted = inventory.TryExchange(null, candidate, out _);
            if (granted && inventory.Count("polluted_water") > 0) hasObtainedPollutedWater = true;
            return granted;
        }
        public bool TryBuildNextFacility()
        {
            foreach (var definition in Config.facilities)
            {
                if (HasFacility(definition.id)) continue;
                var ok = ProductionService.TryBuild(definition.recipeId, definition.localAnchor, out var error);
                var recipe = Config.recipes.First(x => x.id == definition.recipeId);
                status = ok ? definition.displayName + " 建造中" : "材料/位置不可用 · " + definition.displayName + "（" + string.Join(" ", recipe.inputs.Select(x => x.itemId + "×" + x.quantity)) + "） · " + error;
                return ok;
            }
            status = "基础设施已完成"; return false;
        }
        public bool TryStartPurification()
        {
            var ok = ProductionService.TryStartPurification("purifier_basic", out var error);
            status = ok ? "净水生产已开始" : error; return ok;
        }
        public bool TryCraftTool() => TryCraftRecipe("basic_tool");
        public bool TryCraftRecipe(string id)
        {
            var ok = ProductionService.TryBuild(id, player != null ? player.Position : Vector3.zero, out var error);
            status = ok ? "制作中 · " + id : error; return ok;
        }
        private void OnProductionCompleted(S1ProductionResult result)
        {
            status = "生产完成 · " + result.RecipeId;
            if (result.RecipeId == "clean_water_batch" && FirstCleanWaterTime < 0) FirstCleanWaterTime = GameSeconds;
        }
        public S1ActionResult TryUseItem(string id)
        {
            if (!CanAct) return S1ActionResult.Fail("INPUT_IGNORED_STATE");
            var success = SurvivalService.TryConsume(id, out var error); status = success ? "使用 " + id : error;
            return success ? S1ActionResult.Ok(status) : S1ActionResult.Fail(error, status);
        }
        public bool TryTransferStorage(string id, int quantity, bool deposit)
        {
            if (!CanAct || !IsNearFacility("storage_basic")) { status = "靠近储物箱才能存取"; return false; }
            var ok = deposit ? inventory.TryTransferTo(storage, id, quantity, out var error) : storage.TryTransferTo(inventory, id, quantity, out error);
            status = ok ? (deposit ? "存入 " : "取出 ") + id : error; return ok;
        }
        public bool TryDiscard(string id)
        {
            if (!CanAct || id == "hook" || id == "basic_tool") return false;
            return inventory.TryRemove(id, 1, out _);
        }
        public bool IsNearFacility(string id)
        {
            var f = facilities.FirstOrDefault(x => x.facilityId == id && x.active);
            var d = Config.facilities.FirstOrDefault(x => x.id == id);
            return player != null && f != null && d != null && S1ProductionRuntime.FlatDistance(player.Position, f.position) <= d.interactionRadius;
        }
        private bool IsNearBase() => player != null && raftRoot != null && S1ProductionRuntime.FlatDistance(player.Position, raftRoot.position) <= Config.baseRadius;
        public bool TryReturnToRaft()
        {
            if (!CanAct || !IsNearBase() || returnedAtCurrentBase) return false;
            returnedAtCurrentBase = true; returnCount++; status = "已返航"; return true;
        }
        private void HandleNightTransition()
        {
            if (IsNight && !observedNight) { observedNight = true; nightDeaths = deathCount; }
            if (!IsNight && observedNight) { if (nightDeaths == deathCount && !dead) firstNightSurvived = true; observedNight = false; }
        }
        private void UpdateEncounter()
        {
            if (IsNight && !IsNearBase() && enemyResolved && !nightEncountered)
            { enemySpawned = false; enemyResolved = false; nightEncountered = true; }
            if (!enemySpawned && inventory.Count("basic_tool") > 0 && (!IsNearBase() || IsNight)) SpawnEnemy();
            if (enemy != null && !enemy.IsDead && S1ProductionRuntime.FlatDistance(player.Position, enemy.transform.position) > Config.retreatRange)
            { enemyResolved = true; Destroy(enemy.gameObject); enemy = null; status = "已脱离追击 · 可以返航"; }
        }
        private void SpawnEnemy()
        {
            if (enemySpawned || ActiveEnemyCount >= Config.firstNightEnemyLimit || player == null) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule); go.name = "S1_MutantShark";
            go.transform.SetParent(enemyRoot, false); go.transform.position = player.Position + Vector3.forward * 5f;
            go.transform.localScale = new Vector3(1.8f, .35f, .7f);
            if (enemyMaterial != null) go.GetComponent<Renderer>().sharedMaterial = enemyMaterial;
            enemy = go.AddComponent<S1Enemy>(); enemy.Configure(this); enemySpawned = true; status = "变异鲨鱼出现 · 工具攻击或拉开距离";
        }
        public void ApplyEnemyDamage(float amount) { if (CanAct) SurvivalService.ApplyDamage(amount, "enemy"); }
        private void OnDamage(float amount, string source)
        {
            if (FirstInjuryTime < 0) FirstInjuryTime = GameSeconds;
            status = "受到伤害 · " + source;
            if (Vitals.hp <= 0 && !dead) Die();
        }
        public void OnEnemyDefeated(S1Enemy defeated)
        {
            if (enemyResolved) return;
            enemyResolved = true;
            if (!inventory.TryAdd("enemy_scrap", 1, out _))
            {
                if (recoveryItems.Count == 0) recoveryPosition = player.Position;
                AddRecovery("enemy_scrap", 1); RefreshRecoveryMarker();
            }
            status = "敌人已击败 · 废料可在工作台回收为金属";
        }
        public void SetCombatStatus(string value) { status = value; }
        private void Die()
        {
            dead = true; deathCount++; if (FirstDeathTime < 0) FirstDeathTime = GameSeconds;
            salvage.Cancel(); recoveryPosition = player.Position;
            foreach (var entry in inventory.ToEntries())
            {
                if (entry.itemId == "hook" || entry.itemId == "basic_tool" || entry.itemId == "raincoat") continue;
                var count = entry.quantity / 2; if (count <= 0) continue;
                inventory.TryRemove(entry.itemId, count, out _); AddRecovery(entry.itemId, count);
            }
            var extensions = new List<S1InventoryEntry>(); DeathExtender?.Invoke(extensions);
            foreach (var entry in extensions) AddRecovery(entry.itemId, entry.quantity);
            survival.Restore(new S1VitalsData { hp = Config.respawnHp, hunger = Config.respawnHunger, thirst = Config.respawnThirst,
                stamina = Config.respawnStamina, temperature = Config.respawnTemperature });
            player.SetSpawnState(Config.playerSpawnPosition, Vector3.forward); dead = false;
            returnedAtCurrentBase = IsNearBase(); InventoryPanelOpen = false; player.InputSuppressed = false;
            status = "已在木筏复活 · 返回标记位置按 E 回收"; RefreshRecoveryMarker();
        }
        private void AddRecovery(string id, int count)
        {
            var entry = recoveryItems.FirstOrDefault(x => x.itemId == id);
            if (entry == null) recoveryItems.Add(new S1InventoryEntry(id, count)); else entry.quantity = checked(entry.quantity + count);
        }
        public bool TryClaimRecoveryForTest()
        {
            if (!CanAct || recoveryItems.Count == 0 || S1ProductionRuntime.FlatDistance(player.Position, recoveryPosition) > Config.baseRadius) return false;
            for (int i = recoveryItems.Count - 1; i >= 0; i--)
            {
                var entry = recoveryItems[i];
                while (entry.quantity > 0 && inventory.TryAdd(entry.itemId, 1, out _)) entry.quantity--;
                if (entry.quantity == 0) recoveryItems.RemoveAt(i);
            }
            status = recoveryItems.Count == 0 ? "回收完成" : "背包已满 · 剩余物资保留"; RefreshRecoveryMarker(); return true;
        }
        private void RefreshRecoveryMarker()
        {
            if (recoveryMarker != null) Destroy(recoveryMarker);
            if (recoveryItems.Count == 0) return;
            recoveryMarker = GameObject.CreatePrimitive(PrimitiveType.Cube); recoveryMarker.name = "S1_RecoveryCrate";
            recoveryMarker.transform.position = recoveryPosition + Vector3.up * .3f; recoveryMarker.transform.localScale = Vector3.one * .5f;
            if (facilityMaterial != null) recoveryMarker.GetComponent<Renderer>().sharedMaterial = facilityMaterial;
            recoveryMarker.GetComponent<Collider>().isTrigger = true;
        }
        public void CompleteFacility(string id, Vector3 position)
        {
            if (HasFacility(id)) return;
            CreateFacilityView(id, position, facilityRoot);
            facilities.Add(new S1FacilityState { facilityId = id, position = position, active = true });
        }
        private GameObject CreateFacilityView(string id, Vector3 position, Transform parent)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = "S1_Facility_" + id;
            go.transform.SetParent(parent, true); go.transform.position = position; go.transform.localScale = new Vector3(1.2f, .8f, 1.2f);
            if (facilityMaterial != null) go.GetComponent<Renderer>().sharedMaterial = facilityMaterial;
            go.AddComponent<S1Facility>().Configure(id); return go;
        }
        private void UpdateHook()
        {
            if (hookLine == null) return;
            hookLine.enabled = salvage.IsBusy;
            if (!salvage.IsBusy) return;
            var target = S1SalvageRuntime.Targets.FirstOrDefault(x => x.TargetId == salvage.TargetId);
            if (target == null) return;
            hookLine.SetPosition(0, player.Position + Vector3.up * .7f);
            hookLine.SetPosition(1, Vector3.Lerp(player.Position + Vector3.up * .7f, target.transform.position, Mathf.Clamp01(salvage.Remaining / Config.salvageDuration)));
        }
        public void AdvanceGameTimeForTest(float seconds)
        {
            if (seconds <= 0 || paused) return;
            clock.Tick(seconds); survival.Tick(seconds); production.Tick(seconds); salvage.Tick(seconds); HandleNightTransition();
        }
        public void SpawnEnemyForTest() => SpawnEnemy();
        public void SetGameSecondsForTest(double seconds) { clock.Restore(Math.Max(0, seconds)); HandleNightTransition(); }
        public void SetPausedForTest(bool value) { if (value) Pause(); else Resume(); }
        private void Pause()
        {
            if (paused) return; salvage.Cancel(); paused = true; S0WorldState.Current = GameStateId.PauseMenu;
            input?.SetWorldInputEnabled(false); Time.timeScale = 0; InventoryPanelOpen = false;
            if (player != null) player.InputSuppressed = false;
            var result = Save(); status = result.Succeeded ? "已暂停 · 已保存" : "已暂停 · 保存失败 · " + result.Code + " · " + result.Message; hud?.SetPaused(true);
        }
        private void Resume()
        { if (!paused) return; paused = false; Time.timeScale = 1; input?.SetWorldInputEnabled(true); S0WorldState.Current = GameStateId.Gameplay; hud?.SetPaused(false); }
        private void SaveFromPause() { if (paused) { var r = Save(); status = r.Succeeded ? "已保存" : r.Message; } }
        private void LoadFromPause()
        {
            var result = SaveService.Load(); if (!result.Succeeded) { status = result.Message; return; }
            if (S0Bootstrap.Instance == null || S0Bootstrap.Instance.IsLoading) return;
            S1Session.PrepareContinue(result.Data); Time.timeScale = 1; S0Bootstrap.Instance.LoadScene("S1Gameplay");
        }
        private void ReturnToTitle()
        {
            var result = Save(); if (!result.Succeeded && !restoreRejected) { status = result.Message; return; }
            Time.timeScale = 1; S0Bootstrap.Instance?.LoadScene("Title");
        }
        private void QuitGame()
        {
            var result = Save(); if (!result.Succeeded && !restoreRejected) { status = result.Message; return; }
            Time.timeScale = 1; Application.Quit();
        }
        public S1SaveResult Save()
        {
            if (restoreRejected || player == null || inventory == null || (SaveReady != null && !SaveReady())) return new S1SaveResult(false, "S1_SAVE_REJECTED", "原存档已保护或场景未就绪");
            var savedTargets = S1SaveData.CreateDefaultSalvageStates();
            foreach (var target in S1SalvageRuntime.Targets)
            {
                var index = savedTargets.FindIndex(x => x.targetId == target.TargetId);
                if (index >= 0) savedTargets[index] = target.CaptureState();
            }
            var data = new S1SaveData
            {
                buildId = Config.buildId, position = player.Position, facing = player.Facing, gameSeconds = GameSeconds,
                salvageCount = salvageCount, returnCount = returnCount, firstNightSurvived = firstNightSurvived,
                playerDead = dead, deathCount = deathCount, hasObtainedPollutedWater = hasObtainedPollutedWater,
                observedNight = observedNight, nightDeaths = nightDeaths,
                salvageTargets = savedTargets,
                recoveryClaimed = recoveryItems.Count == 0, vitals = new S1VitalsData { hp = Vitals.hp, hunger = Vitals.hunger,
                    thirst = Vitals.thirst, stamina = Vitals.stamina, temperature = Vitals.temperature },
                inventory = inventory.ToEntries(), storage = storage.ToEntries(),
                facilities = facilities.Select(x => new S1FacilityState { facilityId = x.facilityId, position = x.position, active = x.active }).ToList(),
                recoveryItems = recoveryItems.Select(x => new S1InventoryEntry(x.itemId, x.quantity)).ToList(),
                production = new S1ProductionState { active = production.State.active, productionId = production.State.productionId,
                    remainingSeconds = production.State.remainingSeconds, facilityId = production.State.facilityId,
                    anchor = production.State.anchor, readyToClaim = production.State.readyToClaim },
                recoveryCrate = new S1RecoveryCrateState { active = recoveryItems.Count > 0, claimed = recoveryItems.Count == 0,
                    position = recoveryPosition, items = recoveryItems.Select(x => new S1InventoryEntry(x.itemId, x.quantity)).ToList() },
                progressFlags = new S1ProgressFlags { purifierBuilt = HasFacility("purifier_basic"), workbenchBuilt = HasFacility("workbench_basic"),
                    storageBuilt = HasFacility("storage_basic"), toolCrafted = inventory.Count("basic_tool") > 0,
                    enemyEncountered = enemySpawned, enemyResolved = enemyResolved, nightEncountered = nightEncountered, returnedToRaft = returnCount > 0, firstNightSurvived = firstNightSurvived }
            };
            SaveExtender?.Invoke(data); return SaveService.Save(data);
        }
        private void Restore(S1SaveData data)
        {
            if (data == null || !saveService.Validate(data).Succeeded || player == null)
            { RejectRestore("原文件已保护"); return; }
            var candidateInventory = new S1Inventory(Config); var candidateStorage = new S1Inventory(Config, Config.storageCapacity);
            GameObject prepared = null;
            S1SurvivalRuntime candidateSurvival;
            S1ProductionRuntime candidateProduction;
            S1ClockRuntime candidateClock;
            S1SalvageRuntime candidateSalvage;
            List<S1FacilityState> candidateFacilities;
            List<S1InventoryEntry> candidateRecovery;
            S1SalvageTarget[] targets;
            GameObject candidateMarker = null;
            S1Enemy candidateEnemy = null;
            Action commitExtension = null;
            try
            {
                candidateInventory.Restore(data.inventory); candidateStorage.Restore(data.storage);
                candidateSurvival = new S1SurvivalRuntime(Config, candidateInventory, OnDamage, () => CanAct); candidateSurvival.Restore(data.vitals);
                candidateProduction = new S1ProductionRuntime(this, Config, candidateInventory); candidateProduction.Restore(data.production);
                candidateProduction.Completed += OnProductionCompleted;
                candidateSalvage = new S1SalvageRuntime(this, Config); candidateSalvage.Completed += OnSalvageCompleted;
                candidateClock = new S1ClockRuntime(Config); candidateClock.Restore(data.gameSeconds);
                candidateFacilities = data.facilities.Select(x => new S1FacilityState { facilityId = x.facilityId, position = x.position, active = x.active }).ToList();
                candidateRecovery = data.recoveryItems.Select(x => new S1InventoryEntry(x.itemId, x.quantity)).ToList();
                targets = S1SalvageRuntime.Targets.ToArray();
                prepared = new GameObject("S1_RestorePrepared"); prepared.SetActive(false);
                foreach (var facility in candidateFacilities.Where(x => x.active)) CreateFacilityView(facility.facilityId, facility.position, prepared.transform);
                if (candidateRecovery.Count > 0)
                {
                    candidateMarker = GameObject.CreatePrimitive(PrimitiveType.Cube); candidateMarker.transform.SetParent(prepared.transform);
                    candidateMarker.name = "S1_RecoveryCrate"; candidateMarker.transform.position = data.recoveryCrate.position + Vector3.up * .3f;
                    candidateMarker.transform.localScale = Vector3.one * .5f; candidateMarker.GetComponent<Collider>().isTrigger = true;
                    if (facilityMaterial != null) candidateMarker.GetComponent<Renderer>().sharedMaterial = facilityMaterial;
                }
                if (data.progressFlags.enemyEncountered && !data.progressFlags.enemyResolved)
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Capsule); go.transform.SetParent(prepared.transform);
                    go.name = "S1_MutantShark"; go.transform.position = data.position + Vector3.forward * 5f; go.transform.localScale = new Vector3(1.8f, .35f, .7f);
                    if (enemyMaterial != null) go.GetComponent<Renderer>().sharedMaterial = enemyMaterial;
                    candidateEnemy = go.AddComponent<S1Enemy>(); candidateEnemy.Configure(this);
                }
                commitExtension = PrepareRestoreExtension?.Invoke(data);
                if (!player.SetSpawnState(data.position, data.facing)) throw new InvalidOperationException("S1_POSITION_INVALID");
            }
            catch (Exception ex)
            {
                CancelPreparedRestore?.Invoke();
                if (prepared != null) Destroy(prepared);
                RejectRestore("运行状态未改变 · " + ex.Message); return;
            }
            // Candidate state and inactive scene views are prepared before this single-frame commit.
            salvage.Cancel();
            inventory = candidateInventory; storage = candidateStorage; survival = candidateSurvival;
            production = candidateProduction; clock = candidateClock; salvage = candidateSalvage;
            if (facilityRoot != null) foreach (var old in facilityRoot.GetComponentsInChildren<S1Facility>(true)) { old.gameObject.SetActive(false); Destroy(old.gameObject); }
            if (recoveryMarker != null) { recoveryMarker.SetActive(false); Destroy(recoveryMarker); }
            if (enemy != null) { enemy.gameObject.SetActive(false); Destroy(enemy.gameObject); }
            foreach (var view in prepared.GetComponentsInChildren<S1Facility>(true)) view.transform.SetParent(facilityRoot, true);
            if (candidateMarker != null) candidateMarker.transform.SetParent(transform, true);
            if (candidateEnemy != null) candidateEnemy.transform.SetParent(enemyRoot, true);
            Destroy(prepared); recoveryMarker = candidateMarker; enemy = candidateEnemy;
            facilities = candidateFacilities; recoveryItems = candidateRecovery;
            salvageCount = data.salvageCount; returnCount = data.returnCount;
            firstNightSurvived = data.firstNightSurvived; deathCount = data.deathCount; dead = data.playerDead;
            hasObtainedPollutedWater = data.hasObtainedPollutedWater;
            recoveryPosition = data.recoveryCrate.position;
            enemySpawned = data.progressFlags.enemyEncountered; enemyResolved = data.progressFlags.enemyResolved;
            nightEncountered = data.progressFlags.nightEncountered;
            foreach (var target in targets) target.RestoreState(data.salvageTargets.FirstOrDefault(x => x.targetId == target.TargetId));
            observedNight = data.observedNight; nightDeaths = data.nightDeaths;
            returnedAtCurrentBase = IsNearBase(); InventoryPanelOpen = false; player.InputSuppressed = false;
            restoreRejected = false; status = "S1_LOAD OK";
            commitExtension?.Invoke();
        }
        private void RejectRestore(string reason)
        {
            restoreRejected = true; status = "S1_SAVE_REJECTED · " + reason;
            if (player != null) { player.InputSuppressed = true; player.StopImmediate(); }
            input?.SetWorldInputEnabled(false);
        }
        private void OnApplicationQuit() { if (enabled && inventory != null) Save(); }
    }
}
