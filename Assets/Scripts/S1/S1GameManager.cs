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
        public bool IsDead => dead;
        public float Health => health;
        public void Configure(S1GameManager owner)
        {
            manager = owner;
            var enemy = S1ConfigRuntime.Current.enemies.FirstOrDefault(x => x.id == "mutant_shark");
            health = enemy == null ? 40f : enemy.health;
            bodyRenderer = GetComponentInChildren<Renderer>();
        }

        private void Update()
        {
            if (dead || manager == null || manager.Player == null || S0WorldState.Current != GameStateId.Gameplay) return;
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
                    manager.ApplyEnemyDamage(definition.attackDamage);
                    attacking = false;
                }
            }
        }

        public void ApplyDamage(float amount)
        {
            if (dead || amount <= 0f) return;
            health = Mathf.Max(0f, health - amount);
            if (bodyRenderer != null) StartCoroutine(Flash());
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
        public static Func<bool> PrimaryActionOverride;
        public static Func<bool> InteractOverride;
        public static Func<bool> BuildActionOverride;
        public static Action<S1SaveData> SaveExtender;
        public static Action<S1SaveData> RestoreNotifier;

        [SerializeField] private TextAsset configAsset;
        [SerializeField] private S0PlayerController player;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private Transform raftRoot;
        [SerializeField] private S1HudController hud;
        [SerializeField] private Transform facilityRoot;
        [SerializeField] private Transform enemyRoot;
        [SerializeField] private Material facilityMaterial;
        [SerializeField] private Material enemyMaterial;
        private S1Inventory inventory;
        private S1SaveService saveService;
        private readonly List<S1FacilityState> facilities = new List<S1FacilityState>();
        private readonly List<S1InventoryEntry> recoveryItems = new List<S1InventoryEntry>();
        private S1VitalsData vitals;
        private double gameSeconds;
        private float productionRemaining = -1f;
        private string productionId;
        private int salvageCount;
        private int returnCount;
        private bool firstNightSurvived;
        private bool dead;
        private bool paused;
        private bool enemySpawned;
        private bool enemyResolved;
        private bool returnedAtCurrentBase;
        private float lastDay;
        private string status = "S1 初始化";
        private S0InputService input;
        private S1Enemy enemy;
        private S1SalvageTarget channelTarget;
        private float salvageChannelRemaining = -1f;

        public float SalvageChannelRemaining => salvageChannelRemaining;
        public string ChannelTargetId => channelTarget != null ? channelTarget.TargetId : string.Empty;

        public S0PlayerController Player => player;
        public S1Inventory Inventory => inventory;
        public S1VitalsData Vitals => vitals;
        public double GameSeconds => gameSeconds;
        public int SalvageCount => salvageCount;
        public int ReturnCount => returnCount;
        public bool IsNight => S1ConfigRuntime.IsReady && (gameSeconds % S1ConfigRuntime.Current.gameDaySeconds) >= S1ConfigRuntime.Current.daySeconds;
        public string Status => status;
        public bool IsDead => dead;
        public bool IsPaused => paused;
        public bool HasFacility(string id) => facilities.Any(x => x.facilityId == id && x.active);
        public int ActiveEnemyCount => enemy != null && !enemy.IsDead ? 1 : 0;

        public void Configure(TextAsset asset, S0PlayerController playerController, S1HudController hudController,
            Transform raft, Transform facilityParent, Transform enemyParent, S1SaveService saveOverride = null)
        {
            configAsset = asset; player = playerController; hud = hudController; raftRoot = raft;
            facilityRoot = facilityParent; enemyRoot = enemyParent; if (saveOverride != null) saveService = saveOverride;
        }

        private void Awake()
        {
            if (!S1ConfigRuntime.IsReady && !S1ConfigRuntime.Initialize(configAsset, out var error))
            {
                status = "S1_CONFIG_ERROR · " + error;
                enabled = false;
                return;
            }
            inventory = new S1Inventory(S1ConfigRuntime.Current);
            vitals = new S1VitalsData { hp = S1ConfigRuntime.Current.hpMax, hunger = S1ConfigRuntime.Current.hungerMax, thirst = S1ConfigRuntime.Current.thirstMax, stamina = S1ConfigRuntime.Current.staminaMax };
            saveService = saveService ?? new S1SaveService();
            input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();
        }

        private void Start()
        {
            Application.targetFrameRate = S0NumericConstants.TargetFrameRate;
            Application.runInBackground = true;
            Time.timeScale = 1f;
            paused = false; dead = false; S0WorldState.Current = GameStateId.Gameplay;
            input?.SetWorldInputEnabled(true);
            foreach (var target in FindSalvageTargets())
                if (target != null && !target.gameObject.activeSelf) target.gameObject.SetActive(true);
            inventory.TryAdd("hook", 1, out _);
            if (S1Session.TryTake(out var restore)) Restore(restore); else status = "新游戏 · 先打捞 3 次";
            RestoreNotifier?.Invoke(restore);
            if (hud != null) hud.Configure(this);
            hud?.ConfigurePauseActions(Resume, SaveFromPause, LoadFromPause, ReturnToTitle, QuitGame);
        }

        private void Update()
        {
            if (input == null || !S1ConfigRuntime.IsReady) return;
            if (input.WasPressed(InputActionId.Pause)) { if (paused) Resume(); else Pause(); return; }
            if (paused || S0WorldState.Current != GameStateId.Gameplay) return;
            if (!IsNearBase()) returnedAtCurrentBase = false;
            var dt = Time.deltaTime;
            gameSeconds += dt;
            TickVitals(dt);
            TickProduction(dt);
            TickSalvageChannel(dt);
            HandleActions();
            HandleNightTransition();
        }

        private void HandleActions()
        {
            if (dead)
            {
                if (input.WasPressed(InputActionId.Interact) && IsNearBase()) ClaimRecovery();
                return;
            }
            if (input.WasPressed(InputActionId.PrimaryAction))
            {
                if (PrimaryActionOverride != null && PrimaryActionOverride()) return;
                if (enemy != null && !enemy.IsDead)
                {
                    if (Vector3.Distance(player.Position, enemy.transform.position) <= 2.3f)
                        enemy.ApplyDamage(S1ConfigRuntime.Current.weaponDamage);
                    else
                        status = "敌人超出攻击范围 · 靠近至 2.3 米内后左键攻击";
                }
                else
                    TrySalvageNearest();
            }
            if (input.WasPressed(InputActionId.Interact))
            {
                var interacted = TryStartPurification();
                if (!interacted && inventory.Count("clean_water") > 0) { Consume("clean_water"); interacted = true; }
                if (!interacted && HasFacility("workbench_basic") && IsNearBase()) interacted = TryCraftTool();
                if (!interacted && InteractOverride != null) interacted = InteractOverride();
                if (!interacted) interacted = TryReturnToRaft();
                if (!interacted) interacted = TrySalvageNearest();
                if (!interacted) SetInteractHint();
            }
            if (input.WasPressed(InputActionId.Build))
            {
                if (BuildActionOverride != null && BuildActionOverride()) return;
                TryBuildNextFacility();
            }
            if (input.WasPressed(InputActionId.Inventory)) status = "库存 · " + InventorySummary();
        }

        public bool TrySalvageNearest()
        {
            if (salvageChannelRemaining >= 0f)
            {
                status = "打捞进行中 · " + ChannelTargetId + "（重复按键无效）";
                return false;
            }
            var allTargets = FindSalvageTargets();
            var targets = allTargets
                .Where(x => x.IsAvailable && Vector3.Distance(player.Position, x.transform.position) <= S1ConfigRuntime.Current.salvageRange)
                .OrderBy(x => Vector3.Distance(player.Position, x.transform.position)).ToArray();
            if (targets.Length == 0)
            {
                status = allTargets.Length == 0 ? "S1_TARGETS_MISSING" : "S1_TARGET_OUT_OF_RANGE";
                Debug.LogError("S1_SALVAGE_REJECTED status=" + status + " pos=" + player.Position + " all=" + string.Join(",", allTargets.Select(x => x.TargetId + ":" + x.IsAvailable + ":" + Vector3.Distance(player.Position, x.transform.position).ToString("0.0"))));
                return false;
            }
            var target = targets[0];
            if (!target.TryBeginClaim(this)) { status = "S1_TARGET_BUSY"; return false; }
            channelTarget = target;
            salvageChannelRemaining = S1ConfigRuntime.Current.salvageDuration;
            status = "打捞中 · " + target.TargetId + "（剩余 " + Mathf.CeilToInt(salvageChannelRemaining) + " 秒）";
            return true;
        }

        private void TickSalvageChannel(float seconds)
        {
            if (salvageChannelRemaining < 0f) return;
            if (dead) { CancelSalvageChannel("打捞中断 · 已死亡"); return; }
            if (channelTarget == null || !channelTarget.isActiveAndEnabled ||
                Vector3.Distance(player.Position, channelTarget.transform.position) > S1ConfigRuntime.Current.salvageRange)
            {
                CancelSalvageChannel("打捞中断 · 目标超出射程");
                return;
            }
            salvageChannelRemaining -= seconds;
            if (salvageChannelRemaining > 0f)
            {
                status = "打捞中 · " + channelTarget.TargetId + "（剩余 " + Mathf.CeilToInt(salvageChannelRemaining) + " 秒）";
                return;
            }
            var target = channelTarget;
            channelTarget = null;
            salvageChannelRemaining = -1f;
            if (target.CompleteClaim(this))
            {
                salvageCount++;
                status = "打捞成功 · " + salvageCount + "/3 · " + InventorySummary();
                if (salvageCount >= 3 && !enemySpawned) SpawnEnemy();
            }
            else
            {
                status = "S1_INVENTORY_FULL";
                Debug.Log("S1_SALVAGE rejected id=" + target.TargetId + " weight=" + inventory.CurrentWeight + "/" + inventory.Capacity);
            }
        }

        private void CancelSalvageChannel(string reason)
        {
            if (channelTarget != null) channelTarget.CancelClaim();
            channelTarget = null;
            salvageChannelRemaining = -1f;
            status = reason;
        }

        public bool TryGrantSalvage(IEnumerable<S1Amount> amounts)
        {
            var list = amounts == null ? new List<S1Amount>() : amounts.Where(x => x != null && x.quantity > 0).ToList();
            foreach (var amount in list)
                if (inventory.Count(amount.itemId) + amount.quantity > Definition(amount.itemId).maxStack || inventory.CurrentWeight + amount.quantity * inventory.Weight(amount.itemId) > inventory.Capacity + 0.001f)
                    return false;
            foreach (var amount in list) inventory.TryAdd(amount.itemId, amount.quantity, out _);
            return true;
        }

        private static S1SalvageTarget[] FindSalvageTargets()
        {
            return Resources.FindObjectsOfTypeAll<S1SalvageTarget>()
                .Where(x => x != null && x.gameObject.scene.IsValid())
                .Distinct()
                .ToArray();
        }

        public bool TryBuildNextFacility()
        {
            var order = new[] { "purifier_basic", "workbench_basic", "storage_basic" };
            foreach (var id in order)
            {
                if (HasFacility(id)) continue;
                var definition = S1ConfigRuntime.Current.facilities.First(x => x.id == id);
                var recipe = Recipe(id);
                if (!TryConsumeRecipe(recipe)) { status = "材料不足 · " + definition.displayName + "（" + RecipeText(recipe) + "）"; return false; }
                var anchor = definition.localAnchor;
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = "S1_Facility_" + id; go.transform.SetParent(facilityRoot, false); go.transform.localPosition = anchor; go.transform.localScale = new Vector3(1.2f, 0.8f, 1.2f);
                if (facilityMaterial != null) go.GetComponent<Renderer>().sharedMaterial = facilityMaterial;
                go.AddComponent<S1Facility>().Configure(id);
                facilities.Add(new S1FacilityState { facilityId = id, position = go.transform.position, active = true });
                status = definition.displayName + " 建造完成";
                return true;
            }
            status = "基础设施已完成";
            return false;
        }

        public bool TryStartPurification()
        {
            if (!HasFacility("purifier_basic") || productionRemaining >= 0f) return false;
            if (inventory.Count("polluted_water") < 1 || inventory.Count("wood") < 1) { status = "净水材料不足"; return false; }
            inventory.TryRemove("polluted_water", 1, out _); inventory.TryRemove("wood", 1, out _);
            productionId = "clean_water_batch"; productionRemaining = 30f; status = "净水中 · 30 秒"; return true;
        }

        public bool TryCraftTool()
        {
            if (!HasFacility("workbench_basic") || inventory.Count("basic_tool") > 0)
            {
                status = "工具制作不可 · 工作台=" + HasFacility("workbench_basic") + " · 已有工具=" + inventory.Count("basic_tool");
                Debug.Log("S1_CRAFT_REJECT gate=" + status + " facilities=" + string.Join(",", facilities.Select(x => x.facilityId + ":" + x.active)) + " inv=" + InventorySummary());
                return false;
            }
            var recipe = Recipe("basic_tool");
            if (!TryConsumeRecipe(recipe)) { status = "工具材料不足"; Debug.Log("S1_CRAFT_REJECT materials recipe=" + (recipe == null ? "null" : string.Join(",", recipe.inputs.Select(x => x.itemId + ":" + x.quantity))) + " inv=" + InventorySummary()); return false; }
            inventory.TryAdd("basic_tool", 1, out _); status = "基础工具制作完成"; return true;
        }

        public S1ActionResult TryUseItem(string id)
        {
            if (string.Equals(id, "polluted_water", StringComparison.Ordinal))
            {
                status = "污染水不可直接饮用";
                return S1ActionResult.Fail("S1_POLLUTED_WATER_UNSAFE", status);
            }
            if (!inventory.TryRemove(id, 1, out var error))
            {
                status = "物品不可用 · " + id;
                return S1ActionResult.Fail(error ?? "S1_ITEM_INSUFFICIENT", status);
            }
            if (id == "clean_water") vitals.thirst = Mathf.Min(S1ConfigRuntime.Current.thirstMax, vitals.thirst + 30f);
            else if (id == "canned_food") vitals.hunger = Mathf.Min(S1ConfigRuntime.Current.hungerMax, vitals.hunger + 20f);
            else if (id == "medkit_basic") vitals.hp = Mathf.Min(S1ConfigRuntime.Current.hpMax, vitals.hp + 25f);
            else
            {
                inventory.TryAdd(id, 1, out _);
                status = "物品不可用 · " + id;
                return S1ActionResult.Fail("S1_ITEM_NOT_USABLE", status);
            }
            status = "使用 " + id;
            return S1ActionResult.Ok(status);
        }

        public bool TryReturnToRaft()
        {
            if (!IsNearBase()) { status = "未进入木筏返航半径"; return false; }
            if (returnedAtCurrentBase) return false;
            returnedAtCurrentBase = true;
            returnCount++;
            status = "已返航 · 木筏设施可用";
            return true;
        }

        public void AdvanceGameTimeForTest(float seconds)
        {
            if (seconds <= 0f || paused) return;
            gameSeconds += seconds; TickVitals(seconds); TickProduction(seconds); TickSalvageChannel(seconds); HandleNightTransition();
        }

        public void SpawnEnemyForTest() { SpawnEnemy(); }
        public void SetGameSecondsForTest(double seconds) { gameSeconds = Math.Max(0d, seconds); HandleNightTransition(); }
        public void SetPausedForTest(bool value) { if (value && !paused) Pause(); else if (!value && paused) Resume(); }
        public bool TryClaimRecoveryForTest() { if (!dead || !IsNearBase() || recoveryItems.Count == 0) return false; ClaimRecovery(); return true; }

        private void TickVitals(float seconds)
        {
            var drain = S1ConfigRuntime.Current.dailyDrain / S1ConfigRuntime.Current.gameDaySeconds * seconds;
            vitals.hunger = Mathf.Clamp(vitals.hunger - drain, 0f, S1ConfigRuntime.Current.hungerMax);
            vitals.thirst = Mathf.Clamp(vitals.thirst - drain, 0f, S1ConfigRuntime.Current.thirstMax);
            var severe = vitals.hunger <= S1ConfigRuntime.Current.severeThreshold || vitals.thirst <= S1ConfigRuntime.Current.severeThreshold;
            if (severe) vitals.hp = Mathf.Max(0f, vitals.hp - S1ConfigRuntime.Current.severeDamagePerMinute / 60f * seconds);
            if (vitals.hp <= 0f && !dead) Die();
        }

        private void TickProduction(float seconds)
        {
            if (productionRemaining < 0f) return;
            productionRemaining -= seconds;
            if (productionRemaining > 0f) return;
            productionRemaining = -1f;
            if (productionId == "clean_water_batch") inventory.TryAdd("clean_water", 1, out _);
            status = "净水完成 · 可饮用"; productionId = null;
        }

        private void HandleNightTransition()
        {
            var day = Mathf.Floor((float)(gameSeconds / S1ConfigRuntime.Current.gameDaySeconds));
            if (day > lastDay) { lastDay = day; returnCount = 0; }
            if (IsNight && !enemySpawned && salvageCount >= 3) SpawnEnemy();
            if (!IsNight && gameSeconds > S1ConfigRuntime.Current.daySeconds && !firstNightSurvived)
            {
                firstNightSurvived = true;
                status = "首夜已度过";
            }
        }

        private void SpawnEnemy()
        {
            if (enemySpawned || ActiveEnemyCount >= S1ConfigRuntime.Current.firstNightEnemyLimit) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = "S1_MutantShark"; go.transform.SetParent(enemyRoot, false); go.transform.position = new Vector3(6f, 0.55f, 7f); go.transform.localScale = new Vector3(1.8f, 0.35f, 0.7f);
            if (enemyMaterial != null) go.GetComponent<Renderer>().sharedMaterial = enemyMaterial;
            enemy = go.AddComponent<S1Enemy>(); enemy.Configure(this); enemySpawned = true; status = "危险兴趣点 · 变异鲨鱼出现";
        }

        public void ApplyEnemyDamage(float amount)
        {
            if (dead) return;
            vitals.hp = Mathf.Max(0f, vitals.hp - amount);
            status = "受到攻击 · HP " + vitals.hp.ToString("0");
            if (vitals.hp <= 0f) Die();
        }

        public void OnEnemyDefeated(S1Enemy defeated)
        {
            inventory.TryAdd("enemy_scrap", 1, out _); enemyResolved = true; status = "敌人已击败 · 获得废料";
        }

        public void SetCombatStatus(string value) { status = value; }

        private void Die()
        {
            dead = true; CancelSalvageChannel("打捞中断 · 已死亡"); S0WorldState.Current = GameStateId.PauseMenu; input?.SetWorldInputEnabled(false);
            recoveryItems.Clear();
            foreach (var entry in inventory.ToEntries())
            {
                if (entry.itemId == "hook" || entry.quantity <= 1) continue;
                var dropped = entry.quantity / 2;
                if (dropped > 0) { inventory.TryRemove(entry.itemId, dropped, out _); recoveryItems.Add(new S1InventoryEntry(entry.itemId, dropped)); }
            }
            vitals.hp = 60f; vitals.hunger = 50f; vitals.thirst = 50f; vitals.stamina = 100f; vitals.temperature = 100f;
            paused = false; Time.timeScale = 1f; S0WorldState.Current = GameStateId.Gameplay; input?.SetWorldInputEnabled(true);
            status = "已死亡 · 返回木筏领取回收物资";
        }

        private void ClaimRecovery()
        {
            foreach (var entry in recoveryItems) inventory.TryAdd(entry.itemId, entry.quantity, out _);
            recoveryItems.Clear(); status = "回收完成 · 物资已返回背包";
        }

        private bool IsNearBase() => player != null && raftRoot != null && Vector3.Distance(player.Position, raftRoot.position) <= S1ConfigRuntime.Current.baseRadius;
        private void Consume(string id)
        {
            TryUseItem(id);
        }

        private void SetInteractHint()
        {
            if (salvageChannelRemaining >= 0f && channelTarget != null)
            {
                status = "打捞中 · " + channelTarget.TargetId + "（剩余 " + Mathf.CeilToInt(salvageChannelRemaining) + " 秒）";
                return;
            }
            if (inventory.Count("polluted_water") > 0 && !HasFacility("purifier_basic"))
            {
                status = "有污染水 · 先按 B 建造净水器（" + RecipeText(Recipe("purifier_basic")) + "）";
                return;
            }
            if (!HasFacility("purifier_basic"))
            {
                status = "目标 · 打捞材料后按 B 建造净水器（" + RecipeText(Recipe("purifier_basic")) + "）";
                return;
            }
            if (HasFacility("purifier_basic") && !HasFacility("workbench_basic") && inventory.Count("basic_tool") == 0)
            {
                status = "下一步 · 按 B 建造工作台（" + RecipeText(Recipe("workbench_basic")) + "）";
                return;
            }
            status = "附近无可交互目标 · 靠近漂浮物后按 E 或左键打捞";
        }

        private static string RecipeText(S1RecipeDefinition recipe)
        {
            return recipe == null || recipe.inputs == null
                ? string.Empty
                : string.Join(" ", recipe.inputs.Select(x => x.itemId + "×" + x.quantity));
        }

        private bool TryConsumeRecipe(S1RecipeDefinition recipe)
        {
            if (recipe == null || recipe.inputs == null) return false;
            if (recipe.inputs.Any(x => inventory.Count(x.itemId) < x.quantity)) return false;
            foreach (var inputAmount in recipe.inputs) inventory.TryRemove(inputAmount.itemId, inputAmount.quantity, out _);
            return true;
        }
        private S1RecipeDefinition Recipe(string id) => S1ConfigRuntime.Current.recipes.FirstOrDefault(x => x.id == id);
        private S1ItemDefinition Definition(string id) => S1ConfigRuntime.Current.items.First(x => x.id == id);
        private string InventorySummary() => string.Join(",", inventory.ToEntries().Select(x => x.itemId + "×" + x.quantity));

        private void Pause()
        {
            if (paused) return; paused = true; S0WorldState.Current = GameStateId.PauseMenu; input?.SetWorldInputEnabled(false); Time.timeScale = 0f; Save(); status = "已暂停 · 已保存"; hud?.SetPaused(true);
        }
        private void Resume()
        {
            if (!paused) return; paused = false; Time.timeScale = 1f; input?.SetWorldInputEnabled(true); S0WorldState.Current = GameStateId.Gameplay; status = "继续探索"; hud?.SetPaused(false);
        }

        private void SaveFromPause()
        {
            if (!paused) return;
            var result = Save();
            status = result.Succeeded ? "已保存" : "保存失败 · " + result.Code;
        }

        private void LoadFromPause()
        {
            var result = saveService.Load();
            if (!result.Succeeded) { status = "没有可继续的存档 · " + result.Code; return; }
            var bootstrap = S0Bootstrap.Instance;
            if (bootstrap == null || bootstrap.IsLoading) { status = "SCENE_LOAD_FAILED · S1Gameplay"; return; }
            S1Session.PrepareContinue(result.Data);
            paused = false;
            Time.timeScale = 1f;
            input?.SetWorldInputEnabled(true);
            bootstrap.LoadScene("S1Gameplay");
        }

        private void ReturnToTitle()
        {
            var result = Save();
            if (!result.Succeeded) { status = "返回标题失败 · " + result.Code; return; }
            var bootstrap = S0Bootstrap.Instance;
            if (bootstrap == null || bootstrap.IsLoading) { status = "SCENE_LOAD_FAILED · Title"; return; }
            paused = false;
            Time.timeScale = 1f;
            input?.SetWorldInputEnabled(true);
            hud?.SetPaused(false);
            bootstrap.LoadScene("Title");
        }

        private void QuitGame()
        {
            var result = Save();
            if (!result.Succeeded) { status = "退出失败 · 存档未写入 · " + result.Code; return; }
            Time.timeScale = 1f;
            Application.Quit();
        }

        public S1SaveResult Save()
        {
            if (player == null) return new S1SaveResult(false, "S1_SAVE_REJECTED", "player.missing");
            var data = new S1SaveData
            {
                buildId = S1ConfigRuntime.Current.buildId,
                position = player.Position,
                facing = player.Facing,
                gameSeconds = gameSeconds,
                salvageCount = salvageCount,
                returnCount = returnCount,
                firstNightSurvived = firstNightSurvived,
                recoveryClaimed = recoveryItems.Count == 0,
                vitals = new S1VitalsData { hp = vitals.hp, hunger = vitals.hunger, thirst = vitals.thirst, stamina = vitals.stamina },
                inventory = inventory.ToEntries(),
                facilities = facilities.Select(x => new S1FacilityState { facilityId = x.facilityId, position = x.position, active = x.active }).ToList(),
                recoveryItems = recoveryItems.Select(x => new S1InventoryEntry(x.itemId, x.quantity)).ToList(),
                production = new S1ProductionState { active = productionRemaining >= 0f, productionId = productionId, remainingSeconds = Mathf.Max(0f, productionRemaining) },
                recoveryCrate = new S1RecoveryCrateState { active = recoveryItems.Count > 0, claimed = recoveryItems.Count == 0, items = recoveryItems.Select(x => new S1InventoryEntry(x.itemId, x.quantity)).ToList() },
                progressFlags = new S1ProgressFlags
                {
                    purifierBuilt = HasFacility("purifier_basic"),
                    workbenchBuilt = HasFacility("workbench_basic"),
                    storageBuilt = HasFacility("storage_basic"),
                    toolCrafted = inventory.Count("basic_tool") > 0,
                    enemyEncountered = enemySpawned,
                    enemyResolved = enemyResolved,
                    returnedToRaft = returnCount > 0,
                    firstNightSurvived = firstNightSurvived
                }
            };
            SaveExtender?.Invoke(data);
            return saveService.Save(data);
        }

        private void Restore(S1SaveData data)
        {
            if (data == null || !saveService.Validate(data).Succeeded || player == null || !player.SetSpawnState(data.position, data.facing)) { status = "S1_SAVE_REJECTED · 使用新游戏"; return; }
            gameSeconds = data.gameSeconds; salvageCount = data.salvageCount; returnCount = data.returnCount; firstNightSurvived = data.firstNightSurvived;
            try { inventory.Restore(data.inventory); } catch { status = "S1_SAVE_REJECTED · 库存"; return; }
            vitals = data.vitals; recoveryItems.Clear(); recoveryItems.AddRange(data.recoveryItems);
            if (data.production != null && data.production.active)
            {
                productionId = data.production.productionId;
                productionRemaining = Mathf.Max(0f, data.production.remainingSeconds);
            }
            if (recoveryItems.Count == 0 && data.recoveryCrate != null && data.recoveryCrate.items != null)
                recoveryItems.AddRange(data.recoveryCrate.items);
            foreach (var facility in data.facilities.Where(x => x.active)) InstantiateFacility(facility.facilityId, facility.position);
            status = "S1_LOAD OK · " + (IsNight ? "夜晚" : "白天");
        }

        private void InstantiateFacility(string id, Vector3 position)
        {
            if (HasFacility(id)) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = "S1_Facility_" + id; go.transform.SetParent(facilityRoot, true); go.transform.position = position; go.transform.localScale = new Vector3(1.2f, 0.8f, 1.2f);
            if (facilityMaterial != null) go.GetComponent<Renderer>().sharedMaterial = facilityMaterial;
            go.AddComponent<S1Facility>().Configure(id); facilities.Add(new S1FacilityState { facilityId = id, position = position, active = true });
        }

        private void OnApplicationQuit() { if (enabled) Save(); }
    }
}
