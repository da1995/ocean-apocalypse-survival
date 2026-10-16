using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.Core;
using Aqua.Presentation;
using Aqua.S1;
using Aqua.S2;
using UnityEngine;

namespace Aqua.S3
{
    public enum S3FacilityPanelKind { None, Workbench, Purifier }

    public sealed partial class S3BuildController
    {
        private S3RuntimeConfig runtimeConfig;
        private S3ProductionQueue productionQueue;
        private S3PurifierRuntime purifier;
        private S3HullRuntime hull;
        private S3NpcRuntime npcs;
        private bool steering;
        private bool resumeSteeringAfterRepair;
        private bool panelOpen;
        private S3FacilityPanelKind facilityPanelKind;
        private Font panelFont;
        private Vector2 panelScroll;
        private Vector3 respawnLocal;
        private readonly Dictionary<string, GameObject> npcViews = new Dictionary<string, GameObject>();
        private Rect PanelRect => new Rect(Mathf.Max(10, Screen.width - 330), 275, 320, Mathf.Min(400, Screen.height - 285));
        private Rect PanelToggleRect => new Rect(Mathf.Max(10, Screen.width - 330), 242, 320, 28);
        public bool BlocksWorldActions => buildMode || steering || panelOpen || selectionMenuOpen || movingModule;
        public bool IsSteeringOnlyBlock => steering && !buildMode && !panelOpen && !selectionMenuOpen && !movingModule;
        public bool OwnsBuildInput => true;
        public bool IsReadyToSave => initialized && productionQueue != null;
        public float FoodRecoveryMultiplier => IsNpcSkillActive("cook") ? 1.25f : 1f;
        // Guard mitigates collision wear; the hull clamps the multiplier so it can only reduce damage.
        public float GuardCollisionDamageMultiplier => IsNpcSkillActive("guard") ? 0.5f : 1f;
        public bool IsNpcSkillActive(string id) => npcs?.IsStationed(id) == true && NpcStation(id)?.IsOperational == true;
        private S3PlacedModuleRecord NpcStation(string id) => construction?.Modules.FirstOrDefault(module =>
            module.Kind == NpcStationKind(id) && module.IsComplete);
        private static S3ModuleKind NpcStationKind(string id)
        {
            switch (id)
            {
                case "cook": return S3ModuleKind.Campfire;
                case "scout": return S3ModuleKind.Lighting;
                case "guard": return S3ModuleKind.WallSegment;
                default: return S3ModuleKind.RepairPoint; // repair_expert
            }
        }
        public string NpcStatus(string id)
        {
            if (!npcs.IsStationed(id)) return "已离岗 · 技能暂停";
            if (!IsNpcSkillActive(id)) return NpcWaitingStatus(id);
            return NpcActiveStatus(id);
        }
        private static string NpcWaitingStatus(string id)
        {
            switch (id)
            {
                case "cook": return "等待可用火堆 · 技能暂停";
                case "scout": return "等待可用照明灯 · 技能暂停";
                case "guard": return "等待完工护墙 · 技能暂停";
                default: return "等待可用维修点 · 技能暂停";
            }
        }
        private static string NpcActiveStatus(string id)
        {
            switch (id)
            {
                case "cook": return "火堆驻场 · 食物恢复提高 25%";
                case "scout": return "照明灯驻场 · 已探明海域标记常驻地图";
                case "guard": return "护墙驻场 · 碰撞受损降低 50%";
                default: return "维修点驻场 · 维修少用 1 木材";
            }
        }
        public static string NpcDisplayName(string id)
        {
            switch (id)
            {
                case "cook": return "厨师";
                case "scout": return "侦察员";
                case "guard": return "护卫";
                default: return "维修专家";
            }
        }
        private static Color NpcViewColor(string id)
        {
            switch (id)
            {
                case "cook": return new Color(0.85f, 0.55f, 0.26f);
                case "scout": return new Color(0.42f, 0.74f, 0.46f);
                case "guard": return new Color(0.70f, 0.42f, 0.78f);
                default: return new Color(0.24f, 0.68f, 0.68f);
            }
        }
        private static float NpcIdleDepth(string id)
        {
            switch (id)
            {
                case "cook": return -0.6f;
                case "scout": return -2.6f;
                case "guard": return -3.6f;
                default: return -1.6f;
            }
        }
        public Vector3 RespawnPosition => initialized ? raftRoot.TransformPoint(respawnLocal) : S1ConfigRuntime.Current.playerSpawnPosition;
        public S3ProductionQueue Queue => productionQueue;
        public S3PurifierRuntime Purifier => purifier;
        public S3HullRuntime Hull => hull;
        public S3NpcRuntime Npcs => npcs;
        public event Action<S3PlacedModuleRecord> CampfireInteracted;
        public bool IsSteering => steering;
        public bool IsBasePanelOpen => panelOpen;
        public S3FacilityPanelKind FacilityPanelKind => facilityPanelKind;
        public bool IsBasePanelVisible => initialized && manager != null && !manager.InventoryPanelOpen && !manager.IsPaused;
        private Rect FacilityPanelRect => AquaHudLayout.FacilityPanel;
        public bool PointerOnPanel => IsBasePanelVisible && input != null && input.Aim.HasScreenPosition &&
            (AquaHudLayout.CommandPanel.Contains(new Vector2(input.Aim.ScreenPosition.x, Screen.height - input.Aim.ScreenPosition.y)) ||
             (panelOpen && FacilityPanelRect.Contains(new Vector2(input.Aim.ScreenPosition.x, Screen.height - input.Aim.ScreenPosition.y))));

        public bool TryCloseTopmostPanel()
        {
            if (selectionMenuOpen)
            {
                selectionMenuOpen = false;
                SetStatus("操作菜单已关闭");
                return true;
            }
            if (movingModule)
            {
                CancelModuleMove();
                return true;
            }
            if (buildMode)
            {
                ExitBuildMode();
                return true;
            }
            if (panelOpen)
            {
                panelOpen = false;
                SetStatus("设施界面已关闭");
                return true;
            }
            if (steering)
            {
                SetSteering(false);
                return true;
            }
            if (selectedModule != null)
            {
                ClearModuleSelection("已取消选中");
                return true;
            }
            return false;
        }

