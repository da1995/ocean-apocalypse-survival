using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aqua.Core;
using Aqua.Data;
using Aqua.Player;
using Aqua.S1;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S1
{
    /// <summary>
    /// Focused boundary fixtures. Explicit setup and test-time APIs are appropriate here;
    /// these tests are NOT counted as the built-player input route or ten balance samples.
    /// </summary>
    public sealed class S1AcceptanceRegressionTests
    {
        private GameObject root;
        private S1GameManager manager;
        private S0PlayerController player;
        private string tempDirectory;
        private string savePath;
        private Action<S1SaveData> previousSaveExtender;
        private Action<List<S1InventoryEntry>> previousDeathExtender;
        private Func<S1SaveData, Action> previousPrepareRestore;
        private Action previousCancelRestore;
        private Func<bool> previousSaveReady;

        [SetUp]
        public void SetUp()
        {
            Assert.That(S0RuntimeConfig.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json"), out var e0), Is.True, e0);
            var configAsset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            Assert.That(S1ConfigRuntime.Initialize(configAsset, out var e1), Is.True, e1);
            S0WorldState.Current = GameStateId.Gameplay;
            Time.timeScale = 1f;
            tempDirectory = Path.Combine(Path.GetTempPath(), "Aqua_S1_Acceptance_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDirectory);
            savePath = Path.Combine(tempDirectory, "isolated.json");
            root = new GameObject("S1_IndependentQA_Fixture");
            var playerObject = Child("Player");
            player = playerObject.AddComponent<S0PlayerController>();
            Assert.That(player.SetSpawnState(S1ConfigRuntime.Current.playerSpawnPosition, Vector3.forward), Is.True);
            player.enabled = false;
            var raft = Child("Raft").transform;
            raft.position = S1ConfigRuntime.Current.playerSpawnPosition;
            manager = Child("Manager").AddComponent<S1GameManager>();
            manager.Configure(configAsset, player, null, raft, Child("Facilities").transform, Child("Enemies").transform, new S1SaveService(savePath));
            // Keep this boundary fixture independent of scene flow, input focus and automatic Update.
            manager.enabled = false;
            previousSaveExtender = S1GameManager.SaveExtender;
            previousDeathExtender = S1GameManager.DeathExtender;
            previousPrepareRestore = S1GameManager.PrepareRestoreExtension;
            previousCancelRestore = S1GameManager.CancelPreparedRestore;
            previousSaveReady = S1GameManager.SaveReady;
            S1GameManager.SaveExtender = null;
            S1GameManager.DeathExtender = null;
            S1GameManager.PrepareRestoreExtension = null;
            S1GameManager.CancelPreparedRestore = null;
            S1GameManager.SaveReady = null;
            Add("hook", 1);
        }

        [TearDown]
        public void TearDown()
        {
            if (root != null) Object.DestroyImmediate(root);
            foreach (var marker in Resources.FindObjectsOfTypeAll<Transform>().Where(x => x != null && x.gameObject.scene.IsValid() && x.name == "S1_RecoveryCrate"))
                Object.DestroyImmediate(marker.gameObject);
            Time.timeScale = 1f;
            S0WorldState.Current = GameStateId.Gameplay;
            S1GameManager.SaveExtender = previousSaveExtender;
            S1GameManager.DeathExtender = previousDeathExtender;
            S1GameManager.PrepareRestoreExtension = previousPrepareRestore;
            S1GameManager.CancelPreparedRestore = previousCancelRestore;
            S1GameManager.SaveReady = previousSaveReady;
            // Only the uniquely created fixture directory is eligible for removal.
            if (!string.IsNullOrEmpty(tempDirectory) && Directory.Exists(tempDirectory) &&
                Path.GetFullPath(tempDirectory).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(tempDirectory).StartsWith("Aqua_S1_Acceptance_", StringComparison.Ordinal))
                Directory.Delete(tempDirectory, true);
        }

        [Test]
        public void StorageRejectsRemoteAndFullDestinationWithoutLosingItems()
        {
            var location = S1ConfigRuntime.Current.facilities.First(x => x.id == "storage_basic").localAnchor;
            manager.CompleteFacility("storage_basic", location);
            Add("wood", 3);
            Move(new Vector3(8f, .15f, -5f));
            Assert.That(manager.TryTransferStorage("wood", 1, true), Is.False);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(3));
            Assert.That(Stored("wood"), Is.Zero);
            Move(location + Vector3.back * 1.2f);
            Assert.That(manager.TryTransferStorage("wood", 1, true), Is.True);
            Assert.That(manager.Inventory.Count("wood") + Stored("wood"), Is.EqualTo(3));
            Add("wood", 97);
            Add("wood", 99*(manager.InventorySlotCapacity-manager.InventoryUsedSlots));
            var fullWood = manager.Inventory.Count("wood");
            Assert.That(manager.InventoryUsedSlots, Is.EqualTo(manager.InventorySlotCapacity));
            Assert.That(manager.TryTransferStorage("wood", 1, false), Is.False);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(fullWood));
            Assert.That(Stored("wood"), Is.EqualTo(1));
            Assert.That(manager.Inventory.TryRemove("wood", 1, out _), Is.True);
            Assert.That(manager.TryTransferStorage("wood", 1, false), Is.True);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(fullWood));
            Assert.That(Stored("wood"), Is.Zero);
        }

        [Test]
        public void RepeatedDeathsMergeCargoAndRespawnWithoutDeadLock()
        {
            Add("wood", 8);
            Move(new Vector3(7f, .15f, 5f));
            manager.ApplyEnemyDamage(1000f);
            Assert.That(manager.IsDead, Is.False, "Respawn is immediate; cargo is not a dead-state flag.");
            Assert.That(Vector3.Distance(player.Position, manager.PlayerBirthPosition), Is.LessThan(.01f));
            Assert.That(manager.RecoveryItemCount, Is.EqualTo(4));
            Add("metal", 2);
            Move(new Vector3(8f, .15f, 4f));
            manager.ApplyEnemyDamage(1000f);
            Assert.That(manager.DeathCount, Is.EqualTo(2));
            Assert.That(manager.RecoveryItemCount, Is.EqualTo(7), "First wood4 + second wood2/metal1 must survive the merge.");
            var save = manager.Save();
            Assert.That(save.Succeeded, Is.True, save.Message);
            Assert.That(save.Data.recoveryCrate.items.Where(x => x.itemId == "wood").Sum(x => x.quantity), Is.EqualTo(6));
            Assert.That(save.Data.recoveryCrate.items.Where(x => x.itemId == "metal").Sum(x => x.quantity), Is.EqualTo(1));
            Assert.That(save.Data.recoveryCrate.position, Is.EqualTo(new Vector3(8f, .15f, 4f)));
        }

        [Test]
        public void FullAndPartialRecoverySurviveLoadWithoutChangingAliveState()
        {
            Add("wood", 8);
            var deathPoint = new Vector3(6f, .15f, 5f);
            Move(deathPoint);
            manager.ApplyEnemyDamage(1000f);
            var fullWood = 99 * (manager.InventorySlotCapacity - manager.InventoryUsedSlots + 1);
            Add("wood", fullWood - manager.Inventory.Count("wood"));
            Move(deathPoint);
            Assert.That(manager.TryClaimRecoveryForTest(), Is.True);
            Assert.That(manager.RecoveryItemCount, Is.EqualTo(4));
            Assert.That(manager.Inventory.TryRemove("wood", 1, out _), Is.True);
            Assert.That(manager.TryClaimRecoveryForTest(), Is.True);
            Assert.That(manager.RecoveryItemCount, Is.EqualTo(3));
            Assert.That(manager.IsDead, Is.False);
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Message);
            var loaded = new S1SaveService(savePath).Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            Restore(loaded.Data);
            Assert.That(manager.IsDead, Is.False);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(fullWood));
            Assert.That(manager.RecoveryItemCount, Is.EqualTo(3));
            Assert.That(manager.TryUseItem("wood").Succeeded, Is.False);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(fullWood), "Invalid use must not consume material.");
        }

        [Test]
        public void EmptyInventoryDeathNeedsNoRecoveryClickToResume()
        {
            manager.Inventory.Clear();
            Move(new Vector3(8f, .15f, 4f));
            manager.ApplyEnemyDamage(1000f);
            Assert.That(manager.IsDead, Is.False);
            Assert.That(manager.CanAct, Is.True);
            Assert.That(manager.RecoveryItemCount, Is.Zero);
            Assert.That(manager.TryClaimRecoveryForTest(), Is.False);
            Assert.That(Vector3.Distance(player.Position, manager.PlayerBirthPosition), Is.LessThan(.01f));
            Assert.That(manager.Save().Succeeded, Is.True);
        }

        [Test]
        public void RejectedRestoreIsAtomicAndDoesNotOverwriteExistingSlot()
        {
            Add("wood", 4);
            manager.AdvanceGameTimeForTest(12f);
            var valid = manager.Save();
            Assert.That(valid.Succeeded, Is.True, valid.Message);
            var bytes = File.ReadAllBytes(savePath);
            var beforeInventory = Signature(manager.Inventory.ToEntries());
            var beforeVitals = JsonUtility.ToJson(manager.Vitals);
            var beforePosition = player.Position;
            var beforeTime = manager.GameSeconds;
            var corrupt = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(valid.Data));
            corrupt.position = new Vector3(9f, .15f, 4f);
            corrupt.gameSeconds = 500f;
            corrupt.inventory.Add(new S1InventoryEntry("unknown_qa_item", 1));
            Restore(corrupt);
            Assert.That(player.Position, Is.EqualTo(beforePosition));
            Assert.That(manager.GameSeconds, Is.EqualTo(beforeTime));
            Assert.That(JsonUtility.ToJson(manager.Vitals), Is.EqualTo(beforeVitals));
            Assert.That(Signature(manager.Inventory.ToEntries()), Is.EqualTo(beforeInventory));
            Assert.That(manager.Save().Succeeded, Is.False, "A rejected load protects the original slot against later autosave.");
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(savePath));
        }

        [Test]
        public void PauseCancelsSalvageAndReleasesTargetWithoutGrantingLoot()
        {
            var target = Child("QA_PauseTarget").AddComponent<S1SalvageTarget>();
            target.transform.position = player.Position + Vector3.forward * 3f;
            target.Configure("QA_PauseTarget", new[] { new S1Amount { itemId = "wood", quantity = 1 } }, false);
            Assert.That(manager.SalvageService.TryStartSalvage(target.TargetId, player.Position, Vector3.forward, out var error), Is.True, error);
            Assert.That(target.Busy, Is.True);
            var time = manager.GameSeconds;
            manager.SetPausedForTest(true);
            Assert.That(manager.IsPaused, Is.True);
            Assert.That(target.Busy, Is.False);
            Assert.That(target.IsAvailable, Is.True);
            Assert.That(manager.SalvageService.IsBusy, Is.False);
            manager.AdvanceGameTimeForTest(20f);
            Assert.That(manager.GameSeconds, Is.EqualTo(time));
            manager.SetPausedForTest(false);
            manager.AdvanceGameTimeForTest(20f);
            Assert.That(manager.Inventory.Count("wood"), Is.Zero);
        }

        [Test]
        public void RuntimeInterfacesExecuteInventorySurvivalClockAndSaveContracts()
        {
            IS1Inventory inventory = manager.InventoryService;
            IS1SurvivalState survival = manager.SurvivalService;
            IS1Clock clock = manager.Clock;
            IS1SaveService save = manager.SaveService;
            Assert.That(inventory.TryAdd("canned_food", 1, out var error), Is.True, error);
            var immutableBefore = survival.Vitals;
            survival.Tick(60f);
            Assert.That(survival.Vitals.Hunger, Is.LessThan(immutableBefore.Hunger));
            Assert.That(immutableBefore.Hunger, Is.EqualTo(S1ConfigRuntime.Current.hungerMax));
            Assert.That(survival.TryConsume("canned_food", out error), Is.True, error);
            Assert.That(inventory.Count("canned_food"), Is.Zero);
            manager.AdvanceGameTimeForTest(2f);
            Assert.That(clock.GameSeconds, Is.EqualTo(2d));
            var snapshot = manager.Save();
            Assert.That(snapshot.Succeeded, Is.True, snapshot.Message);
            Assert.That(save.Save(snapshot.Data).Succeeded, Is.True);
            Assert.That(save.Load().Data.gameSeconds, Is.EqualTo(clock.GameSeconds));
        }

        [Test]
        public void OutOfOrderSalvageAndRefreshedWaterUseRealServiceAndCompletionEvents()
        {
            var dry = Target("QA_FirstDry", player.Position + Vector3.forward * 3f, false);
            var water = Target("QA_RenewableWater", player.Position + Vector3.forward * 5f, true);
            var completions = new List<S1SalvageResult>();
            manager.SalvageService.Completed += completions.Add;
            Claim(dry);
            Assert.That(manager.Inventory.Count("polluted_water"), Is.Zero);
            Claim(water);
            Assert.That(manager.Inventory.Count("polluted_water"), Is.EqualTo(1));
            Assert.That(manager.Inventory.TryRemove("polluted_water", 1, out _), Is.True);
            water.TickRefresh(S1ConfigRuntime.Current.salvageCooldown + .1f);
            Claim(water);
            Assert.That(manager.Inventory.Count("polluted_water"), Is.EqualTo(1), "Renewal is independent of first-salvage count.");
            Assert.That(completions.Count, Is.EqualTo(3));
            Assert.That(completions.All(x => x.Succeeded && x.Code == "OK" && x.SceneId == "S1Gameplay"), Is.True);
            Assert.That(completions[2].Granted.Any(x => x.itemId == "polluted_water" && x.quantity == 1), Is.True);
            Assert.That(completions[2].GameSeconds, Is.GreaterThan(completions[1].GameSeconds));
        }

        [Test]
        public void AimedSalvageIgnoresCloserTargetBehindPlayer()
        {
            var front = Target("QA_AimedFront", player.Position + Vector3.forward * 3f, false);
            Target("QA_CloserBehind", player.Position + Vector3.back * 2f, false);
            Assert.That(manager.SalvageService.TryStartSalvage(null, player.Position, Vector3.forward, out var error), Is.True, error);
            Assert.That(manager.ChannelTargetId, Is.EqualTo(front.TargetId));
            manager.AdvanceGameTimeForTest(S1ConfigRuntime.Current.salvageDuration + .01f);
            Assert.That(front.Claimed, Is.True);
        }

        [Test]
        public void RaisedPlayerSelectsTheTargetUnderPlanarAimRatherThanFartherLowAngleTarget()
        {
            Move(new Vector3(9.84f, .78f, 1.68f));
            var aimed = Target("QA_RaisedNear", new Vector3(10f, .35f, 4f), false);
            Target("QA_RaisedFar", new Vector3(11f, .35f, 9f), false);
            var direction = aimed.transform.position - player.Position; direction.y = 0;
            Assert.That(manager.SalvageService.TryStartSalvage(null, player.Position, direction.normalized, out var error), Is.True, error);
            Assert.That(manager.ChannelTargetId, Is.EqualTo(aimed.TargetId), "Target ranking must use the same ground-plane angle as aim eligibility.");
        }

        [Test]
        public void FullInventoryKeepsCompletedWaterUntilCapacityBecomesAvailable()
        {
            Purifier();
            Add("wood", 1); Add("polluted_water", 1);
            var results = new List<S1ProductionResult>();
            manager.ProductionService.Completed += results.Add;
            Assert.That(manager.ProductionService.TryStartPurification("purifier_basic", out var error), Is.True, error);
            var waterLimit = 99*(manager.InventorySlotCapacity-manager.InventoryUsedSlots);
            Add("clean_water", waterLimit);
            manager.AdvanceGameTimeForTest(Recipe("clean_water_batch").productionSeconds + .01f);
            Assert.That(manager.Inventory.Count("clean_water"), Is.EqualTo(waterLimit));
            Assert.That(manager.ProductionRemaining, Is.Zero);
            Assert.That(results, Is.Empty, "Completion event describes granted output, not a lost item.");
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Message);
            Assert.That(saved.Data.production.active && saved.Data.production.readyToClaim, Is.True);
            Assert.That(manager.Inventory.TryRemove("clean_water", waterLimit, out _), Is.True);
            manager.AdvanceGameTimeForTest(.01f);
            Assert.That(manager.Inventory.Count("clean_water"), Is.EqualTo(1));
            Assert.That(manager.ProductionRemaining, Is.LessThan(0f));
            Assert.That(results.Count, Is.EqualTo(1));
            Assert.That(results[0].Produced.Single().itemId, Is.EqualTo("clean_water"));
        }

        [Test]
        public void ProductionReadyAwayFromFacilityRemainsPendingUntilPlayerReturns()
        {
            Purifier();
            Add("wood", 1); Add("polluted_water", 1);
            Assert.That(manager.ProductionService.TryStartPurification("purifier_basic", out var error), Is.True, error);
            Move(new Vector3(8f, .15f, -5f));
            manager.AdvanceGameTimeForTest(Recipe("clean_water_batch").productionSeconds + .01f);
            Assert.That(manager.Inventory.Count("clean_water"), Is.Zero, "Finished facility output must not teleport to a remote player.");
            Assert.That(manager.ProductionRemaining, Is.Zero);
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Message);
            Assert.That(saved.Data.production.readyToClaim, Is.True);
            Move(manager.PlayerBirthPosition);
            manager.AdvanceGameTimeForTest(.01f);
            Assert.That(manager.Inventory.Count("clean_water"), Is.EqualTo(1));
            Assert.That(manager.ProductionRemaining, Is.LessThan(0f));
        }

        [Test]
        public void ConfiguredRecipeInputsOutputsAndDurationDriveProductionInterface()
        {
            Purifier();
            var recipe = Recipe("clean_water_batch");
            recipe.inputs = new[] { new S1Amount { itemId = "wood", quantity = 2 }, new S1Amount { itemId = "polluted_water", quantity = 1 } };
            recipe.outputs = new[] { new S1Amount { itemId = "clean_water", quantity = 2 } };
            recipe.productionSeconds = 3f;
            Add("wood", 2); Add("polluted_water", 1);
            Assert.That(manager.ProductionService.TryStartPurification("purifier_basic", out var error), Is.True, error);
            Assert.That(manager.Inventory.Count("wood"), Is.Zero);
            manager.AdvanceGameTimeForTest(2.9f);
            Assert.That(manager.Inventory.Count("clean_water"), Is.Zero);
            manager.AdvanceGameTimeForTest(.11f);
            Assert.That(manager.Inventory.Count("clean_water"), Is.EqualTo(2));
        }

        [Test]
        public void RepeatingNonWaterSecondNodeThreeTimesStillGuaranteesFirstWater()
        {
            // Same drops as node02, deliberately never visiting the normal water node.
            var target = Target("QA_Repeated02", player.Position + Vector3.forward * 3f, false);
            target.Configure("QA_Repeated02", new[] { new S1Amount { itemId = "plastic", quantity = 2 }, new S1Amount { itemId = "fiber", quantity = 1 } }, false);
            Claim(target);
            Assert.That(manager.Inventory.Count("polluted_water"), Is.Zero);
            target.TickRefresh(S1ConfigRuntime.Current.salvageCooldown + .1f);
            Claim(target);
            Assert.That(manager.Inventory.Count("polluted_water"), Is.Zero);
            target.TickRefresh(S1ConfigRuntime.Current.salvageCooldown + .1f);
            Claim(target);
            Assert.That(manager.SalvageCount, Is.EqualTo(3));
            Assert.That(manager.Inventory.Count("polluted_water"), Is.EqualTo(1), "Third successful salvage must break the no-water route.");
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Message);
            Assert.That(saved.Data.hasObtainedPollutedWater, Is.True);
        }

        [Test]
        public void SaveRestorePreservesClaimedNodeCooldownInsteadOfRefreshingLoot()
        {
            const string id = "S1_Salvage_02";
            var existing = S1SalvageRuntime.Targets.FirstOrDefault(x => x.TargetId == id);
            var target = existing ?? Target(id, player.Position + Vector3.forward * 3f, false);
            var original = target.CaptureState();
            try
            {
                target.RestoreState(null);
                var position = target.transform.position + Vector3.back * 2f;
                position.y = .15f;
                Move(position);
                Claim(target);
                target.TickRefresh(4f);
                var remaining = target.RefreshRemaining;
                var saved = manager.Save();
                Assert.That(saved.Succeeded, Is.True, saved.Message);
                var loaded = new S1SaveService(savePath).Load();
                Assert.That(loaded.Succeeded, Is.True, loaded.Message);
                target.TickRefresh(100f);
                Assert.That(target.IsAvailable, Is.True);
                Restore(loaded.Data);
                Assert.That(target.Claimed, Is.True);
                Assert.That(target.IsAvailable, Is.False);
                Assert.That(target.RefreshRemaining, Is.EqualTo(remaining).Within(.001f));
                Assert.That(manager.SalvageService.TryStartSalvage(id, player.Position, Vector3.forward, out _), Is.False);
                target.TickRefresh(remaining - .1f);
                Assert.That(target.IsAvailable, Is.False);
                target.TickRefresh(.11f);
                Assert.That(target.IsAvailable, Is.True);
            }
            finally { if (existing != null) existing.RestoreState(original); }
        }

        [Test]
        public void LoadingAfterNightDeathCannotCountThatNightAsSurvived()
        {
            manager.AdvanceGameTimeForTest(S1ConfigRuntime.Current.daySeconds + 1f);
            Assert.That(manager.IsNight, Is.True);
            manager.ApplyEnemyDamage(1000f);
            Assert.That(manager.DeathCount, Is.EqualTo(1));
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Message);
            Assert.That(saved.Data.observedNight, Is.True);
            Assert.That(saved.Data.nightDeaths, Is.Zero, "Persist deaths counted at this night's beginning.");
            Restore(new S1SaveService(savePath).Load().Data);
            manager.AdvanceGameTimeForTest((float)(S1ConfigRuntime.Current.gameDaySeconds - manager.GameSeconds + .1d));
            Assert.That(manager.IsNight, Is.False);
            Assert.That(manager.FirstNightSurvived, Is.False, "Reload must not reset the night-start death baseline.");
        }

        [Test]
        public void FailingRestoreExtensionLeavesWorldUnchangedAndLocksPlayerAndSlot()
        {
            Purifier();
            Add("wood", 4);
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Message);
            var fileBefore = File.ReadAllBytes(savePath);
            var beforePosition = player.Position;
            var beforeInventory = Signature(manager.Inventory.ToEntries());
            var beforeFacility = root.GetComponentsInChildren<S1Facility>().Single();
            var candidate = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(saved.Data));
            candidate.position = new Vector3(8f, .15f, 5f);
            candidate.inventory = new List<S1InventoryEntry> { new S1InventoryEntry("hook", 1), new S1InventoryEntry("metal", 2) };
            candidate.facilities.Add(new S1FacilityState { facilityId = "workbench_basic", active = true,
                position = S1ConfigRuntime.Current.facilities.First(x => x.id == "workbench_basic").localAnchor });
            candidate.progressFlags.workbenchBuilt = true;
            var preparationCalled = false;
            var cancelled = false;
            S1GameManager.PrepareRestoreExtension = _ => { preparationCalled = true; throw new InvalidOperationException("QA_EXTENSION_PREPARE_FAILURE"); };
            S1GameManager.CancelPreparedRestore = () => cancelled = true;
            Restore(candidate);
            Assert.That(preparationCalled, Is.True);
            Assert.That(cancelled, Is.True);
            Assert.That(player.Position, Is.EqualTo(beforePosition));
            Assert.That(Signature(manager.Inventory.ToEntries()), Is.EqualTo(beforeInventory));
            Assert.That(manager.HasFacility("purifier_basic"), Is.True);
            Assert.That(manager.HasFacility("workbench_basic"), Is.False);
            Assert.That(root.GetComponentsInChildren<S1Facility>().Single(), Is.SameAs(beforeFacility));
            Assert.That(player.InputSuppressed, Is.True);
            Assert.That(manager.CanAct, Is.False);
            Assert.That(player.TryMove(Vector2.right, .25f, out _), Is.False, "The public motor must also respect the rejected-restore input lock.");
            Assert.That(player.Position, Is.EqualTo(beforePosition));
            Assert.That(manager.Save().Succeeded, Is.False);
            CollectionAssert.AreEqual(fileBefore, File.ReadAllBytes(savePath));
        }

        private S1SalvageTarget Target(string id, Vector3 position, bool water)
        {
            var target = Child(id).AddComponent<S1SalvageTarget>();
            target.transform.position = position;
            target.Configure(id, new[] { new S1Amount { itemId = "wood", quantity = 1 } }, water);
            return target;
        }
        private void Claim(S1SalvageTarget target)
        {
            Assert.That(manager.SalvageService.TryStartSalvage(target.TargetId, player.Position, target.transform.position - player.Position, out var error), Is.True, error);
            manager.AdvanceGameTimeForTest(S1ConfigRuntime.Current.salvageDuration + .01f);
            Assert.That(target.Claimed, Is.True);
        }
        private void Purifier() => manager.CompleteFacility("purifier_basic", S1ConfigRuntime.Current.facilities.First(x => x.id == "purifier_basic").localAnchor);
        private static S1RecipeDefinition Recipe(string id) => S1ConfigRuntime.Current.recipes.First(x => x.id == id);

        private GameObject Child(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform);
            return go;
        }
        private void Add(string id, int count) => Assert.That(manager.Inventory.TryAdd(id, count, out var error), Is.True, error);
        private void Move(Vector3 position) => Assert.That(player.SetSpawnState(position, Vector3.forward), Is.True);
        private int Stored(string id) => manager.StorageEntries.Where(x => x.itemId == id).Sum(x => x.quantity);
        private static string Signature(IEnumerable<S1InventoryEntry> entries) => string.Join("|", entries.OrderBy(x => x.itemId).Select(x => x.itemId + ":" + x.quantity));
        private void Restore(S1SaveData data) => typeof(S1GameManager).GetMethod("Restore", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(manager, new object[] { data });
    }
}
