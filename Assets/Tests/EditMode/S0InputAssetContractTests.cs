using System.Linq;
using Aqua.Input;
using Aqua.SceneFlow;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aqua.Tests
{
    public sealed class S0InputAssetContractTests
    {
        private const string AssetPath = "Assets/InputSystem_Actions.inputactions";
        private static readonly string[] ExpectedActions =
        {
            "Move", "Aim", "Interact", "PrimaryAction", "Dodge", "Inventory", "Build", "BuildRotate", "BuildNext", "BuildRemove", "Pause", "Weapon", "UseFood", "UseWater", "UseMedicine"
        };

        [Test]
        public void AssetContainsExactlyTheFrozenS0Actions()
        {
            var asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(AssetPath);
            Assert.That(asset, Is.Not.Null);
            Assert.That(asset.actionMaps.Select(map => map.name), Is.EqualTo(new[] { "S0" }));

            var map = asset.FindActionMap("S0", true);
            Assert.That(map.actions.Select(action => action.name), Is.EquivalentTo(ExpectedActions));
            Assert.That(map.FindAction("Move", true).expectedControlType, Is.EqualTo("Vector2"));
            Assert.That(map.FindAction("Aim", true).expectedControlType, Is.EqualTo("Vector2"));

            var ids = map.actions.Select(action => action.id).ToArray();
            Assert.That(ids.Distinct().Count(), Is.EqualTo(ids.Length));
        }

        [Test]
        public void AssetBindingsCoverFrozenKeyboardMouseAndGamepadControlsOnly()
        {
            var asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(AssetPath);
            Assert.That(asset, Is.Not.Null);
            var bindings = asset.FindActionMap("S0", true).bindings;
            var paths = bindings.Select(binding => binding.path).ToArray();

            Assert.That(paths, Does.Contain("<Keyboard>/w"));
            Assert.That(paths, Does.Contain("<Keyboard>/enter"));
            Assert.That(paths, Does.Contain("<Mouse>/position"));
            Assert.That(paths, Does.Contain("<Mouse>/leftButton"));
            Assert.That(paths, Does.Contain("<Keyboard>/e"));
            Assert.That(paths, Does.Contain("<Keyboard>/r"));
            Assert.That(paths, Does.Contain("<Keyboard>/q"));
            Assert.That(paths, Does.Contain("<Keyboard>/x"));
            Assert.That(paths, Does.Contain("<Keyboard>/escape"));
            Assert.That(paths, Does.Contain("<Keyboard>/1"));
            Assert.That(paths, Does.Contain("<Keyboard>/2"));
            Assert.That(paths, Does.Contain("<Gamepad>/leftStick"));
            Assert.That(paths, Does.Contain("<Gamepad>/rightStick"));
            Assert.That(paths, Does.Contain("<Gamepad>/buttonSouth"));
            Assert.That(paths, Does.Contain("<Gamepad>/leftShoulder"));
            Assert.That(paths, Does.Contain("<Gamepad>/dpad/right"));
            Assert.That(paths, Does.Contain("<Gamepad>/buttonNorth"));
            Assert.That(paths, Does.Contain("<Gamepad>/start"));
            Assert.That(paths.Any(path => path.Contains("Touchscreen") || path.Contains("XRController") || path.Contains("Joystick")), Is.False);
        }

        [Test]
        public void BootScenePersistsRuntimeAssetReferences()
        {
            var config = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json");
            var actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>(AssetPath);
            Assert.That(config, Is.Not.Null);
            Assert.That(actions, Is.Not.Null);

            AssertSceneReferences("Assets/Scenes/S0/Boot.unity", config, actions, true);
        }

        private static void AssertSceneReferences(string path, TextAsset config, InputActionAsset actions, bool hasBootstrap)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var roots = scene.GetRootGameObjects();
                var bootstraps = roots.SelectMany(root => root.GetComponentsInChildren<S0Bootstrap>(true)).ToArray();
                var inputServices = roots.SelectMany(root => root.GetComponentsInChildren<S0InputService>(true)).ToArray();
                Assert.That(bootstraps.Length, Is.EqualTo(hasBootstrap ? 1 : 0));
                Assert.That(inputServices.Length, Is.EqualTo(1));
                if (hasBootstrap)
                    Assert.That(bootstraps[0].ConfigurationAsset, Is.SameAs(config));
                Assert.That(inputServices[0].ActionsAsset, Is.SameAs(actions));
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