        private bool CloseModuleMenu()
        {
            if (!selectionMenuOpen) return false;
            selectionMenuOpen = false;
            selectedModule = null;
            return true;
        }
        private bool CloseModuleMove()
        {
            if (!movingModule) return false;
            CancelModuleMove();
            return true;
        }
        private bool CloseBuildLayer()
        {
            if (!buildMode) return false;
            ExitBuildMode();
            return true;
        }
        private bool CloseBaseLayer()
        {
            if (!panelOpen) return false;
            SetBasePanelOpen(false);
            return true;
        }
        private bool CloseSteeringLayer()
        {
            if (!steering) return false;
            SetSteering(false);
            return true;
        }
        public void SetBasePanelOpen(bool value)
        {
            panelOpen = value;
            if (!value) facilityPanelKind = S3FacilityPanelKind.None;
            if (value) S1GameManager.RegisterPanelCloser(CloseBaseLayer);
            else S1GameManager.UnregisterPanelCloser(CloseBaseLayer);
        }

        public void OpenFacilityPanel(S3FacilityPanelKind kind)
        {
            if (kind == S3FacilityPanelKind.None) { SetBasePanelOpen(false); return; }
            facilityPanelKind = kind;
            SetBasePanelOpen(true);
        }
        public S1ProductionState ProductionState
        {
            get
            {
                var job = productionQueue?.Jobs.FirstOrDefault();
                if (job != null)
                    return new S1ProductionState { active = true, productionId = job.recipeId ?? "s3_construction",
                        remainingSeconds = job.remaining, readyToClaim = job.remaining <= 0,
                        facilityId = job.type == "Craft" ? LookupRecipe(job.recipeId)?.requiredFacility : "raft", anchor = raftRoot.position };
                if (purifier != null && purifier.IsActive)
                {
                    var record = construction?.Modules.FirstOrDefault(module => module.Kind == S3ModuleKind.Purifier);
                    return new S1ProductionState { active = true, productionId = "clean_water_batch",
                        remainingSeconds = purifier.RemainingSeconds, readyToClaim = false,
                        facilityId = "purifier_basic", anchor = record == null ? raftRoot.position : ModuleWorldPosition(record) };
                }
                return new S1ProductionState();
            }
        }

        private void InitializeBaseRuntime()
        {
            respawnLocal = raftRoot.InverseTransformPoint(S1ConfigRuntime.Current.playerSpawnPosition);
            runtimeConfig = S3RuntimeConfig.Load();
            productionQueue = new S3ProductionQueue(runtimeConfig);
            var purifierRecipe = LookupRecipe("clean_water_batch");
            purifier = new S3PurifierRuntime(purifierRecipe == null ? 30f : purifierRecipe.productionSeconds);
            hull = new S3HullRuntime(runtimeConfig);
            npcs = new S3NpcRuntime();
            foreach (var record in construction.Modules)
            {
                if (record.Layer == S3ModuleLayer.Deck)
                    record.View = GameObject.Find("S1_RaftModule_" + record.AnchorCell.x / 2 + "_" + record.AnchorCell.y / 2);
                else if (record.View != null) AlignView(record);
            }
            SyncFacilities();
            UpdateNpcViews();
        }

        private S3MaterialAmount[] BuildCosts(S3ModuleKind kind) => runtimeConfig.BuildRecipe(kind).inputs
            .Select(input => new S3MaterialAmount(input.itemId, input.quantity)).ToArray();

        public bool TryInteract()
        {
            if (!initialized || manager == null || construction == null || !manager.CanAct || buildMode || steering)
                return false;
            if (!TryFindInteractionTarget(out var target, true))
            {
                if (TryInteractNpc(true) || TryInteractWreckPoint()) return true;
                if (!TryFindInteractionTarget(out target)) return TryInteractNpc(false);
            }
            if (!target.IsComplete)
            {
                SetStatus("设施施工中 · 暂不可用");
                return true;
            }

            switch (target.Kind)
            {
                case S3ModuleKind.Storage:
                    manager.OpenStoragePanel(target.Id);
                    return true;
                case S3ModuleKind.Purifier:
                    OpenFacilityPanel(S3FacilityPanelKind.Purifier);
                    SetStatus("净水器已打开 · 输入份数后点击开始生产");
                    return true;
                case S3ModuleKind.Workbench:
                    OpenFacilityPanel(S3FacilityPanelKind.Workbench);
                    SetStatus("工作台已打开 · 选择制作配方");
                    return true;
                case S3ModuleKind.RepairPoint:
                    RequestRepair();
                    return true;
                case S3ModuleKind.Campfire:
                    CampfireInteracted?.Invoke(target);
                    SetStatus("火堆已就绪 · 可取暖和照明");
                    return true;
                case S3ModuleKind.Lighting:
                    if (!target.IsComplete || target.Health <= 0f)
                    { SetStatus("照明尚未就绪 · 请先完工并维修灯具"); return true; }
                    if (!SetModulePowered(target.Id, !target.Powered))
                    { SetStatus("照明当前不可用"); return true; }
                    SetStatus(target.Powered ? "照明已开启" : "照明已关闭");
                    return true;
                default:
                    return false;
            }
        }

        private bool TryFindInteractionTarget(out S3PlacedModuleRecord target, bool pointerOnly = false)
        {
            target = null;
            var ray = CreateAimRay();
            if (ray.HasValue)
            {
                foreach (var hit in Physics.RaycastAll(ray.Value, 100f, ~0, QueryTriggerInteraction.Ignore)
                             .OrderBy(candidate => candidate.distance))
                {
                    var placed = hit.transform.GetComponentInParent<S3PlacedModule>();
                    if (placed != null)
                    {
                        var record = construction.FindById(placed.ModuleId);
                        if (record != null && IsNearInteractionTarget(record))
                        {
                            target = record;
                            return true;
                        }
                    }

                    var legacy = hit.transform.GetComponentInParent<S1Facility>();
                    if (legacy != null && TryFindFacilityRecord(legacy.FacilityId, out var legacyRecord) &&
                        IsNearInteractionTarget(legacyRecord))
                    {
                        target = legacyRecord;
                        return true;
                    }
                }
            }

            if (pointerOnly) return false;
            var direction = player != null ? player.Facing : Vector3.forward;
            if (input != null && input.Aim.HasStickDirection)
                direction = new Vector3(input.Aim.StickDirection.x, 0f, input.Aim.StickDirection.y);
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f) return false;
            target = construction.Modules
                .Where(candidate => candidate.Layer == S3ModuleLayer.Facility && IsNearInteractionTarget(candidate))
                .Select(candidate => new
                {
                    Record = candidate,
                    Angle = Vector3.Angle(direction, ModuleWorldPosition(candidate) - player.Position),
                    Distance = FlatDistance(ModuleWorldPosition(candidate), player.Position)
                })
                .Where(candidate => candidate.Angle <= 45f)
                .OrderBy(candidate => candidate.Angle)
                .ThenBy(candidate => candidate.Distance)
                .Select(candidate => candidate.Record)
                .FirstOrDefault();
            return target != null;
        }

