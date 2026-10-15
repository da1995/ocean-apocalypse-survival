using System;
using System.Linq;
using Aqua.S1;
using Aqua.S3;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aqua.S5
{
    /// <summary>Attaches the S5 base loop to the existing S1 atomic save transaction.</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(240)]
    public sealed class S5BaseRuntimeBridge : MonoBehaviour, IS1SaveParticipant
    {
        private S1GameManager manager;
        private S3BuildController ship;
        private S5EconomyDatabase database;
        private S5BaseRuntime runtime;
        private S5BaseState prepared;
        private S3ConstructionRuntime boundConstruction;
        private bool registered;
        public S5BaseRuntime Runtime => runtime;
        public bool IsReadyToSave => manager != null && runtime != null;
        public static S5BaseRuntimeBridge Current { get; private set; }
        public event Action<S3PlacedModuleRecord> CookingRequested;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void RegisterValidator()
        {
            S1SaveService.OptionalStateValidator = ValidateSave;
            SceneManager.sceneLoaded -= Install;
            SceneManager.sceneLoaded += Install;
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void EditorValidator() => RegisterValidator();
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallAfterLoad() => Install(SceneManager.GetActiveScene(), LoadSceneMode.Single);

        private static void Install(Scene scene, LoadSceneMode mode)
        {
            if (S1StageOptions.OnlyS1 || scene.name != "S1Gameplay" || FindFirstObjectByType<S5BaseRuntimeBridge>() != null) return;
            var host = GameObject.Find("S1_GameManager") ?? GameObject.Find("S3_Root");
            if (host != null) host.AddComponent<S5BaseRuntimeBridge>();
        }

        private void Awake()
        {
            if (Current != null && Current != this) { Destroy(this); return; }
            Current = this;
            database = LoadDatabase();
            manager = FindFirstObjectByType<S1GameManager>();
            ship = FindFirstObjectByType<S3BuildController>();
            Register();
        }

        private void Start()
        {
            manager ??= FindFirstObjectByType<S1GameManager>();
            ship ??= FindFirstObjectByType<S3BuildController>();
            if (manager == null || database == null) return;
            Register();
            if (runtime == null) ReceiveSession(null);
            if (ship != null) ship.CampfireInteracted += OnCampfire;
        }

        private void Update()
        {
            if (runtime == null || manager == null || !manager.CanAct) return;
            BindConstruction();
            runtime.Tick(manager.GameSeconds, CookingOperational());
        }

        private void Register()
        {
            if (registered) return;
            S1GameManager.RegisterSaveParticipant(this);
            registered = true;
        }

        public void ReceiveSession(S1SaveData data)
        {
            if (database == null || manager == null) return;
            runtime = data == null || string.IsNullOrWhiteSpace(data.s5BasePayload)
                ? new S5BaseRuntime(database, data?.gameSeconds ?? manager.GameSeconds)
                : RestorePayload(data.s5BasePayload, data.gameSeconds);
            BindConstruction();
        }

        public void ExtendSave(S1SaveData data)
        {
            if (!IsReadyToSave) throw new InvalidOperationException("S5_SAVE_NOT_READY");
            runtime.Tick(data.gameSeconds, CookingOperational());
            data.s5BasePayload = JsonUtility.ToJson(runtime.Capture());
        }

        public Action PrepareRestore(S1SaveData data)
        {
            if (database == null) throw new InvalidOperationException("S5_CONFIG_MISSING");
            var candidate = data == null || string.IsNullOrWhiteSpace(data.s5BasePayload)
                ? new S5BaseRuntime(database, data?.gameSeconds ?? 0)
                : RestorePayload(data.s5BasePayload, data.gameSeconds);
            prepared = candidate.Capture();
            var token = prepared;
            var committed = false;
            return () =>
            {
                if (committed) return;
                if (!ReferenceEquals(prepared, token)) throw new InvalidOperationException("S5_RESTORE_CANCELLED");
                committed = true;
                runtime = candidate;
                prepared = null;
                BindConstruction();
            };
        }

        public void CancelPreparedRestore() => prepared = null;

        private bool CanManage(out string error)
        {
            error = null;
            if (runtime == null || manager == null || ship == null || !ship.IsInitialized || !manager.CanAct || ship.IsSteering ||
                ship.IsBuildMode || manager.InventoryPanelOpen || !manager.IsAtBase)
            { error = "请返回木筏，停止驾驶并关闭背包后操作"; return false; }
            return true;
        }
        public bool BuildPlot(Vector2Int cell, out string error)
        {
            if (!CanManage(out error)) return false;
            if (!IsSupported(ship.Construction, cell) || runtime.State.plots.Any(p => p.cell == cell))
            { error = "种植箱需要一格已完工空甲板"; return false; }
            if (S3GridCoordinates.TryLocalToCell(ship.RaftRoot.InverseTransformPoint(manager.Player.Position), out var playerCell) && playerCell == cell)
            { error = "玩家正位于该格，请移开后建造"; return false; }
            return runtime.BuildPlot(cell, manager.Inventory, out error);
        }
        public bool UpgradePlot(int index, out string error) { return CanManage(out error) && runtime.UpgradePlot(index, manager.Inventory, out error); }
        public bool RecyclePlot(int index, out string error) { return CanManage(out error) && runtime.RecyclePlot(index, manager.Inventory, out error); }
        public bool Plant(int index, string cropId, out string error) { return CanManage(out error) && runtime.Plant(index, cropId, manager.Inventory, out error); }
        public bool Care(int index, string task, out string error) { return CanManage(out error) && runtime.Care(index, task, out error); }
        public bool Harvest(int index, out string error) { return CanManage(out error) && runtime.Harvest(index, manager.Inventory, out error); }
        public bool RetainSeed(string cropId, out string error) { return CanManage(out error) && runtime.RetainSeed(cropId, manager.Inventory, out error); }
        public bool StartCooking(string recipeId, string moduleId, out string error)
        {
            if (!CanManage(out error)) return false;
            var module = ship.Construction.FindById(moduleId);
            if (!NearFire(module)) { error = "请靠近已完工、可用的火堆"; return false; }
            return runtime.StartCooking(recipeId, moduleId, manager.Inventory, out error);
        }
        public bool ClaimCooking(out string error)
        {
            if (!CanManage(out error)) return false;
            if (!NearFire(ship.Construction.FindById(runtime.State.cooking?.moduleId))) { error = "请靠近烹饪任务所在火堆领取"; return false; }
            return runtime.ClaimCooking(manager.Inventory, out error);
        }
        public bool CancelCooking(out string error) { return CanManage(out error) && runtime.CancelCooking(manager.Inventory, out error); }
        public bool Trade(string itemId, int quantity, bool buy, out string error)
        { return CanManage(out error) && runtime.Trade(itemId, quantity, buy, manager.Inventory, out error); }
        public bool DrawLucky(out string error, out S5LuckyReward reward, out bool jackpot)
        {
            reward = null; jackpot = false;
            return CanManage(out error) && runtime.DrawLucky(manager.Inventory, out error, out reward, out jackpot);
        }
        public bool PurchaseVip(string tierId, out string error)
        { return CanManage(out error) && runtime.PurchaseVip(tierId, out error); }

        public Vector3 PlotPosition(S5PlotState p) => ship.RaftRoot.TransformPoint(S3GridCoordinates.CellCenterLocal(p.cell));
        public static bool IsSupported(S3ConstructionRuntime construction, Vector2Int cell) => S3GridCoordinates.IsValidCell(cell) &&
            construction.Modules.Any(m => m.Layer == S3ModuleLayer.Deck && m.IsComplete && m.OccupiedCells().Contains(cell)) && construction.FindFacilityAtCell(cell) == null;
        private bool NearFire(S3PlacedModuleRecord module) => module != null && module.Kind == S3ModuleKind.Campfire && module.IsOperational &&
            Vector3.Distance(manager.Player.Position, module.View != null ? module.View.transform.position :
                ship.RaftRoot.TransformPoint(S3GridCoordinates.CellCenterLocal(module.AnchorCell))) <= 3f;
        private bool CookingOperational() => runtime?.State.cooking != null && ship?.Construction.FindById(runtime.State.cooking.moduleId)?.IsOperational == true;
        private void OnCampfire(S3PlacedModuleRecord module) => CookingRequested?.Invoke(module);
        private void BindConstruction()
        {
            if (ship?.Construction == null || boundConstruction == ship.Construction) return;
            if (boundConstruction != null) { boundConstruction.ExternalCellReserved = null; boundConstruction.ExternalModuleBusy = null; }
            boundConstruction = ship.Construction;
            boundConstruction.ExternalCellReserved = cell => runtime?.State.plots.Any(p => p.cell == cell) == true;
            boundConstruction.ExternalModuleBusy = module => runtime?.State.cooking?.moduleId == module.Id;
        }
        private S5BaseRuntime RestorePayload(string payload, double rootSeconds)
        {
            var state = JsonUtility.FromJson<S5BaseState>(payload);
            var error = S5BaseRuntime.Validate(database, state, rootSeconds);
            if (error != null) throw new InvalidOperationException(error);
            return new S5BaseRuntime(database, rootSeconds, state);
        }
        private static string ValidateSave(S1SaveData data)
        {
            if (data == null || string.IsNullOrWhiteSpace(data.s5BasePayload)) return null;
            var asset = Resources.Load<TextAsset>("S5Economy");
            if (asset == null) return "save.s5.config";
            try
            {
                var db = JsonUtility.FromJson<S5EconomyDatabase>(asset.text);
                var state = JsonUtility.FromJson<S5BaseState>(data.s5BasePayload);
                var error = S5BaseRuntime.Validate(db, state, data.gameSeconds);
                if (error != null) return error;
                if (data.baseWorld == null || data.schemaVersion != S1SaveService.BaseSchemaVersion) return "save.s5.base";
                foreach (var plot in state.plots)
                    if (!S3GridCoordinates.IsValidCell(plot.cell) || !data.baseWorld.modules.Any(m => m.kind == 0 && m.complete &&
                        S3SaveCodec.ToRecord(m).OccupiedCells().Contains(plot.cell)) || data.baseWorld.modules.Any(m =>
                        S3ModuleCatalog.GetSpecification((S3ModuleKind)m.kind).Layer == S3ModuleLayer.Facility && S3SaveCodec.ToRecord(m).OccupiedCells().Contains(plot.cell)))
                        return "save.s5.support";
                if (state.cooking != null && !S5BaseRuntime.EmptyCooking(state.cooking) && !data.baseWorld.modules.Any(m => m.id == state.cooking.moduleId && m.kind == (int)S3ModuleKind.Campfire && m.complete))
                    return "save.s5.fire";
                return null;
            }
            catch (Exception ex) { return "save.s5.payload:" + ex.GetType().Name; }
        }
        private static S5EconomyDatabase LoadDatabase()
        {
            var asset = Resources.Load<TextAsset>("S5Economy");
            return asset == null ? null : JsonUtility.FromJson<S5EconomyDatabase>(asset.text);
        }
        private void OnDestroy()
        {
            if (registered) S1GameManager.UnregisterSaveParticipant(this);
            if (ship != null) ship.CampfireInteracted -= OnCampfire;
            if (boundConstruction != null) { boundConstruction.ExternalCellReserved = null; boundConstruction.ExternalModuleBusy = null; }
            if (Current == this) Current = null;
        }
    }
}
