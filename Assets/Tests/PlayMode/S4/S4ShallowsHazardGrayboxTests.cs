#if UNITY_EDITOR
using System.Collections;
using Aqua.S4;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S4
{
    public sealed class S4ShallowsHazardGrayboxTests : InputTestFixture
    {
        private S4ShallowsHazardGrayboxController controller;
        private IEnumerator Load()
        {
            var operation = EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Scenes/S4/S4ShallowsHazardGraybox.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return operation;
            yield return null;
            controller = Object.FindFirstObjectByType<S4ShallowsHazardGrayboxController>();
            Assert.That(controller, Is.Not.Null);
            Assert.That(controller.Ready, Is.True);
            controller.RestartTechnicalSession();
        }
        private void Warp(Vector3 position)
        {
            controller.Actor.enabled = false;
            controller.Actor.transform.position = new Vector3(position.x, 0.25f, position.z);
            controller.Actor.enabled = true; Physics.SyncTransforms();
        }
        private void Advance(float seconds)
        {
            for (var index = 0; index < Mathf.RoundToInt(seconds * 4f); index++) controller.AdvanceFrame(0.25f, Vector2.zero);
        }
        [UnityTest]
        public IEnumerator InputBindingMovesTheIndependentTestHull()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            yield return Load();
            yield return null; // Release latch observes a neutral input sample after test-session reset.
            var before = controller.Actor.transform.position;
            Press(keyboard.wKey);
            for (var index = 0; index < 8; index++) yield return null;
            Release(keyboard.wKey);
            Assert.That(Vector3.Distance(before, controller.Actor.transform.position), Is.GreaterThan(0.05f));
            Assert.That(controller.Status, Is.EqualTo("Technical Graybox - not final art"));
            Assert.That(controller.PreviewTimings, Is.True, "Fast timings are only a labeled technical preview.");
        }
        [UnityTest]
        public IEnumerator PauseStopsMovementClockAndDamage()
        {
            yield return Load();
            Advance(20f);
            Warp(controller.DangerPosition + new Vector3(0f, 0f, -1.8f));
            Advance(6.5f); controller.SetPaused(true);
            var before = controller.Actor.transform.position;
            var time = controller.Hazard.ElapsedSeconds; var health = controller.Hull.Health;
            for (var index = 0; index < 40; index++) controller.AdvanceFrame(0.25f, Vector2.one);
            yield return null;
            Assert.That(controller.Hazard.ElapsedSeconds, Is.EqualTo(time));
            Assert.That(controller.Hull.Health, Is.EqualTo(health));
            Assert.That(controller.Actor.transform.position, Is.EqualTo(before));
        }
        [UnityTest]
        public IEnumerator ContactWarningPrecedesSlowdownAndRealContractDamage()
        {
            yield return Load();
            Advance(20f);
            Warp(controller.DangerPosition + new Vector3(0f, 0f, -1.8f));
            Advance(0.25f);
            Assert.That(controller.Hazard.ContactWarningSeconds, Is.GreaterThan(5f));
            Assert.That(controller.Hull.Health, Is.EqualTo(100f));
            Advance(6f);
            Assert.That(controller.Hazard.MovementMultiplier, Is.EqualTo(0.45f));
            Assert.That(controller.Hull.Health, Is.EqualTo(100f));
            Advance(2f);
            Assert.That(controller.Hull.Health, Is.EqualTo(96f));
            Warp(new Vector3(3f, 0f, -5.4f)); Advance(3f);
            Assert.That(controller.Hazard.MovementMultiplier, Is.EqualTo(1f));
            Assert.That(controller.Hull.Health, Is.EqualTo(96f), "Safe retreat cannot receive queued damage.");
        }
        [UnityTest]
        public IEnumerator EvacuationRequiresExitProximityAndStopsTheRegion()
        {
            yield return Load();
            Assert.That(controller.TryEvacuate(), Is.False);
            Warp(controller.ExitPosition);
            Assert.That(controller.TryEvacuate(), Is.True);
            Assert.That(controller.TryEvacuate(), Is.False);
            var time = controller.Hazard.ElapsedSeconds; var before = controller.Actor.transform.position;
            controller.AdvanceFrame(1f, Vector2.one);
            Assert.That(controller.Evacuated, Is.True);
            Assert.That(controller.Hazard.Phase, Is.EqualTo(S4TidePhase.Dormant));
            Assert.That(controller.Hazard.ElapsedSeconds, Is.EqualTo(time));
            Assert.That(controller.Actor.transform.position, Is.EqualTo(before));
        }
        [UnityTest]
        public IEnumerator FocusLossFreezesTheHarnessWithoutChangingGlobalTimeScale()
        {
            yield return Load();
            var before = controller.Actor.transform.position;
            var clock = controller.Hazard.ElapsedSeconds;
            var timeScale = Time.timeScale;
            controller.SendMessage("OnApplicationFocus", false);
            controller.AdvanceFrame(1f, Vector2.one);
            Assert.That(controller.Actor.transform.position, Is.EqualTo(before));
            Assert.That(controller.Hazard.ElapsedSeconds, Is.EqualTo(clock));
            Assert.That(Time.timeScale, Is.EqualTo(timeScale));
            controller.SendMessage("OnApplicationFocus", true);
        }
        [UnityTest]
        public IEnumerator TechnicalRestartDoesNotDuplicateInputConsumers()
        {
            yield return Load();
            var sourceCount = Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None).Length;
            for (var index = 0; index < 5; index++) controller.RestartTechnicalSession();
            Assert.That(controller.Hazard.ElapsedSeconds, Is.Zero);
            Assert.That(controller.Hull.Health, Is.EqualTo(100f));
            Assert.That(Object.FindObjectsByType<S4ShallowsHazardGrayboxController>(FindObjectsSortMode.None), Has.Length.EqualTo(1));
            Assert.That(Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None), Has.Length.EqualTo(sourceCount));
        }
    }
}
#endif