        private bool TryInteractWreckPoint()
        {
            var wreck = GameObject.Find("S1_HalfSunkRepairBoat");
            var collider = wreck != null ? wreck.GetComponent<Collider>() : null;
            if (collider == null || FlatDistance(player.Position, collider.ClosestPoint(player.Position)) > 2f) return false;
            SetStatus("此处是半沉废船危险打捞点，不可维修；维修点只修理玩家木筏与其设施");
            return true;
        }

        private bool TryFindFacilityRecord(string facilityId, out S3PlacedModuleRecord record)
        {
            record = construction.Modules.FirstOrDefault(candidate =>
                S3RuntimeConfig.FacilityId(candidate.Kind) == facilityId || candidate.Id == facilityId);
            return record != null;
        }

        private bool IsNearInteractionTarget(S3PlacedModuleRecord record)
        {
            if (record == null || record.Layer != S3ModuleLayer.Facility || player == null) return false;
            var definition = S1ConfigRuntime.Current.facilities.FirstOrDefault(candidate =>
                candidate.id == S3RuntimeConfig.FacilityId(record.Kind));
            var radius = definition != null ? definition.interactionRadius : 3f;
            return FlatDistance(ModuleWorldPosition(record), player.Position) <= radius + 0.0001f;
        }

        private Vector3 ModuleWorldPosition(S3PlacedModuleRecord record)
        {
            return raftRoot.TransformPoint(S3GridCoordinates.CellCenterLocal(record.AnchorCell));
        }

        private void BeginConstruction(S3PlacedModuleRecord record)
        {
            productionQueue.EnqueueConstruction(record, runtimeConfig.BuildRecipe(record.Kind).productionSeconds);
            AlignView(record);
            UpdateModuleState(record);
        }

        public bool TryBuildLegacyFacility(string facilityId, out string error)
        {
            error = null;
            if (!initialized) TryInitialize();
            if (!initialized || manager == null || construction == null || productionQueue == null)
            {
                error = "S3_BUILD_UNAVAILABLE";
                return false;
            }
            if (!manager.CanAct || buildMode || steering)
            {
                error = "INPUT_IGNORED_STATE";
                return false;
            }

            var definition = S1ConfigRuntime.Current.facilities.FirstOrDefault(candidate => candidate.id == facilityId);
            if (definition == null)
            {
                error = "S1_RECIPE_MISSING";
                return false;
            }
            if (FlatDistance(manager.Player.Position, definition.localAnchor) > S1ConfigRuntime.Current.buildInteractionRadius)
            {
                error = "S1_INVALID_ANCHOR";
                return false;
            }
            if (!TryResolveLegacyFacility(facilityId, out var kind, out var anchorCell))
            {
                error = "S1_RECIPE_MISSING";
                return false;
            }
            if (!CampfireCompleted)
            {
                error = "请先建造火堆并等待施工完成";
                return false;
            }
            if (construction.Modules.Any(module => S3RuntimeConfig.FacilityId(module.Kind) == facilityId))
            {
                error = "S1_FACILITY_EXISTS";
                return false;
            }
            if (!productionQueue.CanConstruct)
            {
                error = "S1_PRODUCTION_BUSY";
                return false;
            }

            var prefab = ValidPrefabs().FirstOrDefault(candidate => candidate.GetComponent<S3ModuleMarker>().Kind == kind);
            if (prefab == null)
            {
                error = "S3_BUILD_PREFAB_MISSING";
                return false;
            }
            var hasPlayerCell = TryGetPlayerCell(out var playerCell);
            if (!construction.TryCommitPlacement(kind, anchorCell, 0, S3WallEdge.North, playerCell, hasPlayerCell,
                BuildCosts(kind), manager.Inventory, out var record, out var validation))
            {
                error = validation.Code == "S3_MATERIALS_INSUFFICIENT" ? validation.Message : validation.Code;
                return false;
            }

            var view = Instantiate(prefab, raftRoot, false);
            view.name = "S3_Placed_" + DisplayName(kind);
            view.SetActive(false);
            var marker = view.GetComponent<S3ModuleMarker>();
            view.transform.localPosition = GetLocalPosition(marker, anchorCell, 0);
            view.transform.localRotation = Quaternion.identity;
            var placed = view.GetComponent<S3PlacedModule>() ?? view.AddComponent<S3PlacedModule>();
            placed.Configure(record);
            record.View = view;
            BeginConstruction(record);
            view.SetActive(true);
            SetStatus("已开始施工 · " + DisplayName(kind));
            return true;
        }

