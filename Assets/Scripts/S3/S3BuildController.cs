using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.Core;
using Aqua.Input;
using Aqua.Player;
using Aqua.S1;
using Aqua.S2;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aqua.S3
{
    [DefaultExecutionOrder(-20)]
    public sealed partial class S3BuildController : MonoBehaviour, IS1BaseExtension, IS1StorageContainerProvider
    {
        [SerializeField] private S1GameManager manager;
        [SerializeField] private S0PlayerController player;
        [SerializeField] private Transform raftRoot;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private S3PlacementPreview previewPrefab;
        [SerializeField] private GameObject[] modulePrefabs = Array.Empty<GameObject>();
        [SerializeField] private float buildInteractionRadius = 6f;
        [SerializeField] private float worldMinX = -12f;
        [SerializeField] private float worldMaxX = 12f;
        [SerializeField] private float worldMinZ = -8f;
        [SerializeField] private float worldMaxZ = 12f;

        private S0InputService input;
        private S3ConstructionRuntime construction;
        private S3PlacementPreview preview;
        private bool initialized;
        private bool buildMode;
        private bool demolitionMode;
        private int selectedIndex;
        private int rotationQuarterTurns;
        private Vector2Int previewCell;
        private S3PlacedModuleRecord removalTarget;
        private bool previewHasTarget;
        private bool previewLegal;
        private S3PlacedModuleRecord selectedModule;
        private bool movingModule;
        private bool draggingModule;
        private bool moveAwaitingConfirmation;
        private int movingRotation;
        private Vector2Int movingCell;
        private bool movingLegal;
        private string selectionFeedback;
        private float selectionFeedbackRemaining;
        private Vector3 selectionFeedbackPosition;
        private bool selectionFeedbackSuccess;
        private bool selectionMenuOpen;
        private Vector2 selectionMenuPointer;
        private Func<bool> modulePointerBlock;
        private bool modulePointerGateInstalled;

        public bool IsBuildMode => buildMode;
        public bool IsDemolitionMode => demolitionMode;
        public bool IsInitialized => initialized;
        public bool IsMovingModule => movingModule;
        public bool IsMoveAwaitingConfirmation => moveAwaitingConfirmation;
        public S3PlacedModuleRecord SelectedModule => selectedModule;
        public bool IsSelectionMenuOpen => selectionMenuOpen;
        public bool IsPreviewLegal => previewLegal;
        public bool BuildInfoImguiSuppressed { get; set; }
        public bool BuildInfoVisible => initialized && manager != null && manager.CanAct && !manager.InventoryPanelOpen;
        public bool CampfireCompleted => construction != null && construction.Modules.Any(module => module.Kind == S3ModuleKind.Campfire && module.IsComplete);
        public string CurrentBuildingName => DisplayName(CurrentModuleKind);
        public string BuildMaterialsHint => CurrentMarker == null || manager?.Inventory == null ? string.Empty :
            string.Join("\n", BuildCosts(CurrentMarker.Kind).Select(cost =>
                AquaPlayerText.ItemName(cost.itemId) + " " + manager.Inventory.Count(cost.itemId) + "/" + cost.quantity));
        public string BuildPrerequisiteHint => CurrentModuleKind == S3ModuleKind.Campfire || CampfireCompleted
            ? string.Empty : "前置未完成：请先建造火堆并等待施工完成";
        public string BuildPreviewHint => !string.IsNullOrEmpty(BuildPrerequisiteHint) ? BuildPrerequisiteHint :
            "预览状态：" + (previewHasTarget ? (previewLegal ? "可建造" : "不可建造") : "请指向甲板网格");
        public int RotationQuarterTurns => rotationQuarterTurns;
        public S3ModuleKind CurrentModuleKind => CurrentMarker != null ? CurrentMarker.Kind : S3ModuleKind.DeckPanel;
        public S3ConstructionRuntime Construction => construction;
        public S3PlacedModuleRecord RemovalTarget => removalTarget;
        public Transform RaftRoot => raftRoot;
        public S0PlayerController Player => player;
        public S1GameManager Manager => manager;
        public IS3HullSpatialAdapter HullSpatialAdapter { get; set; }
        public S3ModuleMarker CurrentMarker => CurrentPrefab != null ? CurrentPrefab.GetComponent<S3ModuleMarker>() : null;
        public float CurrentBuildSeconds => runtimeConfig != null && CurrentMarker != null
            ? runtimeConfig.BuildRecipe(CurrentMarker.Kind).productionSeconds : 0f;
        public string ConstructionTimingHint
        {
            get
            {
                var job = productionQueue?.Jobs.FirstOrDefault(entry => entry.type == "Construction" || entry.type == "Repair");
                var module = job != null ? construction?.FindById(job.moduleId) : null;
                return job == null ? string.Empty : (job.type == "Repair" ? "维修：" : "施工：") + (module != null ? DisplayName(module.Kind) : "模块") +
                    " · 剩余 " + job.remaining.ToString("0.0") + " / " + job.duration.ToString("0.#") + " 秒";
            }
        }
        public string BuildTimingHint => "建造耗时：" + CurrentBuildSeconds.ToString("0.#") + " 秒";
        private GameObject CurrentPrefab => ValidPrefabs().ElementAtOrDefault(selectedIndex);

        private void Awake()
        {
            manager ??= FindFirstObjectByType<S1GameManager>();
            if (manager != null && !S1StageOptions.OnlyS1) manager.BaseExtension = this;
            if (S1StageOptions.OnlyS1) enabled = false;
            modulePointerBlock = BlocksSelectedModulePointer;
        }

        private void Update()
        {
            if (!initialized)
            {
                TryInitialize();
                return;
            }

            if (input == null)
                input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();
            if (input == null) return;
            if (!manager.CanAct || manager.InventoryPanelOpen) { if (buildMode) ExitBuildMode(); return; }
            if (S1GameManager.AdditionalWorldActionsBlocked) return;

            NormalizeModuleSelection();
            InstallModulePointerGate();
            selectionFeedbackRemaining = Mathf.Max(0f, selectionFeedbackRemaining - Time.unscaledDeltaTime);
            if (HandleModuleEditInput()) return;

            if (input.WasPressed(InputActionId.Build))
            {
                if (buildMode) ExitBuildMode(); else EnterBuildMode();
                return;
            }
            if (!buildMode) return;
            if (PointerOnPanel)
            {
                preview?.Hide(); previewHasTarget = false; previewLegal = false;
                return;
            }

            if (input.WasPressed(InputActionId.BuildRemove))
            {
                demolitionMode = !demolitionMode;
                removalTarget = null;
                SetStatus(demolitionMode ? "拆除模式 · 指向模块后按 E 确认" : "建造模式 · 指向网格选择模块");
            }
            if (!demolitionMode && input.WasPressed(InputActionId.BuildNext))
            {
                SelectNextModule();
            }
            if (!demolitionMode && input.WasPressed(InputActionId.BuildRotate))
            {
                rotationQuarterTurns = (rotationQuarterTurns + 1) & 3;
            }
            if (input.WasPressed(InputActionId.Interact))
            {
                RefreshPreview();
                if (demolitionMode) ConfirmRemoval(); else ConfirmPlacement();
                return;
            }

            RefreshPreview();
            if (player != null) player.InputSuppressed = true;
        }

        private bool HandleModuleEditInput()
        {
            if (movingModule)
            {
                if (input.WasPressed(InputActionId.BuildRotate))
                {
                    movingRotation = (movingRotation + 1) & 3;
                    ValidateMovePreview();
                }
                if (input.WasPressed(InputActionId.Build))
                {
                    CancelModuleMove();
                    return true;
                }
                if (Mouse.current != null)
                    HandleMovePointer(Mouse.current.position.ReadValue(), Mouse.current.leftButton.wasPressedThisFrame,
                        Mouse.current.leftButton.isPressed, Mouse.current.leftButton.wasReleasedThisFrame);
                if (player != null) player.InputSuppressed = true;
                return true;
            }

            if (buildMode) return false;
            if (selectionMenuOpen)
            {
                if (input.PrimaryActionFromPointer)
                {
                    S1GameManager.ConsumePointerAction();
                    var point = new Vector2(input.Aim.ScreenPosition.x, Screen.height - input.Aim.ScreenPosition.y);
                    if (SelectionMenuActionRect(0).Contains(point)) RotateSelectedModule();
                    else if (SelectionMenuActionRect(1).Contains(point)) BeginMoveSelected();
                    else if (SelectionMenuActionRect(2).Contains(point)) RecycleSelectedModule();
                    // Clicking the 取消 entry or anywhere outside the menu box dismisses the whole
                    // selection; a click that lands on the menu background (not a button) keeps it open.
                    else if (SelectionMenuActionRect(3).Contains(point) || !SelectionMenuRect.Contains(point))
                        ClearModuleSelection("已取消选中");
                }
                return true;
            }
            if (PointerOnPanel || S1GameManager.IsWorldPointerBlocked(modulePointerBlock)) return false;
            if (input.PrimaryActionFromPointer && TryInteractNpc(true))
            {
                S1GameManager.ConsumePointerAction();
                return true;
            }
            if (input.PrimaryActionFromPointer && TryFindModuleAtPointer(out var clicked))
            {
                S1GameManager.ConsumePointerAction();
                selectedModule = selectedModule == clicked ? null : clicked;
                selectionFeedback = selectedModule == null ? "已取消选中" : "选中：" + DisplayName(clicked.Kind) + " · 再次点击取消 · 右键操作";
                SetStatus(selectionFeedback);
                return true;
            }
            // Clicking empty deck/water with a module already highlighted clears the selection so the
            // player is never locked into a lingering selection they cannot dismiss by clicking away.
            if (input.PrimaryActionFromPointer && selectedModule != null)
            {
                S1GameManager.ConsumePointerAction();
                ClearModuleSelection("已取消选中");
                return true;
            }
            if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame)
            {
                if (TryFindModuleAtPointer(out var pointed))
                {
                    if (pointed.Layer == S3ModuleLayer.Deck && selectedModule != pointed) return false;
                    selectedModule = pointed;
                    selectionFeedback = "选中：" + DisplayName(pointed.Kind) + " · 右键操作";
                    SetStatus(selectionFeedback);
                }
                else return false;
                S1GameManager.ConsumePointerAction();
                selectionMenuOpen = true;
                S1GameManager.RegisterPanelCloser(CloseModuleMenu);
                selectionMenuPointer = input.Aim.ScreenPosition;
                return true;
            }
            return false;
        }

        private bool TryFindModuleAtPointer(out S3PlacedModuleRecord record)
        {
            record = null;
            var ray = CreateAimRay();
            if (!ray.HasValue) return false;
            foreach (var hit in Physics.RaycastAll(ray.Value, 100f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
            {
                var placed = hit.transform.GetComponentInParent<S3PlacedModule>();
                if (placed == null) continue;
                record = construction.FindById(placed.ModuleId);
                if (record != null) return true;
            }
            return false;
        }

        private bool BlocksSelectedModulePointer()
        {
            if (PointerOnPanel || movingModule || buildMode) return true;
            if (selectionMenuOpen) return true;
            if (!TryFindModuleAtPointer(out var pointed)) return false;
            // Empty deck is a walking surface; right-click commands on it remain available.
            return pointed.Layer != S3ModuleLayer.Deck || selectedModule == pointed ||
                Mouse.current?.leftButton.wasPressedThisFrame == true;
        }

        private void InstallModulePointerGate()
        {
            if (modulePointerGateInstalled) return;
            S1GameManager.RegisterPointerBlocker(modulePointerBlock);
            modulePointerGateInstalled = true;
        }

        private void RefreshMovePreview()
        {
            if (selectedModule == null || selectedModule.View == null || !TryGetCursorCell(out movingCell))
            {
                movingLegal = false;
                preview?.Hide();
                return;
            }
            ValidateMovePreview();
        }

        private void ValidateMovePreview()
        {
            movingLegal = false;
            if (selectedModule?.View == null) { preview?.Hide(); return; }
            var marker = selectedModule.View.GetComponent<S3ModuleMarker>();
            if (marker == null) { preview?.Hide(); return; }
            var wallEdge = marker.Specification.Layer == S3ModuleLayer.Edge
                ? GetRotatedWallEdge(marker.WallEdge, movingRotation) : marker.WallEdge;
            var validation = construction.ValidateMove(selectedModule, movingCell, movingRotation, wallEdge,
                GetPlayerCellOrDefault(), TryGetPlayerCell(out _));
            movingLegal = validation.IsValid && IsWithinWorldBounds(marker, movingCell, movingRotation) &&
                WithinInteractionRadius(marker, movingCell, movingRotation) && HasExternalCollisionForMove(marker, selectedModule, movingCell, movingRotation);
            if (!movingLegal && validation.IsValid) validation = S3BuildValidation.Invalid("S3_MOVE_INVALID", "目标位置不可用");
            if (!movingLegal && validation.Code != "S3_MODULE_NOT_MOVABLE") SetStatus(validation.Message);
            previewHasTarget = preview != null && preview.Show(marker, raftRoot, movingCell, movingRotation,
                marker.WallEdge, movingLegal);
        }

        private void HandleMovePointer(Vector2 screenPoint, bool pressed, bool held, bool released)
        {
            if (pressed || released) S1GameManager.ConsumePointerAction();
            var point = new Vector2(screenPoint.x, Screen.height - screenPoint.y);
            if (pressed && moveAwaitingConfirmation)
            {
                if (CancelMoveRect.Contains(point)) { CancelModuleMove(); return; }
                if (ConfirmMoveRect.Contains(point)) { ConfirmModuleMove(); return; }
            }
            var blocked = PointerOnPanel || S1GameManager.IsWorldPointerBlocked(modulePointerBlock);
            if (pressed && !blocked) { draggingModule = true; moveAwaitingConfirmation = false; }
            if (draggingModule && (held || released) && !blocked) RefreshMovePreview();
            if (released && draggingModule)
            {
                draggingModule = false;
                moveAwaitingConfirmation = true;
                SetStatus(movingLegal ? "点击建筑上方 √ 保存，× 恢复原位" : "目标位置无效，可重新拖动或点击 × 取消");
            }
        }

        public Rect ConfirmMoveRect => MoveActionRect(false);
        public Rect CancelMoveRect => MoveActionRect(true);
        public Rect SelectionMenuRect => new Rect(Mathf.Clamp(selectionMenuPointer.x, 10f, Screen.width - 190f),
            Mathf.Clamp(Screen.height - selectionMenuPointer.y, 80f, Screen.height - 170f), 180f, 158f);
        public Rect SelectionMenuActionRect(int index) => new Rect(SelectionMenuRect.x + 10f,
            SelectionMenuRect.y + 38f + index * 30f, 160f, index == 3 ? 22f : 25f);

        public void RotateSelectedModuleFromUi() => RotateSelectedModule();
        public void BeginMoveSelectedFromUi() => BeginMoveSelected();
        public void RecycleSelectedModuleFromUi() => RecycleSelectedModule();
        public void ClearModuleSelectionFromUi() => ClearModuleSelection("已取消选中");

        private Rect MoveActionRect(bool cancel)
        {
            var camera = targetCamera != null ? targetCamera : Camera.main;
            if (!movingModule || selectedModule?.View == null || camera == null) return new Rect();
            var marker = selectedModule.View.GetComponent<S3ModuleMarker>();
            if (marker == null) return new Rect();
            var position = raftRoot.TransformPoint(GetLocalPosition(marker, movingCell, movingRotation)) + Vector3.up * 1.4f;
            var screen = camera.WorldToScreenPoint(position);
            if (screen.z <= 0f) return new Rect();
            var left = Mathf.Clamp(screen.x - 63f, 8f, Mathf.Max(8f, Screen.width - 134f));
            return new Rect(left + (cancel ? 68f : 0f), Mathf.Clamp(Screen.height - screen.y - 30f, 8f,
                Mathf.Max(8f, Screen.height - 40f)), 58f, 32f);
        }

        private bool HasExternalCollisionForMove(S3ModuleMarker marker, S3PlacedModuleRecord ignored, Vector2Int cell, int rotation)
        {
            var prefab = modulePrefabs.FirstOrDefault(x => x != null && x.GetComponent<S3ModuleMarker>()?.Kind == marker.Kind);
            var collider = prefab != null ? prefab.GetComponent<BoxCollider>() : null;
            if (collider == null) return true;
            var localPosition = GetLocalPosition(marker, cell, rotation);
            var localRotation = Quaternion.Euler(0f, rotation * 90f, 0f);
            var worldRotation = raftRoot.rotation * localRotation;
            var scaledCenter = Vector3.Scale(collider.center, prefab.transform.localScale);
            var center = raftRoot.TransformPoint(localPosition + localRotation * scaledCenter);
            var scaledSize = Vector3.Scale(collider.size, prefab.transform.localScale);
            var halfExtents = new Vector3(Mathf.Abs(scaledSize.x), Mathf.Abs(scaledSize.y), Mathf.Abs(scaledSize.z)) * 0.5f;
            foreach (var hit in Physics.OverlapBox(center, halfExtents, worldRotation, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit == null || hit.transform == player.transform || hit.transform.IsChildOf(player.transform)) continue;
                var placed = hit.GetComponentInParent<S3PlacedModule>();
                if (placed != null && placed.ModuleId == ignored.Id) continue;
                if (placed != null) continue;
                if (hit.transform.parent == raftRoot && hit.name.StartsWith("S1_RaftModule", StringComparison.Ordinal)) continue;
                if (preview != null && hit.transform.IsChildOf(preview.transform)) continue;
                return false;
            }
            return true;
        }

        private void ConfirmModuleMove()
        {
            ValidateMovePreview();
            if (!movingLegal || selectedModule == null)
            {
                ShowSelectionFeedback(false, selectedModule?.View != null ? selectedModule.View.transform.position : player.Position,
                    "移动位置不可用");
                return;
            }
            var marker = selectedModule.View.GetComponent<S3ModuleMarker>();
            if (marker == null)
            {
                ShowSelectionFeedback(false, selectedModule.View.transform.position, "移动目标缺少模块定义");
                return;
            }
            var wallEdge = selectedModule.Layer == S3ModuleLayer.Edge
                ? GetRotatedWallEdge(marker.WallEdge, movingRotation) : marker.WallEdge;
            if (!construction.TryMove(selectedModule, movingCell, movingRotation, wallEdge, GetPlayerCellOrDefault(),
                TryGetPlayerCell(out _), out var validation))
            {
                ShowSelectionFeedback(false, selectedModule.View.transform.position, validation.Message);
                return;
            }
            AlignView(selectedModule);
            UpdateModuleState(selectedModule);
            ShowSelectionFeedback(true, ModuleWorldPosition(selectedModule), "已移动");
            movingModule = false;
            draggingModule = false;
            moveAwaitingConfirmation = false;
            S1GameManager.UnregisterPanelCloser(CloseModuleMove);
            preview?.Hide();
            if (player != null) player.InputSuppressed = false;
            SyncFacilities();
        }

        private void CancelModuleMove()
        {
            var position = selectedModule != null ? ModuleWorldPosition(selectedModule) : player != null ? player.Position : transform.position;
            movingModule = false;
            draggingModule = false;
            moveAwaitingConfirmation = false;
            S1GameManager.UnregisterPanelCloser(CloseModuleMove);
            preview?.Hide();
            if (player != null) player.InputSuppressed = false;
            selectedModule = null;
            ShowSelectionFeedback(false, position, "已取消移动 · 建筑恢复原位");
        }
        public S1BaseJobData ConstructionJob => productionQueue?.Jobs.FirstOrDefault(entry => entry.type == "Construction" || entry.type == "Repair");

        private void ShowSelectionFeedback(bool success, Vector3 position, string message)
        {
            selectionFeedback = message;
            selectionFeedbackSuccess = success;
            selectionFeedbackPosition = position + Vector3.up * 1.2f;
            selectionFeedbackRemaining = 1.5f;
            SetStatus((success ? "√ " : "× ") + message);
        }

        private void RotateSelectedModule()
        {
            if (selectedModule == null) return;
            var marker = selectedModule.View != null ? selectedModule.View.GetComponent<S3ModuleMarker>() : null;
            if (marker == null)
            {
                ShowSelectionFeedback(false, ModuleWorldPosition(selectedModule), "旋转目标缺少模块定义");
                return;
            }
            var nextRotation = (selectedModule.RotationQuarterTurns + 1) & 3;
            var wallEdge = selectedModule.Layer == S3ModuleLayer.Edge
                ? GetRotatedWallEdge(marker.WallEdge, nextRotation) : marker.WallEdge;
            if (!construction.TryMove(selectedModule, selectedModule.AnchorCell, nextRotation, wallEdge,
                GetPlayerCellOrDefault(), TryGetPlayerCell(out _), out var validation))
            {
                ShowSelectionFeedback(false, ModuleWorldPosition(selectedModule), validation.Message);
                return;
            }
            AlignView(selectedModule);
            UpdateModuleState(selectedModule);
            selectionMenuOpen = false;
            ShowSelectionFeedback(true, ModuleWorldPosition(selectedModule), "已旋转");
            SyncFacilities();
        }

        private void RecycleSelectedModule()
        {
            if (selectedModule == null) return;
            var target = selectedModule;
            var position = ModuleWorldPosition(target);
            if (!CanRemoveModule(target) || !CanFitRefund(target))
            {
                selectionMenuOpen = false;
                ShowSelectionFeedback(false, position, "当前不能回收，请先完成队列或清空仓库");
                return;
            }
            if (!construction.TryRemove(target, GetPlayerCellOrDefault(), TryGetPlayerCell(out _), manager.Inventory,
                out var validation))
            {
                selectionMenuOpen = false;
                ShowSelectionFeedback(false, position, validation.Message);
                return;
            }
            if (target.View != null) Destroy(target.View);
            selectedModule = null;
            selectionMenuOpen = false;
            ShowSelectionFeedback(true, position, "已回收，返还材料80%");
            SyncFacilities();
        }

        private void BeginMoveSelected()
        {
            if (selectedModule == null || selectedModule.IsCore)
            {
                SetStatus("核心甲板不能移动");
                return;
            }
            selectionMenuOpen = false;
            movingModule = true;
            draggingModule = false;
            moveAwaitingConfirmation = false;
            movingCell = selectedModule.AnchorCell;
            movingRotation = selectedModule.RotationQuarterTurns;
            S1GameManager.UnregisterPanelCloser(CloseModuleMenu);
            S1GameManager.RegisterPanelCloser(CloseModuleMove);
            ValidateMovePreview();
            if (player != null) player.InputSuppressed = true;
            SetStatus("按住左键拖动，松开后点击 √ 保存 / × 恢复 · R旋转 · Esc取消");
        }

        public void Configure(S1GameManager gameManager, S0PlayerController playerController, Transform hullRoot,
            Camera camera, S3PlacementPreview placementPreview, GameObject[] prefabs)
        {
            manager = gameManager;
            player = playerController;
            raftRoot = hullRoot;
            targetCamera = camera;
            previewPrefab = placementPreview;
            modulePrefabs = prefabs ?? Array.Empty<GameObject>();
        }

        public void EnterBuildMode()
        {
            if (!initialized || manager == null || !manager.CanAct) return;
            steering = false;
            buildMode = true;
            S1GameManager.RegisterPanelCloser(CloseBuildLayer);
            demolitionMode = false;
            removalTarget = null;
            rotationQuarterTurns = 0;
            if (!CampfireCompleted)
                selectedIndex = Math.Max(0, ValidPrefabs().ToList().FindIndex(prefab => prefab.GetComponent<S3ModuleMarker>().Kind == S3ModuleKind.Campfire));
            if (player != null) player.InputSuppressed = true;
            SetStatus("建造模式 · B 退出 · Q 切换模块 · R 旋转 · E 确认 · X 拆除");
        }

        public void ExitBuildMode()
        {
            buildMode = false;
            S1GameManager.UnregisterPanelCloser(CloseBuildLayer);
            demolitionMode = false;
            removalTarget = null;
            previewHasTarget = false;
            previewLegal = false;
            preview?.Hide();
            if (player != null) player.InputSuppressed = false;
        }

        public void SelectNextModule()
        {
            var count = ValidPrefabs().Count();
            if (count == 0) return;
            selectedIndex = (selectedIndex + 1) % count;
            rotationQuarterTurns = 0;
            SetStatus("选择模块 · " + DisplayName(CurrentModuleKind));
        }

        public S3BuildValidation ValidateCurrentPreview()
        {
            if (!initialized || CurrentMarker == null)
                return S3BuildValidation.Invalid("S3_BUILD_UNAVAILABLE", "建造模块尚未就绪");
            if (!TryGetCursorCell(out var cell))
                return S3BuildValidation.Invalid("S3_CURSOR_INVALID", "无法定位建造网格");
            return ValidatePlacement(CurrentMarker, cell, rotationQuarterTurns);
        }

        private void TryInitialize()
        {
            manager ??= FindFirstObjectByType<S1GameManager>();
            player ??= manager != null ? manager.Player : FindFirstObjectByType<S0PlayerController>();
            raftRoot ??= GameObject.Find("S1_Raft")?.transform;
            targetCamera ??= Camera.main;
            input ??= S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();
            if (manager == null || player == null || raftRoot == null || manager.Inventory == null) return;

            construction = new S3ConstructionRuntime();
            SeedLegacyFacilities();
            InitializeBaseRuntime();
            preview = previewPrefab != null
                ? Instantiate(previewPrefab, transform)
                : new GameObject("S3_PlacementPreview").AddComponent<S3PlacementPreview>();
            preview.name = "S3_PlacementPreview_Runtime";
            preview.Hide();
            initialized = true;
        }

        private void SeedLegacyFacilities()
        {
            SeedLegacyFacility("purifier_basic", new Vector2Int(3, 2));
            SeedLegacyFacility("workbench_basic", new Vector2Int(1, 2));
            SeedLegacyFacility("storage_basic", new Vector2Int(3, 3));
        }

        private void SeedLegacyFacility(string id, Vector2Int cell)
        {
            if (manager == null || !manager.HasFacility(id)) return;
            var view = GameObject.Find("S1_Facility_" + id);
            construction.TrySeedLegacyFacility(id, cell, view, out _);
        }

        private void RefreshPreview()
        {
            previewHasTarget = false;
            previewLegal = false;
            removalTarget = null;
            if (preview == null || raftRoot == null || player == null) return;

            if (demolitionMode)
            {
                RefreshRemovalPreview();
                return;
            }

            var marker = CurrentMarker;
            if (marker == null || !TryGetCursorCell(out var cell))
            {
                preview.Hide();
                return;
            }

            var validation = ValidatePlacement(marker, cell, rotationQuarterTurns);
            previewCell = cell;
            previewLegal = validation.IsValid;
            previewHasTarget = preview.Show(marker, raftRoot, cell, rotationQuarterTurns, validation.IsValid);
            if (!validation.IsValid) SetStatus(validation.Message);
        }

        private S3BuildValidation ValidatePlacement(S3ModuleMarker marker, Vector2Int cell, int rotation)
        {
            if (marker.Kind != S3ModuleKind.Campfire && !CampfireCompleted)
                return S3BuildValidation.Invalid("S3_CAMPFIRE_REQUIRED", "请先建造火堆并等待施工完成");
            if (!TryGetPlayerCell(out var playerCell)) playerCell = default;
            var wallEdge = marker.Specification.Layer == S3ModuleLayer.Edge
                ? GetRotatedWallEdge(marker.WallEdge, rotation)
                : marker.WallEdge;
            var validation = construction.ValidatePlacement(marker.Kind, cell, rotation, wallEdge, playerCell,
                TryGetPlayerCell(out _));
            if (!validation.IsValid) return validation;
            if (productionQueue == null || !productionQueue.CanConstruct)
                return S3BuildValidation.Invalid("S3_PRODUCTION_BUSY", "施工需要空闲队列");
            if (!IsWithinWorldBounds(marker, cell, rotation))
                return S3BuildValidation.Invalid("S3_WORLD_BOUNDS", "目标超出世界边界");
            if (!WithinInteractionRadius(marker, cell, rotation))
                return S3BuildValidation.Invalid("S3_BUILD_OUT_OF_RANGE", "建造目标超出交互距离");
            if (!HasMaterials(BuildCosts(marker.Kind)))
                return S3BuildValidation.Invalid("S3_MATERIALS_INSUFFICIENT", S1MaterialFeedback.Missing(manager.Inventory,
                    BuildCosts(marker.Kind).Select(cost => new S1Amount { itemId = cost.itemId, quantity = cost.quantity })));
            if (!HasExternalCollision(marker, cell, rotation))
                return S3BuildValidation.Invalid("S3_COLLISION_BLOCKED", "目标位置有非建造阻挡体");
            return validation;
        }

        private void RefreshRemovalPreview()
        {
            if (!TryFindRemovalTarget(out var target) || target.View == null)
            {
                preview.Hide();
                return;
            }

            var playerCellAvailable = TryGetPlayerCell(out var playerCell);
            var validation = construction.ValidateRemoval(target, playerCell, playerCellAvailable);
            if (validation.IsValid && !CanRemoveModule(target)) validation = S3BuildValidation.Invalid("S3_MODULE_BUSY", "设施被队列使用或储物箱仍有库存");
            if (validation.IsValid && !CanFitRefund(target))
                validation = S3BuildValidation.Invalid("S3_REFUND_CAPACITY", "背包无法容纳拆除返还材料");
            removalTarget = target;
            previewLegal = validation.IsValid;
            previewHasTarget = preview.Show(target.View.GetComponent<S3ModuleMarker>(), raftRoot,
                target.AnchorCell, target.RotationQuarterTurns,
                target.View.GetComponent<S3ModuleMarker>().WallEdge, validation.IsValid);
            if (!validation.IsValid) SetStatus(validation.Message);
        }

        private void ConfirmPlacement()
        {
            if (!previewHasTarget || !previewLegal || CurrentMarker == null)
            {
                SetStatus("当前位置不能建造");
                return;
            }
            var marker = CurrentMarker;
            var cell = previewCell;
            var rotation = rotationQuarterTurns;
            var finalValidation = ValidatePlacement(marker, cell, rotation);
            if (!finalValidation.IsValid) { SetStatus(finalValidation.Message); return; }
            var wallEdge = marker.Specification.Layer == S3ModuleLayer.Edge
                ? GetRotatedWallEdge(marker.WallEdge, rotation)
                : marker.WallEdge;
            var localPosition = GetLocalPosition(marker, cell, rotation);
            var view = Instantiate(CurrentPrefab, raftRoot, false);
            view.name = "S3_Placed_" + DisplayName(marker.Kind);
            view.SetActive(false);
            view.transform.localPosition = localPosition;
            view.transform.localRotation = Quaternion.Euler(0f, rotation * 90f, 0f);
            var placed = view.GetComponent<S3PlacedModule>() ?? view.AddComponent<S3PlacedModule>();

            if (!construction.TryCommitPlacement(marker.Kind, cell, rotation, wallEdge, GetPlayerCellOrDefault(),
                TryGetPlayerCell(out _), BuildCosts(marker.Kind), manager.Inventory, out var record, out var validation))
            {
                Destroy(view);
                SetStatus(validation.Message);
                return;
            }

            placed.Configure(record);
            record.View = view;
            BeginConstruction(record);
            view.SetActive(true);
            SetStatus("已开始施工 · " + DisplayName(marker.Kind) + " · 预计 " + CurrentBuildSeconds.ToString("0.#") + " 秒");
            RefreshPreview();
        }

        private void ConfirmRemoval()
        {
            if (removalTarget == null || !previewLegal)
            {
                SetStatus("当前位置不能拆除");
                return;
            }
            var target = removalTarget;
            if (!CanRemoveModule(target)) { SetStatus("设施正在使用或仍有库存"); return; }
            if (!construction.TryRemove(target, GetPlayerCellOrDefault(), TryGetPlayerCell(out _), manager.Inventory,
                out var validation))
            {
                SetStatus(validation.Message);
                return;
            }
            if (target.View != null) Destroy(target.View);
            SyncFacilities();
            removalTarget = null;
            SetStatus("已拆除 · 返还材料 80%");
            RefreshPreview();
        }

        private bool TryFindRemovalTarget(out S3PlacedModuleRecord target)
        {
            target = null;
            var ray = CreateAimRay();
            if (ray.HasValue)
            {
                foreach (var hit in Physics.RaycastAll(ray.Value, 100f, ~0, QueryTriggerInteraction.Ignore)
                             .OrderBy(x => x.distance))
                {
                    var placed = hit.transform.GetComponentInParent<S3PlacedModule>();
                    if (placed == null) continue;
                    target = construction.FindById(placed.ModuleId);
                    if (target != null) return true;
                }
            }
            if (!TryGetCursorCell(out var cell)) return false;
            target = construction.FindModuleAtCell(cell);
            if (target != null) return true;
            var edge = NearestWallEdge(cell);
            target = construction.FindWallAtEdge(cell, edge);
            return target != null;
        }

        private bool TryGetCursorCell(out Vector2Int cell)
        {
            cell = default;
            var ray = CreateAimRay();
            if (ray.HasValue)
            {
                var plane = new Plane(raftRoot.up, raftRoot.TransformPoint(new Vector3(0f, S3GridCoordinates.DeckHeight, 0f)));
                if (plane.Raycast(ray.Value, out var distance))
                {
                    var point = ray.Value.GetPoint(distance);
                    return S3GridCoordinates.TryLocalToCell(raftRoot.InverseTransformPoint(point), out cell);
                }
            }

            var direction = input != null ? input.Aim.StickDirection : Vector2.zero;
            if (direction.sqrMagnitude < 0.01f && player != null)
                direction = new Vector2(player.Facing.x, player.Facing.z);
            if (direction.sqrMagnitude < 0.01f) return false;
            var target = player.Position + new Vector3(direction.x, 0f, direction.y).normalized * 2f;
            return S3GridCoordinates.TryLocalToCell(raftRoot.InverseTransformPoint(target), out cell);
        }

        private Ray? CreateAimRay()
        {
            var camera = targetCamera != null ? targetCamera : Camera.main;
            if (camera == null || input == null || !input.Aim.HasScreenPosition) return null;
            return camera.ScreenPointToRay(input.Aim.ScreenPosition);
        }

        private bool TryGetPlayerCell(out Vector2Int cell)
        {
            cell = default;
            return player != null && raftRoot != null && S3GridCoordinates.TryLocalToCell(
                raftRoot.InverseTransformPoint(player.Position), out cell);
        }

        private Vector2Int GetPlayerCellOrDefault() => TryGetPlayerCell(out var cell) ? cell : default;

        private bool WithinInteractionRadius(S3ModuleMarker marker, Vector2Int cell, int rotation)
        {
            if (player == null || raftRoot == null) return false;
            var center = raftRoot.TransformPoint(GetLocalPosition(marker, cell, rotation));
            center.y = player.Position.y;
            return Vector2.Distance(new Vector2(center.x, center.z), new Vector2(player.Position.x, player.Position.z)) <=
                   buildInteractionRadius + 0.0001f;
        }

        private bool IsWithinWorldBounds(S3ModuleMarker marker, Vector2Int cell, int rotation)
        {
            var localCenter = GetLocalPosition(marker, cell, rotation);
            var specification = marker.Specification;
            var halfX = 0.5f;
            var halfZ = 0.08f;
            if (specification.Layer != S3ModuleLayer.Edge)
            {
                if (!S3GridCoordinates.TryGetRotatedFootprint(specification.Footprint, rotation, out var size))
                    return false;
                halfX = size.x * 0.5f;
                halfZ = size.y * 0.5f;
            }
            var points = new[]
            {
                new Vector3(localCenter.x - halfX, 0f, localCenter.z - halfZ),
                new Vector3(localCenter.x - halfX, 0f, localCenter.z + halfZ),
                new Vector3(localCenter.x + halfX, 0f, localCenter.z - halfZ),
                new Vector3(localCenter.x + halfX, 0f, localCenter.z + halfZ)
            };
            return points.All(point =>
            {
                var world = raftRoot.TransformPoint(point);
                return AquaOceanWorld.Enabled ? AquaOceanWorld.Contains(world) : world.x >= worldMinX && world.x <= worldMaxX && world.z >= worldMinZ && world.z <= worldMaxZ;
            });
        }

        private bool HasExternalCollision(S3ModuleMarker marker, Vector2Int cell, int rotation)
        {
            var prefab = modulePrefabs.FirstOrDefault(x => x != null && x.GetComponent<S3ModuleMarker>()?.Kind == marker.Kind);
            var collider = prefab != null ? prefab.GetComponent<BoxCollider>() : null;
            if (collider == null) return true;
            var localPosition = GetLocalPosition(marker, cell, rotation);
            var localRotation = Quaternion.Euler(0f, rotation * 90f, 0f);
            var worldRotation = raftRoot.rotation * localRotation;
            var scaledCenter = Vector3.Scale(collider.center, prefab.transform.localScale);
            var center = raftRoot.TransformPoint(localPosition + localRotation * scaledCenter);
            var scaledSize = Vector3.Scale(collider.size, prefab.transform.localScale);
            var halfExtents = new Vector3(Mathf.Abs(scaledSize.x), Mathf.Abs(scaledSize.y), Mathf.Abs(scaledSize.z)) * 0.5f;
            foreach (var hit in Physics.OverlapBox(center, halfExtents, worldRotation, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit == null || hit.transform == player.transform || hit.transform.IsChildOf(player.transform)) continue;
                if (hit.GetComponentInParent<S3PlacedModule>() != null) continue;
                if (hit.transform.parent == raftRoot && hit.name.StartsWith("S1_RaftModule", StringComparison.Ordinal)) continue;
                if (preview != null && hit.transform.IsChildOf(preview.transform)) continue;
                return false;
            }
            return true;
        }

        private bool HasMaterials(IReadOnlyList<S3MaterialAmount> costs)
        {
            if (manager?.Inventory == null) return false;
            return costs.All(x => x != null && manager.Inventory.Count(x.itemId) >= x.quantity);
        }

        private void DrawBuildInfo()
        {
            if (manager == null || BuildInfoImguiSuppressed) return;
            if (!buildMode)
            {
                var timing = ConstructionTimingHint;
                if (!string.IsNullOrEmpty(timing))
                {
                    var progressRect = new Rect(18f, 260f, 380f, 56f);
                    GUI.Box(progressRect, GUIContent.none);
                    var progressStyle = new GUIStyle(GUI.skin.label) { font = panelFont, fontSize = 14, wordWrap = true };
                    GUI.Label(new Rect(progressRect.x + 10f, progressRect.y + 8f, progressRect.width - 20f, 40f), timing, progressStyle);
                }
                return;
            }
            var rect = new Rect(18f, 132f, 380f, 250f);
            GUI.Box(rect, GUIContent.none);
            var title = new GUIStyle(GUI.skin.label) { font = panelFont, fontSize = 18, fontStyle = FontStyle.Bold };
            var body = new GUIStyle(GUI.skin.label) { font = panelFont, fontSize = 14, wordWrap = true };
            GUI.Label(new Rect(rect.x + 12f, rect.y + 10f, rect.width - 24f, 26f), "建造预览", title);
            if (demolitionMode)
            {
                GUI.Label(new Rect(rect.x + 12f, rect.y + 42f, rect.width - 24f, 28f), "当前模式：拆除模块", body);
                GUI.Label(new Rect(rect.x + 12f, rect.y + 72f, rect.width - 24f, 42f),
                    removalTarget == null ? "指向目标模块后按 E 确认" : "目标：" + DisplayName(removalTarget.Kind) + " · 返还材料 80%", body);
            }
            else
            {
                var marker = CurrentMarker;
                if (marker == null)
                {
                    GUI.Label(new Rect(rect.x + 12f, rect.y + 42f, rect.width - 24f, 28f), "当前建筑：未加载", body);
                }
                else
                {
                    var costs = BuildCosts(marker.Kind);
                    var materialLine = string.Join("  ", costs.Select(cost =>
                        AquaPlayerText.ItemName(cost.itemId) + " " + manager.Inventory.Count(cost.itemId) + "/" + cost.quantity));
                    GUI.Label(new Rect(rect.x + 12f, rect.y + 42f, rect.width - 24f, 28f),
                        "当前建筑：" + DisplayName(marker.Kind) + " · 朝向 " + (rotationQuarterTurns * 90) + "°", body);
                    GUI.Label(new Rect(rect.x + 12f, rect.y + 72f, rect.width - 24f, 58f), "所需材料：" + materialLine, body);
                }
            }
            GUI.Label(new Rect(rect.x + 12f, rect.y + 132f, rect.width - 24f, 28f), demolitionMode ? "拆除无需施工等待" : BuildTimingHint, body);
            GUI.Label(new Rect(rect.x + 12f, rect.y + 160f, rect.width - 24f, 28f),
                "预览状态：" + (previewHasTarget ? (previewLegal ? "可建造" : "不可建造") : "未指向网格"), body);
            GUI.Label(new Rect(rect.x + 12f, rect.y + 192f, rect.width - 24f, 42f),
                "B 退出 · Q 切换建筑 · R 旋转 · E 确认 · X 拆除", body);
        }

        private bool CanFitRefund(S3PlacedModuleRecord record)
        {
            if (manager?.Inventory == null) return false;
            var refunds = record.ConstructionInputs.Select(x => new S1Amount
            {
                itemId = x.itemId,
                quantity = Mathf.FloorToInt(x.quantity * 0.8f)
            }).Where(x => x.quantity > 0).ToArray();
            return manager.Inventory.CanExchange(null, refunds);
        }

        private Vector3 GetLocalPosition(S3ModuleMarker marker, Vector2Int cell, int rotation)
        {
            if (marker.Specification.Layer == S3ModuleLayer.Edge)
            {
                S3GridCoordinates.TryGetWallEdgeCenterLocal(cell, marker.WallEdge, rotation, out var wallCenter, out _);
                return wallCenter;
            }
            S3GridCoordinates.TryGetFootprintCenterLocal(cell, marker.Specification.Footprint, rotation, out var center);
            return center;
        }

        private static S3WallEdge GetRotatedWallEdge(S3WallEdge edge, int rotation)
        {
            return (S3WallEdge)(((int)edge + rotation) & 3);
        }

        private void NormalizeModuleSelection()
        {
            if (selectedModule == null) return;
            if (construction == null || construction.FindById(selectedModule.Id) != selectedModule || selectedModule.View == null)
            {
                selectedModule = null;
                selectionMenuOpen = false;
                movingModule = false;
                draggingModule = false;
                moveAwaitingConfirmation = false;
                S1GameManager.UnregisterPanelCloser(CloseModuleMenu);
                S1GameManager.UnregisterPanelCloser(CloseModuleMove);
                preview?.Hide();
                if (player != null) player.InputSuppressed = false;
            }
        }

        /// <summary>
        /// Fully dismisses any module edit state (menu, in-progress move, highlight) and stops the
        /// base from reporting <see cref="BlocksWorldActions"/>, so a lingering selection can never keep
        /// the player's world input (WASD / salvage / interact) suppressed. Safe to call at any time.
        /// </summary>
        private void ClearModuleSelection(string status = null)
        {
            if (movingModule) CancelModuleMove();
            if (selectionMenuOpen)
            {
                selectionMenuOpen = false;
                S1GameManager.UnregisterPanelCloser(CloseModuleMenu);
            }
            selectedModule = null;
            if (!string.IsNullOrEmpty(status)) SetStatus(status);
        }

        private S3WallEdge NearestWallEdge(Vector2Int cell)
        {
            var ray = CreateAimRay();
            var plane = new Plane(raftRoot.up, raftRoot.TransformPoint(new Vector3(0f, S3GridCoordinates.DeckHeight, 0f)));
            var local = ray.HasValue && plane.Raycast(ray.Value, out var distance)
                ? raftRoot.InverseTransformPoint(ray.Value.GetPoint(distance))
                : raftRoot.InverseTransformPoint(player != null ? player.Position : raftRoot.position);
            var center = S3GridCoordinates.CellCenterLocal(cell);
            var delta = local - center;
            return Mathf.Abs(delta.x) > Mathf.Abs(delta.z)
                ? (delta.x >= 0f ? S3WallEdge.East : S3WallEdge.West)
                : (delta.z >= 0f ? S3WallEdge.North : S3WallEdge.South);
        }

        private IEnumerable<GameObject> ValidPrefabs()
        {
            return (modulePrefabs ?? Array.Empty<GameObject>()).Where(x => x != null && x.GetComponent<S3ModuleMarker>() != null);
        }

        private void SetStatus(string message)
        {
            if (manager != null && !string.IsNullOrWhiteSpace(message)) manager.SetCombatStatus(message);
        }

        private static string DisplayName(S3ModuleKind kind)
        {
            return kind switch
            {
                S3ModuleKind.DeckPanel => "甲板",
                S3ModuleKind.WallSegment => "墙段",
                S3ModuleKind.Storage => "储物箱",
                S3ModuleKind.Purifier => "净水器",
                S3ModuleKind.Campfire => "火堆",
                S3ModuleKind.Workbench => "工作台",
                S3ModuleKind.Lighting => "照明",
                S3ModuleKind.RepairPoint => "维修点",
                _ => "模块"
            };
        }

        private void OnDestroy()
        {
            S1GameManager.UnregisterPanelCloser(CloseModuleMenu);
            S1GameManager.UnregisterPanelCloser(CloseModuleMove);
            S1GameManager.UnregisterPanelCloser(CloseBuildLayer);
            S1GameManager.UnregisterPanelCloser(CloseBaseLayer);
            S1GameManager.UnregisterPanelCloser(CloseSteeringLayer);
            S1GameManager.UnregisterPointerBlocker(modulePointerBlock);
            modulePointerGateInstalled = false;
            CancelRestore();
            Aqua.Presentation.AquaCjkFont.Release(panelFont);
            foreach (var view in npcViews.Values) if (view != null) Destroy(view);
            preview?.Hide();
            if (player != null) player.InputSuppressed = false;
            if (manager != null && ReferenceEquals(manager.BaseExtension, this)) manager.BaseExtension = null;
        }
    }
}
