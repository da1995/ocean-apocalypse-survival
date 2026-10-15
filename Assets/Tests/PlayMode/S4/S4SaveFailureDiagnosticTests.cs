#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S4
{
    // Diagnostic-only: reproduces the manual-play save flow (base + each region
    // expedition) and records the exact S1SaveResult code so the real save
    // failure cause can be pinned without guessing. Not a behavioural gate.
    public sealed class S4SaveFailureDiagnosticTests : InputTestFixture
    {
        private S1GameManager manager;
        private S3BuildController controller;
        private S4RegionExpeditionController expedition;
        private S1SaveService saves;
        private string savePath;
        private readonly List<string> log = new List<string>();
        private int saveFailures;

        [UnityTest]
        public IEnumerator CaptureSaveCodesAcrossBaseAndEveryRegion()
        {
            yield return LoadRealScene();
            expedition = Object.FindFirstObjectByType<S4RegionExpeditionController>();
            Record("base/fresh", null);

            // Reach a real steerable state: campfire + one completed extended deck.
            GrantRecipe(S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.Campfire));
            if (!controller.TryBuildLegacyCampfire(out var campfireError)) log.Add("campfire-fail:" + campfireError);
            manager.AdvanceGameTimeForTest(S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.Campfire).productionSeconds + 0.1f);
            GrantRecipe(S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.DeckPanel));
            if (controller.TryBuildDeckForTest(new Vector2Int(0, 4), out var deckError))
            {
                manager.AdvanceGameTimeForTest(S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.DeckPanel).productionSeconds + 0.1f);
                Record("base/with-extra-deck", null);
            }
            else log.Add("deck-build-skip:" + deckError);

            // Carry every gate item so expedition entry is never blocked.
            foreach (var gateItem in new[] { "hook", "raincoat", "basic_tool" })
                manager.Inventory.TryAdd(gateItem, 2, out _);

            var raft = controller.RaftRoot;
            var deckCell = new Vector2Int(0, 0);
            foreach (var regionId in S4RegionIds.All)
            {
                // Drop the raft onto the authored base entry portal and stand the
                // player on a completed deck cell, then use the real entry API.
                var entry = expedition.BaseEntryWorldPosition(regionId);
                raft.position = new Vector3(entry.x, raft.position.y, entry.z);
                manager.Player.SetSpawnState(raft.TransformPoint(S3GridCoordinates.CellCenterLocal(deckCell)), Vector3.forward);
                Physics.SyncTransforms();
                Record("base/at-entry/" + regionId, null);

                if (!expedition.EnterRegion(regionId, out var enterError))
                {
                    log.Add("enter-fail:" + regionId + ":" + enterError + " | status=" + manager.Status);
                    continue;
                }
                Record("expedition/entered/" + regionId, raft.position);

                // Move the raft toward the region interior, as an explorer would.
                var exit = expedition.RegionExitWorldPosition(regionId);
                raft.position = new Vector3(exit.x, raft.position.y, exit.z);
                manager.Player.SetSpawnState(raft.TransformPoint(S3GridCoordinates.CellCenterLocal(deckCell)), Vector3.forward);
                Physics.SyncTransforms();
                Record("expedition/moved/" + regionId, raft.position);

                if (!expedition.ExitRegion(out var exitError))
                    log.Add("exit-fail:" + regionId + ":" + exitError + " | status=" + manager.Status);
                yield return null;
            }

            // Back at base: reproduce an in-progress craft job at save time, the
            // common real-play state the existing regression never saves within.
            raft.position = new Vector3(-4f, raft.position.y, 2f);
            manager.Player.SetSpawnState(raft.TransformPoint(S3GridCoordinates.CellCenterLocal(deckCell)), Vector3.forward);
            Physics.SyncTransforms();
            manager.Inventory.Clear();
            var workbench = S1ConfigRuntime.Current.recipes.First(r => r.id == "workbench_basic");
            foreach (var input in workbench.inputs) manager.Inventory.TryAdd(input.itemId, input.quantity, out _);
            if (manager.TryBuildNextFacility())
            {
                manager.AdvanceGameTimeForTest(workbench.productionSeconds + 0.1f);
                Record("base/workbench-built", null);
                manager.Inventory.Clear();
                manager.Inventory.TryAdd("metal", 1, out _);
                if (controller.TryProduceAmmoPack())
                {
                    Record("base/craft-job-active", null);
                    manager.AdvanceGameTimeForTest(1f);
                    Record("base/craft-job-midway", null);
                }
                else log.Add("ammo-produce-fail:" + manager.Status);
            }
            else log.Add("workbench-build-fail:" + manager.Status);

            // Round-trip: save, then load+restore through the real pipeline and
            // confirm the restored session is not rejected back to a new game.
            var roundTrip = manager.Save();
            log.Add("roundtrip/save => " + (roundTrip.Succeeded ? "OK" : "FAIL") + " " + roundTrip.Code + " / " + roundTrip.Message);
            if (!roundTrip.Succeeded) saveFailures++;
            if (roundTrip.Succeeded)
            {
                var loaded = saves.Load();
                log.Add("roundtrip/load => " + (loaded.Succeeded ? "OK" : "FAIL") + " " + loaded.Code + " / " + loaded.Message);
                if (!loaded.Succeeded) saveFailures++;
            }
            yield return null;

            foreach (var line in log) TestContext.WriteLine("SAVEDIAG " + line);
            Assert.That(saveFailures, Is.EqualTo(0), "A save/load was rejected during base+region sweep:\n" + string.Join("\n", log));
            Assert.Pass(string.Join("\n", log));
        }

        private void GrantRecipe(S1RecipeDefinition recipe)
        {
            if (recipe?.inputs == null) return;
            foreach (var input in recipe.inputs) manager.Inventory.TryAdd(input.itemId, input.quantity, out _);
        }

        private void Record(string label, Vector3? raftPos)
        {
            string code;
            try
            {
                var r = manager.Save();
                if (!r.Succeeded) saveFailures++;
                code = (r.Succeeded ? "OK " : "FAIL ") + r.Code + " / " + r.Message;
            }
            catch (Exception ex) { saveFailures++; code = "THROW " + ex.GetType().Name + ": " + ex.Message; }
            var pos = raftPos.HasValue ? raftPos.Value : controller.RaftRoot.position;
            log.Add(label + " => " + code + "  [raft=" + pos.ToString("F2") +
                " oceanWorldEnabled=" + AquaOceanWorld.Enabled + " inExp=" + (expedition != null && expedition.InExpedition) + "]");
        }

        [UnityTest]
        public IEnumerator CaptureSaveCodesAcrossBaseProgression()
        {
            yield return LoadRealScene();
            expedition = Object.FindFirstObjectByType<S4RegionExpeditionController>();
            var deckCell = new Vector2Int(0, 0);
            manager.Player.SetSpawnState(controller.RaftRoot.TransformPoint(S3GridCoordinates.CellCenterLocal(deckCell)), Vector3.forward);
            Physics.SyncTransforms();
            Record("prog/fresh", null);

            GrantRecipe(S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.Campfire));
            if (controller.TryBuildLegacyCampfire(out var campfireError))
            {
                Record("prog/campfire-queued", null);
                manager.AdvanceGameTimeForTest(S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.Campfire).productionSeconds + 0.1f);
                Record("prog/campfire-built", null);
            }
            else log.Add("campfire-fail:" + campfireError + " | status=" + manager.Status);

            foreach (var facilityId in new[] { "purifier_basic", "workbench_basic", "storage_basic" })
            {
                manager.Inventory.Clear();
                var recipe = S1ConfigRuntime.Current.recipes.First(r => r.id == facilityId);
                foreach (var input in recipe.inputs) manager.Inventory.TryAdd(input.itemId, input.quantity, out _);
                if (!manager.TryBuildNextFacility()) { log.Add("facility-fail:" + facilityId + " | status=" + manager.Status); continue; }
                Record("prog/" + facilityId + "-queued", null);
                manager.AdvanceGameTimeForTest(recipe.productionSeconds + 0.1f);
                Record("prog/" + facilityId + "-built", null);
            }

            manager.Inventory.Clear();
            manager.Inventory.TryAdd("metal", 1, out _);
            if (controller.TryProduceAmmoPack())
            {
                Record("prog/ammo-job-active", null);
                manager.AdvanceGameTimeForTest(1f);
                Record("prog/ammo-job-midway", null);
                manager.AdvanceGameTimeForTest(5f);
                Record("prog/ammo-job-done", null);
            }
            else log.Add("ammo-fail | status=" + manager.Status);

            foreach (var line in log) TestContext.WriteLine("SAVEDIAG " + line);
            Assert.That(saveFailures, Is.EqualTo(0), "A save was rejected during base progression:\n" + string.Join("\n", log));
            Assert.Pass(string.Join("\n", log));
        }

        [UnityTest]
        public IEnumerator RestoreRealBuildSaveFileAndResave()
        {
            // The exact file the player's build wrote (editor persistentDataPath ==
            // build persistentDataPath because companyName/productName match).
            var realPath = Path.Combine(Application.persistentDataPath, "s1_slot0.json");
            log.Add("real-path=" + realPath + " exists=" + File.Exists(realPath));
            if (!File.Exists(realPath))
            {
                foreach (var line in log) TestContext.WriteLine("SAVEDIAG " + line);
                Assert.Ignore("No real build save present at " + realPath);
                yield break;
            }

            // Boot a fresh game first so runtime config is initialized exactly as on
            // the title screen, then read the real file under those conditions.
            yield return LoadRealScene();

            var realService = new S1SaveService(realPath);
            var loaded = realService.Load();
            log.Add("real/load => " + (loaded.Succeeded ? "OK" : "FAIL") + " " + loaded.Code + " / " + loaded.Message);
            if (loaded.Data != null)
            {
                var validation = realService.Validate(loaded.Data);
                log.Add("real/validate => " + (validation.Succeeded ? "OK" : "FAIL") + " " + validation.Code + " / " + validation.Message);
            }
            if (loaded.Data == null)
            {
                // Load rejected the real file: the title screen would silently fall
                // back to a fresh game, matching "再次读取存档会返回原始刚进入游戏".
                foreach (var line in log) TestContext.WriteLine("SAVEDIAG " + line);
                Assert.Fail("real save rejected by Load: " + loaded.Code + " / " + loaded.Message + "\n" + string.Join("\n", log));
                yield break;
            }

            // Drive the real title "继续" path: arm the session and reload gameplay so
            // S1GameManager.Start() takes it, then read the committed state. Wait for a
            // genuinely new manager instance so we never read the pre-reload fresh game.
            var staleManager = manager;
            S1Session.PrepareContinue(loaded.Data);
            S0Bootstrap.Instance.LoadScene("S1Gameplay");
            yield return null;
            yield return Until(() => SceneManager.GetActiveScene().name == "S1Gameplay" &&
                !S0Bootstrap.Instance.IsLoading &&
                Object.FindFirstObjectByType<S1GameManager>() is var m && m != null && m != staleManager &&
                Object.FindFirstObjectByType<S3BuildController>()?.IsInitialized == true, "S1Gameplay continue-reload");
            manager = Object.FindFirstObjectByType<S1GameManager>();
            controller = Object.FindFirstObjectByType<S3BuildController>();
            expedition = Object.FindFirstObjectByType<S4RegionExpeditionController>();
            yield return null;
            log.Add("restore/status => " + manager.Status);
            log.Add("restore/canAct => " + manager.CanAct);

            // If restore was rejected, every subsequent save is poisoned and the user
            // is dropped onto a fresh game — the reported "保存存档失败" symptom chain.
            var resave = manager.Save();
            log.Add("restore/resave => " + (resave.Succeeded ? "OK" : "FAIL") + " " + resave.Code + " / " + resave.Message);

            foreach (var line in log) TestContext.WriteLine("SAVEDIAG " + line);
            Assert.Pass(string.Join("\n", log));
        }

        private IEnumerator LoadRealScene(S1SaveData continueData = null)
        {
            Time.timeScale = 1f;
            foreach (var bootstrap in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None)) Object.Destroy(bootstrap.gameObject);
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None)) Object.Destroy(input.gameObject);
            yield return null;
            savePath = Path.Combine(Path.GetTempPath(), "aqua-s4-savediag-" + Guid.NewGuid().ToString("N") + ".json");
            saves = new S1SaveService(savePath);
            SceneManager.sceneLoaded += BindIsolatedSaveService;
            S1Session.PrepareNewGame();
            yield return SceneManager.LoadSceneAsync("Boot");
            yield return Until(() => SceneManager.GetActiveScene().name == "Title" && S0WorldState.Current == GameStateId.Title &&
                S0Bootstrap.Instance != null && !S0Bootstrap.Instance.IsLoading && S0InputService.Instance != null && S0InputService.Instance.IsReady, "Boot -> Title");
            S1GameManager.EncounterReadyOverride = () => false;
            // Arm the Continue session right before the gameplay scene starts so
            // S1GameManager.Start() takes it exactly as the real title "继续" does.
            if (continueData != null) S1Session.PrepareContinue(continueData);
            S0Bootstrap.Instance.LoadScene("S1Gameplay");
            yield return Until(() => SceneManager.GetActiveScene().name == "S1Gameplay" &&
                Object.FindFirstObjectByType<S3BuildController>()?.IsInitialized == true, "S1Gameplay init");
            manager = Object.FindFirstObjectByType<S1GameManager>();
            controller = Object.FindFirstObjectByType<S3BuildController>();
            Assert.That(manager.Player.SetSpawnState(manager.PlayerBirthPosition, Vector3.forward), Is.True);
            yield return null;
        }

        private void BindIsolatedSaveService(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "S1Gameplay") return;
            var owner = Object.FindFirstObjectByType<S1GameManager>();
            owner.Configure(null, owner.Player, Object.FindFirstObjectByType<S1HudController>(),
                GameObject.Find("S1_Raft").transform, GameObject.Find("S1_Facilities").transform,
                GameObject.Find("S1_Enemies").transform, saves);
        }

        [UnityTearDown]
        public IEnumerator CleanUp()
        {
            S1GameManager.EncounterReadyOverride = null;
            SceneManager.sceneLoaded -= BindIsolatedSaveService;
            Time.timeScale = 1f;
            S1Session.PrepareNewGame();
            var gameplay = SceneManager.GetSceneByName("S1Gameplay");
            if (gameplay.IsValid() && gameplay.isLoaded)
            {
                var cleanup = SceneManager.CreateScene("S4SaveDiagCleanup");
                SceneManager.SetActiveScene(cleanup);
                yield return SceneManager.UnloadSceneAsync(gameplay);
            }
            foreach (var bootstrap in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None)) Object.Destroy(bootstrap.gameObject);
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None)) Object.Destroy(input.gameObject);
            yield return null;
            if (!string.IsNullOrEmpty(savePath))
            {
                foreach (var suffix in new[] { "", ".tmp", ".bak" })
                    if (File.Exists(savePath + suffix)) File.Delete(savePath + suffix);
            }
        }

        private static IEnumerator Until(Func<bool> condition, string label)
        {
            var deadline = Time.realtimeSinceStartup + 30f;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > deadline) Assert.Fail("Timed out waiting for " + label);
                yield return null;
            }
        }
    }
}
#endif