        public bool TryBuildLegacyCampfire(out string error)
        {
            error = null;
            if (!initialized) TryInitialize();
            if (!initialized || manager == null || construction == null)
            {
                error = "S3_BUILD_UNAVAILABLE";
                return false;
            }
            if (!manager.CanAct || buildMode || steering || !manager.IsAtBase)
            {
                error = "INPUT_IGNORED_STATE";
                return false;
            }
            if (construction.Modules.Any(module => module.Kind == S3ModuleKind.Campfire))
            {
                error = "S2_CAMPFIRE_EXISTS";
                return false;
            }

            if (productionQueue == null || !productionQueue.CanConstruct)
            {
                error = "S3_PRODUCTION_BUSY";
                return false;
            }
            var prefab = ValidPrefabs().FirstOrDefault(candidate => candidate.GetComponent<S3ModuleMarker>().Kind == S3ModuleKind.Campfire);
            if (prefab == null)
            {
                error = "S3_BUILD_PREFAB_MISSING";
                return false;
            }
            var cell = new Vector2Int(0, 3);
            var hasPlayerCell = TryGetPlayerCell(out var playerCell);
            if (!construction.TryCommitPlacement(S3ModuleKind.Campfire, cell, 0, S3WallEdge.North, playerCell, hasPlayerCell,
                BuildCosts(S3ModuleKind.Campfire), manager.Inventory, out var record, out var validation))
            {
                error = validation.Code == "S3_MATERIALS_INSUFFICIENT" ? validation.Message : validation.Code;
                return false;
            }

            var view = Instantiate(prefab, raftRoot, false);
            view.name = "S3_Placed_火堆";
            view.SetActive(false);
            var marker = view.GetComponent<S3ModuleMarker>();
            view.transform.localPosition = GetLocalPosition(marker, cell, 0);
            view.transform.localRotation = Quaternion.identity;
            var placed = view.GetComponent<S3PlacedModule>() ?? view.AddComponent<S3PlacedModule>();
            placed.Configure(record);
            record.View = view;
            BeginConstruction(record);
            view.SetActive(true);
            SetStatus("火堆已开始施工 · 建造耗时 " + runtimeConfig.BuildRecipe(S3ModuleKind.Campfire).productionSeconds.ToString("0.#") + " 秒");
            return true;
        }

        private static bool TryResolveLegacyFacility(string facilityId, out S3ModuleKind kind, out Vector2Int anchorCell)
        {
            switch (facilityId)
            {
                case "purifier_basic": kind = S3ModuleKind.Purifier; anchorCell = new Vector2Int(3, 2); return true;
                case "workbench_basic": kind = S3ModuleKind.Workbench; anchorCell = new Vector2Int(1, 2); return true;
                case "storage_basic": kind = S3ModuleKind.Storage; anchorCell = new Vector2Int(3, 3); return true;
                default: kind = default; anchorCell = default; return false;
            }
        }

        private static float FlatDistance(Vector3 first, Vector3 second)
        {
            return Vector2.Distance(new Vector2(first.x, first.z), new Vector2(second.x, second.z));
        }

        public bool TryProduce(string recipeId, out string error)
        {
            error = null;
            if (!initialized || !manager.CanAct || buildMode || steering) { error = "基地未就绪或当前操作状态不允许制作"; return false; }
            if (recipeId == "clean_water_batch") return TryStartPurifier(1, out error);
            var recipe = LookupRecipe(recipeId);
            if (recipe == null) { error = "配方不存在"; return false; }
            if (recipe.requiredFacility == "raft") { error = "请按 B 进入网格建造，选择目标格"; return false; }
            if (!manager.IsNearFacility(recipe.requiredFacility)) { error = "请靠近已完工、通电且可用的设施"; return false; }
            if (recipe.outputs.Any(output => (output.itemId == "basic_tool" || output.itemId == "raincoat") && manager.Inventory.Count(output.itemId) > 0))
            { error = "已持有该唯一物品"; return false; }
            error = S1MaterialFeedback.Missing(manager.Inventory, recipe.inputs);
            if (error.Length > 0) return false;
            error = null;
            return productionQueue.EnqueueCraft(recipe, out error);
        }

        public bool TryProduceAmmoPack()
        {
            if (!TryProduce("ammo_pack", out var error))
            {
                SetStatus(error);
                return false;
            }
            SetStatus("弹药包已加入生产队列 · 3 秒");
            return true;
        }

        public bool TryProduceHerbalMedkit()
        {
            if (!TryProduce("medkit_herbal", out var error))
            {
                SetStatus(error);
                return false;
            }
            SetStatus("草药医疗包已加入生产队列 · 8 秒");
            return true;
        }

        public bool TryProduceElectricalAmmoPack()
        {
            if (!TryProduce("ammo_pack_electrical", out var error))
            {
                SetStatus(error);
                return false;
            }
            SetStatus("强化弹药包已加入生产队列 · 12 秒");
            return true;
        }

        public bool TryProduceRaincoat()
        {
            if (!TryProduce("raincoat", out var error))
            {
                SetStatus(error);
                return false;
            }
            SetStatus("雨衣已加入生产队列 · 8 秒");
            return true;
        }

        public bool TryReclaimAlloy()
        {
            if (!TryProduce("alloy_reclaim", out var error))
            {
                SetStatus(error);
                return false;
            }
            SetStatus("合金回收已加入生产队列 · 6 秒");
            return true;
        }

        public bool TryStartPurifier(int requestedBatches, out string error)
        {
            error = null;
            if (!initialized || manager == null || purifier == null || construction == null || !manager.CanAct || buildMode || steering)
            { error = "基地未就绪或当前操作状态不允许制作"; return false; }
            if (!manager.IsNearFacility("purifier_basic"))
            { error = "请靠近已完工、通电且可用的净水器"; return false; }
            if (!IsPurifierOperational())
            { error = "净水器未完工、断电或已损坏"; return false; }
            var success = purifier.TryStart(requestedBatches, true, out error);
            if (success) SetStatus(purifier.Status);
            return success;
        }

        public bool StopPurifier(out string error)
        {
            error = null;
            if (!initialized || manager == null || purifier == null || !manager.CanAct)
            { error = "基地未就绪或当前操作状态不允许制作"; return false; }
            if (!manager.IsNearFacility("purifier_basic"))
            { error = "请靠近净水器后停止生产"; return false; }
            purifier.Stop();
            SetStatus(purifier.Status);
            return true;
        }

        public S1RecipeDefinition LookupRecipe(string id)
        {
            return S3SaveCodec.LookupRecipe(id);
        }

        public void TickProduction(float seconds)
        {
            if (!initialized || !manager.CanAct) return;
            hull.Tick(seconds);
            productionQueue.Tick(seconds, manager.Inventory, JobOperational, LookupRecipe, CompleteJob);
            purifier?.Tick(seconds, manager.Inventory, IsPurifierOperational, LookupRecipe("clean_water_batch"));
            TickSteering(seconds);
            SyncFacilities();
            UpdateNpcViews();
        }

        private bool IsPurifierOperational()
        {
            return construction != null && construction.Modules.Any(module => module.Kind == S3ModuleKind.Purifier && module.IsOperational);
        }

