using System;
using System.Collections;
using System.IO;
using System.Linq;
using Aqua.Core;
using Aqua.Data;
using Aqua.S1;
using Aqua.S3;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S1
{
    // Component integration with explicit fixture positioning/time; never counted as a player run.
    // Real-input two-process acceptance is implemented separately by S1AcceptanceProbe.
    public sealed class S1GoldenPathTests
    {
        [UnityTest]
        public IEnumerator ConfiguredS1SystemsIntegrateAndPersistInScene()
        {
            Assert.That(S0RuntimeConfig.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json"), out var e0), Is.True, e0);
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            Assert.That(S1ConfigRuntime.Initialize(asset, out var e1), Is.True, e1);
            S1Session.PrepareNewGame();
            SceneManager.LoadScene("S1Gameplay");
            S1GameManager manager = null;
            for (var frame = 0; frame < 180; frame++)
            {
                manager = Object.FindFirstObjectByType<S1GameManager>();
                if (manager?.Inventory?.Count("hook") == 1) break;
                yield return null;
            }
            Assert.That(manager?.Player, Is.Not.Null);
            var path = Path.Combine(Application.temporaryCachePath, "aqua-s1-scene-qa-" + Guid.NewGuid().ToString("N") + ".json");
            manager.Configure(asset, manager.Player, Object.FindFirstObjectByType<S1HudController>(),
                GameObject.Find("S1_Raft").transform, GameObject.Find("S1_Facilities").transform,
                GameObject.Find("S1_Enemies").transform, new S1SaveService(path));
            manager.enabled = false;
            S0WorldState.Current = GameStateId.Gameplay;
            var priorSaveExtension = S1GameManager.SaveExtender;
            S1GameManager.SaveExtender = null;
            try
            {
                foreach (var number in new[] { 1, 2, 3 }) Salvage(manager, number);
                Assert.That(manager.SalvageCount, Is.EqualTo(3));
                Assert.That(manager.Inventory.Count("polluted_water"), Is.GreaterThan(0));
                Assert.That(manager.TryUseItem("polluted_water").Code, Is.EqualTo("S1_POLLUTED_WATER_UNSAFE"));
                Move(manager, manager.PlayerBirthPosition);
                var baseController = Object.FindFirstObjectByType<S3BuildController>();
                if (baseController != null)
                {
                    var campfireRecipe = S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.Campfire);
                    foreach (var amount in campfireRecipe.inputs)
                        Assert.That(manager.Inventory.TryAdd(amount.itemId, amount.quantity, out var error), Is.True, error);
                    Assert.That(baseController.TryBuildLegacyCampfire(out var fireError), Is.True, fireError);
                    Assert.That(baseController.CampfireCompleted, Is.False);
                    manager.AdvanceGameTimeForTest(campfireRecipe.productionSeconds + .01f);
                    Assert.That(baseController.CampfireCompleted, Is.True);
                }
                Build(manager, "purifier_basic");
                Assert.That(manager.ProductionService.TryStartPurification("purifier_basic", out var waterError), Is.True, waterError);
                manager.AdvanceGameTimeForTest(Recipe("clean_water_batch").productionSeconds - .1f);
                Assert.That(manager.Inventory.Count("clean_water"), Is.Zero);
                manager.AdvanceGameTimeForTest(.11f);
                Assert.That(manager.Inventory.Count("clean_water"), Is.EqualTo(1));
                Assert.That(manager.TryUseItem("clean_water").Succeeded, Is.True);
                Assert.That(manager.TryUseItem("canned_food").Succeeded, Is.True);
                Salvage(manager, 4);
                Move(manager, manager.PlayerBirthPosition);
                Build(manager, "workbench_basic");
                Assert.That(manager.TryCraftTool(), Is.True, manager.Status);
                Assert.That(manager.Inventory.Count("basic_tool"), Is.Zero, "Tool must wait for production.");
                manager.AdvanceGameTimeForTest(Recipe("basic_tool").productionSeconds + .01f);
                Assert.That(manager.Inventory.Count("basic_tool"), Is.EqualTo(1));
                manager.SpawnEnemyForTest();
                var enemy = Object.FindObjectsByType<S1Enemy>(FindObjectsSortMode.None).First(x => !x.IsDead);
                for (var hit = 0; hit < 20 && !enemy.IsDead; hit++) enemy.ApplyDamage(S1ConfigRuntime.Current.weaponDamage);
                Assert.That(manager.EnemyResolved, Is.True);
                // Arrival accounting observes a real Update outside base; fixture teleports
                // alone must not fabricate a departure event or bypass the initial-arrival gate.
                Move(manager, new Vector3(3f, .15f, 2f));
                manager.enabled = true;
                yield return null;
                manager.enabled = false;
                Move(manager, manager.PlayerBirthPosition);
                Assert.That(manager.TryReturnToRaft(), Is.True);
                Assert.That(manager.TryReturnToRaft(), Is.False);
                while (manager.Inventory.Count("plastic") < 4) Salvage(manager, 2);
                while (manager.Inventory.Count("wood") < 6) Salvage(manager, 5);
                Move(manager, manager.PlayerBirthPosition);
                Build(manager, "storage_basic");
                Assert.That(manager.TryTransferStorage("metal", 1, true), Is.True);
                Assert.That(manager.TryTransferStorage("metal", 1, false), Is.True);
                var pausedAt = manager.GameSeconds;
                manager.SetPausedForTest(true);
                manager.AdvanceGameTimeForTest(20f);
                Assert.That(manager.GameSeconds, Is.EqualTo(pausedAt));
                manager.SetPausedForTest(false);
                manager.AdvanceGameTimeForTest((float)(S1ConfigRuntime.Current.daySeconds + 1 - manager.GameSeconds));
                Assert.That(manager.IsNight, Is.True);
                manager.AdvanceGameTimeForTest(S1ConfigRuntime.Current.gameDaySeconds - S1ConfigRuntime.Current.daySeconds + 1f);
                Assert.That(manager.FirstNightSurvived, Is.True);
                var save = manager.Save();
                Assert.That(save.Succeeded, Is.True, save.Message);
                var load = new S1SaveService(path).Load();
                Assert.That(load.Succeeded, Is.True, load.Message);
                Assert.That(load.Data.firstNightSurvived, Is.True);
                Assert.That(load.Data.facilities.Count, Is.EqualTo(3));
                Assert.That(load.Data.inventory.Sum(x => x.quantity), Is.EqualTo(save.Data.inventory.Sum(x => x.quantity)));
                Move(manager, new Vector3(7f, .15f, 5f));
                manager.ApplyEnemyDamage(1000f);
                Assert.That(manager.IsDead, Is.False, "Immediate respawn is separate from unclaimed cargo.");
                Assert.That(manager.CanAct, Is.True);
                Assert.That(Vector3.Distance(manager.Player.Position, manager.PlayerBirthPosition), Is.LessThan(.01f));
                Move(manager, manager.RecoveryPosition);
                if (manager.RecoveryItemCount > 0) Assert.That(manager.TryClaimRecoveryForTest(), Is.True);
                Assert.That(manager.TryClaimRecoveryForTest(), Is.False);
            }
            finally
            {
                S1GameManager.SaveExtender = priorSaveExtension;
                manager.enabled = false;
                Time.timeScale = 1f;
                S0WorldState.Current = GameStateId.Gameplay;
                if (File.Exists(path)) File.Delete(path);
                if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
            }
        }
        private static void Salvage(S1GameManager manager, int number)
        {
            var id = "S1_Salvage_" + number.ToString("00");
            var target = Object.FindObjectsByType<S1SalvageTarget>(FindObjectsSortMode.None).First(x => x.TargetId == id);
            if (!target.IsAvailable) target.TickRefresh(S1ConfigRuntime.Current.salvageCooldown + 1f);
            var position = target.transform.position + Vector3.back * 2f;
            position.y = .15f;
            Move(manager, position);
            var before = manager.SalvageCount;
            Assert.That(manager.SalvageService.TryStartSalvage(id, manager.Player.Position, Vector3.forward, out var error), Is.True, error);
            Assert.That(manager.SalvageService.TryStartSalvage(id, manager.Player.Position, Vector3.forward, out _), Is.False);
            manager.AdvanceGameTimeForTest(S1ConfigRuntime.Current.salvageDuration + .01f);
            Assert.That(manager.SalvageCount, Is.EqualTo(before + 1), manager.Status);
        }
        private static void Move(S1GameManager manager, Vector3 position) => Assert.That(manager.Player.SetSpawnState(position, Vector3.forward), Is.True);
        private static S1RecipeDefinition Recipe(string id) => S1ConfigRuntime.Current.recipes.First(x => x.id == id);
        private static void Build(S1GameManager manager, string id)
        {
            Assert.That(manager.TryBuildNextFacility(), Is.True, manager.Status);
            Assert.That(manager.HasFacility(id), Is.False, "Facility must wait for configured build time.");
            manager.AdvanceGameTimeForTest(Recipe(id).productionSeconds + .01f);
            Assert.That(manager.HasFacility(id), Is.True);
        }
    }
}
