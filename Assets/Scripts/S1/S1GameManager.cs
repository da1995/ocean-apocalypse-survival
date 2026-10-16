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
using UnityEngine.InputSystem;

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
        public bool IsAttacking => attacking;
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
                    if (distance <= definition.attackRange)
                    {
                        manager.ApplyEnemyDamage(definition.attackDamage);
                        manager.TriggerPresentationEffect(S1PresentationEffect.SharkBiteSplash,
                            transform.position, manager.Player.Position - transform.position);
                    }
                    attacking = false;
                }
            }
        }

        public void ApplyDamage(float amount)
        {
            if (dead || amount <= 0f) return;
            health = Mathf.Max(0f, health - amount);
            hitFlashRemaining = 0.12f;
            if (manager != null)
                manager.TriggerPresentationEffect(S1PresentationEffect.HitFlash, transform.position,
                    manager.Player != null ? manager.Player.Position - transform.position : Vector3.forward);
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

    public sealed partial class S1GameManager : MonoBehaviour
    {
        public IS1BaseExtension BaseExtension { get; set; }
        public static Func<bool> PrimaryActionOverride, InteractOverride, BuildActionOverride, WorldPointerBlocked, EncounterReadyOverride;
        /// <summary>
        /// Navigation-only interaction route. While the hull is being steered the
        /// base blocks world actions (salvage, facilities, build); region entry/exit
        /// and in-region hotspots still need E. This hook is consulted only when
        /// steering is the sole blocker so inventory, build, panels and pause keep
        /// their existing shielding.
        /// </summary>
        public static Func<bool> NavigationInteractOverride;
        private static readonly List<Func<bool>> panelClosers = new List<Func<bool>>();
        private static readonly List<Func<bool>> pointerBlockers = new List<Func<bool>>();
        private static int pointerConsumedFrame = -1;
        public static bool PointerActionConsumed => pointerConsumedFrame == Time.frameCount;
        public static void ConsumePointerAction() => pointerConsumedFrame = Time.frameCount;
        public static Action<S1SaveData> SaveExtender, RestoreNotifier;
        public static Func<S1SaveData, Action> PrepareRestoreExtension;
        public static Action CancelPreparedRestore;
        public static Func<bool> SaveReady;
        public static IS1SaveParticipant SaveParticipant;
        private static readonly List<IS1SaveParticipant> additionalSaveParticipants = new List<IS1SaveParticipant>();
        private static readonly List<Func<bool>> additionalWorldActionBlockers = new List<Func<bool>>();
        public static void RegisterWorldActionBlocker(Func<bool> blocker)
        { if (blocker != null && !additionalWorldActionBlockers.Contains(blocker)) additionalWorldActionBlockers.Add(blocker); }
        public static void UnregisterWorldActionBlocker(Func<bool> blocker) => additionalWorldActionBlockers.Remove(blocker);
        public static bool AdditionalWorldActionsBlocked => additionalWorldActionBlockers.Any(blocker => blocker());
        public static void RegisterSaveParticipant(IS1SaveParticipant participant)
        { if (participant != null && !additionalSaveParticipants.Contains(participant)) additionalSaveParticipants.Add(participant); }
        public static void UnregisterSaveParticipant(IS1SaveParticipant participant) => additionalSaveParticipants.Remove(participant);
        private static IS1SaveParticipant[] SaveParticipants() => additionalSaveParticipants
            .Concat(SaveParticipant == null ? Array.Empty<IS1SaveParticipant>() : new[] { SaveParticipant }).Distinct().ToArray();
        public static Action<List<S1InventoryEntry>> DeathExtender;
        public event Action<S1PresentationAction> PresentationActionTriggered;
        public event Action<S1PresentationEffectEvent> PresentationEffectTriggered;
        /// <summary>Raised inside Die() with the death position, before the raft respawn.</summary>
        public static Action<Vector3> PlayerDied;
        public static void RegisterPanelCloser(Func<bool> closer)
        {
            if (closer == null) return;
            panelClosers.Remove(closer);
            panelClosers.Add(closer);
        }
        public static void UnregisterPanelCloser(Func<bool> closer) => panelClosers.Remove(closer);
        public static void RegisterPointerBlocker(Func<bool> blocker)
        {
            if (blocker != null && !pointerBlockers.Contains(blocker)) pointerBlockers.Add(blocker);
        }
        public static void UnregisterPointerBlocker(Func<bool> blocker) => pointerBlockers.Remove(blocker);
        public static bool IsWorldPointerBlocked(Func<bool> ignoredBlocker = null)
        {
            if (WorldPointerBlocked?.Invoke() == true) return true;
            foreach (var blocker in pointerBlockers)
                if (blocker != ignoredBlocker && blocker()) return true;
            return false;
        }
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
        private bool testResourcesFilled;
        private int inventorySlotCapacity;
        private float inventoryWeightCapacity;
        private bool skipSaveOnQuit;
        private int storageSlotCapacity;
        private string status = "S1 初始化";
        private float attackCooldown;
        private LineRenderer hookLine;
        private GameObject hookTip;
        private Vector3 hookTargetPosition;
        private float hookVisualRemaining;
        private bool hookReturning;
        private S1ConfigData Config => S1ConfigRuntime.Current;
        public IS1Inventory InventoryService => inventory;
        public IS1SurvivalState SurvivalService => survival;
        public IS1SalvageService SalvageService => salvage;
        public IS1ProductionService ProductionService => production;
        public IS1Clock Clock => clock;
        public IS1SaveService SaveService => saveService;
        public S0PlayerController Player => player;
        public S1Inventory Inventory => inventory;
        public int InventorySlotCapacity => inventory?.SlotCapacity ?? inventorySlotCapacity;
        public float InventoryWeightCapacity => inventory?.Capacity ?? inventoryWeightCapacity;
        public int StorageSlotCapacity => storage?.SlotCapacity ?? storageSlotCapacity;
        public int InventoryUsedSlots => inventory?.UsedSlots ?? 0;
        public int StorageUsedSlots => storage?.UsedSlots ?? 0;
        public int StorageLevel => StorageSlotCapacity < 50 ? 1 : StorageSlotCapacity < 100 ? 2 : 3;
        public List<S1InventoryEntry> StorageGridSlots => storage?.ToBackpackSlots() ?? new List<S1InventoryEntry>();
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
        public string RecoveryContents => string.Join("、", recoveryItems.Select(entry =>
            AquaPlayerText.ItemName(entry.itemId) + " ×" + entry.quantity));
        public long StoredItemCount => storage?.ToEntries().Sum(entry => (long)entry.quantity) ?? 0;
        public Vector3 RecoveryPosition => recoveryPosition;
        public Vector3 PlayerBirthPosition => BaseExtension?.RespawnPosition ?? Config.playerSpawnPosition;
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
        public float DebugMovementMultiplier { get; set; } = 1f;
        private bool storagePanelMode;
        public bool StoragePanelOpen => InventoryPanelOpen && storagePanelMode;
        public string CurrentObjective => recoveryItems.Count > 0 ? "返回回收标记按 E；背包满时先在仓库存放物资" :
            production?.State.active == true ? (production.State.readyToClaim ? "产物已就绪：靠近设施并留出背包空间领取" : "正在生产：可在设施附近等待完成") :
            salvageCount < 3 ? "指向漂浮物并左键，完成三次打捞，获得木材、金属、塑料和污染水" :
            !HasFacility("purifier_basic") ? "返回木筏按 B 建净水器；靠近净水器按 E 净水，按 G 饮用" :
            !HasFacility("workbench_basic") ? "净水器旁按 E 净水；补充木材和金属，返回按 B 建工作台" :
            inventory.Count("basic_tool") == 0 ? "靠近工作台按 E 制作工具，需要木材、金属、纤维" :
            !enemyResolved ? "带工具离开木筏探索；左键攻击鲨鱼或拉开距离脱离追击" :
            !HasFacility("storage_basic") ? "收集木材和塑料，返回木筏按 B 建储物箱；靠近按 E 存取，Tab 查看随身背包" :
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
            inventorySlotCapacity = 30;
            inventoryWeightCapacity = 50f;
            storageSlotCapacity = Config.storageSlotCapacity;
            inventory = new S1Inventory(Config, inventoryWeightCapacity, inventorySlotCapacity, false, true, true);
            storage = new S1Inventory(Config, Config.storageCapacity, storageSlotCapacity, false, false, true);
            clock = new S1ClockRuntime(Config); survival = new S1SurvivalRuntime(Config, inventory, OnDamage, () => CanAct);
            production = new S1ProductionRuntime(this, Config, inventory); salvage = new S1SalvageRuntime(this, Config);
            survival.FoodRecoveryMultiplier = () => BaseExtension?.FoodRecoveryMultiplier ?? 1f;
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
            if (restore == null && !restoreRejected) { RestoreNotifier?.Invoke(null); BaseExtension?.ReceiveSession(null); foreach (var participant in SaveParticipants()) participant.ReceiveSession(null); }
            returnedAtCurrentBase = IsNearBase();
            if (S1StageOptions.OnlyS1)
                gameObject.AddComponent<S1VisionController>().Configure(this, player, targetCamera != null ? targetCamera : Camera.main, raftRoot, Config);
            if (hud != null) { hud.Configure(this); hud.ConfigurePauseActions(Resume, SaveFromPause, LoadFromPause, ReturnToTitle, QuitGame); }
            var cameraInput = (targetCamera != null ? targetCamera : Camera.main)?.GetComponent<S0IsoCamera>();
            if (cameraInput != null) cameraInput.InterfacePointerBlocked = () => InventoryPanelOpen || IsWorldPointerBlocked();
            hookLine = gameObject.AddComponent<LineRenderer>(); hookLine.positionCount = 9; hookLine.startWidth = .055f; hookLine.endWidth = .028f;
            hookLine.numCapVertices = 4; hookLine.numCornerVertices = 3;
            hookLine.sharedMaterial = facilityMaterial; hookLine.enabled = false;
            hookTip = GameObject.CreatePrimitive(PrimitiveType.Sphere); hookTip.name = "S1_HookTip";
            hookTip.transform.SetParent(transform, false); hookTip.transform.localScale = Vector3.one * .12f;
            Destroy(hookTip.GetComponent<Collider>());
            if (facilityMaterial != null) hookTip.GetComponent<Renderer>().sharedMaterial = facilityMaterial;
            hookTip.SetActive(false);
        }
        private void Update()
        {
            if (input == null || clock == null) return;
            if (input.WasPressed(InputActionId.Pause))
            {
                if (TryCloseTopmostPanel()) return;
                if (paused) Resume(); else Pause();
                return;
            }
            if (paused || S0WorldState.Current != GameStateId.Gameplay || restoreRejected) return;
            if (Vitals.hp <= 0 && !dead) Die();
            if (!IsNearBase()) returnedAtCurrentBase = false;
            clock.Tick(Time.deltaTime); SurvivalService.Tick(Time.deltaTime); production.Tick(Time.deltaTime); salvage.Tick(Time.deltaTime);
            attackCooldown = Mathf.Max(0, attackCooldown - Time.deltaTime);
            if (input.WasPressed(InputActionId.Inventory))
            {
                if (InventoryPanelOpen && !StoragePanelOpen) CloseInventoryPanel();
                else OpenInventoryPanel();
            }
            player.InputSuppressed = InventoryPanelOpen || BaseExtension?.BlocksWorldActions == true || AdditionalWorldActionsBlocked;
            player.MovementSpeedMultiplier = inventory.MovementMultiplier * Mathf.Clamp(DebugMovementMultiplier, 1f, 5f);
            if (input.WasPressed(InputActionId.UseFood)) TryUseItem("canned_food");
            if (input.WasPressed(InputActionId.UseWater)) TryUseItem("clean_water");
            if (input.WasPressed(InputActionId.UseMedicine)) TryUseItem("medkit_basic");
            if (!InventoryPanelOpen) HandleActions();
            HandleNightTransition(); UpdateEncounter(); UpdateHook();
        }
        private void HandleActions()
        {
            if (!CanAct || AdditionalWorldActionsBlocked) return;
            if (BaseExtension?.BlocksWorldActions == true || (BaseExtension?.OwnsBuildInput == true && input.WasPressed(InputActionId.Build)))
            {
                if (!InventoryPanelOpen && BaseExtension.IsSteeringOnlyBlock && input.WasPressed(InputActionId.Interact))
                    NavigationInteractOverride?.Invoke();
                return;
            }
            player.ApplyAim(input.Aim);
            if (input.WasPressed(InputActionId.PrimaryAction) && !PointerActionConsumed && !IsWorldPointerBlocked())
            {
                if (TryInteractRecoveryAtPointer()) return;
                if (PrimaryActionOverride?.Invoke() != true)
                {
                    var delta = enemy == null ? Vector3.zero : enemy.transform.position - player.Position; delta.y = 0;
                    if (enemy != null && !enemy.IsDead && delta.magnitude <= Config.weaponRange && Vector3.Angle(player.Facing, delta) <= 60)
                    {
                        if (InventoryService.Count("basic_tool") == 0) status = "需要先制作基础工具";
                        else if (attackCooldown <= 0) { enemy.ApplyDamage(Config.weaponDamage); attackCooldown = Config.weaponCooldown; }
                    }
                    else if (!TrySalvageNearest())
                        TrySetClickDestination();
                }
            }
            if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame &&
                !PointerActionConsumed && !IsWorldPointerBlocked())
                TrySetClickDestination();
            if (input.WasPressed(InputActionId.Interact))
            {
                if (TryInteractRecoveryAtPointer()) return;
                if (BaseExtension?.TryInteract() == true) return;
                if (TryClaimRecoveryForTest()) return;
                if (IsNearFacility("storage_basic")) { OpenStoragePanel(); return; }
                if (IsNearFacility("purifier_basic") && InventoryService.Count("polluted_water") > 0 && TryStartPurification()) return;
                if (IsNearFacility("workbench_basic") && InventoryService.Count("basic_tool") == 0 && TryCraftTool()) return;
                if (IsNearFacility("workbench_basic") && InventoryService.Count("enemy_scrap") > 0 && TryCraftRecipe("scrap_metal")) return;
                if (InteractOverride?.Invoke() == true) return;
                if (TryReturnToRaft()) return;
                TrySalvageNearest();
            }
            if (input.WasPressed(InputActionId.Build) && BaseExtension?.OwnsBuildInput != true && BuildActionOverride?.Invoke() != true) TryBuildNextFacility();
        }

        private bool TrySetClickDestination()
        {
            var camera = targetCamera != null ? targetCamera : Camera.main;
            if (player == null || input == null || !input.Aim.HasScreenPosition || camera == null) return false;
            var point = input.Aim.ScreenPosition;
            if (!camera.pixelRect.Contains(point)) return false;
            var ray = camera.ScreenPointToRay(point);
            var plane = new Plane(Vector3.up, new Vector3(0f, player.Position.y, 0f));
            if (!plane.Raycast(ray, out var distance) || distance < 0f) return false;
            player.SetClickDestination(ray.GetPoint(distance));
            status = "已设定移动目标";
            return true;
        }
        public bool TrySalvageNearest()
        {
            string pointedTarget = null;
            Vector3 pointedPosition = Vector3.zero;
            var camera = targetCamera != null ? targetCamera : Camera.main;
            var mouseTargeting = input != null && input.Aim.HasScreenPosition && camera != null;
            if (mouseTargeting)
            {
                var ray = camera.ScreenPointToRay(input.Aim.ScreenPosition);
                foreach (var hit in Physics.RaycastAll(ray, 100f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
                {
                    if (hit.transform == player.transform || hit.transform.IsChildOf(player.transform)) continue;
                    var target = hit.transform.GetComponentInParent<S1SalvageTarget>();
                    if (target != null && target.IsAvailable)
                    {
                        pointedTarget = target.TargetId;
                        pointedPosition = target.transform.position;
                    }
                    if (pointedTarget != null) break;
                }
                if (pointedTarget == null)
                {
                    var plane = new Plane(Vector3.up, new Vector3(0f, player.Position.y, 0f));
                    if (plane.Raycast(ray, out var distance))
                    {
                        var clickPoint = ray.GetPoint(distance);
                        var nearest = S1SalvageRuntime.Targets
                            .Where(target => target.IsAvailable &&
                                S1ProductionRuntime.FlatDistance(player.Position, target.transform.position) <= Config.salvageRange)
                            .Select(target => new
                            {
                                Target = target,
                                Distance = Vector2.Distance(new Vector2(clickPoint.x, clickPoint.z),
                                    new Vector2(target.transform.position.x, target.transform.position.z))
                            })
                            .Where(candidate => candidate.Distance <= 1.15f)
                            .OrderBy(candidate => candidate.Distance)
                            .FirstOrDefault();
                        if (nearest != null)
                        {
                            pointedTarget = nearest.Target.TargetId;
                            pointedPosition = nearest.Target.transform.position;
                        }
                    }
                }
            }
            if (mouseTargeting && pointedTarget == null)
            {
                status = "鼠标点击位置没有可打捞物";
                return false;
            }
            var facing = player.Facing;
            if (!string.IsNullOrEmpty(pointedTarget))
            {
                var targetDirection = pointedPosition - player.Position;
                targetDirection.y = 0f;
                if (targetDirection.sqrMagnitude > 0.0001f) facing = targetDirection.normalized;
            }
            var ok = SalvageService.TryStartSalvage(pointedTarget, player.Position, facing, out var error);
            if (ok)
            {
                TriggerPresentationAction(S1PresentationAction.Salvage);
                var target = S1SalvageRuntime.Targets.FirstOrDefault(candidate => candidate.TargetId == pointedTarget);
                if (target != null) hookTargetPosition = target.transform.position;
                hookReturning = false;
                hookVisualRemaining = Config.salvageDuration;
            }
            status = ok ? "抓钩命中 · 拉回中" : error; return ok;
        }
        private void OnSalvageCompleted(S1SalvageResult result)
        {
            var target = S1SalvageRuntime.Targets.FirstOrDefault(candidate => candidate.TargetId == result.TargetId);
            if (target != null) hookTargetPosition = target.transform.position;
            hookReturning = true;
            hookVisualRemaining = .32f;
            if (result.Succeeded)
            {
                salvageCount++;
                status = "打捞完成 · " + string.Join(" ", result.Granted.Select(x => x.itemId + "×" + x.quantity));
                TriggerPresentationEffect(S1PresentationEffect.SalvageRepair,
                    target != null ? target.transform.position : player.Position, player.Facing);
            }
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
                if (BaseExtension != null)
                {
                    var legacyOk = BaseExtension.TryBuildLegacyFacility(definition.id, out var legacyError);
                    var legacyRecipe = Config.recipes.First(x => x.id == definition.recipeId);
                    status = legacyOk ? definition.displayName + " 建造中" : "材料/位置不可用 · " + definition.displayName + "（" + string.Join(" ", legacyRecipe.inputs.Select(x => x.itemId + "×" + x.quantity)) + "） · " + legacyError;
                    return legacyOk;
                }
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
            if (!CanAct || !EnsureStorageAccess()) { status = "靠近当前储物箱才能存取"; return false; }
            var available = deposit ? inventory.Count(id) : storage.Count(id);
            if (quantity > available)
            { status = AquaPlayerText.ItemName(id) + " 数量不足：当前 " + available + "，需要 " + quantity; return false; }
            var ok = deposit ? inventory.TryTransferTo(storage, id, quantity, out var error) : storage.TryTransferTo(inventory, id, quantity, out error);
            status = ok ? (deposit ? "存入 " : "取出 ") + AquaPlayerText.ItemName(id) + " ×" + quantity : error; return ok;
        }
        public bool TryUpgradeInventorySlots(int newCapacity, out string error)
        {
            error = null;
            if (!CanAct) { error = "INPUT_IGNORED_STATE"; return false; }
            if (!inventory.TrySetSlotCapacity(newCapacity, out error)) return false;
            inventorySlotCapacity = inventory.SlotCapacity;
            inventoryWeightCapacity = S1Inventory.BackpackWeightForSlots(inventorySlotCapacity);
            inventory.TrySetWeightCapacity(inventoryWeightCapacity, out _);
            status = "背包格数已扩展至 " + inventory.SlotCapacity;
            return true;
        }
        public bool TryUpgradeStorageSlots(int newCapacity, out string error)
        {
            error = null;
            if (!CanAct) { error = "INPUT_IGNORED_STATE"; return false; }
            if (!storage.TrySetSlotCapacity(newCapacity, out error)) return false;
            storageSlotCapacity = storage.SlotCapacity;
            status = "仓库格数已扩展至 " + storage.SlotCapacity;
            return true;
        }
        public bool OpenInventoryPanel()
        {
            if (!CanAct) return false;
            storagePanelMode = false;
            InventoryPanelOpen = true;
            RegisterPanelCloser(CloseInventoryLayer);
            player.InputSuppressed = true;
            status = "随身背包已打开 · Tab / Esc 关闭";
            return true;
        }
        public bool OpenStoragePanel(string containerId = null)
        {
            if (!CanAct || !SelectStorageContainer(containerId))
            {
                status = "靠近储物箱才能存取";
                return false;
            }
            InventoryPanelOpen = true;
            storagePanelMode = true;
            RegisterPanelCloser(CloseInventoryLayer);
            player.InputSuppressed = true;
            status = "储物箱已打开 · Esc 关闭 · Tab 查看随身背包";
            return true;
        }
        private bool TryCloseTopmostPanel()
        {
            for (var index = panelClosers.Count - 1; index >= 0; index--)
            {
                var closer = panelClosers[index];
                panelClosers.RemoveAt(index);
                if (closer != null && closer()) return true;
            }
            return BaseExtension?.TryCloseTopmostPanel() == true;
        }
        private bool CloseInventoryLayer()
        {
            if (!InventoryPanelOpen) return false;
            CloseInventoryPanel();
            return true;
        }
        public bool TryExpandStorageWithMaterials()
        {
            if (!CanAct || !EnsureStorageAccess())
            { status = "靠近储物箱才能扩容"; return false; }
            if (StorageSlotCapacity >= 100) { status = "储物箱已升至最高等级"; return false; }
            var next = StorageSlotCapacity < 50 ? 50 : 100;
            var cost = StorageUpgradeCost;
            var missing = S1MaterialFeedback.Missing(inventory, cost);
            if (missing.Length > 0) { status = missing; return false; }
            if (!storage.TryExpandStorage(inventory, next - StorageSlotCapacity, cost, out var error))
            { status = error; return false; }
            storageSlotCapacity = storage.SlotCapacity;
            status = "储物箱升级成功：等级 " + StorageLevel + " · " + storageSlotCapacity + " 格";
            return true;
        }
        public S1Amount[] StorageUpgradeCost => StorageSlotCapacity < 50
            ? new[] { new S1Amount { itemId = "enemy_scrap", quantity = 3 }, new S1Amount { itemId = "metal", quantity = 5 } }
            : new[] { new S1Amount { itemId = "wood", quantity = 20 }, new S1Amount { itemId = "enemy_scrap", quantity = 6 }, new S1Amount { itemId = "metal", quantity = 10 } };
        public string StorageUpgradeLabel => StorageSlotCapacity >= 100 ? "储物箱已升至最高等级 · " + StorageSlotCapacity + " 格" :
            "升级至等级 " + (StorageLevel + 1) + " · " + (StorageSlotCapacity < 50 ? 50 : 100) + " 格 · " +
            string.Join("  ", StorageUpgradeCost.Select(x => AquaPlayerText.ItemName(x.itemId) + "×" + x.quantity));
        public string BackpackUpgradeLabel => InventorySlotCapacity >= 100 ? "背包已全部解锁 · 300 kg" :
            InventorySlotCapacity < 50 ? "扩容至50格 · 100 kg · 木材×20 塑料×10 纤维×10" : "扩容至100格 · 300 kg · 木材×40 金属×20 纤维×20";
        public bool TryExpandBackpackWithMaterials()
        {
            if (!CanAct) return false;
            if (inventory.SlotCapacity >= 100) { status = "背包已升至最高等级 · 300 kg"; return false; }
            var next = inventory.SlotCapacity < 50 ? 50 : 100;
            var cost = next == 50 ? new[] { new S1Amount { itemId = "wood", quantity = 20 }, new S1Amount { itemId = "plastic", quantity = 10 }, new S1Amount { itemId = "fiber", quantity = 10 } } :
                new[] { new S1Amount { itemId = "wood", quantity = 40 }, new S1Amount { itemId = "metal", quantity = 20 }, new S1Amount { itemId = "fiber", quantity = 20 } };
            var missing = S1MaterialFeedback.Missing(inventory, cost);
            if (missing.Length > 0) { status = missing; return false; }
            if (!inventory.TryExchange(cost, null, out var error)) { status = error; return false; }
            inventory.TrySetSlotCapacity(next, out _);
            var nextWeight = next < 100 ? 100f : 300f;
            if (!inventory.TrySetWeightCapacity(nextWeight, out error)) { status = error; return false; }
            inventorySlotCapacity = next; inventoryWeightCapacity = nextWeight;
            status = "背包扩容成功：" + nextWeight.ToString("0") + " kg · " + next + "/100 格"; return true;
        }
        public bool TryDiscardStored(string id, int quantity)
        {
            if (!CanAct || !EnsureStorageAccess())
            { status = "靠近储物箱才能丢弃仓库物品"; return false; }
            var success = storage.TryRemove(id, quantity, out var error);
            status = success ? "已丢弃储物箱中的 " + AquaPlayerText.ItemName(id) + " ×" + quantity : error;
            return success;
        }
        public void CloseInventoryPanel()
        {
            if (!InventoryPanelOpen) return;
            var wasStorage = StoragePanelOpen;
            InventoryPanelOpen = false;
            UnregisterPanelCloser(CloseInventoryLayer);
            if (player != null) player.InputSuppressed = BaseExtension?.BlocksWorldActions == true;
            status = wasStorage ? "储物箱已关闭" : "随身背包已关闭";
        }
        public bool TryDiscard(string id)
        {
            return TryDiscard(id, 1);
        }
        public bool TryDiscard(string id, int quantity)
        {
            if (!CanAct) return false;
            if (id == "hook" || id == "basic_tool") { status = "抓钩和基础工具不可丢弃"; return false; }
            var ok = inventory.TryRemove(id, quantity, out var error);
            status = ok ? "已丢弃背包中的 " + AquaPlayerText.ItemName(id) + " ×" + quantity : error;
            return ok;
        }
        public bool IsNearFacility(string id)
        {
            var d = Config.facilities.FirstOrDefault(x => x.id == id);
            return player != null && d != null && facilities.Any(f => f.facilityId == id && f.active &&
                S1ProductionRuntime.FlatDistance(player.Position, f.position) <= d.interactionRadius);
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
            if (!enemySpawned && (inventory.Count("basic_tool") > 0 || EncounterReadyOverride?.Invoke() == true) && (!IsNearBase() || IsNight)) SpawnEnemy();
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
            TriggerPresentationAction(S1PresentationAction.Hurt);
            TriggerPresentationEffect(S1PresentationEffect.HitFlash, player != null ? player.Position : transform.position, player != null ? player.Facing : Vector3.forward);
            if (Vitals.hp <= 0 && !dead) Die();
        }
        public void OnEnemyDefeated(S1Enemy defeated)
        {
            if (enemyResolved) return;
            enemyResolved = true;
            if (!inventory.TryAdd("enemy_scrap", 1, out _))
            {
                if (recoveryItems.Count == 0) recoveryPosition = defeated != null ? defeated.transform.position : player.Position;
                AddRecovery("enemy_scrap", 1); RefreshRecoveryMarker();
                status = "敌人已击败 · 战利品保留在回收宝箱中 · 靠近后按 E 或左键拾取";
                return;
            }
            status = "敌人已击败 · 废料可在工作台回收为金属";
        }
        public void SetCombatStatus(string value) { status = value; }
        public void TriggerPresentationAction(S1PresentationAction action) => PresentationActionTriggered?.Invoke(action);
        public void TriggerPresentationEffect(S1PresentationEffect effect, Vector3 position, Vector3 direction) =>
            PresentationEffectTriggered?.Invoke(new S1PresentationEffectEvent(effect, position, direction));
        private void Die()
        {
            dead = true; deathCount++; if (FirstDeathTime < 0) FirstDeathTime = GameSeconds;
            TriggerPresentationAction(S1PresentationAction.Defeated);
            salvage.Cancel(); recoveryPosition = player.Position;
            PlayerDied?.Invoke(player.Position);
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
            player.SetSpawnState(PlayerBirthPosition, Vector3.forward); dead = false;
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
            var claimed = new List<string>();
            var blocked = new List<string>();
            for (int i = recoveryItems.Count - 1; i >= 0; i--)
            {
                var entry = recoveryItems[i];
                var received = 0;
                while (entry.quantity > 0)
                {
                    if (!inventory.TryAdd(entry.itemId, 1, out var error))
                    {
                        var name = AquaPlayerText.ItemName(entry.itemId);
                        blocked.Add(error == "S1_STACK_LIMIT"
                            ? name + "堆叠已满（上限 " + Config.items.First(item => item.id == entry.itemId).maxStack + "）· 请存放或丢弃该物品"
                            : error == "S1_INVENTORY_SLOTS_FULL"
                                ? "随身背包格已满（" + inventory.UsedSlots + "/" + inventory.SlotCapacity + "）· 存放或丢弃一整格物品即可"
                                : AquaPlayerText.Localize(error));
                        break;
                    }
                    entry.quantity--;
                    received++;
                }
                if (received > 0) claimed.Add(AquaPlayerText.ItemName(entry.itemId) + " ×" + received);
                if (entry.quantity == 0) recoveryItems.RemoveAt(i);
            }
            status = claimed.Count > 0 ? "已拾取到随身背包：" + string.Join("、", claimed) : "未拾取";
            if (recoveryItems.Count > 0) status += " · 宝箱剩余：" + RecoveryContents + " · " + string.Join("；", blocked.Distinct());
            RefreshRecoveryMarker();
            return true;
        }
        private bool TryInteractRecoveryAtPointer()
        {
            if (recoveryMarker == null || recoveryItems.Count == 0 || input == null || !input.Aim.HasScreenPosition) return false;
            var camera = targetCamera != null ? targetCamera : Camera.main;
            if (camera == null) return false;
            var ray = camera.ScreenPointToRay(input.Aim.ScreenPosition);
            var collider = recoveryMarker.GetComponent<Collider>();
            var pointed = collider != null && collider.Raycast(ray, out _, 100f);
            if (!pointed)
                pointed = recoveryMarker.GetComponentsInChildren<SpriteRenderer>()
                    .Any(renderer => renderer.enabled && renderer.bounds.IntersectRay(ray));
            if (!pointed) return false;
            if (S1ProductionRuntime.FlatDistance(player.Position, recoveryPosition) > Config.baseRadius)
                status = "靠近回收宝箱后按 E 或左键拾取";
            else TryClaimRecoveryForTest();
            ConsumePointerAction();
            return true;
        }
        private void RefreshRecoveryMarker()
        {
            if (recoveryItems.Count == 0)
            {
                if (recoveryMarker != null) Destroy(recoveryMarker);
                recoveryMarker = null;
                return;
            }
            if (recoveryMarker == null)
            {
                recoveryMarker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                recoveryMarker.name = "S1_RecoveryCrate";
            }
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
        public void SyncBaseFacilities(IEnumerable<S1FacilityState> states)
        {
            facilities = states.Select(state => new S1FacilityState { facilityId = state.facilityId,
                position = state.position, active = state.active }).ToList();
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
            var start = player.Position + Vector3.up * .7f;
            var endpoint = hookTargetPosition;
            var reach = 0f;
            if (salvage.IsBusy)
            {
                var target = S1SalvageRuntime.Targets.FirstOrDefault(x => x.TargetId == salvage.TargetId);
                if (target != null) endpoint = target.transform.position;
                hookTargetPosition = endpoint;
                var elapsed = Config.salvageDuration - salvage.Remaining;
                const float extendSeconds = .85f;
                const float retractSeconds = .7f;
                reach = elapsed < extendSeconds ? elapsed / extendSeconds :
                    salvage.Remaining < retractSeconds ? salvage.Remaining / retractSeconds : 1f;
            }
            else if (hookReturning)
            {
                hookVisualRemaining -= Time.deltaTime;
                reach = Mathf.Clamp01(hookVisualRemaining / .32f);
                if (hookVisualRemaining <= 0f) hookReturning = false;
            }

            var visible = salvage.IsBusy || hookReturning;
            hookLine.enabled = visible;
            if (hookTip != null) hookTip.SetActive(visible);
            if (!visible) return;
            endpoint = Vector3.Lerp(start, endpoint, Mathf.Clamp01(reach));
            var span = endpoint - start;
            var side = Vector3.Cross(Vector3.up, span).normalized;
            for (var index = 0; index < hookLine.positionCount; index++)
            {
                var t = index / (float)(hookLine.positionCount - 1);
                var point = Vector3.Lerp(start, endpoint, t);
                point += Vector3.up * (Mathf.Sin(t * Mathf.PI) * .32f);
                point += side * (Mathf.Sin(t * Mathf.PI) * .06f);
                hookLine.SetPosition(index, point);
            }
            if (hookTip != null) hookTip.transform.position = endpoint;
        }
        public void AdvanceGameTimeForTest(float seconds)
        {
            if (seconds <= 0 || paused) return;
            clock.Tick(seconds); survival.Tick(seconds); production.Tick(seconds); salvage.Tick(seconds); HandleNightTransition();
        }
        public void SpawnEnemyForTest() => SpawnEnemy();
        public void SetGameSecondsForTest(double seconds) { clock.Restore(Math.Max(0, seconds)); HandleNightTransition(); }
        public bool FillResourcesForTest()
        {
            if (!CanAct || inventory == null) return false;
            var filled = inventory.FillForTest(new[] { "wood", "plastic", "metal", "fiber", "canned_food",
                "polluted_water", "clean_water", "medkit_basic", "enemy_scrap", "ammo" });
            testResourcesFilled = filled > 0;
            if (testResourcesFilled) SetCombatStatus("测试资源已补满 · 仅当前测试会话");
            return testResourcesFilled;
        }
        public void SetPausedForTest(bool value) { if (value) Pause(); else Resume(); }
        private void Pause()
        {
            if (paused) return; salvage.Cancel(); paused = true; S0WorldState.Current = GameStateId.PauseMenu;
            input?.SetWorldInputEnabled(false); Time.timeScale = 0; InventoryPanelOpen = false;
            if (player != null) player.InputSuppressed = false;
            status = "已暂停 · 可选择保存或不保存退出"; hud?.SetPaused(true);
        }
        private void Resume()
        { if (!paused) return; paused = false; Time.timeScale = 1; input?.SetWorldInputEnabled(true); S0WorldState.Current = GameStateId.Gameplay; hud?.SetPaused(false); status = "游戏已继续"; }
        private void SaveFromPause() { if (paused) { var r = Save(); status = r.Succeeded ? "游戏已保存 · 进度已写入存档" : "保存失败 · " + r.Message; } }
        private void LoadFromPause()
        {
            var result = SaveService.Load(); if (!result.Succeeded) { status = result.Message; return; }
            if (S0Bootstrap.Instance == null || S0Bootstrap.Instance.IsLoading) return;
            S1Session.PrepareContinue(result.Data); PrepareSceneTransition(); S0Bootstrap.Instance.LoadScene("S1Gameplay");
        }
        private void ReturnToTitle()
        {
            var result = Save(); if (!result.Succeeded && !restoreRejected) { status = result.Message; return; }
            PrepareSceneTransition(); S0Bootstrap.Instance?.LoadScene("Title");
        }
        private void QuitGame()
        {
            var result = Save(); if (!result.Succeeded && !restoreRejected) { status = result.Message; return; }
            Time.timeScale = 1; Application.Quit();
        }
        public void ReturnToTitleWithoutSaving()
        {
            S1Session.PrepareNewGame();
            PrepareSceneTransition(); S0Bootstrap.Instance?.LoadScene("Title");
        }
        private void PrepareSceneTransition()
        {
            paused = false;
            InventoryPanelOpen = false;
            hud?.SetPaused(false);
            player?.StopImmediate();
            if (player != null) player.InputSuppressed = true;
            input?.SetWorldInputEnabled(false);
            Time.timeScale = 1f;
            S0WorldState.Current = GameStateId.Loading;
        }
        public void QuitWithoutSaving() { skipSaveOnQuit = true; Time.timeScale = 1; Application.Quit(); }
        public S1SaveResult Save()
        {
            if (restoreRejected || player == null || inventory == null || (SaveReady != null && !SaveReady()) ||
                SaveParticipants().Any(participant => !participant.IsReadyToSave))
            {
                var blocker = restoreRejected ? "restoreRejected" : player == null ? "player==null" : inventory == null ? "inventory==null"
                    : (SaveReady != null && !SaveReady()) ? "SaveReady==false"
                    : "participant:" + string.Join(",", SaveParticipants().Where(p => !p.IsReadyToSave).Select(p => p.GetType().Name));
                var rejected = new S1SaveResult(false, "S1_SAVE_REJECTED", "原存档已保护或场景未就绪");
                LogSaveFailure("gate.pre", rejected, blocker);
                return rejected;
            }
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
                inventory = inventory.ToPersistentEntries(),
                storage = storage.ToPersistentEntries(),
                inventorySlotCapacity = inventory.SlotCapacity,
                inventoryWeightCapacity = inventory.Capacity,
                storageSlotCapacity = storageSlotCapacity,
                storageGridVersion = 1,
                storageContainersVersion = containerStorages.Count > 0 ? 1 : 0,
                selectedStorageContainerId = selectedStorageContainerId,
                storageContainers = CaptureStorageContainers(),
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
            if (BaseExtension != null && !BaseExtension.IsReadyToSave)
            {
                var rejected = new S1SaveResult(false, "S1_SAVE_REJECTED", "基地系统未就绪");
                LogSaveFailure("gate.base", rejected, "BaseExtension.IsReadyToSave==false");
                return rejected;
            }
            SaveExtender?.Invoke(data); BaseExtension?.ExtendSave(data);
            foreach (var participant in SaveParticipants()) participant.ExtendSave(data);
            var saveResult = SaveService.Save(data);
            if (!saveResult.Succeeded) LogSaveFailure("service", saveResult, null);
            return saveResult;
        }
        private void Restore(S1SaveData data)
        {
            if (data != null && data.schemaVersion < S1SaveService.BaseSchemaVersion && data.baseWorld != null)
            {
                data = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(data));
                data.baseWorld = null;
            }
            var initialValidation = data == null ? new S1SaveResult(false, "S1_SAVE_REJECTED", "data.null") : saveService.Validate(data);
            if (data == null || !initialValidation.Succeeded || player == null)
            { RejectRestore("原文件已保护"); return; }
            var candidateInventoryCapacity = data.inventorySlotCapacity <= 30 ? 30 : data.inventorySlotCapacity <= 50 ? 50 : 100;
            var candidateWeightCapacity = S1Inventory.BackpackWeightForSlots(candidateInventoryCapacity);
            // Old unlimited stacks are split without losing any cargo; preserve larger legacy upgrades.
            var legacyStorageSlots = data.storageGridVersion == 0 ? data.storage.Sum(entry => ((long)entry.quantity + 98) / 99) : 0;
            var candidateStorageCapacity = Math.Max(Math.Max(Config.storageSlotCapacity, data.storageSlotCapacity), (int)legacyStorageSlots);
            var candidateInventory = new S1Inventory(Config, candidateWeightCapacity, candidateInventoryCapacity, false, true, true);
            var candidateStorage = new S1Inventory(Config, Config.storageCapacity, candidateStorageCapacity, false, false, true);
            var candidateContainers = new Dictionary<string, S1Inventory>(StringComparer.Ordinal);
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
                if (data.storageContainersVersion == 1)
                {
                    foreach (var container in data.storageContainers)
                    {
                        var contents = new S1Inventory(Config, Config.storageCapacity, container.slotCapacity, false, false, true);
                        contents.Restore(container.items);
                        candidateContainers.Add(container.id, contents);
                    }
                    candidateStorage = candidateContainers[data.selectedStorageContainerId];
                    candidateStorageCapacity = candidateStorage.SlotCapacity;
                }
                candidateSurvival = new S1SurvivalRuntime(Config, candidateInventory, OnDamage, () => CanAct); candidateSurvival.Restore(data.vitals);
                candidateSurvival.FoodRecoveryMultiplier = () => BaseExtension?.FoodRecoveryMultiplier ?? 1f;
                candidateProduction = new S1ProductionRuntime(this, Config, candidateInventory); candidateProduction.Restore(data.production);
                candidateProduction.Completed += OnProductionCompleted;
                candidateSalvage = new S1SalvageRuntime(this, Config); candidateSalvage.Completed += OnSalvageCompleted;
                candidateClock = new S1ClockRuntime(Config); candidateClock.Restore(data.gameSeconds);
                candidateFacilities = data.facilities.Select(x => new S1FacilityState { facilityId = x.facilityId, position = x.position, active = x.active }).ToList();
                candidateRecovery = data.recoveryItems.Select(x => new S1InventoryEntry(x.itemId, x.quantity)).ToList();
                targets = S1SalvageRuntime.Targets.ToArray();
                prepared = new GameObject("S1_RestorePrepared"); prepared.SetActive(false);
                if (data.baseWorld != null && BaseExtension == null) throw new InvalidOperationException("S3_BASE_REQUIRED");
                if (BaseExtension == null)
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
                var legacyCommit = PrepareRestoreExtension?.Invoke(data);
                var baseCommit = BaseExtension?.PrepareRestore(data);
                var participantCommits = SaveParticipants().Select(participant => participant.PrepareRestore(data)).ToArray();
                commitExtension = () => { legacyCommit?.Invoke(); baseCommit?.Invoke(); };
                var existingCommit = commitExtension;
                commitExtension = () => { existingCommit?.Invoke(); foreach (var commit in participantCommits) commit?.Invoke(); };
                if (!player.SetSpawnState(data.position, data.facing)) throw new InvalidOperationException("S1_POSITION_INVALID");
            }
            catch (Exception ex)
            {
                CancelPreparedRestore?.Invoke();
                BaseExtension?.CancelRestore();
                foreach (var participant in SaveParticipants()) participant.CancelPreparedRestore();
                if (prepared != null) Destroy(prepared);
                RejectRestore("运行状态未改变 · " + ex.Message); return;
            }
            // Candidate state and inactive scene views are prepared before this single-frame commit.
            salvage.Cancel();
            inventorySlotCapacity = candidateInventoryCapacity; inventoryWeightCapacity = candidateWeightCapacity; storageSlotCapacity = candidateStorageCapacity;
            inventory = candidateInventory; storage = candidateStorage; survival = candidateSurvival;
            containerStorages = candidateContainers;
            selectedStorageContainerId = data.storageContainersVersion == 1 ? data.selectedStorageContainerId : null;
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
            DebugMovementMultiplier = 1f;
            restoreRejected = false; status = "S1_LOAD OK";
            commitExtension?.Invoke();
        }
        private void RejectRestore(string reason)
        {
            restoreRejected = true; status = "S1_SAVE_REJECTED · " + reason;
            // A rejected restore poisons CanAct and every Save() for the rest of the
            // session, so surface it loudly: this is the one event that turns into the
            // player-visible "读档回到新游戏 + 之后保存全部失败" chain. Warning (not error)
            // so the many tests that intentionally exercise rejection stay green while
            // the cause still lands in Player.log.
            Debug.LogWarning("[S1Restore] REJECTED reason=" + reason +
                " | subsequent Save()/CanAct are now blocked for this session");
            if (player != null) { player.InputSuppressed = true; player.StopImmediate(); }
            input?.SetWorldInputEnabled(false);
        }
        private void LogSaveFailure(string stage, S1SaveResult result, string blocker)
        {
            Debug.LogWarning("[S1Save] REJECTED @" + stage + " code=" + result.Code + " msg=" + result.Message +
                (string.IsNullOrEmpty(blocker) ? string.Empty : " blocker=" + blocker) +
                " | restoreRejected=" + restoreRejected + " player=" + (player != null) +
                " oceanWorld=" + Aqua.Core.AquaOceanWorld.Enabled);
        }
        private void OnDestroy() => UnregisterPanelCloser(CloseInventoryLayer);
        private void OnApplicationQuit() { if (!skipSaveOnQuit && enabled && inventory != null) Save(); }
    }
}