        private bool JobOperational(S1BaseJobData job)
        {
            if (job.type == "Construction") return true;
            if (job.type == "Repair")
            {
                var target = construction.FindById(job.moduleId);
                return target != null && target.IsComplete &&
                    ((target.Kind == S3ModuleKind.RepairPoint && target.Health <= 0) ||
                     construction.Modules.Any(module => module.Kind == S3ModuleKind.RepairPoint && module.IsOperational));
            }
            var recipe = LookupRecipe(job.recipeId);
            return recipe != null && manager.IsNearFacility(recipe.requiredFacility);
        }

        private void CompleteJob(S1BaseJobData job)
        {
            var record = construction.FindById(job.moduleId);
            var recoveredDistance = 0f;
            if (job.type == "Construction" && record != null) { record.IsComplete = true; UpdateModuleState(record); }
            if (job.type == "Repair")
            {
                hull.Repair(record);
                if (record != null) UpdateModuleState(record);
                // A repair is often triggered right after poking the repair point, which can leave the
                // module edit menu/highlight active. Clear it so world input is never left suppressed.
                ClearModuleSelection();
                Physics.SyncTransforms();
                if (hull.Health > 0 && HullSpatialAdapter is IS3HullRecoverySpatialAdapter recovery &&
                    recovery.TryFindRepairRecovery(raftRoot, player, out var offset))
                {
                    var actorPosition = player.Position + offset;
                    if (player.SetSpawnState(actorPosition, player.Facing))
                    { raftRoot.position += offset; recoveredDistance = offset.magnitude; Physics.SyncTransforms(); }
                }
                // Repairing from the steering state used to leave the player in a
                // stopped input mode. Rebind steering after the queue commits so
                // WASD immediately drives the repaired hull again.
                if (resumeSteeringAfterRepair && hull.Health > 0)
                {
                    resumeSteeringAfterRepair = false;
                    SetSteering(true);
                }
                manager.TriggerPresentationEffect(S1PresentationEffect.RepairSparks,
                    record != null && record.View != null ? record.View.transform.position : raftRoot.position,
                    player != null ? player.Facing : Vector3.forward);
            }
            SetStatus(job.type == "Craft" ? "生产完成 · " + AquaPlayerText.Localize(job.recipeId) : job.type == "Repair" ?
                "维修完成" + (recoveredDistance > 0 ? " · 已脱离障碍 " + recoveredDistance.ToString("0.00") + " 米" : "") : "模块施工完成");
            SyncFacilities();
        }

        public bool CancelJob(string id)
        {
            if (!initialized || !manager.CanAct) return false;
            var success = productionQueue.Cancel(id, manager.Inventory, job =>
            {
                if (job.type != "Construction") return;
                var record = construction.FindById(job.moduleId);
                construction.ReleaseConstruction(record);
                if (record.View != null) Destroy(record.View);
            }, out var error);
            SetStatus(success ? "任务已取消 · 已扣材料返还 80%" : error);
            return success;
        }

        public bool RequestRepair()
        {
            if (!initialized || manager == null) return false;
            if (!manager.CanAct) { SetStatus("当前状态无法维修"); return false; }
            if (!manager.IsAtBase) { SetStatus("维修点只修理玩家木筏与其设施 · 请先回到木筏"); return false; }
            // Repair is a player operation; leaving steering here prevents the repaired hull
            // from keeping the avatar input-suppressed after the queue completes. Keep the
            // previous state local until the repair is actually accepted, so a rejected
            // request cannot unexpectedly re-enable steering on a later repair.
            var wasSteering = steering;
            resumeSteeringAfterRepair = false;
            if (steering) SetSteering(false);
            var damaged = construction.Modules.Where(module => module.IsComplete && module.Health < 100).OrderBy(module => module.Health).FirstOrDefault();
            var station = construction.Modules.Where(module => module.Kind == S3ModuleKind.RepairPoint && module.IsComplete)
                .OrderBy(module => module.IsOperational ? 0 : module.Health <= 0 ? 1 : 2).FirstOrDefault();
            if (station == null) { if (wasSteering) SetSteering(true); SetStatus("需要先在木筏建造并完成维修点"); return false; }
            if (station.Health > 0 && !station.Powered) { if (wasSteering) SetSteering(true); SetStatus("维修点已关闭 · 请先开启维修点"); return false; }
            if (hull.Health >= 100 && damaged == null) { if (wasSteering) SetSteering(true); SetStatus("木筏与设施均完好 · 无需维修"); return false; }
            var target = station.Health <= 0 ? station : damaged ?? construction.Modules.First(module => module.IsCore);
            var inputs = runtimeConfig.repairInputs.Select(amount => new S1Amount { itemId = amount.itemId,
                quantity = amount.itemId == "wood" && IsNpcSkillActive("repair_expert") ? Mathf.Max(1, amount.quantity - 1) : amount.quantity });
            if (!manager.Inventory.CanExchange(inputs, null))
            {
                if (wasSteering) SetSteering(true);
                var missing = S1MaterialFeedback.Missing(manager.Inventory, inputs);
                SetStatus(missing.Length > 0 ? missing : "维修材料交换失败 · 请检查背包");
                return false;
            }
            var success = productionQueue.EnqueueRepair(target, inputs, out var error);
            if (success)
            {
                resumeSteeringAfterRepair = wasSteering;
                ClearModuleSelection();
                manager.TriggerPresentationAction(S1PresentationAction.Repair);
            }
            else if (wasSteering)
            {
                SetSteering(true);
            }
            SetStatus(success ? "玩家木筏维修已入队 · 请留在木筏并备齐木板与金属" : error);
            return success;
        }

        private bool CanRemoveModule(S3PlacedModuleRecord record) => !productionQueue.References(record, LookupRecipe) &&
            (record.Kind != S3ModuleKind.Storage || manager.StoredItemCountForContainer(record.Id) == 0);

        public bool TryResolveStorageContainer(string requestedId, Vector3 position, out string id)
        {
            id = construction?.Modules.Where(module => module.Kind == S3ModuleKind.Storage && module.IsOperational &&
                (requestedId == null || module.Id == requestedId) &&
                FlatDistance(position, ModuleWorldPosition(module)) <= S1ConfigRuntime.Current.facilities.First(item => item.id == "storage_basic").interactionRadius)
                .OrderBy(module => FlatDistance(position, ModuleWorldPosition(module)))
                .ThenBy(module => module.Id, StringComparer.Ordinal).FirstOrDefault()?.Id;
            return id != null;
        }

