using System;
using System.Collections;
using System.IO;
using System.Linq;
using Aqua.Core;
using Aqua.Input;
using Aqua.Presentation;
using Aqua.S1;
using Aqua.S2;
using Aqua.S3;
using Aqua.S5;
using Aqua.SceneFlow;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using UnityEngine.SceneManagement;

namespace Aqua.Tests.S5
{
    public sealed class S5SceneRegressionTests : InputTestFixture
    {
        private S1GameManager manager;
        private S3BuildController ship;
        private S5BaseRuntimeBridge bridge;
        private AquaS5HudCanvas hud;
        private S1SaveService saves;
        private Keyboard keyboard;
        private Mouse mouse;
        private Func<bool> previousEncounter;

        private IEnumerator SetupScene()
        {
            Time.timeScale = 1;
            previousEncounter = S1GameManager.EncounterReadyOverride;
            S1GameManager.EncounterReadyOverride = () => false;
            foreach (var owner in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None)) Object.Destroy(owner.gameObject);
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None)) Object.Destroy(input.gameObject);
            yield return null;
            keyboard = InputSystem.AddDevice<Keyboard>(); mouse = InputSystem.AddDevice<Mouse>();
            S0InputService.SetForceFocusedForTest(true);
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../Evidence/S5_SceneSlots_20261011", Guid.NewGuid().ToString("N"), "slot.json"));
            saves = new S1SaveService(path);
            SceneManager.sceneLoaded += BindSlot;
            S1Session.PrepareNewGame();
            yield return SceneManager.LoadSceneAsync("Boot");
            yield return Until(() => SceneManager.GetActiveScene().name == "Title" && S0Bootstrap.Instance?.IsLoading == false && S0InputService.Instance?.IsReady == true);
            S0Bootstrap.Instance.LoadScene("S1Gameplay");
            yield return Until(Ready); FreezeClock();
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
            InputSystem.Update();
            keyboard = InputSystem.AddDevice<Keyboard>(); mouse = InputSystem.AddDevice<Mouse>();
            InputSystem.Update();
            yield return null;
            foreach (var enemy in Object.FindObjectsByType<S2Ambusher>(FindObjectsSortMode.None)) enemy.enabled = false;
        }
        private bool Ready()
        {
            manager = Object.FindFirstObjectByType<S1GameManager>(); ship = Object.FindFirstObjectByType<S3BuildController>();
            bridge = Object.FindFirstObjectByType<S5BaseRuntimeBridge>(); hud = Object.FindFirstObjectByType<AquaS5HudCanvas>();
            return manager?.CanAct == true && ship?.IsInitialized == true && bridge?.Runtime != null && hud != null;
        }
        private void BindSlot(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "S1Gameplay") return;
            var owner = Object.FindFirstObjectByType<S1GameManager>();
            owner.Configure(null, owner.Player, Object.FindFirstObjectByType<S1HudController>(), GameObject.Find("S1_Raft").transform,
                GameObject.Find("S1_Facilities").transform, GameObject.Find("S1_Enemies").transform, saves);
        }
        private void FreezeClock() => ((S1ClockRuntime)manager.Clock).SetInspectionRate(0);
        private void Add(string id, int count) => Assert.That(manager.Inventory.TryAdd(id, count, out var error), Is.True, id + ": " + error);
        private void BuildFire()
        {
            manager.Player.SetSpawnState(manager.PlayerBirthPosition, Vector3.forward);
            manager.Inventory.Clear();
            foreach (var amount in S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.Campfire).inputs) Add(amount.itemId, amount.quantity);
            Assert.That(ship.TryBuildLegacyCampfire(out var error), Is.True, error);
            // Advance production through the real manager; inspection clock is intentionally frozen.
            manager.AdvanceGameTimeForTest(9);
            Assert.That(ship.CampfireCompleted, Is.True);
        }
        private void PlotMaterials() { Add("wood", 16); Add("plastic", 8); Add("fiber", 4); Add("clean_water", 8); Add("seed_potato", 2); Add("crop_potato", 4); }

        [UnityTest]
        public IEnumerator GrowingPlotCookingMarketAndCrewSurviveWholeSceneReload()
        {
            yield return SetupScene();
            BuildFire(); PlotMaterials();
            var fire = ship.Construction.Modules.Single(m => m.Kind == S3ModuleKind.Campfire);
            var cell = ship.Construction.Modules.Where(m => m.Layer == S3ModuleLayer.Deck).SelectMany(m => m.OccupiedCells())
                .First(c => ship.Construction.FindFacilityAtCell(c) == null && c != new Vector2Int(0, 0));
            Assert.That(bridge.BuildPlot(cell, out var error), Is.True, error);
            manager.SetGameSecondsForTest(manager.GameSeconds + 9); yield return null;
            Assert.That(bridge.Plant(0, "potato", out error), Is.True, error);
            Assert.That(bridge.Care(0, "water", out error), Is.True, error);
            Assert.That(bridge.Trade("seed_carrot", 1, true, out error), Is.True, error);
            manager.Player.SetSpawnState(fire.View.transform.position + Vector3.back, Vector3.forward);
            Assert.That(bridge.StartCooking("s5_roast_potato", fire.Id, out error), Is.True, error);
            Assert.That(ship.Npcs.Recruit("cook", S3NpcRuntime.RescuePosition("cook")), Is.True);
            Assert.That(ship.Npcs.Recruit("cook", S3NpcRuntime.RescuePosition("cook")), Is.False);
            ship.Npcs.ToggleStation("cook");
            manager.Player.SetSpawnState(manager.PlayerBirthPosition, Vector3.forward);
            yield return null;
            var saved = manager.Save(); Assert.That(saved.Succeeded, Is.True, saved.Message);
            var expected = JsonUtility.FromJson<S5BaseState>(saved.Data.s5BasePayload);
            manager.ReturnToTitleWithoutSaving();
            yield return Until(() => SceneManager.GetActiveScene().name == "Title" && S0WorldState.Current == GameStateId.Title);
            Assert.That(S5BaseRuntimeBridge.Current, Is.Null);
            var loaded = saves.Load(); Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            S1Session.PrepareContinue(loaded.Data); S0Bootstrap.Instance.LoadScene("S1Gameplay");
            yield return Until(Ready); manager.SetPausedForTest(true);
            Assert.That(bridge.Runtime.Plot(0).cropId, Is.EqualTo("potato"));
            Assert.That(bridge.Runtime.Plot(0).watered, Is.True);
            Assert.That(bridge.Runtime.Plot(0).readyAt, Is.EqualTo(expected.plots[0].readyAt));
            Assert.That(bridge.Runtime.State.coins, Is.EqualTo(expected.coins));
            Assert.That(bridge.Runtime.State.purchasedToday, Is.EqualTo(1));
            Assert.That(bridge.Runtime.State.cooking.recipeId, Is.EqualTo(expected.cooking.recipeId));
            Assert.That(ship.Npcs.Crew.Count, Is.EqualTo(1)); Assert.That(ship.FoodRecoveryMultiplier, Is.EqualTo(1f));
            manager.SetPausedForTest(false); FreezeClock();
            var state = bridge.Runtime;
            var commit = bridge.PrepareRestore(loaded.Data); bridge.CancelPreparedRestore();
            Assert.Throws<InvalidOperationException>(() => commit());
            Assert.That(bridge.Runtime, Is.SameAs(state), "Cancelled candidate must never replace the live economy.");
        }

        [UnityTest]
        public IEnumerator ReservedDeckAndCookingFireCannotBeMovedOrRemovedAndBadPayloadIsRejected()
        {
            yield return SetupScene();
            BuildFire(); PlotMaterials();
            Assert.That(ship.TryBuildDeckForTest(new Vector2Int(0, 4), out var error), Is.True, error);
            manager.AdvanceGameTimeForTest(9); yield return null;
            Assert.That(bridge.BuildPlot(new Vector2Int(0, 4), out error), Is.True, error);
            var deck = ship.Construction.Modules.Single(m => m.AnchorCell == new Vector2Int(0, 4) && m.Layer == S3ModuleLayer.Deck);
            Assert.That(ship.Construction.ValidateRemoval(deck, Vector2Int.zero, false).Code, Is.EqualTo("S3_DECK_DEPENDENCY"));
            var occupied = ship.Construction.ValidatePlacement(S3ModuleKind.Storage, new Vector2Int(0, 4), 0, S3WallEdge.North, Vector2Int.zero, false);
            Assert.That(occupied.Code, Is.EqualTo("S3_FACILITY_OCCUPIED"));
            var fire = ship.Construction.Modules.Single(m => m.Kind == S3ModuleKind.Campfire);
            manager.Player.SetSpawnState(fire.View.transform.position + Vector3.back, Vector3.forward);
            Assert.That(bridge.StartCooking("s5_roast_potato", fire.Id, out error), Is.True, error);
            Assert.That(ship.Construction.ValidateRemoval(fire, Vector2Int.zero, false).Code, Is.EqualTo("S3_MODULE_BUSY"));
            yield return null; var saved = manager.Save(); Assert.That(saved.Succeeded, Is.True, saved.Message);
            var copy = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(saved.Data));
            var payload = JsonUtility.FromJson<S5BaseState>(copy.s5BasePayload); payload.plots[0].cell = new Vector2Int(32, 32);
            copy.s5BasePayload = JsonUtility.ToJson(payload);
            Assert.That(saves.Validate(copy).Succeeded, Is.False);
            copy = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(saved.Data)); payload = JsonUtility.FromJson<S5BaseState>(copy.s5BasePayload);
            payload.cooking.moduleId = "not-a-fire"; copy.s5BasePayload = JsonUtility.ToJson(payload);
            Assert.That(saves.Validate(copy).Succeeded, Is.False);
        }

        [UnityTest]
        public IEnumerator LauncherClickBlocksBuildInputAndEscapeClosesBeforePause()
        {
            yield return SetupScene();
            var r = AquaS5HudCanvas.LauncherRect;
            yield return Click(new Vector2(r.x + 38 * AquaHudLayout.Scale, Screen.height - r.center.y));
            Assert.That(hud.PanelOpen, Is.True); Assert.That(S1GameManager.AdditionalWorldActionsBlocked, Is.True);
            yield return Tap(Key.B); Assert.That(ship.IsBuildMode, Is.False);
            yield return Tap(Key.Escape); Assert.That(hud.PanelOpen, Is.False); Assert.That(manager.IsPaused, Is.False);
            Assert.That(S1GameManager.AdditionalWorldActionsBlocked, Is.False);
            hud.OpenTab(2); yield return null; yield return null;
            foreach (var label in hud.GetComponentsInChildren<UnityEngine.UI.Text>().Where(t => t.isActiveAndEnabled))
            {
                var corners = new Vector3[4]; label.rectTransform.GetWorldCorners(corners);
                Assert.That(corners.All(c => c.x >= 0 && c.x <= Screen.width && c.y >= 0 && c.y <= Screen.height), Is.True, label.text);
            }
        }

        [UnityTest]
        public IEnumerator CrewSkillsStopWhenTheirStationIsUnavailable()
        {
            yield return SetupScene(); BuildFire();
            var fire = ship.Construction.Modules.Single(m => m.Kind == S3ModuleKind.Campfire);
            Assert.That(ship.Npcs.Recruit("cook", S3NpcRuntime.RescuePosition("cook")), Is.True);
            Assert.That(ship.FoodRecoveryMultiplier, Is.EqualTo(1.25f));
            ship.Npcs.ToggleStation("cook"); Assert.That(ship.FoodRecoveryMultiplier, Is.EqualTo(1f));
            ship.Npcs.ToggleStation("cook");
            Assert.That(ship.Construction.TryRemove(fire, Vector2Int.zero, false, manager.Inventory, out var validation), Is.True, validation.Message);
            Assert.That(ship.FoodRecoveryMultiplier, Is.EqualTo(1f));
            Assert.That(ship.Npcs.Recruit("repair_expert", S3NpcRuntime.RescuePosition("repair_expert")), Is.True);
            Assert.That(ship.IsNpcSkillActive("repair_expert"), Is.False, "Repair expert waits for a repair point.");
        }

        [UnityTest]
        public IEnumerator CookedFoodCanBeUsedFromActualBackpackButton()
        {
            yield return SetupScene();
            manager.Inventory.Clear(); Add("food_roast_potato", 2);
            ((S1SurvivalRuntime)manager.SurvivalService).Restore(new S1VitalsData { hp = 100, hunger = 20, thirst = 100, stamina = 100, temperature = 100 });
            yield return Tap(Key.Tab);
            var inventoryHud = Object.FindFirstObjectByType<S1HudController>();
            var slot = inventoryHud.BackpackSlotRect(0); yield return Click(new Vector2(slot.center.x, Screen.height - slot.center.y));
            Assert.That(inventoryHud.SelectedBackpackItem, Is.EqualTo("food_roast_potato"));
            Assert.That(inventoryHud.InventoryActions, Does.Contain("use"));
            var button = inventoryHud.ItemButtonRect("food_roast_potato", "use"); yield return Click(new Vector2(button.center.x, Screen.height - button.center.y));
            Assert.That(manager.Inventory.Count("food_roast_potato"), Is.EqualTo(1)); Assert.That(manager.Vitals.hunger, Is.EqualTo(50).Within(.1));
        }

        [UnityTest]
        public IEnumerator ScoutGuardRecruitAndLuckyVipRunThroughBridgeInLiveScene()
        {
            yield return SetupScene();
            // S5-005: the scout/guard prototypes added this session recruit through the live base controller.
            Assert.That(ship.Npcs.Recruit("scout", S3NpcRuntime.RescuePosition("scout")), Is.True);
            Assert.That(ship.Npcs.Recruit("guard", S3NpcRuntime.RescuePosition("guard")), Is.True);
            Assert.That(ship.Npcs.IsStationed("scout") && ship.Npcs.IsStationed("guard"), Is.True);
            // Guard mitigation stays neutral until its wall station is operational (skill gating wired this session).
            Assert.That(ship.IsNpcSkillActive("guard"), Is.False, "guard waits for an operational wall segment");
            Assert.That(ship.GuardCollisionDamageMultiplier, Is.EqualTo(1f));

            // S5-007/008: fund the base and drive the exact bridge entry points the new HUD tab invokes.
            bridge.Runtime.State.coins = 5000;
            Assert.That(bridge.DrawLucky(out var drawError, out var reward, out _), Is.True, drawError);
            Assert.That(reward, Is.Not.Null);
            Assert.That(bridge.Runtime.State.coins, Is.LessThan(5000), "a lucky draw must spend virtual coins");
            Assert.That(bridge.Runtime.LuckyDrawsRemaining, Is.LessThan(bridge.Runtime.EffectiveDailyDraws));

            var beforeVipDraws = bridge.Runtime.EffectiveDailyDraws;
            Assert.That(bridge.PurchaseVip("deckhand", out var vipError), Is.True, vipError);
            Assert.That(bridge.Runtime.VipActive, Is.True);
            Assert.That(bridge.Runtime.EffectiveDailyDraws, Is.GreaterThan(beforeVipDraws), "VIP convenience adds daily draws");
        }
        private IEnumerator Click(Vector2 p) { Set(mouse.position, p); yield return null; Press(mouse.leftButton); yield return null; yield return null; Release(mouse.leftButton); yield return null; yield return null; }
        private IEnumerator Tap(Key key) { Press(keyboard[key]); yield return null; yield return null; Release(keyboard[key]); yield return null; yield return null; }
        private static IEnumerator Until(Func<bool> predicate) { var end = Time.realtimeSinceStartup + 25; while (!predicate() && Time.realtimeSinceStartup < end) yield return null; Assert.That(predicate(), Is.True, "S5 scene readiness"); }
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            SceneManager.sceneLoaded -= BindSlot; S1GameManager.EncounterReadyOverride = previousEncounter; S0InputService.SetForceFocusedForTest(false);
            Time.timeScale = 1; S1Session.PrepareNewGame();
            var gameplay = SceneManager.GetSceneByName("S1Gameplay");
            if (gameplay.IsValid() && gameplay.isLoaded) { SceneManager.SetActiveScene(SceneManager.CreateScene("S5Cleanup")); yield return SceneManager.UnloadSceneAsync(gameplay); }
            foreach (var owner in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None)) Object.Destroy(owner.gameObject);
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None)) Object.Destroy(input.gameObject);
            yield return null;
        }
    }
}
