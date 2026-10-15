#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using Aqua.Core;
using Aqua.Input;
using Aqua.S1;
using Aqua.S3;
using Aqua.S4;
using Aqua.SceneFlow;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S4
{
    public sealed class S4RealHullSceneIntegrationTests : InputTestFixture
    {
        private S1GameManager manager;
        private S3BuildController controller;
        private S4HullTideSession session;
        private S4TideHazardDefinition definition;
        private S4HullTideSaveService pairedSaves;
        private S1SaveService baseSaves;
        private Func<bool> previousEncounterOverride;

        [UnitySetUp]
        public IEnumerator LoadRealS3Scene()
        {
            Time.timeScale = 1f;
            previousEncounterOverride = S1GameManager.EncounterReadyOverride;
            S1GameManager.EncounterReadyOverride = () => false;
            foreach (var bootstrap in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None)) Object.Destroy(bootstrap.gameObject);
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None)) Object.Destroy(input.gameObject);
            yield return null;
            var directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../Evidence/S4_003_HullIntegration_20261006/SceneSlots",
                TestContext.CurrentContext.Test.Name + "_" + Guid.NewGuid().ToString("N")));
            baseSaves = new S1SaveService(Path.Combine(directory, "isolated-s3-base.json"));
            pairedSaves = new S4HullTideSaveService(Path.Combine(directory, "session.s4-expedition.json"));
            SceneManager.sceneLoaded += BindIsolatedBaseSlot;
            S1Session.PrepareNewGame();
            yield return SceneManager.LoadSceneAsync("Boot");
            yield return Until(() => SceneManager.GetActiveScene().name == "Title" && S0WorldState.Current == GameStateId.Title &&
                S0Bootstrap.Instance != null && !S0Bootstrap.Instance.IsLoading && S0InputService.Instance != null && S0InputService.Instance.IsReady,
                "Boot -> Title");
            // Integration fixture uses the public game loader, not synthetic title input in UnitySetUp.
            // Existing S3 input regression tests continue to cover the title confirmation path.
            S0Bootstrap.Instance.LoadScene("S1Gameplay");
            yield return Until(() => SceneManager.GetActiveScene().name == "S1Gameplay" &&
                Object.FindFirstObjectByType<S3BuildController>()?.IsInitialized == true, "Real S3 hull initialization");
            manager = Object.FindFirstObjectByType<S1GameManager>(); controller = Object.FindFirstObjectByType<S3BuildController>();
            Assert.That(manager.Player.SetSpawnState(manager.PlayerBirthPosition, Vector3.forward), Is.True);
            definition = JsonUtility.FromJson<S4TideHazardDefinition>(AssetDatabase.LoadAssetAtPath<TextAsset>(
                "Assets/Data/S4/S4ShallowsHazard.json").text);
            definition.profileId += ".hull_integration_test";
            definition.normalSeconds = 2; definition.warningSeconds = 3; definition.lowTideSeconds = 12;
            definition.contactGraceSeconds = 2; definition.damageIntervalSeconds = 1;
            session = new S4HullTideSession(controller.Hull, definition);
            Assert.That(session.TryEnter(out var error), Is.True, error);
        }
        private void BindIsolatedBaseSlot(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "S1Gameplay") return;
            var owner = Object.FindFirstObjectByType<S1GameManager>();
            owner.Configure(null, owner.Player, Object.FindFirstObjectByType<S1HudController>(),
                GameObject.Find("S1_Raft").transform, GameObject.Find("S1_Facilities").transform,
                GameObject.Find("S1_Enemies").transform, baseSaves);
        }
        private void Advance(double seconds, bool exposed = true)
        {
            while (seconds > 1e-9)
            {
                var step = Math.Min(seconds, 0.25);
                Assert.That(session.TryAdvance(step, exposed, manager.IsPaused, out var error), Is.True, error); seconds -= step;
            }
        }
        [UnityTest]
        public IEnumerator HazardDamageAndMovementUseTheLiveControllerHullAndS3SaveCapture()
        {
            var hull = controller.Hull; var speed = hull.Movement(Vector2.right, 1).magnitude;
            Advance(8);
            Assert.That(controller.Hull, Is.SameAs(hull)); Assert.That(hull.Health, Is.EqualTo(96));
            Assert.That(hull.Movement(Vector2.right, 1).magnitude, Is.EqualTo(speed * 0.45f).Within(0.001));
            var saved = manager.Save(); Assert.That(saved.Succeeded, Is.True, saved.Message);
            Assert.That(saved.Data.baseWorld.hullHealth, Is.EqualTo(hull.Health));
            Advance(0.25, false); Assert.That(hull.Movement(Vector2.right, 1).magnitude, Is.EqualTo(speed).Within(0.001));
            yield return null;
        }
        [UnityTest]
        public IEnumerator RealManagerPauseDoesNotSaveAndExplicitSaveUsesOnlyTheIsolatedSlot()
        {
            Advance(8); var before = JsonUtility.ToJson(session.Capture()); manager.SetPausedForTest(true);
            Assert.That(manager.IsPaused, Is.True); Advance(1); yield return null;
            Assert.That(JsonUtility.ToJson(session.Capture()), Is.EqualTo(before));
            Assert.That(baseSaves.Load().Succeeded, Is.False, "Pausing alone must not create a save.");
            Assert.That(manager.Save().Succeeded, Is.True);
            Assert.That(baseSaves.Load().Succeeded, Is.True, "Explicit save must target the isolated evidence slot.");
            manager.SetPausedForTest(false); Advance(1); Assert.That(controller.Hull.Health, Is.EqualTo(92));
        }
        [UnityTest]
        public IEnumerator FullS3RestoreRequiresExplicitRebindingAndPairedRestoreDoesNotLoseModules()
        {
            Advance(7.5); var paired = session.Capture(); var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Message); var oldHull = controller.Hull; var modules = controller.Construction.Modules.Count;
            Advance(0.5); Assert.That(oldHull.Health, Is.EqualTo(96));
            var commit = controller.PrepareRestore(saved.Data); commit();
            Assert.That(controller.Hull, Is.Not.SameAs(oldHull)); session.Dispose();
            session = new S4HullTideSession(controller.Hull, definition);
            Assert.That(session.TryRestore(paired, out var error), Is.True, error); Advance(0.5);
            Assert.That(controller.Hull.Health, Is.EqualTo(96)); Assert.That(controller.Construction.Modules.Count, Is.EqualTo(modules));
            Assert.That(controller.Hull.EnvironmentMovementMultiplier, Is.EqualTo(0.45f)); yield return null;
        }
        [UnityTest]
        public IEnumerator PairedDiskRestoreOnTheLiveHullIsAtomicAndCorruptionCannotRepairIt()
        {
            Advance(7.5); Assert.That(pairedSaves.Save(session).Succeeded, Is.True); Advance(0.5);
            Assert.That(controller.Hull.Health, Is.EqualTo(96));
            Assert.That(pairedSaves.LoadAndRestore(session).Succeeded, Is.True); Assert.That(controller.Hull.Health, Is.EqualTo(100));
            Advance(0.5); var before = JsonUtility.ToJson(session.Capture()); File.WriteAllText(pairedSaves.Path, "corrupt.test.slot");
            Assert.That(pairedSaves.LoadAndRestore(session).Succeeded, Is.False);
            Assert.That(JsonUtility.ToJson(session.Capture()), Is.EqualTo(before)); yield return null;
        }
        [UnityTest]
        public IEnumerator LiveHullDeathStopsMovementAndDoesNotRepeatSettlementAfterRestore()
        {
            var deaths = 0; session.Target.Died += _ => deaths++;
            session.Target.ApplyDamage(new S4DamagePacket("hazard:shallows:tidal_grounding", session.Target.TargetId, S4DamageType.Environment, 100));
            var dead = session.Capture(); Assert.That(session.TryRestore(dead, out _), Is.True); Advance(1);
            Assert.That(controller.Hull.Health, Is.Zero); Assert.That(controller.Hull.Movement(Vector2.right, 1), Is.EqualTo(Vector3.zero));
            Assert.That(deaths, Is.EqualTo(1)); Assert.That(session.TryEnter(out _), Is.False); yield return null;
        }
        [UnityTearDown]
        public IEnumerator CleanUp()
        {
            SceneManager.sceneLoaded -= BindIsolatedBaseSlot;
            session?.Dispose(); session = null;
            if (manager != null && manager.IsPaused) manager.SetPausedForTest(false);
            S1GameManager.EncounterReadyOverride = previousEncounterOverride;
            Time.timeScale = 1f; S1Session.PrepareNewGame();
            var gameplay = SceneManager.GetSceneByName("S1Gameplay");
            if (gameplay.IsValid() && gameplay.isLoaded)
            {
                var cleanup = SceneManager.CreateScene("S4HullIntegrationCleanup"); SceneManager.SetActiveScene(cleanup);
                yield return SceneManager.UnloadSceneAsync(gameplay);
            }
            foreach (var bootstrap in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None)) Object.Destroy(bootstrap.gameObject);
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None)) Object.Destroy(input.gameObject);
            yield return null;
        }
        public override void TearDown()
        {
            base.TearDown();
        }
        private static IEnumerator Until(Func<bool> predicate, string step)
        {
            var deadline = Time.realtimeSinceStartup + 20;
            while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(predicate(), Is.True, step);
        }
    }
}
#endif
