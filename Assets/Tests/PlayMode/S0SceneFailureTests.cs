using System.Collections;
using System.Reflection;
using Aqua.Core;
using Aqua.SceneFlow;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Aqua.Tests
{
    public sealed class S0SceneFailureTests
    {
        private S0Bootstrap bootstrap;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            foreach (var existing in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None))
                Object.Destroy(existing.gameObject);
            yield return null;
            var root = new GameObject("S0_SceneFailureTest");
            bootstrap = root.AddComponent<S0Bootstrap>();
            bootstrap.enabled = false; // Exercise only the loader, without the Boot initialization flow.
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (bootstrap != null) Object.Destroy(bootstrap.gameObject);
            Time.timeScale = 1f;
            yield return null;
        }

        [UnityTest]
        public IEnumerator MissingSceneReachesErrorThenAllowsAValidLoad()
        {
            Time.timeScale = 0f;
            LogAssert.Expect(LogType.Error, "SCENE_LOAD_FAILED · Missing_S0_Audit_Scene · scene.unavailable");
            bootstrap.LoadScene("Missing_S0_Audit_Scene");
            for (var frame = 0; frame < 180 && bootstrap.IsLoading; frame++) yield return null;
            Assert.That(bootstrap.IsLoading, Is.False);
            Assert.That(S0WorldState.Current, Is.EqualTo(GameStateId.Error));
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("Error"));
            Assert.That(Time.timeScale, Is.EqualTo(1f));
            Assert.That(bootstrap.LastLoadError, Does.Contain("Missing_S0_Audit_Scene"));
            bootstrap.LoadScene("Title");
            for (var frame = 0; frame < 180 && bootstrap.IsLoading; frame++) yield return null;
            Assert.That(bootstrap.IsLoading, Is.False);
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("Title"));
            Assert.That(S0WorldState.Current, Is.EqualTo(GameStateId.Title));
        }

        [UnityTest]
        public IEnumerator MissingErrorSceneDoesNotRecurseOrLeaveLoadingStuck()
        {
            typeof(S0Bootstrap).GetField("errorScene", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(bootstrap, "Missing_S0_Error_Scene");
            LogAssert.Expect(LogType.Error, "SCENE_LOAD_FAILED · Missing_S0_Audit_Scene · scene.unavailable");
            LogAssert.Expect(LogType.Error, "SCENE_LOAD_FAILED · Missing_S0_Error_Scene · scene.unavailable");
            bootstrap.LoadScene("Missing_S0_Audit_Scene");
            for (var frame = 0; frame < 30 && bootstrap.IsLoading; frame++) yield return null;
            Assert.That(bootstrap.IsLoading, Is.False);
            Assert.That(S0WorldState.Current, Is.EqualTo(GameStateId.Error));
            Assert.That(bootstrap.LastLoadError, Does.Contain("Missing_S0_Error_Scene"));
            yield return null;
            LogAssert.NoUnexpectedReceived();
        }
    }
}
