using System.Collections;
using System.IO;
using Aqua.Data;
using Aqua.Input;
using Aqua.Player;
using Aqua.Core;
using Aqua.Save;
using Aqua.SceneFlow;
using Aqua.S1;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Aqua.Tests
{
    public sealed class S0RuntimeIntegrationTests : InputTestFixture
    {
        private string isolatedSavePath;
        private string productionSavePath;
        private byte[] productionSaveSnapshot;
        private bool productionSaveExisted;

        private const string TestActionsJson = @"{
          ""name"": ""S0 Test Actions"",
          ""maps"": [{
            ""name"": ""S0"",
            ""id"": ""50b647ce-0186-48ee-9f3e-e22c139627f8"",
            ""actions"": [
              { ""name"": ""Move"", ""type"": ""Value"", ""id"": ""4bbd43b8-1a99-4b94-84e3-6de863080b8a"", ""expectedControlType"": ""Vector2"" },
              { ""name"": ""Aim"", ""type"": ""Value"", ""id"": ""69732494-44ec-4229-b80a-a071dd5adab8"", ""expectedControlType"": ""Vector2"" },
              { ""name"": ""Interact"", ""type"": ""Button"", ""id"": ""3d5aa66e-3198-4c23-9d75-0999f7b6a91f"" },
              { ""name"": ""PrimaryAction"", ""type"": ""Button"", ""id"": ""4d8244c6-5be8-490c-bbed-a333468cf5db"" },
              { ""name"": ""Dodge"", ""type"": ""Button"", ""id"": ""52cef4e0-26f3-4f81-a10e-0e9eb8f57ce9"" },
              { ""name"": ""Inventory"", ""type"": ""Button"", ""id"": ""67a9a0d6-8d20-4196-a22c-455a0a2df25f"" },
              { ""name"": ""Build"", ""type"": ""Button"", ""id"": ""3acb523d-4e3a-488b-851f-849912cf2689"" },
              { ""name"": ""Pause"", ""type"": ""Button"", ""id"": ""3c670ff9-82e3-4cbe-a76c-24ab96318e63"" }
            ],
            ""bindings"": []
          }],
          ""controlSchemes"": []
        }";

        [UnityTest]
        public IEnumerator InputServiceAcceptsActionAssetAssignedAfterAwake()
        {
            foreach (var existing in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None))
                Object.Destroy(existing.gameObject);
            yield return null;

            var serviceObject = new GameObject("S0_LateConfiguredInputTest");
            var service = serviceObject.AddComponent<S0InputService>();
            var asset = InputActionAsset.FromJson(TestActionsJson);

            service.ConfigureActionsAsset(asset);
            yield return null;

            Assert.That(service.IsReady, Is.True);
            Object.Destroy(serviceObject);
            Object.Destroy(asset);
            yield return null;
        }

        [UnityTest]
        public IEnumerator RestoredPlayerPositionRespectsConfiguredSafetyMargin()
        {
            Assert.That(S0RuntimeConfig.Initialize(JsonUtility.ToJson(new S0ConfigData()), out var configError), Is.True, configError);
            var playerObject = new GameObject("S0_RestoreBoundsTest");
            playerObject.AddComponent<CharacterController>();
            var player = playerObject.AddComponent<S0PlayerController>();

            Assert.That(player.SetSpawnState(new Vector3(11.8f, 0.15f, 0f), Vector3.forward), Is.False);
            Assert.That(player.SetSpawnState(new Vector3(11.65f, 0.15f, 0f), Vector3.forward), Is.True);

            Object.Destroy(playerObject);
            yield return null;
            S0RuntimeConfig.Initialize((TextAsset)null, out _);
        }

        [UnityTest]
        public IEnumerator VirtualGamepadDrivesMoveAndDeviceDetection()
        {
            const string gamepadActionsJson = @"{
              ""name"": ""S0 Gamepad Test Actions"",
              ""maps"": [{
                ""name"": ""S0"",
                ""id"": ""7a1d1d2e-0000-4000-9000-0000000000aa"",
                ""actions"": [
                  { ""name"": ""Move"", ""type"": ""Value"", ""id"": ""7a1d1d2e-0000-4000-9000-0000000000a1"", ""expectedControlType"": ""Vector2"" },
                  { ""name"": ""Aim"", ""type"": ""Value"", ""id"": ""7a1d1d2e-0000-4000-9000-0000000000a2"", ""expectedControlType"": ""Vector2"" },
                  { ""name"": ""Interact"", ""type"": ""Button"", ""id"": ""7a1d1d2e-0000-4000-9000-0000000000a3"" },
                  { ""name"": ""PrimaryAction"", ""type"": ""Button"", ""id"": ""7a1d1d2e-0000-4000-9000-0000000000a4"" },
                  { ""name"": ""Dodge"", ""type"": ""Button"", ""id"": ""7a1d1d2e-0000-4000-9000-0000000000a5"" },
                  { ""name"": ""Inventory"", ""type"": ""Button"", ""id"": ""7a1d1d2e-0000-4000-9000-0000000000a6"" },
                  { ""name"": ""Build"", ""type"": ""Button"", ""id"": ""7a1d1d2e-0000-4000-9000-0000000000a7"" },
                  { ""name"": ""Pause"", ""type"": ""Button"", ""id"": ""7a1d1d2e-0000-4000-9000-0000000000a8"" }
                ],
                ""bindings"": [
                  { ""name"": """", ""id"": ""7a1d1d2e-0000-4000-9000-0000000000b1"", ""path"": ""<Gamepad>/leftStick"", ""action"": ""Move"", ""isComposite"": false, ""isPartOfComposite"": false },
                  { ""name"": """", ""id"": ""7a1d1d2e-0000-4000-9000-0000000000b2"", ""path"": ""<Gamepad>/rightStick"", ""action"": ""Aim"", ""isComposite"": false, ""isPartOfComposite"": false },
                  { ""name"": """", ""id"": ""7a1d1d2e-0000-4000-9000-0000000000b3"", ""path"": ""<Gamepad>/buttonSouth"", ""action"": ""Interact"", ""isComposite"": false, ""isPartOfComposite"": false }
                ]
              }],
              ""controlSchemes"": []
            }";

            var previousState = S0WorldState.Current;
            foreach (var existing in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None))
                Object.Destroy(existing.gameObject);
            yield return null;

            var serviceObject = new GameObject("S0_GamepadInputTest");
            var service = serviceObject.AddComponent<S0InputService>();
            var asset = InputActionAsset.FromJson(gamepadActionsJson);
            service.ConfigureActionsAsset(asset);
            yield return null;
            Assert.That(service.IsReady, Is.True);

            S0WorldState.Current = GameStateId.Gameplay;
            ((IInputService)service).SetWorldInputEnabled(true);

            var pad = InputSystem.AddDevice<Gamepad>();
            var interactObserved = false;
            System.Action<InputActionId, InputDeviceKind> observe = (action, device) =>
            {
                if (action == InputActionId.Interact && device == InputDeviceKind.Gamepad)
                    interactObserved = true;
            };
            ((IInputService)service).ActionObserved += observe;
            try
            {
                Set(pad.leftStick, new Vector2(0f, 1f));
                yield return null;
                yield return null;
                Assert.That(service.Move.y, Is.GreaterThan(0.5f), "Virtual gamepad leftStick did not drive Move.");

                Press(pad.buttonSouth);
                yield return null;
                Release(pad.buttonSouth);
                yield return null;
                Assert.That(interactObserved, Is.True, "Gamepad buttonSouth did not raise a Gamepad Interact.");
                Assert.That(((IInputService)service).Device, Is.EqualTo(InputDeviceKind.Gamepad));
            }
            finally
            {
                ((IInputService)service).ActionObserved -= observe;
                InputSystem.RemoveDevice(pad);
                Object.Destroy(serviceObject);
                Object.Destroy(asset);
                S0WorldState.Current = previousState;
            }
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator CleanupRuntimeIntegrationState()
        {
            Time.timeScale = 1f;
            yield return null;

            DeleteTestSave(isolatedSavePath);
            DeleteTestSave(isolatedSavePath == null ? null : isolatedSavePath + ".tmp");
            if (productionSavePath != null)
            {
                Assert.That(File.Exists(productionSavePath), Is.EqualTo(productionSaveExisted));
                if (productionSaveExisted)
                    CollectionAssert.AreEqual(productionSaveSnapshot, File.ReadAllBytes(productionSavePath));
            }

            isolatedSavePath = null;
            productionSavePath = null;
            productionSaveSnapshot = null;
            productionSaveExisted = false;
        }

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
        public IEnumerator BootTitleStartsCurrentGameplayAndPauseReturnsToTitle()
        {
            Time.timeScale = 1f;
            S0InputService.SetForceFocusedForTest(true);
            SceneManager.LoadScene("Boot");
            var deadline = Time.realtimeSinceStartup + 8f;
            while (S0WorldState.Current != GameStateId.Title && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("Title"));
            Assert.That(S0RuntimeConfig.IsReady && S0InputService.Instance.IsReady, Is.True);
            Assert.That(Application.CanStreamedLevelBeLoaded("TestScene"), Is.False, "Retired S0 playground must stay out of the player.");
            var keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                Press(keyboard.enterKey); yield return null; Release(keyboard.enterKey); yield return null;
                deadline = Time.realtimeSinceStartup + 8f;
                S1GameManager manager = null;
                while (Time.realtimeSinceStartup < deadline)
                {
                    manager = Object.FindFirstObjectByType<S1GameManager>();
                    if (manager?.CanAct == true) break;
                    yield return null;
                }
                Assert.That(manager?.CanAct, Is.True);
                yield return null; yield return null;
                Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("S1Gameplay"));
                Assert.That(Object.FindFirstObjectByType<S1HudController>(), Is.Not.Null);
                var initialPosition = manager.Player.Position;
                Press(keyboard.wKey); yield return new WaitForSeconds(.3f); Release(keyboard.wKey); yield return null;
                Assert.That(manager.Player.Position.z, Is.GreaterThan(initialPosition.z + .1f));
                Press(keyboard.escapeKey); yield return null; Release(keyboard.escapeKey); yield return null;
                Assert.That(manager.IsPaused, Is.True);
                Assert.That(Time.timeScale, Is.EqualTo(0f));
                manager.ReturnToTitleWithoutSaving();
                deadline = Time.realtimeSinceStartup + 8f;
                while (SceneManager.GetActiveScene().name != "Title" && Time.realtimeSinceStartup < deadline) yield return null;
                yield return null;
                Assert.That(S0WorldState.Current, Is.EqualTo(GameStateId.Title));
                Assert.That(Time.timeScale, Is.EqualTo(1f));
                Assert.That(Object.FindFirstObjectByType<S1HudController>(), Is.Null, "Pause HUD must be unloaded when returning to Title.");
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                S0InputService.SetForceFocusedForTest(false);
            }
        }

        private static void DeleteTestSave(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                File.Delete(path);
        }
    }
}
