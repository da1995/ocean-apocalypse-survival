using System.Collections;
using Aqua.Core;
using Aqua.Input;
using Aqua.SceneFlow;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Aqua.Tests.S1
{
    public sealed class S1TitleFlowPlayModeTests : InputTestFixture
    {
        [UnitySetUp]
        public IEnumerator DestroyFlowSingletonsFromEarlierTests()
        {
            foreach (var bootstrap in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None))
                Object.Destroy(bootstrap.gameObject);
            foreach (var service in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None))
                Object.Destroy(service.gameObject);
            yield return null;
        }

        [UnityTest]
        public IEnumerator TitlePrimaryStartLoadsS1GameplayThroughRealInput()
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene("Boot");

            var titleLoaded = false;
            for (var frame = 0; frame < 300 && !titleLoaded; frame++)
            {
                titleLoaded = SceneManager.GetActiveScene().name == "Title";
                if (!titleLoaded) yield return null;
            }
            Assert.That(titleLoaded, Is.True, "Boot did not reach Title.");
            Assert.That(S0WorldState.Current, Is.EqualTo(GameStateId.Title));
            Assert.That(S0InputService.Instance != null && S0InputService.Instance.IsReady, Is.True);

            var keyboard = InputSystem.AddDevice<Keyboard>();
            Press(keyboard.enterKey);
            yield return null;
            Release(keyboard.enterKey);

            var s1Loaded = false;
            for (var frame = 0; frame < 300 && !s1Loaded; frame++)
            {
                s1Loaded = SceneManager.GetActiveScene().name == "S1Gameplay";
                if (!s1Loaded) yield return null;
            }
            Assert.That(s1Loaded, Is.True, "Enter at Title did not load S1Gameplay.");

            var gameplayReady = false;
            for (var frame = 0; frame < 300 && !gameplayReady; frame++)
            {
                gameplayReady = S0WorldState.Current == GameStateId.Gameplay;
                if (!gameplayReady) yield return null;
            }
            Assert.That(gameplayReady, Is.True, "S1Gameplay did not reach the Gameplay world state.");

            InputSystem.RemoveDevice(keyboard);
        }
    }
}