        private void SyncFacilities()
        {
            if (manager == null || construction == null || raftRoot == null) return;
            manager.SynchronizeStorageContainers(construction.Modules.Where(module => module.Kind == S3ModuleKind.Storage && module.IsComplete)
                .Select(module => module.Id));
            manager.SyncBaseFacilities(construction.Modules.Where(module => module.IsOperational && S3RuntimeConfig.FacilityId(module.Kind) != null)
                .Select(module => new S1FacilityState { facilityId = S3RuntimeConfig.FacilityId(module.Kind), active = true,
                    position = raftRoot.TransformPoint(S3GridCoordinates.CellCenterLocal(module.AnchorCell)) }));
        }

        private void AlignView(S3PlacedModuleRecord record)
        {
            if (record.View == null) return;
            record.View.transform.SetParent(raftRoot, false);
            var marker = EnsureMarker(record);
            record.View.transform.localPosition = GetLocalPosition(marker, record.AnchorCell, record.RotationQuarterTurns);
            record.View.transform.localRotation = Quaternion.Euler(0, record.RotationQuarterTurns * 90, 0);
            (record.View.GetComponent<S3PlacedModule>() ?? record.View.AddComponent<S3PlacedModule>()).Configure(record);
        }

        private S3ModuleMarker EnsureMarker(S3PlacedModuleRecord record)
        {
            if (record == null || record.View == null) return null;
            var marker = record.View.GetComponent<S3ModuleMarker>();
            if (marker == null)
            {
                marker = record.View.AddComponent<S3ModuleMarker>();
                marker.ConfigureGraybox(record.Kind, null,
                    record.Layer == S3ModuleLayer.Edge ? S3WallEdge.North : record.WallEdge,
                    record.ConstructionInputs);
            }
            return marker;
        }

        private void UpdateModuleState(S3PlacedModuleRecord record)
        {
            if (record.View == null) return;
            record.View.GetComponent<S3PlacedModule>()?.Configure(record);
            var properties = new MaterialPropertyBlock();
            var color = !record.IsComplete ? new Color(0.75f, 0.65f, 0.2f) : record.Health <= 0 ? new Color(0.4f, 0.15f, 0.15f) :
                record.Powered ? new Color(0.6f, 0.55f, 0.4f) : new Color(0.3f, 0.3f, 0.3f);
            properties.SetColor("_BaseColor", color); properties.SetColor("_Color", color);
            foreach (var renderer in record.View.GetComponentsInChildren<Renderer>())
                if (!(renderer is SpriteRenderer)) renderer.SetPropertyBlock(properties);
            if (record.Kind == S3ModuleKind.Campfire)
            {
                if (S2ConfigRuntime.Current != null && !S2Campfire.All.Any(fire => fire != null && fire.isActiveAndEnabled))
                {
                    var fire = record.View.GetComponent<S2Campfire>() ?? record.View.AddComponent<S2Campfire>();
                    fire.enabled = record.IsOperational;
                }
            }
            else if (record.Kind == S3ModuleKind.Lighting)
            {
                var glow = record.View.GetComponent<Light>() ?? record.View.AddComponent<Light>();
                glow.type = LightType.Point; glow.range = S1ConfigRuntime.Current.lightVisionRadius; glow.intensity = 1.5f;
                glow.color = new Color(1f, 0.7f, 0.35f); glow.enabled = record.IsOperational;
            }
        }

        public void CollectVisionLights(List<S1BaseVisionLight> lights)
        {
            if (!initialized) return;
            foreach (var module in construction.Modules)
                if (module.Kind == S3ModuleKind.Lighting && module.IsOperational)
                    lights.Add(new S1BaseVisionLight(raftRoot.TransformPoint(S3GridCoordinates.CellCenterLocal(module.AnchorCell)),
                        S1ConfigRuntime.Current.lightVisionRadius));
        }

        public bool SetModulePowered(string id, bool powered)
        {
            if (!initialized || !manager.CanAct) return false;
            var module = construction.FindById(id);
            if (module == null || module.Layer != S3ModuleLayer.Facility || !module.IsComplete) return false;
            module.Powered = powered;
            UpdateModuleState(module); SyncFacilities();
            return true;
        }

        public bool SetSteering(bool enabled)
        {
            if (!initialized || !manager.CanAct) return false;
            if (enabled)
            {
                if (manager.InventoryPanelOpen) { SetStatus("请先关闭背包 / 仓储，再驾驶玩家木筏"); return false; }
                if (hull.Health <= 0) { SetStatus("玩家木筏船体已损毁 · 请使用维修点维修后再驾驶"); return false; }
                if (!construction.Modules.Any(module => module.Layer == S3ModuleLayer.Deck && !module.IsCore && module.IsComplete))
                { SetStatus("需要先建造并完成一块扩展甲板，才能驾驶玩家木筏"); return false; }
                var facilityAtPlayer = TryGetPlayerCell(out var cell) ? construction.FindFacilityAtCell(cell) : null;
                if (!TryGetPlayerCell(out cell) ||
                    !construction.Modules.Any(module => module.Layer == S3ModuleLayer.Deck && module.IsComplete && module.OccupiedCells().Contains(cell)) ||
                    (facilityAtPlayer != null && facilityAtPlayer.Kind != S3ModuleKind.RepairPoint))
                { SetStatus("请站在玩家木筏的空闲可通行甲板上驾驶 · 半沉废船不是玩家船体"); return false; }
            }
            if (enabled)
            {
                if (movingModule) CancelModuleMove();
                CloseModuleMenu(); selectedModule = null;
            }
            ExitBuildMode(); steering = enabled;
            if (enabled) SetBasePanelOpen(false);
            if (enabled) S1GameManager.RegisterPanelCloser(CloseSteeringLayer);
            else S1GameManager.UnregisterPanelCloser(CloseSteeringLayer);
            player.InputSuppressed = steering || manager.InventoryPanelOpen;
            SetStatus(enabled ? "驾驶模式 · 移动输入控制整船 · 面板停止驾驶" : "已停止驾驶");
            return true;
        }

