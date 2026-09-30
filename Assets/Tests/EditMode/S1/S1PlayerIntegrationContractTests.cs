using System.Linq;
using Aqua.Input;
using Aqua.Player;
using Aqua.SceneFlow;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using GameStateId = Aqua.Core.GameStateId;

namespace Aqua.Tests.S1
{
    public sealed class S1PlayerIntegrationContractTests
    {
        private const string Boot = "Assets/Scenes/S0/Boot.unity";
        private const string Title = "Assets/Scenes/S0/Title.unity";
        private const string S1 = "Assets/Scenes/S1/S1Gameplay.unity";
        private const string Actions = "Assets/InputSystem_Actions.inputactions";

        [Test]
        public void PlayerBuildStartsAtBootAndIncludesS0TitleAndS1()
        {
            var scenes = EditorBuildSettings.scenes.Where(x => x.enabled).Select(x => x.path).ToArray();
            Assert.That(scenes, Is.Not.Empty);
            Assert.That(scenes[0], Is.EqualTo(Boot));
            Assert.That(scenes, Does.Contain(Title));
            Assert.That(scenes, Does.Contain(S1));
        }

        [Test]
        public void S1SceneBindsSharedInputAssetAndUsesOrthographicIsoCamera()
        {
            var scene = EditorSceneManager.OpenScene(S1, OpenSceneMode.Additive);
            try
            {
                var expectedActions = AssetDatabase.LoadAssetAtPath<Object>(Actions);
                Assert.That(expectedActions, Is.Not.Null);
                var input = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<S0InputService>(true)).Single();
                Assert.That(input.ActionsAsset, Is.SameAs(expectedActions));
                var camera = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<Camera>(true)).Single(x => x.CompareTag("MainCamera"));
                Assert.That(camera.orthographic, Is.True);
                Assert.That(camera.orthographicSize, Is.GreaterThan(0f));
                Assert.That(scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<S0IsoCamera>(true)).Count(), Is.EqualTo(1));
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        [Test]
        public void BootstrapRoutesS1GameplayToGameplayStateInsteadOfError()
        {
            Assert.That(S0Bootstrap.ResolveStateAfterLoad("S1Gameplay"), Is.EqualTo(GameStateId.Gameplay));
            Assert.That(S0Bootstrap.ResolveStateAfterLoad("TestScene"), Is.EqualTo(GameStateId.Gameplay));
            Assert.That(S0Bootstrap.ResolveStateAfterLoad("Title"), Is.EqualTo(GameStateId.Title));
            Assert.That(S0Bootstrap.ResolveStateAfterLoad("UnknownScene"), Is.EqualTo(GameStateId.Error));
        }

        [Test]
        public void TitleSceneCarriesSingleStageGameSourceRoutingToS1()
        {
            var scene = EditorSceneManager.OpenScene(Title, OpenSceneMode.Additive);
            try
            {
                var sources = scene.GetRootGameObjects()
                    .SelectMany(x => x.GetComponentsInChildren<MonoBehaviour>(true))
                    .OfType<ITitleGameSource>()
                    .ToList();
                Assert.That(sources.Count, Is.EqualTo(1));
                Assert.That(sources[0].GameplaySceneId, Is.EqualTo("S1Gameplay"));
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
