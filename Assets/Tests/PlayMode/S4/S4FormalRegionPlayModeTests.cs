#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Aqua.Core;
using Aqua.Input;
using Aqua.Player;
using Aqua.S1;
using Aqua.S3;
using Aqua.S4;
using Aqua.SceneFlow;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S4
{
    /// <summary>
    /// Formal-controller regression: exercises the real S3 hull, the public S4
    /// entry/exit path, the equipment gates, and the S1 save transaction.
    /// This is engine evidence, not a substitute for target-PC human/perf sign-off.
    /// </summary>
    public sealed partial class S4FormalRegionPlayModeTests : InputTestFixture
    {
        private Keyboard keyboard;
        private Mouse mouse;
        private S1GameManager manager;
        private S3BuildController s3;
        private S4RegionExpeditionController s4;
        private S1SaveService saves;
        private string savePath;

        // Unity coroutine setup must create the input runtime before loading scenes.
        // NUnit otherwise resets the action state after these scene-bound maps exist.
        public override void Setup() { }

        [UnitySetUp]
        public IEnumerator LoadFormalGameplay()
        {
            base.Setup();
            Time.timeScale = 1f;
            foreach (var bootstrap in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None)) Object.Destroy(bootstrap.gameObject);
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None)) Object.Destroy(input.gameObject);
            yield return null;

            savePath = Path.Combine(Path.GetTempPath(), "aqua-s4-formal-" + Guid.NewGuid().ToString("N") + ".json");
            saves = new S1SaveService(savePath);
            SceneManager.sceneLoaded += BindIsolatedSaveService;
            keyboard = InputSystem.AddDevice<Keyboard>();
            S1Session.PrepareNewGame();
            yield return SceneManager.LoadSceneAsync("Boot");
            yield return Until(() => SceneManager.GetActiveScene().name == "Title" &&
                S0WorldState.Current == GameStateId.Title && S0Bootstrap.Instance != null &&
                !S0Bootstrap.Instance.IsLoading && S0InputService.Instance != null && S0InputService.Instance.IsReady,
                "Boot -> Title");
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            S0Bootstrap.Instance.LoadScene("S1Gameplay");
            yield return Until(() => SceneManager.GetActiveScene().name == "S1Gameplay" &&
                S0WorldState.Current == GameStateId.Gameplay &&
                Object.FindFirstObjectByType<S1GameManager>()?.Player != null,
                "Title -> S1Gameplay");

            manager = Object.FindFirstObjectByType<S1GameManager>();
            s3 = Object.FindFirstObjectByType<S3BuildController>();
            yield return Until(() => s3 != null && s3.IsInitialized, "S3 initialization");
            // Batch-mode test runs never receive window focus; without this the
            // input service drops every injected key, which is what the earlier
            // audit probes ran into. Player builds are unaffected.
            S0InputService.SetForceFocusedForTest(true);
            s4 = Object.FindFirstObjectByType<S4RegionExpeditionController>();
            yield return Until(() => s4 != null && s4.Map != null && ReferenceEquals(S1GameManager.SaveParticipant, s4),
                "S4 formal controller binding");
            Assert.That(manager.Player.SetSpawnState(s3.RaftRoot.TransformPoint(S3GridCoordinates.CellCenterLocal(new Vector2Int(0, 0))), Vector3.forward), Is.True);
            yield return null;
            yield return EnsureSteeringDeck();
            manager.Inventory.Clear();
            PreparePersistentEquipment("hook");
            RemoveEquipment("basic_tool");
            RemoveEquipment("raincoat");
        }

        [UnityTest]
        public IEnumerator FormalControllerEnforcesGatesAndCompletesAllRegionEntryExitRoutes()
        {
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            RemoveEquipment("hook");
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.False);
            Assert.That(error, Is.EqualTo("S4_GATE_MISSING_HOOK"));
            PreparePersistentEquipment("hook");
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out error), Is.True, error);
            Assert.That(s4.InExpedition, Is.True);
            Assert.That(s4.ActiveRegionId, Is.EqualTo(S4RegionIds.Shallows));
            Assert.That(s4.TideSession, Is.Not.Null);
            Assert.That(s4.GetRegionState(S4RegionIds.Shallows), Is.EqualTo(S4RegionState.Active));
            Assert.That(s4.Map.GetState(S4PoiIds.ShallowsSalvage).Discovered, Is.True);
            ExitAtMarker();
            AssertRouteUnloaded(S4RegionIds.Shallows);

            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Mangrove));
            Assert.That(s4.EnterRegion(S4RegionIds.Mangrove, out error), Is.False);
            Assert.That(error, Is.EqualTo("S4_GATE_MISSING_RAINCOAT"));
            PreparePersistentEquipment("raincoat");
            Assert.That(s4.EnterRegion(S4RegionIds.Mangrove, out error), Is.True, error);
            Assert.That(s4.GetRegionState(S4RegionIds.Mangrove), Is.EqualTo(S4RegionState.Active));
            ExitAtMarker();
            AssertRouteUnloaded(S4RegionIds.Mangrove);

            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.GarbageCurrent));
            RemoveEquipment("basic_tool");
            Assert.That(s4.EnterRegion(S4RegionIds.GarbageCurrent, out error), Is.False);
            Assert.That(error, Is.EqualTo("S4_GATE_MISSING_BASIC_TOOL"));
            PreparePersistentEquipment("basic_tool");
            Assert.That(s4.EnterRegion(S4RegionIds.GarbageCurrent, out error), Is.True, error);
            Assert.That(s4.GetRegionState(S4RegionIds.GarbageCurrent), Is.EqualTo(S4RegionState.Active));
            ExitAtMarker();
            AssertRouteUnloaded(S4RegionIds.GarbageCurrent);

            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.SkylineRuins));
            RemoveEquipment("raincoat");
            Assert.That(s4.EnterRegion(S4RegionIds.SkylineRuins, out error), Is.False);
            Assert.That(error, Is.EqualTo("S4_GATE_MISSING_RAINCOAT"));
            PreparePersistentEquipment("raincoat");
            RemoveEquipment("basic_tool");
            Assert.That(s4.EnterRegion(S4RegionIds.SkylineRuins, out error), Is.False);
            Assert.That(error, Is.EqualTo("S4_GATE_MISSING_BASIC_TOOL"));
            PreparePersistentEquipment("basic_tool");
            Assert.That(s4.EnterRegion(S4RegionIds.SkylineRuins, out error), Is.True, error);
            Assert.That(s4.GetRegionState(S4RegionIds.SkylineRuins), Is.EqualTo(S4RegionState.Active));
            ExitAtMarker();
            AssertRouteUnloaded(S4RegionIds.SkylineRuins);
            yield return null;
        }

        [UnityTest]
        public IEnumerator LiveS3SpatialAdapterRejectsWorldBoundaryAndReefCollision()
        {
            PreparePersistentEquipment("hook");
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);

            var raft = s3.RaftRoot;
            var hullBounds = GetHullBounds(raft);
            var playerOffset = manager.Player.Position - raft.position;
            var boundsOffset = hullBounds.center - raft.position;
            var easternLimit = AquaOceanWorld.MaxX - hullBounds.extents.x - 0.02f;
            raft.position = new Vector3(easternLimit - boundsOffset.x, raft.position.y, -boundsOffset.z);
            Assert.That(manager.Player.SetSpawnState(raft.position + playerOffset, Vector3.forward), Is.True);
            Physics.SyncTransforms();
            Assert.That(s3.HullSpatialAdapter.TryValidateMove(raft.position, Vector3.right * 0.25f, raft,
                manager.Player, out var boundaryReason), Is.False, "The full hull must stop at the finite region boundary.");
            StringAssert.Contains("世界边界", boundaryReason);

            var reef = GameObject.Find("S4_FORMAL_REGION_" + s4.ActiveRegionId).transform.Find("S4_REGION_COLLISION_REEF").gameObject;
            Assert.That(reef, Is.Not.Null);
            var reefBounds = reef.GetComponent<Collider>().bounds;
            hullBounds = GetHullBounds(raft);
            boundsOffset = hullBounds.center - raft.position;
            var startZ = reefBounds.max.z + hullBounds.extents.z + 0.08f;
            var southernLimit = -12f + hullBounds.extents.z;
            var northernLimit = 12f - hullBounds.extents.z;
            Assert.That(startZ, Is.InRange(southernLimit, northernLimit),
                "The reef must leave a valid hull-sized lane for a collision approach.");
            raft.position = new Vector3(reefBounds.center.x - boundsOffset.x, raft.position.y, startZ - boundsOffset.z);
            Assert.That(manager.Player.SetSpawnState(raft.position + playerOffset, Vector3.forward), Is.True);
            Physics.SyncTransforms();
            // Include the initial 0.08 m gap and the collision skin. The old
            // 0.1 m sweep only hit a marker's deferred-destruction collider.
            Assert.That(Physics.BoxCastAll(GetHullBounds(raft).center, GetHullBounds(raft).extents * 0.98f,
                Vector3.back, Quaternion.identity, 0.26f, ~0, QueryTriggerInteraction.Ignore)
                .Any(hit => hit.collider == reef.GetComponent<Collider>()), Is.True,
                "The approach must intersect the reef itself, not a temporary water or marker collider.");
            Assert.That(s3.HullSpatialAdapter.TryValidateMove(raft.position, Vector3.back * 0.25f, raft,
                manager.Player, out var obstacleReason), Is.False, "The reef collider must stop the real S3 hull.");
            StringAssert.Contains("船体空间受阻", obstacleReason);
            yield return null;
        }

        [UnityTest]
        public IEnumerator InvalidS4PayloadRejectsTheWholePlayerRestoreWithoutChangingTheLiveSessionOrSlot()
        {
            PreparePersistentEquipment("hook");
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);
            Assert.That(s3.Hull.TryApplyDamage(11f), Is.True);
            manager.SetGameSecondsForTest(91.25);
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Code + ":" + saved.Message);

            var bytesBefore = File.ReadAllBytes(savePath);
            var inventoryBefore = manager.Inventory.ToEntries().OrderBy(entry => entry.itemId)
                .Select(entry => entry.itemId + ":" + entry.quantity).ToArray();
            var playerBefore = manager.Player.Position;
            var hullBefore = s3.RaftRoot.position;
            var hullRuntime = s3.Hull;
            var hullHealthBefore = hullRuntime.Health;
            var gameSecondsBefore = manager.GameSeconds;
            var corrupt = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(saved.Data));
            var payload = JsonUtility.FromJson<S4ExpeditionSavePayload>(corrupt.s4ExpeditionPayload);
            payload.activeRegionId = "s4.unknown_region";
            corrupt.s4ExpeditionPayload = JsonUtility.ToJson(payload);

            typeof(S1GameManager).GetMethod("Restore", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(manager, new object[] { corrupt });

            Assert.That(manager.Player.Position, Is.EqualTo(playerBefore));
            Assert.That(manager.GameSeconds, Is.EqualTo(gameSecondsBefore));
            CollectionAssert.AreEqual(inventoryBefore, manager.Inventory.ToEntries().OrderBy(entry => entry.itemId)
                .Select(entry => entry.itemId + ":" + entry.quantity).ToArray());
            Assert.That(s3.Hull, Is.SameAs(hullRuntime));
            Assert.That(s3.Hull.Health, Is.EqualTo(hullHealthBefore).Within(0.001f));
            Assert.That(s3.RaftRoot.position, Is.EqualTo(hullBefore));
            Assert.That(s4.InExpedition, Is.True);
            Assert.That(s4.ActiveRegionId, Is.EqualTo(S4RegionIds.Shallows));
            CollectionAssert.AreEqual(bytesBefore, File.ReadAllBytes(savePath));
            Assert.That(manager.Save().Succeeded, Is.False, "A rejected transaction must protect the current slot from autosave.");
            CollectionAssert.AreEqual(bytesBefore, File.ReadAllBytes(savePath));
            yield return null;
        }

        [UnityTest]
        public IEnumerator FormalControllerSaveReloadRebindsActiveRegionAndPreservesPairedHullState()
        {
            PreparePersistentEquipment("hook");
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);
            var entry = GameObject.Find("S4_REGION_ENTRY");
            Assert.That(entry, Is.Not.Null);
            Assert.That(manager.Player.SetSpawnState(entry.transform.position + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(s3.Hull.TryApplyDamage(17f), Is.True);
            Assert.That(s4.SelectRoute("s4.shallows.route_barge_hold", out error), Is.True, error);
            manager.SetGameSecondsForTest(123.5);
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Code + ":" + saved.Message);
            Assert.That(saved.Data.s4ExpeditionPayload, Does.Contain(S4RegionIds.Shallows));
            var beforePayload = JsonUtility.FromJson<S4ExpeditionSavePayload>(saved.Data.s4ExpeditionPayload);
            var beforeHealth = s3.Hull.Health;
            var beforeHullPosition = s3.RaftRoot.position;
            var beforePlayerPosition = manager.Player.Position;

            S1Session.PrepareContinue(saved.Data);
            yield return SceneManager.LoadSceneAsync("S1Gameplay");
            yield return Until(() => SceneManager.GetActiveScene().name == "S1Gameplay" &&
                Object.FindFirstObjectByType<S1GameManager>() != null &&
                Object.FindFirstObjectByType<S3BuildController>()?.IsInitialized == true,
                "S1Gameplay reload");
            manager = Object.FindFirstObjectByType<S1GameManager>();
            s3 = Object.FindFirstObjectByType<S3BuildController>();
            s4 = Object.FindFirstObjectByType<S4RegionExpeditionController>();
            yield return Until(() => s4 != null && ReferenceEquals(S1GameManager.SaveParticipant, s4) && s4.InExpedition,
                "S4 automatic restore binding");

            Assert.That(s4.ActiveRegionId, Is.EqualTo(S4RegionIds.Shallows));
            Assert.That(s4.ActiveRouteId, Is.EqualTo("s4.shallows.route_barge_hold"));
            Assert.That(s4.TideSession, Is.Not.Null);
            Assert.That(s4.GetRegionState(S4RegionIds.Shallows), Is.EqualTo(S4RegionState.Active));
            Assert.That(s3.IsSteering, Is.True);
            Assert.That(s3.Hull.Health, Is.EqualTo(beforeHealth).Within(0.001f));
            Assert.That(Vector3.Distance(s3.RaftRoot.position, beforeHullPosition), Is.LessThan(0.001f));
            Assert.That(Vector3.Distance(manager.Player.Position, beforePlayerPosition), Is.LessThan(0.001f));
            Assert.That(s4.Map.GetState(S4PoiIds.ShallowsSalvage).Discovered, Is.True);
            Assert.That(s4.TideSession.Capture().ship.hull.health, Is.EqualTo(beforePayload.hullTide.ship.hull.health).Within(0.001f));
            Assert.That(manager.Save().Succeeded, Is.True, manager.Status);
            yield return null;
        }

        private IEnumerator EnsureSteeringDeck()
        {
            Assert.That(manager.FillResourcesForTest(), Is.True);
            if (!s3.CampfireCompleted)
            {
                Assert.That(s3.TryBuildLegacyCampfire(out var error), Is.True, error);
                var campfireDuration = S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.Campfire).productionSeconds;
                manager.AdvanceGameTimeForTest(campfireDuration + 0.1f);
            }
            if (!s3.Construction.Modules.Any(module => module.Layer == S3ModuleLayer.Deck && !module.IsCore && module.IsComplete))
            {
                var cell = new Vector2Int(0, 4);
                Assert.That(s3.TryBuildDeckForTest(cell, out var error), Is.True, error);
                var duration = S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.DeckPanel).productionSeconds;
                manager.AdvanceGameTimeForTest(duration + 0.1f);
                yield return Until(() => s3.Construction.Modules.Any(module => module.Kind == S3ModuleKind.DeckPanel &&
                    !module.IsCore && module.AnchorCell == cell && module.IsComplete), "extension deck complete");
            }
            Assert.That(s3.Construction.Modules.Any(module => module.Layer == S3ModuleLayer.Deck && !module.IsCore && module.IsComplete), Is.True);
        }

        private void PlaceAtPortal(Vector3 portal)
        {
            Assert.That(s3.SetSteering(false), Is.True, manager.Status);
            s3.RaftRoot.position = portal;
            Assert.That(manager.Player.SetSpawnState(portal + S3GridCoordinates.CellCenterLocal(new Vector2Int(0, 0)), Vector3.forward), Is.True);
            Physics.SyncTransforms();
        }

        private void ExitAtMarker()
        {
            var marker = GameObject.Find("S4_FORMAL_REGION_" + s4.ActiveRegionId).transform.Find("S4_REGION_EXIT").gameObject;
            Assert.That(marker, Is.Not.Null);
            Assert.That(manager.Player.SetSpawnState(marker.transform.position + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(s4.ExitRegion(out var error), Is.True, error);
        }

        private void AssertRouteUnloaded(string regionId)
        {
            Assert.That(s4.InExpedition, Is.False);
            Assert.That(s4.ActiveRegionId, Is.Null);
            Assert.That(s4.GetRegionState(regionId), Is.EqualTo(S4RegionState.Unloaded));
            Assert.That(s3.IsSteering, Is.True);
        }

        private void PreparePersistentEquipment(string id)
        {
            if (manager.Inventory.Count(id) > 0) return;
            Assert.That(manager.Inventory.TryAdd(id, 1, out var error), Is.True, id + ":" + error);
        }

        private void RemoveEquipment(string id)
        {
            while (manager.Inventory.Count(id) > 0)
                Assert.That(manager.Inventory.TryRemove(id, 1, out var error), Is.True, id + ":" + error);
        }

        private void BindIsolatedSaveService(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "S1Gameplay") return;
            var owner = Object.FindFirstObjectByType<S1GameManager>();
            owner.Configure(null, owner.Player, Object.FindFirstObjectByType<S1HudController>(),
                GameObject.Find("S1_Raft").transform, GameObject.Find("S1_Facilities").transform,
                GameObject.Find("S1_Enemies").transform, saves);
        }

        private void Aim(Vector3 world)
        {
            var screen = Camera.main.WorldToScreenPoint(world);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(screen.x, screen.y) });
        }

        private static Bounds GetHullBounds(Transform root)
        {
            var renderers = root.GetComponentsInChildren<Collider>().Where(c => c.enabled && !c.isTrigger).ToArray();
            Assert.That(renderers.Length, Is.GreaterThan(0), "The real S3 hull must expose spatial render bounds.");
            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            bounds.extents = new Vector3(Mathf.Max(0.6f, bounds.extents.x), Mathf.Max(0.3f, bounds.extents.y), Mathf.Max(0.6f, bounds.extents.z));
            return bounds;
        }

        private IEnumerator ClickWorld(Vector3 world)
        {
            Aim(world); yield return null; yield return null;
            var screen = Camera.main.WorldToScreenPoint(world);
            var position = new Vector2(screen.x, screen.y);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(MouseButton.Left));
            yield return null; yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
            yield return null; yield return null;
        }

        private IEnumerator Tap(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return null;
        }

        private static IEnumerator Until(Func<bool> predicate, string step)
        {
            var deadline = Time.realtimeSinceStartup + 20f;
            while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(predicate(), Is.True, step);
        }

        [UnityTearDown]
        public IEnumerator CleanUp()
        {
            S0InputService.SetForceFocusedForTest(false);
            SceneManager.sceneLoaded -= BindIsolatedSaveService;
            Time.timeScale = 1f;
            S1Session.PrepareNewGame();
            var gameplay = SceneManager.GetSceneByName("S1Gameplay");
            if (gameplay.IsValid() && gameplay.isLoaded)
            {
                var cleanup = SceneManager.CreateScene("S4FormalCleanup");
                SceneManager.SetActiveScene(cleanup);
                yield return SceneManager.UnloadSceneAsync(gameplay);
            }
            foreach (var bootstrap in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None)) Object.Destroy(bootstrap.gameObject);
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None)) Object.Destroy(input.gameObject);
            yield return null;
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
            if (File.Exists(savePath)) File.Delete(savePath);
            if (File.Exists(savePath + ".tmp")) File.Delete(savePath + ".tmp");
        }

        public override void TearDown()
        {
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None)) Object.DestroyImmediate(input.gameObject);
            if (keyboard != null && InputSystem.devices.Contains(keyboard)) InputSystem.RemoveDevice(keyboard);
            if (mouse != null && InputSystem.devices.Contains(mouse)) InputSystem.RemoveDevice(mouse);
            keyboard = null; mouse = null;
            base.TearDown();
        }
    }
}
#endif