        /// <summary>
        /// Deterministic integration hook for engine acceptance fixtures. It
        /// still uses the live construction runtime, inventory exchange,
        /// prefab, and production queue; unlike the pointer path it does not
        /// depend on a rendered camera in batch-mode validation.
        /// </summary>
        public bool TryBuildDeckForTest(Vector2Int anchorCell, out string error)
        {
            error = null;
            if (!initialized) TryInitialize();
            if (!initialized || manager == null || construction == null)
            { error = "S3_BUILD_UNAVAILABLE"; return false; }
            if (!manager.CanAct || buildMode || steering || !manager.IsAtBase)
            { error = "INPUT_IGNORED_STATE"; return false; }
            if (!CampfireCompleted)
            { error = "S3_CAMPFIRE_REQUIRED"; return false; }
            if (productionQueue == null || !productionQueue.CanConstruct)
            { error = "S3_PRODUCTION_BUSY"; return false; }
            var prefab = ValidPrefabs().FirstOrDefault(candidate =>
                candidate.GetComponent<S3ModuleMarker>().Kind == S3ModuleKind.DeckPanel);
            if (prefab == null)
            { error = "S3_BUILD_PREFAB_MISSING"; return false; }
            var hasPlayerCell = TryGetPlayerCell(out var playerCell);
            if (!construction.TryCommitPlacement(S3ModuleKind.DeckPanel, anchorCell, 0, S3WallEdge.North,
                playerCell, hasPlayerCell, BuildCosts(S3ModuleKind.DeckPanel), manager.Inventory,
                out var record, out var validation))
            { error = validation.Code == "S3_MATERIALS_INSUFFICIENT" ? validation.Message : validation.Code; return false; }

            var view = Instantiate(prefab, raftRoot, false);
            view.name = "S3_Placed_甲板_测试";
            view.SetActive(false);
            var marker = view.GetComponent<S3ModuleMarker>();
            view.transform.localPosition = GetLocalPosition(marker, anchorCell, 0);
            view.transform.localRotation = Quaternion.identity;
            var placed = view.GetComponent<S3PlacedModule>() ?? view.AddComponent<S3PlacedModule>();
            placed.Configure(record);
            record.View = view;
            BeginConstruction(record);
            view.SetActive(true);
            SetStatus("已开始施工 · 甲板");
            return true;
        }

        /// <summary>
        /// Rebinds steering after the root S1/S3 restore has already rebuilt the
        /// hull modules.  The player position is part of the same save transaction
        /// and may be outside the local deck-cell probe for one frame while S4
        /// moves the restored hull back to its saved region position, so this path
        /// validates the hull state and completed deck but does not reject a valid
        /// restored session on a transient cell query.
        /// </summary>
        public bool TryRebindSteeringAfterRestore()
        {
            if (!initialized || !manager.CanAct || hull == null || hull.Health <= 0 || construction == null) return false;
            if (!construction.Modules.Any(module => module.Layer == S3ModuleLayer.Deck && !module.IsCore && module.IsComplete)) return false;
            ExitBuildMode();
            steering = true;
            S1GameManager.RegisterPanelCloser(CloseSteeringLayer);
            player.InputSuppressed = true;
            SetStatus("驾驶模式 · 读档后已重新绑定玩家木筏");
            return true;
        }

        private void TickSteering(float seconds)
        {
            if (!steering) return;
            if (manager.InventoryPanelOpen || manager.IsDead || hull.Health <= 0)
            { steering = false; player.InputSuppressed = manager.InventoryPanelOpen; S1GameManager.UnregisterPanelCloser(CloseSteeringLayer); return; }
            var delta = hull.Movement(input != null ? input.Move : Vector2.zero, seconds);
            if (delta.sqrMagnitude < 0.000001f) return;
            // The hull move is teleport-based (raftRoot += delta). A high speed or a long
            // frame can make one delta longer than a thin reef/hull/building, so a single
            // unchecked hop tunnels straight through. Sub-step the move into bounded swept
            // increments and stop at the first blocked increment.
            const float maxStep = 0.2f;
            var steps = Mathf.Clamp(Mathf.CeilToInt(delta.magnitude / maxStep), 1, 64);
            var stepDelta = delta / steps;
            for (var i = 0; i < steps; i++)
            {
                if (IsHullMoveBlocked(stepDelta, out var reason))
                {
                    if (!string.IsNullOrWhiteSpace(reason)) SetStatus(reason);
                    var target = construction.Modules.Where(module => module.Layer == S3ModuleLayer.Deck).OrderBy(module => module.Health).FirstOrDefault();
                    if (hull.Collide(target, GuardCollisionDamageMultiplier)) { if (target != null) UpdateModuleState(target); SetStatus("船体碰撞 · 停止移动，耐久受损"); }
                    return;
                }
                raftRoot.position += stepDelta;
                player.SetSpawnState(player.Position + stepDelta, player.Facing);
            }
        }

        private bool IsHullMoveBlocked(Vector3 delta, out string reason)
        {
            reason = null;
            if (HullSpatialAdapter != null)
                return !HullSpatialAdapter.TryValidateMove(raftRoot.position, delta, raftRoot, player, out reason);
            var cells = construction.DeckCells;
            var minCell = new Vector2Int(cells.Min(cell => cell.x), cells.Min(cell => cell.y));
            var maxCell = new Vector2Int(cells.Max(cell => cell.x), cells.Max(cell => cell.y));
            var center = raftRoot.TransformPoint(new Vector3((minCell.x + maxCell.x + 1) * 0.5f - 2,
                0.55f, (minCell.y + maxCell.y + 1) * 0.5f - 2));
            var half = new Vector3((maxCell.x - minCell.x + 1) * 0.5f, 0.4f, (maxCell.y - minCell.y + 1) * 0.5f);
            var next = center + delta;
            if (next.x - half.x < worldMinX || next.x + half.x > worldMaxX || next.z - half.z < worldMinZ || next.z + half.z > worldMaxZ)
                return true;
            return Physics.BoxCastAll(center, half * 0.99f, delta.normalized, Quaternion.identity, delta.magnitude + 0.01f, ~0,
                QueryTriggerInteraction.Ignore).Any(hit => hit.collider != null && !hit.transform.IsChildOf(raftRoot) &&
                hit.transform != player.transform && !hit.transform.IsChildOf(player.transform));
        }

        public bool RecruitNpc(string id)
        {
            if (!initialized || !manager.CanAct || !npcs.Recruit(id, player.Position)) { SetStatus("请到目标 NPC 附近救援；已招募不能重复"); return false; }
            UpdateNpcViews(); SetStatus(NpcDisplayName(id) + "已救援 · " + NpcStatus(id)); return true;
        }

