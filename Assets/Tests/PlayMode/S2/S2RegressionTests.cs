using System;
using System.Collections;
using System.IO;
using System.Linq;
using Aqua.Core;
using Aqua.Data;
using Aqua.Input;
using Aqua.S1;
using Aqua.S2;
using Aqua.S3;
using Aqua.SceneFlow;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S2
{
    // These are scene integration regressions, not replacement implementations of the systems.
    // Data setup uses public APIs; key actions go through queued device events and the player loop.
    public sealed class S2RegressionTests : InputTestFixture
    {
        private Keyboard keyboard;
        private S1GameManager manager;
        private S2GameplayController root;
        private S1SaveService saves;
        private string savePath;
        private Vector3 home;


        public IEnumerator LoadRealScene()
        {
            Time.timeScale = 1f;
            foreach (var bootstrap in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None))
                Object.Destroy(bootstrap.gameObject);
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None))
                Object.Destroy(input.gameObject);
            yield return null;
            savePath = Path.Combine(Path.GetTempPath(), "aqua-s2-regression-" + Guid.NewGuid().ToString("N") + ".json");
            saves = new S1SaveService(savePath);
            // sceneLoaded is before Start: even pause/quit autosaves use this isolated service.
            SceneManager.sceneLoaded += BindIsolatedSaveService;
            keyboard = InputSystem.AddDevice<Keyboard>();
            S1Session.PrepareNewGame();
            yield return SceneManager.LoadSceneAsync("Boot");
            yield return Until(() => SceneManager.GetActiveScene().name == "Title" &&
                                    S0WorldState.Current == GameStateId.Title &&
                                    S0Bootstrap.Instance != null && !S0Bootstrap.Instance.IsLoading &&
                                    S0InputService.Instance != null && S0InputService.Instance.IsReady, "Boot -> Title");
            yield return null;
            Assert.That(S0InputService.Instance?.IsReady, Is.True);
            // Bind the synthetic keyboard after the Boot input service has completed initialization.
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            keyboard = InputSystem.AddDevice<Keyboard>();
            yield return Tap(Key.Enter);
            yield return Until(GameplayReady, "Title Enter -> S1Gameplay + S2 Start");
            BindReferences();
            home = GameObject.Find("S1_Raft").transform.position + Vector3.up * 0.15f;
            MoveTo(home);
        }

        private void BindIsolatedSaveService(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "S1Gameplay") return;
            var owner = Object.FindFirstObjectByType<S1GameManager>();
            Assert.That(owner, Is.Not.Null);
            // Awake has consumed configAsset; Configure preserves all live scene references.
            owner.Configure(null, owner.Player, Object.FindFirstObjectByType<S1HudController>(),
                GameObject.Find("S1_Raft").transform, GameObject.Find("S1_Facilities").transform,
                GameObject.Find("S1_Enemies").transform, saves);
        }

        [UnityTearDown]
        public IEnumerator CleanUp()
        {
            SceneManager.sceneLoaded -= BindIsolatedSaveService;
            Time.timeScale = 1f;
            S1Session.PrepareNewGame();
            if (keyboard != null && keyboard.added)
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            var gameplay = SceneManager.GetSceneByName("S1Gameplay");
            if (gameplay.IsValid() && gameplay.isLoaded)
            {
                var cleanup = SceneManager.CreateScene("S2RegressionCleanup");
                SceneManager.SetActiveScene(cleanup);
                yield return SceneManager.UnloadSceneAsync(gameplay);
            }
            foreach (var bootstrap in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None))
                Object.Destroy(bootstrap.gameObject);
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None))
                Object.Destroy(input.gameObject);
            yield return null;
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (!string.IsNullOrEmpty(savePath))
            {
                if (File.Exists(savePath)) File.Delete(savePath);
                if (File.Exists(savePath + ".tmp")) File.Delete(savePath + ".tmp");
            }
        }

        public override void TearDown()
        {
            // NUnit TearDown runs before UnityTearDown: release maps/devices before the fixture restores its InputSystem.
            foreach (var service in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None))
                Object.DestroyImmediate(service.gameObject);
            if (keyboard != null && InputSystem.devices.Contains(keyboard)) InputSystem.RemoveDevice(keyboard);
            keyboard = null;
            base.TearDown();
        }

        [UnityTest]
        public IEnumerator RuntimePrimitivesUseSerializedUrpMaterialsIncludingFire()
        {
            yield return LoadRealScene();
            BuildFacilities(3);
            if (manager.BaseExtension == null)
            {
                manager.Inventory.Clear();
                Add("wood", Mathf.CeilToInt(S2ConfigRuntime.Current.campfire.costWood));
                Assert.That(root.TryBuildCampfire(), Is.True);
            }
            Assert.That(root.CampfireBuilt, Is.True);
            var renderers = root.GetComponentsInChildren<MeshRenderer>(true)
                .Concat(manager.Player.GetComponentsInChildren<MeshRenderer>(true))
                .Where(renderer => renderer.name.StartsWith("S2_", StringComparison.Ordinal))
                .Concat(S2Campfire.All.SelectMany(fire => fire.GetComponentsInChildren<MeshRenderer>(true)))
                .Where(renderer => renderer.GetComponent<TextMesh>() == null).Distinct().ToArray();
            Assert.That(renderers.Length, Is.GreaterThanOrEqualTo(4));
            foreach (var renderer in renderers)
                foreach (var material in renderer.sharedMaterials)
                {
                    Assert.That(material, Is.Not.Null, renderer.name);
                    Assert.That(material.shader.name, Does.StartWith("Universal Render Pipeline/"), renderer.name);
                    Assert.That(material.shader.isSupported, Is.True, renderer.name);
                }
        }

        [UnityTest]
        public IEnumerator NumberKeysSelectExactSlotsIncludingRepeatedSelection()
        {
            yield return LoadRealScene();
            foreach (var slot in new[] { 2, 2, 1, 1, 2, 1 })
            {
                Press(keyboard[slot == 1 ? Key.Digit1 : Key.Digit2]);
                yield return null;
                // Held state still identifies the originating key, without a second InputSystem.Update.
                Assert.That(S0InputService.Instance.RequestedWeaponSlot, Is.EqualTo(slot));
                yield return null;
                Assert.That(root.Weapons.Slot, Is.EqualTo(slot), "1/2 select, they must not toggle");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator PauseFreezesWeatherReloadAmmoTemperatureStaminaAndMovement()
        {
            yield return LoadRealScene();
            SeedWeapons(2, 0, 12, 2f, 0.4f, 0.75f);
            root.Weather.ForcePhaseForTest(S2WeatherPhase.Rain, 180f);
            manager.Vitals.temperature = 80f;
            manager.Vitals.stamina = 40f;
            yield return Tap(Key.Escape);
            Assert.That(manager.IsPaused, Is.True);
            Assert.That(S0WorldState.Current, Is.EqualTo(GameStateId.PauseMenu));
            Assert.That(Time.timeScale, Is.Zero);
            var before = Snapshot();
            var position = manager.Player.Position;
            // Space and 1/2 must also be ignored while the menu owns input.
            yield return Tap(Key.Space);
            yield return Tap(Key.Digit1);
            yield return Hold(Key.W, 0.35f);
            var after = Snapshot();
            Assert.That(after.weatherPhase, Is.EqualTo(before.weatherPhase));
            Assert.That(after.weatherRemaining, Is.EqualTo(before.weatherRemaining));
            Assert.That(after.magRemaining, Is.EqualTo(before.magRemaining));
            Assert.That(after.ammoCount, Is.EqualTo(before.ammoCount));
            Assert.That(after.weaponSlot, Is.EqualTo(before.weaponSlot));
            Assert.That(after.reloadRemaining, Is.EqualTo(before.reloadRemaining));
            Assert.That(after.fireCooldown, Is.EqualTo(before.fireCooldown));
            Assert.That(after.meleeCooldown, Is.EqualTo(before.meleeCooldown));
            Assert.That(after.vitals.temperature, Is.EqualTo(before.vitals.temperature));
            Assert.That(after.vitals.stamina, Is.EqualTo(before.vitals.stamina));
            Assert.That(Vector3.Distance(position, manager.Player.Position), Is.LessThan(0.001f));
            Assert.That(root.Dodge.IsDashing, Is.False);
            yield return Tap(Key.Escape);
            Assert.That(manager.IsPaused, Is.False);
            yield return new WaitForSecondsRealtime(0.25f);
            Assert.That(root.Weather.PhaseRemaining, Is.LessThan(before.weatherRemaining));
            Assert.That(root.Weapons.ReloadRemaining, Is.LessThan(before.reloadRemaining));
            Assert.That(manager.Vitals.stamina, Is.GreaterThan(before.vitals.stamina));
            yield return Until(() => !root.Weapons.IsReloading, "reload resumes");
            Assert.That(root.Weapons.MagRemaining + manager.Inventory.Count("ammo"), Is.EqualTo(12));
        }

        [UnityTest]
        public IEnumerator ShootingAndAutomaticReloadConserveAmmoThroughRealInput()
        {
            yield return LoadRealScene();
            SeedWeapons(2, 1, 7);
            yield return Tap(Key.Enter);
            Assert.That(root.Weapons.MagRemaining, Is.Zero);
            Assert.That(root.Weapons.IsReloading, Is.True);
            Assert.That(manager.Inventory.Count("ammo"), Is.EqualTo(7));
            yield return Tap(Key.Enter);
            Assert.That(root.Weapons.MagRemaining, Is.Zero, "cannot fire during reload");
            Assert.That(manager.Inventory.Count("ammo"), Is.EqualTo(7));
            yield return Until(() => !root.Weapons.IsReloading, "automatic reload completion");
            Assert.That(root.Weapons.MagRemaining, Is.EqualTo(Mathf.Min(7, S2ConfigRuntime.Current.weapons.magSize)));
            Assert.That(root.Weapons.MagRemaining + manager.Inventory.Count("ammo"), Is.EqualTo(7));
            yield return Tap(Key.Enter);
            Assert.That(root.Weapons.MagRemaining + manager.Inventory.Count("ammo"), Is.EqualTo(6));
        }

        [UnityTest]
        public IEnumerator DeathRecoveryReturnsMaterialsAndRestoresMovementAndShooting()
        {
            yield return LoadRealScene();
            SeedWeapons(2, 3, 0);
            Add("wood", 8);
            manager.ApplyEnemyDamage(1000f);
            Assert.That(manager.IsDead, Is.False, "Death respawns independently of unclaimed cargo.");
            Assert.That(manager.DeathCount, Is.EqualTo(1));
            Assert.That(manager.RecoveryItemCount, Is.GreaterThan(0));
            Assert.That(root.Weapons.Slot, Is.EqualTo(1));
            Assert.That(root.Weapons.MagRemaining, Is.Zero);
            yield return Tap(Key.E);
            Assert.That(manager.IsDead, Is.False, "recovery must clear the dead action gate");
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(8));
            Assert.That(manager.TryClaimRecoveryForTest(), Is.False, "a claim cannot duplicate materials");
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(8));
            Assert.That(manager.Inventory.Count("ammo"), Is.EqualTo(3), "loaded rounds are recovered as reserve ammo");
            yield return Tap(Key.Digit2);
            yield return Tap(Key.Enter);
            Assert.That(root.Weapons.IsReloading, Is.True);
            Assert.That(root.Weapons.MagRemaining, Is.Zero);
            yield return Until(() => !root.Weapons.IsReloading, "recovered reserve reloads into empty pistol");
            Assert.That(root.Weapons.MagRemaining + manager.Inventory.Count("ammo"), Is.EqualTo(3));
            yield return VerifyActionsAfterRecovery();
        }

        [UnityTest]
        public IEnumerator EmptyRecoveryStillExitsDeathAndRestoresActions()
        {
            yield return LoadRealScene();
            SeedWeapons(1, 0, 0);
            manager.Inventory.Clear();
            manager.ApplyEnemyDamage(1000f);
            Assert.That(manager.IsDead, Is.False, "An empty death must immediately restore action eligibility.");
            Assert.That(manager.DeathCount, Is.EqualTo(1));
            Assert.That(Snapshot().recoveryItems, Is.Empty);
            yield return Tap(Key.E);
            Assert.That(manager.IsDead, Is.False, "empty dropped inventory must not soft-lock recovery");
            Assert.That(manager.Vitals.hp, Is.GreaterThan(0f));
            Assert.That(manager.TryClaimRecoveryForTest(), Is.False);
            Assert.That(root.Weapons.MagRemaining + manager.Inventory.Count("ammo"), Is.Zero);
            SeedWeapons(2, 3, 0); // Separate action fixture, only after the empty recovery succeeded.
            yield return VerifyActionsAfterRecovery();
        }

        private IEnumerator VerifyActionsAfterRecovery()
        {
            Assert.That(S0WorldState.Current, Is.EqualTo(GameStateId.Gameplay));
            var position = manager.Player.Position;
            yield return Hold(Key.S, 0.35f);
            Assert.That(Vector3.Distance(position, manager.Player.Position), Is.GreaterThan(0.05f));
            yield return Tap(Key.Digit2);
            var ammo = root.Weapons.MagRemaining + manager.Inventory.Count("ammo");
            Assert.That(ammo, Is.GreaterThan(0), "post-recovery shooting fixture has loaded ammo");
            yield return Tap(Key.Enter);
            Assert.That(root.Weapons.MagRemaining + manager.Inventory.Count("ammo"), Is.EqualTo(ammo - 1));
        }

        [UnityTest]
        public IEnumerator DiskSaveAndSessionReloadPreservePartialMagazineSlotAndTemperature()
        {
            yield return LoadRealScene();
            SeedWeapons(2, 2, 7, -1f, 0.4f, 0.75f);
            manager.Vitals.temperature = 82.5f;
            root.Weather.ForcePhaseForTest(S2WeatherPhase.Rain, 170f);
            var expected = Snapshot();
            Assert.That(expected.magRemaining, Is.EqualTo(2));
            Assert.That(expected.weaponSlot, Is.EqualTo(2));
            Assert.That(expected.vitals.temperature, Is.EqualTo(82.5f).Within(0.001f));
            for (var round = 0; round < 3; round++)
            {
                var loaded = saves.Load();
                Assert.That(loaded.Succeeded, Is.True, loaded.Message);
                Assert.That(loaded.Data.magRemaining + loaded.Data.ammoCount, Is.EqualTo(9));
                yield return ReloadThroughSession(loaded.Data);
                Assert.That(root.Weapons.Slot, Is.EqualTo(2), manager.Status);
                Assert.That(root.Weapons.MagRemaining, Is.EqualTo(2), "never estimate a full magazine from reserve ammo");
                Assert.That(manager.Inventory.Count("ammo"), Is.EqualTo(7));
                Assert.That(root.Weapons.IsReloading, Is.False);
                Assert.That(manager.Vitals.temperature, Is.EqualTo(82.5f).Within(0.1f));
                var actual = Snapshot();
                var elapsed = (float)(actual.gameSeconds - loaded.Data.gameSeconds);
                AssertTimer(actual.fireCooldown, loaded.Data.fireCooldown, elapsed);
                AssertTimer(actual.meleeCooldown, loaded.Data.meleeCooldown, elapsed);
                Assert.That(actual.weatherPhase, Is.EqualTo("Rain"));
                AssertTimer(actual.weatherRemaining, loaded.Data.weatherRemaining, elapsed);
            }
        }

        [UnityTest]
        public IEnumerator DiskReloadResumesInFlightReloadWithoutAddingStartingAmmo()
        {
            yield return LoadRealScene();
            SeedWeapons(2, 0, 9, 1.8f, 0.4f, 0.75f);
            manager.Vitals.temperature = 84f;
            var before = Snapshot();
            Assert.That(before.reloadRemaining, Is.GreaterThan(0f));
            var loaded = saves.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            yield return ReloadThroughSession(loaded.Data);
            Assert.That(root.Weapons.IsReloading, Is.True, manager.Status);
            Assert.That(root.Weapons.MagRemaining, Is.Zero);
            Assert.That(manager.Inventory.Count("ammo"), Is.EqualTo(9));
            var restored = Snapshot();
            AssertTimer(restored.reloadRemaining, before.reloadRemaining, (float)(restored.gameSeconds - before.gameSeconds));
            yield return Until(() => !root.Weapons.IsReloading, "restored reload completes");
            Assert.That(root.Weapons.MagRemaining + manager.Inventory.Count("ammo"), Is.EqualTo(9));
            Assert.That(root.Weapons.MagRemaining, Is.EqualTo(Mathf.Min(9, S2ConfigRuntime.Current.weapons.magSize)));
            Snapshot();
            loaded = saves.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            yield return ReloadThroughSession(loaded.Data);
            Assert.That(root.Weapons.IsReloading, Is.False, "idle sentinel must survive disk serialization");
            Assert.That(root.Weapons.MagRemaining + manager.Inventory.Count("ammo"), Is.EqualTo(9));
        }

        [UnityTest]
        public IEnumerator CraftingRequiresRaftWorkbenchAndRejectsMissingOrFullOutputAtomically()
        {
            yield return LoadRealScene();
            manager.Inventory.Clear();
            Add("basic_tool", 1);
            Add("metal", 1);
            Add("fiber", 4);
            Add("plastic", 2);
            RejectCraft("ammo_pack", "no workbench");
            RejectCraft("raincoat", "no workbench");
            BuildFacilities(2);
            manager.Inventory.Clear();
            Add("metal", 1);
            Add("fiber", 4);
            Add("plastic", 2);
            MoveTo(new Vector3(-10f, 0.15f, -6f));
            RejectCraft("ammo_pack", "away from raft");
            RejectCraft("raincoat", "away from raft");
            MoveTo(home);
            Assert.That(root.TryCraft("ammo_pack"), Is.True, "workbench does not require a previously crafted tool");
            if (manager.BaseExtension is S3BuildController ammoStation)
            {
                Assert.That(manager.Inventory.Count("ammo"), Is.Zero, "Queued crafting cannot grant output immediately.");
                manager.AdvanceGameTimeForTest(ammoStation.LookupRecipe("ammo_pack").productionSeconds + .01f);
            }
            Assert.That(manager.Inventory.Count("metal"), Is.Zero);
            Assert.That(manager.Inventory.Count("ammo"), Is.EqualTo(6));
            RejectCraft("ammo_pack", "missing metal");
            Assert.That(root.TryCraft("raincoat"), Is.True);
            if (manager.BaseExtension is S3BuildController raincoatStation)
                manager.AdvanceGameTimeForTest(raincoatStation.LookupRecipe("raincoat").productionSeconds + .01f);
            Assert.That(manager.Inventory.Count("fiber"), Is.Zero);
            Assert.That(manager.Inventory.Count("plastic"), Is.Zero);
            Assert.That(manager.Inventory.Count("raincoat"), Is.EqualTo(1));
            Add("fiber", 5);
            Add("plastic", 3);
            Add("raincoat", 99*27-1);
            RejectCraft("raincoat", "all 30 grid slots remain occupied after paying materials");
            manager.Inventory.TryRemove("ammo",6,out _);
            Add("metal", 2);
            RejectCraft("ammo_pack", "output needs a new slot while all 30 remain occupied");
            RejectCraft("not_a_recipe", "unknown recipe");
            yield return null;
        }

        [UnityTest]
        public IEnumerator RainWarningRaincoatCampfireAndDayNightVisionAreIntegrated()
        {
            yield return LoadRealScene();
            manager.SetGameSecondsForTest(60d);
            root.Weather.ForcePhaseForTest(S2WeatherPhase.Clear, 0.01f);
            yield return Until(() => root.Weather.IsWarning, "natural Clear -> Warning transition");
            Assert.That(root.Weather.PhaseRemaining, Is.GreaterThanOrEqualTo(29f));
            root.Weather.Tick(root.Weather.PhaseRemaining);
            Assert.That(root.Weather.IsRaining, Is.True);
            Assert.That(root.Weather.PhaseRemaining, Is.InRange(120f, 300f));
            manager.Vitals.temperature = 95f;
            yield return new WaitForSecondsRealtime(0.35f);
            Assert.That(manager.Vitals.temperature, Is.LessThan(95f), "scene Update must drive cold, not only standalone Tick");
            Assert.That(root.VisionDarkness, Is.GreaterThan(0f));
            Assert.That(RenderSettings.fog, Is.True);
            var before = manager.Vitals.temperature;
            root.Cold.Tick(60f, true, false);
            var bareDrain = before - manager.Vitals.temperature;
            Add("raincoat", 1);
            before = manager.Vitals.temperature;
            root.Cold.Tick(60f, true, manager.Inventory.Count("raincoat") > 0);
            Assert.That(before - manager.Vitals.temperature, Is.LessThan(bareDrain));
            BuildFacilities(3);
            manager.Inventory.Clear();
            Add("wood", Mathf.CeilToInt(S2ConfigRuntime.Current.campfire.costWood));
            yield return Tap(Key.B);
            Assert.That(root.CampfireBuilt, Is.True);
            Assert.That(S2Campfire.All.Count(x => x != null), Is.EqualTo(1));
            if (manager.BaseExtension != null)
            {
                Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(Mathf.CeilToInt(S2ConfigRuntime.Current.campfire.costWood)),
                    "B only opens S3 building mode; it must not silently build or consume campfire materials.");
                yield return Tap(Key.B);
            }
            else Assert.That(manager.Inventory.Count("wood"), Is.Zero);
            MoveTo(S2Campfire.All.First(x => x != null).transform.position + Vector3.right * 1.5f);
            manager.Vitals.temperature = 80f;
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(manager.Vitals.temperature, Is.GreaterThan(80f), "campfire must overcome rain in scene Update");
            root.Weather.ForcePhaseForTest(S2WeatherPhase.Clear, 180f);
            manager.SetGameSecondsForTest(S1ConfigRuntime.Current.daySeconds + 1d);
            yield return Until(() => root.VisionDarkness >= 0.8f, "night darkness");
            manager.SetGameSecondsForTest(60d);
            yield return Until(() => root.VisionDarkness <= 0.01f && !RenderSettings.fog, "clear daytime visibility recovers");
        }

        private void BuildFacilities(int count)
        {
            MoveTo(home);
            var baseController = Object.FindFirstObjectByType<S3BuildController>();
            if (baseController != null && !baseController.CampfireCompleted)
            {
                manager.Inventory.Clear();
                var campfireRecipe = S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.Campfire);
                foreach (var amount in campfireRecipe.inputs) Add(amount.itemId, amount.quantity);
                Assert.That(baseController.TryBuildLegacyCampfire(out var error), Is.True, error);
                foreach (var amount in campfireRecipe.inputs) Assert.That(manager.Inventory.Count(amount.itemId), Is.Zero);
                manager.AdvanceGameTimeForTest(campfireRecipe.productionSeconds + .01f);
                Assert.That(baseController.CampfireCompleted, Is.True);
            }
            foreach (var id in new[] { "purifier_basic", "workbench_basic", "storage_basic" }.Take(count))
            {
                if (manager.HasFacility(id)) continue;
                manager.Inventory.Clear();
                foreach (var amount in S1ConfigRuntime.Current.recipes.First(x => x.id == id).inputs)
                    Add(amount.itemId, amount.quantity);
                Assert.That(manager.TryBuildNextFacility(), Is.True, id);
                Assert.That(manager.HasFacility(id), Is.False, "Configured build duration cannot be skipped.");
                manager.AdvanceGameTimeForTest(S1ConfigRuntime.Current.recipes.First(x => x.id == id).productionSeconds + .01f);
                Assert.That(manager.HasFacility(id), Is.True, id);
            }
        }

        private void RejectCraft(string recipe, string reason)
        {
            var before = InventorySignature();
            Assert.That(root.TryCraft(recipe), Is.False, reason);
            Assert.That(InventorySignature(), Is.EqualTo(before), "failed craft changed inventory: " + reason);
        }

        [UnityTest]
        public IEnumerator RestorePreparationCanBeCancelledWithoutChangingLiveState()
        {
            yield return LoadRealScene();
            var state = Snapshot();
            var hp = manager.Vitals.hp;
            var temperature = manager.Vitals.temperature;
            var mag = root.Weapons.MagRemaining;
            var phase = root.Weather.Phase;
            var fires = S2Campfire.All.Count;
            state.weatherPhase = "Rain"; state.weatherRemaining = 120f;
            state.magRemaining = 2; state.weaponSlot = 2; state.reloadRemaining = -1f;
            state.vitals.temperature = 70f; state.campfireBuilt = true;
            var commit = S1GameManager.PrepareRestoreExtension(state);
            Assert.That(S1GameManager.SaveReady(), Is.False);
            Assert.That(manager.Vitals.hp, Is.EqualTo(hp));
            Assert.That(manager.Vitals.temperature, Is.EqualTo(temperature));
            Assert.That(root.Weapons.MagRemaining, Is.EqualTo(mag));
            Assert.That(root.Weather.Phase, Is.EqualTo(phase));
            Assert.That(S2Campfire.All.Count, Is.EqualTo(fires), "An inactive prepared fire must not affect cold or vision.");
            S1GameManager.CancelPreparedRestore();
            Assert.That(S1GameManager.SaveReady(), Is.True);
            yield return null;
            Assert.That(root.CampfireBuilt, Is.False);
            Assert.That(S2Campfire.All.Count, Is.EqualTo(fires));

            commit = S1GameManager.PrepareRestoreExtension(state);
            commit();
            Assert.That(root.Weather.Phase, Is.EqualTo(S2WeatherPhase.Rain));
            Assert.That(root.Weapons.MagRemaining, Is.EqualTo(2));
            Assert.That(manager.Vitals.temperature, Is.EqualTo(70f));
            Assert.That(root.CampfireBuilt, Is.True);
            Assert.That(S2Campfire.All.Count, Is.EqualTo(fires + 1));
            Assert.That(S1GameManager.SaveReady(), Is.True);
        }

        [UnityTest]
        public IEnumerator RestoreRejectsValuesThatWouldOtherwiseBeSilentlyClamped()
        {
            yield return LoadRealScene();
            var state = Snapshot();
            var inventory = InventorySignature();
            var magazine = root.Weapons.MagRemaining;
            var weather = root.Weather.Phase;
            var weatherRemaining = root.Weather.PhaseRemaining;
            state.magRemaining = S2ConfigRuntime.Current.weapons.magSize + 1;
            Assert.Throws<InvalidOperationException>(() => S1GameManager.PrepareRestoreExtension(state));
            state.magRemaining = magazine;
            state.fireCooldown = S2ConfigRuntime.Current.weapons.fireInterval + 0.1f;
            Assert.Throws<InvalidOperationException>(() => S1GameManager.PrepareRestoreExtension(state));
            state.fireCooldown = 0f;
            state.weatherPhase = "Rain";
            state.weatherRemaining = S2ConfigRuntime.Current.weather.rainDurationMax + 1f;
            Assert.Throws<InvalidOperationException>(() => S1GameManager.PrepareRestoreExtension(state));
            Assert.That(InventorySignature(), Is.EqualTo(inventory));
            Assert.That(root.Weapons.MagRemaining, Is.EqualTo(magazine));
            Assert.That(root.Weather.Phase, Is.EqualTo(weather));
            Assert.That(S1GameManager.SaveReady(), Is.True);
            var savedBytes = File.ReadAllBytes(savePath);
            root.Weather.ForcePhaseForTest(S2WeatherPhase.Rain, S2ConfigRuntime.Current.weather.rainDurationMax + 1f);
            Assert.That(manager.Save().Succeeded, Is.False, "A state that cannot be restored must not replace the slot.");
            Assert.That(File.ReadAllBytes(savePath), Is.EqualTo(savedBytes));
            root.Weather.RestorePhase(weather, weatherRemaining);
        }

        [UnityTest]
        public IEnumerator RejectedSessionDisablesS2TicksAndCraftEntrypoints()
        {
            yield return LoadRealScene();
            var oldState = S0WorldState.Current;
            try
            {
                S0WorldState.Current = GameStateId.Error;
                var weather = root.Weather.PhaseRemaining;
                var temperature = manager.Vitals.temperature;
                var inventory = InventorySignature();
                Assert.That(manager.CanAct, Is.False);
                Assert.That(root.TryCraft("ammo_pack"), Is.False);
                Assert.That(root.TryBuildCampfire(), Is.False);
                yield return null;
                yield return null;
                Assert.That(root.Weather.PhaseRemaining, Is.EqualTo(weather));
                Assert.That(manager.Vitals.temperature, Is.EqualTo(temperature));
                Assert.That(InventorySignature(), Is.EqualTo(inventory));
            }
            finally { S0WorldState.Current = oldState; }
        }

        private string InventorySignature() => string.Join("|", manager.Inventory.ToEntries().Select(x => x.itemId + ":" + x.quantity));
        private void Add(string id, int count) => Assert.That(manager.Inventory.TryAdd(id, count, out var error), Is.True, id + ":" + error);
        private void MoveTo(Vector3 position) => Assert.That(manager.Player.SetSpawnState(position, Vector3.forward), Is.True, "test position must be valid");

        private void SeedWeapons(int slot, int magazine, int reserve, float reload = -1f, float fire = 0f, float melee = 0f)
        {
            manager.Inventory.Clear();
            if (reserve > 0) Add("ammo", reserve);
            var state = Snapshot();
            state.weaponSlot = slot;
            state.magRemaining = magazine;
            state.ammoCount = reserve;
            state.reloadRemaining = reload;
            state.fireCooldown = fire;
            state.meleeCooldown = melee;
            root.RestoreState(state);
            Assert.That(root.Weapons.Slot, Is.EqualTo(slot));
            Assert.That(root.Weapons.MagRemaining, Is.EqualTo(magazine));
            Assert.That(manager.Inventory.Count("ammo"), Is.EqualTo(reserve));
        }

        private S1SaveData Snapshot()
        {
            var result = manager.Save();
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(result.Data, Is.Not.Null);
            return result.Data;
        }

        private IEnumerator ReloadThroughSession(S1SaveData data)
        {
            var previous = manager;
            S1Session.PrepareContinue(data);
            yield return SceneManager.LoadSceneAsync("S1Gameplay");
            yield return Until(() => GameplayReady() && Object.FindFirstObjectByType<S1GameManager>() != previous,
                "S1Session -> new scene -> S1 restore notifier -> S2 restore");
            BindReferences();
        }

        private void BindReferences()
        {
            manager = Object.FindFirstObjectByType<S1GameManager>();
            root = S2GameplayController.Current;
            Assert.That(manager.Player, Is.Not.Null);
            Assert.That(root.Dodge, Is.Not.Null);
        }

        private static bool GameplayReady() => SceneManager.GetActiveScene().name == "S1Gameplay" &&
            S0WorldState.Current == GameStateId.Gameplay && S2GameplayController.Current?.Weapons != null &&
            Object.FindFirstObjectByType<S1GameManager>()?.Vitals != null;

        private static void AssertTimer(float actual, float saved, float elapsed)
        {
            Assert.That(actual, Is.InRange(Mathf.Max(0f, saved - elapsed - 0.1f), saved + 0.01f),
                "timer must resume from the saved value and advance only by gameplay time");
        }

        private IEnumerator Tap(Key key)
        {
            Press(keyboard[key]);
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return null;
        }

        private IEnumerator Hold(Key key, float seconds)
        {
            Press(keyboard[key]);
            yield return new WaitForSecondsRealtime(seconds);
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
    }
}