        private bool TryInteractNpc(bool pointerOnly)
        {
            var ray = CreateAimRay();
            var candidates = npcViews.Where(entry => entry.Value != null && entry.Value.activeInHierarchy)
                .Select(entry => new { entry.Key, View = entry.Value, Distance = FlatDistance(player.Position, entry.Value.transform.position) })
                .OrderBy(entry => entry.Distance);
            foreach (var candidate in candidates)
            {
                var rescued = npcs.Crew.Any(npc => npc.id == candidate.Key);
                var pointed = ray.HasValue && candidate.View.GetComponentsInChildren<Renderer>(true)
                    .Any(renderer => (renderer.enabled || !rescued) && renderer.bounds.IntersectRay(ray.Value));
                if (pointerOnly && !pointed) continue;
                if (!pointerOnly && !pointed && candidate.Distance > (rescued ? 2f : 3f)) continue;
                if (candidate.Distance > 3f) { SetStatus("靠近 NPC 后按 E 或左键交互"); return true; }
                if (npcs.Crew.Any(npc => npc.id == candidate.Key))
                    SetStatus(NpcDisplayName(candidate.Key) + " · " + NpcStatus(candidate.Key));
                else RecruitNpc(candidate.Key);
                return true;
            }
            return false;
        }

        private void UpdateNpcViews()
        {
            foreach (var id in new[] { "repair_expert", "cook", "scout", "guard" })
            {
                if (!npcViews.TryGetValue(id, out var view) || view == null)
                {
                    view = GameObject.CreatePrimitive(PrimitiveType.Capsule); view.name = "S3_TECH_GRAYBOX_NPC_" + id;
                    view.transform.localScale = new Vector3(0.4f, 0.6f, 0.4f);
                    var renderer = view.GetComponent<Renderer>();
                    if (renderer != null) renderer.material.color = NpcViewColor(id);
                    Destroy(view.GetComponent<Collider>()); npcViews[id] = view;
                }
                var crew = npcs.Crew.FirstOrDefault(npc => npc.id == id);
                view.transform.SetParent(crew != null ? raftRoot : transform, false);
                var station = crew?.stationed == true ? NpcStation(id) : null;
                view.transform.position = crew != null ? station != null ? ModuleWorldPosition(station) + new Vector3(-.6f, .6f, 0)
                    : raftRoot.TransformPoint(new Vector3(-1.6f, 0.9f, NpcIdleDepth(id))) : S3NpcRuntime.RescuePosition(id) + Vector3.up * 0.6f;
                var rescued = crew != null;
                var name = NpcDisplayName(id);
                var label = AquaWorldLabel.Attach(view, name + (rescued ? " · " + NpcStatus(id) : " · 待救援\n靠近按 E / 左键交互"),
                    NpcViewColor(id), 1.25f);
                // Show both rescue targets and recruited crew in-world. They stay out of the
                // base panel until recruited, but must remain discoverable during exploration.
                var sourceRenderer = view.GetComponent<Renderer>();
                if (sourceRenderer != null) sourceRenderer.enabled = true;
                var labelRenderer = label != null ? label.GetComponent<Renderer>() : null;
                if (labelRenderer != null) labelRenderer.enabled = true;
                label?.SetHoverOnly(true);
                view.SetActive(true);
            }
        }

        public void ReceiveSession(S1SaveData data)
        {
            if (!initialized) TryInitialize();
        }

        private void OnGUI()
        {
            if (BuildInfoImguiSuppressed || !IsBasePanelVisible || (!Application.isEditor && !Debug.isDebugBuild)) return;
            panelFont ??= AquaCjkFont.Create(14);
            var oldFont = GUI.skin.font; GUI.skin.font = panelFont;
            GUI.depth = -3;
            DrawBuildInfo();
            DrawSelectionOverlay();
            GUI.skin.font = oldFont;
        }

        private void DrawSelectionOverlay()
        {
            if (movingModule && moveAwaitingConfirmation)
            {
                var wasEnabled = GUI.enabled;
                GUI.enabled = movingLegal;
                GUI.Button(ConfirmMoveRect, "√ 保存");
                GUI.enabled = wasEnabled;
                GUI.Button(CancelMoveRect, "× 取消");
            }
            if (selectedModule != null && selectedModule.View != null && Camera.main != null)
            {
                var selectedScreen = Camera.main.WorldToScreenPoint(ModuleWorldPosition(selectedModule) + Vector3.up * 1.1f);
                if (selectedScreen.z > 0f)
                    GUI.Label(new Rect(selectedScreen.x - 70f, Screen.height - selectedScreen.y - 18f, 180f, 24f),
                        "已选中：" + DisplayName(selectedModule.Kind),
                        new GUIStyle(GUI.skin.label) { font = panelFont, fontSize = 15, normal = { textColor = new Color(1f, 0.86f, 0.45f) } });
            }
            if (selectionFeedbackRemaining > 0f)
            {
                var screen = Camera.main != null ? Camera.main.WorldToScreenPoint(selectionFeedbackPosition) : Vector3.zero;
                if (screen.z > 0f)
                {
                    var feedbackRect = new Rect(screen.x - 55f, Screen.height - screen.y - 18f, 180f, 28f);
                    GUI.Label(feedbackRect, (selectionFeedbackSuccess ? "√ " : "× ") + selectionFeedback,
                        new GUIStyle(GUI.skin.label) { font = panelFont, fontSize = 16, normal = { textColor = selectionFeedbackSuccess ? Color.green : Color.red } });
                }
            }
            if (!selectionMenuOpen || selectedModule == null) return;
            var menu = SelectionMenuRect;
            var x = menu.x;
            var y = menu.y;
            GUI.Box(menu, string.Empty);
            GUI.Label(new Rect(x + 10f, y + 8f, 160f, 24f), "已选：" + DisplayName(selectedModule.Kind));
            GUI.Button(SelectionMenuActionRect(0), "旋转 90°");
            GUI.Button(SelectionMenuActionRect(1), "移动");
            GUI.Button(SelectionMenuActionRect(2), "回收 / 拆除");
            GUI.Button(SelectionMenuActionRect(3), "取消");
        }
    }
}
