using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aqua.Core;
using Aqua.Input;
using Aqua.Player;
using Aqua.Presentation;
using Aqua.S1;
using Aqua.S2;
using Aqua.S3;
using Aqua.SceneFlow;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S3
{
    public sealed partial class S3SceneRegressionTests : InputTestFixture
    {
        private Keyboard keyboard;
        private Mouse mouse;
        private S1GameManager manager;
        private S3BuildController controller;
        private S1SaveService saves;
        private string savePath;

        [UnityTest]
        public IEnumerator FirstGameplayRenderAndLaterSpawnNeverExposeActorGrayboxes()
        {
            var observed = 0;
            var errors = new List<string>();
            RenderTexture destination = null;
            Action<ScriptableRenderContext, Camera> inspect = (context, camera) =>
            {
                if (SceneManager.GetActiveScene().name != "S1Gameplay" || camera != Camera.main) return;
                var player = Object.FindFirstObjectByType<S0PlayerController>();
                if (player == null) return;
                observed++;
                var owners = new List<GameObject> { player.gameObject };
                owners.AddRange(Object.FindObjectsByType<S1Enemy>(FindObjectsSortMode.None).Select(enemy => enemy.gameObject));
                owners.AddRange(Object.FindObjectsByType<S3ModuleMarker>(FindObjectsSortMode.None).Select(marker => marker.gameObject));
                foreach (var owner in owners)
                {
                    if (owner.GetComponent<S3ModuleMarker>()?.Kind == S3ModuleKind.DeckPanel)
                    {
                        if (owner.GetComponent<AquaGroundSkin>() == null || owner.GetComponent<MeshRenderer>()?.forceRenderingOff != false)
                            errors.Add(owner.name + " must retain its opaque textured deck surface");
                        continue;
                    }
                    if (owner.GetComponentsInChildren<MeshRenderer>().Any(mesh => mesh.GetComponent<TextMesh>() == null && !mesh.forceRenderingOff))
                        errors.Add(owner.name + " still renders a graybox at frame " + Time.frameCount);
                    if (owner.GetComponentInChildren<SpriteRenderer>() == null)
                        errors.Add(owner.name + " has no 2D sprite at frame " + Time.frameCount);
                }
            };
            RenderPipelineManager.endCameraRendering += inspect;
            try
            {
                yield return LoadRealScene();
                S1GameManager.EncounterReadyOverride = () => false;
                destination = new RenderTexture(320, 180, 24);
                Assert.That(destination.Create(), Is.True);
                var request = new RenderPipeline.StandardRequest { destination = destination };
                Assert.That(RenderPipeline.SupportsRenderRequest(Camera.main, request), Is.True);
                RenderPipeline.SubmitRenderRequest(Camera.main, request);
                var beforeSpawn = observed;
                Assert.That(beforeSpawn, Is.GreaterThan(0), "This test requires actual game-camera rendering.");
                var spawn = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                spawn.name = "FirstFrameSpawnedShark";
                spawn.transform.position = new Vector3(10f, 0.2f, -5f);
                spawn.AddComponent<S1Enemy>().Configure(manager);
                RenderPipeline.SubmitRenderRequest(Camera.main, request);
                Assert.That(observed, Is.GreaterThan(beforeSpawn), "The newly spawned enemy must be checked on its first render, before LateUpdate.");
                Assert.That(errors, Is.Empty, string.Join("; ", errors.Take(8)));
                Assert.That(spawn.GetComponent<MeshRenderer>().forceRenderingOff, Is.True);
                Object.Destroy(spawn);
            }
            finally
            {
                RenderPipelineManager.endCameraRendering -= inspect;
                if (destination != null)
                {
                    destination.Release();
                    Object.Destroy(destination);
                }
            }
        }

        [UnityTest]
        public IEnumerator CampfireIsSelectableAndOtherBuildingsWaitForItsCompletedConstruction()
        {
            yield return LoadRealScene();
            Assert.That(manager.FillResourcesForTest(), Is.True);
            controller.EnterBuildMode();
            Assert.That(controller.CurrentModuleKind, Is.EqualTo(S3ModuleKind.Campfire));
            var kinds = new HashSet<S3ModuleKind>();
            for (var index = 0; index < 8; index++)
            {
                kinds.Add(controller.CurrentModuleKind);
                controller.SelectNextModule();
            }
            Assert.That(kinds.Count, Is.EqualTo(8));
            Assert.That(kinds, Does.Contain(S3ModuleKind.Campfire));
            controller.ExitBuildMode();
            var before = manager.Inventory.ToEntries();
            foreach (var id in new[] { "purifier_basic", "workbench_basic", "storage_basic" })
            {
                Assert.That(controller.TryBuildLegacyFacility(id, out var error), Is.False);
                StringAssert.Contains("先建造火堆", error);
            }
            Assert.That(manager.Inventory.ToEntries().Select(entry => entry.itemId + ":" + entry.quantity),
                Is.EqualTo(before.Select(entry => entry.itemId + ":" + entry.quantity)));
            var recipe = S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.Campfire);
            Assert.That(Object.FindFirstObjectByType<S2GameplayController>().TryBuildCampfire(), Is.True, manager.Status);
            Assert.That(controller.CampfireCompleted, Is.False);
            Assert.That(Object.FindFirstObjectByType<S2GameplayController>().CampfireBuilt, Is.False);
            Assert.That(controller.Queue.Jobs.Single().duration, Is.EqualTo(recipe.productionSeconds));
            Assert.That(manager.TryBuildNextFacility(), Is.False);
            manager.AdvanceGameTimeForTest(recipe.productionSeconds * 0.5f);
            Assert.That(manager.TryBuildNextFacility(), Is.False);
            manager.AdvanceGameTimeForTest(recipe.productionSeconds * 0.5f + 0.01f);
            Assert.That(controller.CampfireCompleted, Is.True);
            Assert.That(Object.FindFirstObjectByType<S2GameplayController>().CampfireBuilt, Is.True);
            BuildFacility("purifier_basic");
        }

        [UnityTest]
        public IEnumerator TestFilledRecoveryShowsEarnedLootInBackpackAndPersistsIt()
        {
            yield return LoadRealScene();
            S1GameManager.EncounterReadyOverride = () => false;
            manager.Inventory.Clear();
            Assert.That(manager.FillResourcesForTest(), Is.True);
            manager.SpawnEnemyForTest();
            var enemy = Object.FindFirstObjectByType<S1Enemy>();
            enemy.transform.position = manager.Player.Position + Vector3.forward;
            enemy.ApplyDamage(enemy.Health);
            yield return null;
            Assert.That(manager.RecoveryItemCount, Is.Zero);
            Assert.That(manager.Inventory.Count("enemy_scrap"), Is.EqualTo(11));
            yield return Tap(Key.Tab);
            yield return null;
            var hud = Object.FindFirstObjectByType<S1HudController>();
            Assert.That(manager.InventoryPanelOpen, Is.True);
            Assert.That(manager.StoragePanelOpen, Is.False);
            var text = AquaPlayerText.ItemName("enemy_scrap") + "\n×11";
            Assert.That(hud.GetComponentsInChildren<Text>().Any(label => label.isActiveAndEnabled && label.text == text), Is.True,
                "The actual backpack canvas must show the received item quantity.");
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Code + ":" + saved.Message);
            Assert.That(saved.Data.inventory.Single(entry => entry.itemId == "enemy_scrap").quantity, Is.EqualTo(1));
            Assert.That(saved.Data.inventory.Any(entry => entry.itemId == "wood"), Is.False);
            Assert.That(saved.Data.recoveryItems, Is.Empty);
            var reloaded = saves.Load();
            Assert.That(reloaded.Succeeded, Is.True, reloaded.Message);
            Assert.That(reloaded.Data.inventory.Single(entry => entry.itemId == "enemy_scrap").quantity, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator RecoveryDistinguishesFullKindSlotsAndKeepsPartiallyClaimedContents()
        {
            yield return LoadRealScene();
            S1GameManager.EncounterReadyOverride = () => false;
            manager.Inventory.Clear();
            foreach (var item in S1ConfigRuntime.Current.items.Where(item => item.id != "enemy_scrap")) Add(item.id, 1);
            Add("wood",99*(30-manager.Inventory.UsedSlots));
            Assert.That(manager.Inventory.UsedSlots, Is.EqualTo(30));
            Action defeatShark = () =>
            {
                var owner = new GameObject("RecoveryCapacityShark");
                owner.transform.position = manager.Player.Position + Vector3.right;
                var shark = owner.AddComponent<S1Enemy>();
                shark.Configure(manager);
                shark.ApplyDamage(shark.Health);
            };
            defeatShark();
            Assert.That(manager.TryClaimRecoveryForTest(), Is.True);
            StringAssert.Contains("背包格已满（30/30）", manager.Status);
            Assert.That(manager.RecoveryItemCount, Is.EqualTo(1));
            Assert.That(manager.Inventory.TryRemove("wood", 99, out _), Is.True);
            Assert.That(manager.TryClaimRecoveryForTest(), Is.True);
            Assert.That(manager.Inventory.Count("enemy_scrap"), Is.EqualTo(1));
            Assert.That(manager.Inventory.UsedSlots, Is.EqualTo(30));
            var limit = 99;
            Add("enemy_scrap", limit - 2);
            var fixture = manager.Save();
            Assert.That(fixture.Succeeded, Is.True, fixture.Message);
            fixture.Data.recoveryClaimed = false;
            fixture.Data.recoveryItems = new List<S1InventoryEntry> { new S1InventoryEntry("enemy_scrap", 2) };
            fixture.Data.recoveryCrate = new S1RecoveryCrateState
            {
                active = true,
                claimed = false,
                position = manager.Player.Position,
                items = new List<S1InventoryEntry> { new S1InventoryEntry("enemy_scrap", 2) }
            };
            Assert.That(saves.Save(fixture.Data).Succeeded, Is.True);
            var restored = saves.Load();
            Assert.That(restored.Succeeded, Is.True, restored.Message);
            typeof(S1GameManager).GetMethod("Restore", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(manager, new object[] { restored.Data });
            Assert.That(manager.RecoveryItemCount, Is.EqualTo(2), manager.Status);
            Assert.That(manager.TryClaimRecoveryForTest(), Is.True);
            StringAssert.Contains("已拾取到随身背包：敌人废料 ×1", manager.Status);
            StringAssert.Contains("宝箱剩余：敌人废料 ×1", manager.Status);
            Assert.That(manager.Inventory.Count("enemy_scrap"), Is.EqualTo(limit));
            Assert.That(manager.RecoveryItemCount, Is.EqualTo(1));
            Assert.That(manager.Inventory.TryRemove("enemy_scrap", 1, out _), Is.True);
            Assert.That(manager.TryClaimRecoveryForTest(), Is.True);
            Assert.That(manager.RecoveryItemCount, Is.Zero);
            Assert.That(manager.Inventory.UsedSlots, Is.EqualTo(30));
            Assert.That(manager.Save().Data.inventory.Single(entry => entry.itemId == "enemy_scrap").quantity, Is.EqualTo(limit));
        }

        [UnityTest]
        public IEnumerator PointerMoveWaitsForConfirmationAndCancelRestoresOriginal()
        {
            yield return LoadRealScene();
            BuildFacility("purifier_basic");
            var module = controller.Construction.Modules.Single(record => record.Kind == S3ModuleKind.Purifier);
            var original = module.AnchorCell;
            S3GridCoordinates.TryLocalToCell(GameObject.Find("S1_Raft").transform.InverseTransformPoint(manager.Player.Position), out var playerCell);
            var target = Enumerable.Range(0, 4).SelectMany(horizontal => Enumerable.Range(0, 4)
                .Select(vertical => new Vector2Int(horizontal, vertical))).First(cell => cell != original && cell != playerCell &&
                controller.Construction.ValidateMove(module, cell, module.RotationQuarterTurns, module.WallEdge, playerCell, true).IsValid);

            yield return PositionModuleAwayFromHud(module);
            yield return Click(WorldScreen(module.View.GetComponent<Collider>().bounds.center));
            Assert.That(controller.SelectedModule, Is.SameAs(module),
                $"Pointer={mouse.position.ReadValue()} Screen={Screen.width}x{Screen.height} Panel={controller.PointerOnPanel} Aim={S0InputService.Instance.Aim.HasScreenPosition} Status={manager.Status}");
            Assert.That(manager.SalvageCount, Is.Zero, "Selecting a building must not throw the hook.");
            yield return OpenMoveMenu(module);
            yield return DragModule(module, target);
            Assert.That(controller.IsMoveAwaitingConfirmation, Is.True);
            Assert.That(module.AnchorCell, Is.EqualTo(original), "Releasing the mouse must not commit.");
            var beforeConfirmation = manager.Save();
            Assert.That(beforeConfirmation.Succeeded, Is.True, beforeConfirmation.Message);
            Assert.That(beforeConfirmation.Data.baseWorld.modules.Single(record => record.id == module.Id).cell, Is.EqualTo(original));
            yield return Click(GuiScreen(controller.CancelMoveRect));
            Assert.That(controller.IsMovingModule, Is.False);
            Assert.That(module.AnchorCell, Is.EqualTo(original));

            yield return OpenMoveMenu(module);
            yield return DragModule(module, target);
            yield return Click(GuiScreen(controller.ConfirmMoveRect));
            Assert.That(controller.IsMovingModule, Is.False, manager.Status);
            Assert.That(module.AnchorCell, Is.EqualTo(target), manager.Status);
            Assert.That(manager.IsPaused, Is.False);
        }

        [UnityTest]
        public IEnumerator EscapeClosesOneLayerWithoutPausingOrDoubleCancelling()
        {
            yield return LoadRealScene();
            BuildFacility("purifier_basic");
            var panel = Object.FindFirstObjectByType<AquaEnvironmentTestPanel>();
            controller.SetBasePanelOpen(true);
            Assert.That(panel.SetOpen(true), Is.True);
            yield return Tap(Key.Escape);
            Assert.That(panel.IsOpen, Is.False);
            Assert.That(controller.IsBasePanelOpen, Is.True);
            Assert.That(manager.IsPaused, Is.False);
            yield return Tap(Key.Escape);
            Assert.That(controller.IsBasePanelOpen, Is.False);

            var module = controller.Construction.Modules.Single(record => record.Kind == S3ModuleKind.Purifier);
            yield return OpenMoveMenu(module);
            Assert.That(controller.IsMovingModule, Is.True);
            yield return Tap(Key.Escape);
            Assert.That(controller.IsMovingModule, Is.False);
            Assert.That(manager.IsPaused, Is.False, "Esc cancels a move, not the game in the same frame.");
            yield return Tap(Key.Escape);
            Assert.That(manager.IsPaused, Is.True);
            yield return Tap(Key.Escape);
            Assert.That(manager.IsPaused, Is.False);
        }

        [UnityTest]
        public IEnumerator WarehouseQuantityButtonsDiscardStoredCargoAndExpandWithMaterials()
        {
            yield return LoadRealScene();
            BuildFacility("purifier_basic"); BuildFacility("workbench_basic"); BuildFacility("storage_basic");
            var storage = controller.Construction.Modules.Single(record => record.Kind == S3ModuleKind.Storage);
            Assert.That(manager.Player.SetSpawnState(storage.View.transform.position + Vector3.back, Vector3.forward), Is.True);
            manager.Inventory.Clear(); Add("wood", 70);
            Assert.That(manager.InventorySlotCapacity, Is.EqualTo(30));
            Assert.That(manager.StorageSlotCapacity, Is.EqualTo(25));
            Assert.That(manager.OpenStoragePanel(), Is.True, manager.Status);
            var hud = Object.FindFirstObjectByType<S1HudController>();
            yield return SelectInventoryGridItem(hud, "wood");
            yield return Click(GuiScreen(hud.ItemQuantityRect("wood")));
            yield return Tap(Key.Digit5); yield return Tap(Key.Digit0);
            Assert.That(hud.QuantityLabel("wood"), Is.EqualTo("50 |"));
            yield return Click(GuiScreen(hud.ItemButtonRect("wood", "deposit")));
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(20));
            Assert.That(manager.StorageEntries.Single(entry => entry.itemId == "wood").quantity, Is.EqualTo(50));
            yield return Click(GuiScreen(hud.ItemButtonRect("wood", "withdraw")));
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(70));
            yield return Click(GuiScreen(hud.ItemButtonRect("wood", "deposit")));
            yield return Click(GuiScreen(hud.ItemButtonRect("wood", "discard")));
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(20), "Warehouse discard must not remove carried cargo.");
            Assert.That(manager.StorageUsedSlots, Is.Zero);
            Add("enemy_scrap", 3); Add("metal", 5);
            yield return Click(GuiScreen(hud.StorageUpgradeRect));
            Assert.That(manager.StorageSlotCapacity, Is.EqualTo(50), manager.Status);
            Assert.That(manager.Inventory.Count("enemy_scrap"), Is.Zero);
            Assert.That(manager.Inventory.Count("metal"), Is.Zero);
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Message);
            Assert.That(saves.Load().Data.storageSlotCapacity, Is.EqualTo(50));
            yield return Tap(Key.Escape);
            Assert.That(manager.InventoryPanelOpen, Is.False);
            Assert.That(manager.IsPaused, Is.False);
        }

        [UnityTest]
        public IEnumerator TabOpensOnlyCarriedInventoryAwayFromRaftAndDiscardUsesThatInventory()
        {
            yield return LoadRealScene();
            Object.FindFirstObjectByType<S2Ambusher>().enabled = false;
            Assert.That(manager.Player.SetSpawnState(new Vector3(10f, 0.15f, -6f), Vector3.forward), Is.True);
            manager.Inventory.Clear(); Add("wood", 5);
            yield return Tap(Key.Tab);
            var hud = Object.FindFirstObjectByType<S1HudController>();
            Assert.That(manager.InventoryPanelOpen, Is.True, manager.Status);
            Assert.That(manager.StoragePanelOpen, Is.False);
            StringAssert.Contains("随身背包", hud.InventoryTitle);
            CollectionAssert.AreEqual(new[] { "discard" }, hud.InventoryActions);
            Assert.That(manager.Player.InputSuppressed, Is.True);
            Assert.That(manager.OpenStoragePanel(), Is.False, "Storage access must still require a nearby completed chest.");
            Assert.That(manager.StoragePanelOpen, Is.False);
            yield return Click(GuiScreen(hud.BackpackSlotRect(0)));
            yield return SelectInventoryGridItem(hud, "wood");
            yield return Click(GuiScreen(hud.ItemQuantityRect("wood")));
            yield return Tap(Key.Digit2);
            yield return Click(GuiScreen(hud.ItemButtonRect("wood", "discard")));
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(3), manager.Status);
            Assert.That(manager.StorageUsedSlots, Is.Zero);
            yield return Tap(Key.Escape);
            Assert.That(manager.InventoryPanelOpen, Is.False);
            Assert.That(manager.IsPaused, Is.False);
            Assert.That(manager.Player.InputSuppressed, Is.False);
        }

        [UnityTest]
        public IEnumerator InteractOpensChestAndTabSwitchesToBackpackWithoutTouchingStoredCargo()
        {
            yield return LoadRealScene();
            BuildFacility("purifier_basic"); BuildFacility("workbench_basic"); BuildFacility("storage_basic");
            var storage = controller.Construction.Modules.Single(record => record.Kind == S3ModuleKind.Storage);
            Assert.That(manager.Player.SetSpawnState(storage.View.transform.position + Vector3.back, Vector3.forward), Is.True);
            manager.Inventory.Clear(); Add("wood", 7);
            yield return PositionModuleAwayFromHud(storage);
            Set(mouse.position, WorldScreen(storage.View.GetComponent<Collider>().bounds.center));
            yield return null; yield return Tap(Key.E);
            Assert.That(manager.StoragePanelOpen, Is.True, manager.Status);
            var hud = Object.FindFirstObjectByType<S1HudController>();
            CollectionAssert.AreEqual(new[] { "deposit", "withdraw", "discard" }, hud.InventoryActions);
            StringAssert.Contains("箱内", hud.InventorySummary);
            Assert.That(S1HudController.ItemActionLabel("discard"), Is.EqualTo("丢弃"));
            yield return SelectInventoryGridItem(hud, "wood");
            yield return Click(GuiScreen(hud.ItemButtonRect("wood", "deposit")));
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(6));
            yield return Tap(Key.Tab);
            Assert.That(manager.InventoryPanelOpen, Is.True);
            Assert.That(manager.StoragePanelOpen, Is.False);
            Assert.That(hud.ItemInventoryLabel("wood"), Does.Not.Contain(" / "));
            CollectionAssert.AreEqual(new[] { "discard" }, hud.InventoryActions);
            yield return Click(GuiScreen(hud.BackpackSlotRect(0)));
            yield return Click(GuiScreen(hud.ItemButtonRect("wood", "discard")));
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(5));
            Assert.That(manager.StorageEntries.Single(entry => entry.itemId == "wood").quantity, Is.EqualTo(1));
            yield return Tap(Key.Tab);
            Assert.That(manager.InventoryPanelOpen, Is.False);
            Assert.That(manager.IsPaused, Is.False);
        }

        [UnityTest]
        public IEnumerator WarehouseQuantitiesRememberEachRowReplaceOnTypingAndRejectZero()
        {
            yield return LoadRealScene();
            BuildFacility("purifier_basic"); BuildFacility("workbench_basic"); BuildFacility("storage_basic");
            var storage = controller.Construction.Modules.Single(record => record.Kind == S3ModuleKind.Storage);
            Assert.That(manager.Player.SetSpawnState(storage.View.transform.position + Vector3.back, Vector3.forward), Is.True);
            manager.Inventory.Clear(); Add("wood", 20); Add("metal", 10);
            Assert.That(manager.OpenStoragePanel(), Is.True);
            var hud = Object.FindFirstObjectByType<S1HudController>();
            yield return SelectInventoryGridItem(hud, "wood");
            yield return Click(GuiScreen(hud.ItemQuantityRect("wood")));
            yield return Tap(Key.Digit1); yield return Tap(Key.Digit2);
            Assert.That(hud.QuantityLabel("wood"), Is.EqualTo("12 |"));
            yield return SelectInventoryGridItem(hud, "metal");
            yield return Click(GuiScreen(hud.ItemQuantityRect("metal")));
            yield return Tap(Key.Digit4);
            Assert.That(hud.QuantityLabel("wood"), Is.EqualTo("12"));
            yield return SelectInventoryGridItem(hud, "wood");
            yield return Click(GuiScreen(hud.ItemQuantityRect("wood")));
            Assert.That(hud.QuantityLabel("wood"), Is.EqualTo("12 |"));
            yield return Tap(Key.Digit3);
            Assert.That(hud.QuantityLabel("wood"), Is.EqualTo("3 |"));
            Assert.That(hud.QuantityLabel("metal"), Is.EqualTo("4"));
            yield return Click(GuiScreen(hud.ItemButtonRect("wood", "deposit")));
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(17));
            Assert.That(manager.StorageEntries.Single(entry => entry.itemId == "wood").quantity, Is.EqualTo(3));
            yield return SelectInventoryGridItem(hud, "wood");
            yield return Click(GuiScreen(hud.ItemQuantityRect("wood")));
            yield return Tap(Key.Digit0);
            yield return Click(GuiScreen(hud.ItemButtonRect("wood", "withdraw")));
            StringAssert.Contains("大于0", manager.Status);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(17));
            Assert.That(manager.StorageEntries.Single(entry => entry.itemId == "wood").quantity, Is.EqualTo(3));
        }

        [UnityTest]
        public IEnumerator RepairExpertAndCookCanBeRescuedByWorldInteractAndPointer()
        {
            yield return LoadRealScene();
            Object.FindFirstObjectByType<S2Ambusher>().enabled = false;
            S1GameManager.EncounterReadyOverride = () => false;
            var expert = GameObject.Find("S3_TECH_GRAYBOX_NPC_repair_expert");
            yield return PositionWorldAwayFromHud(expert.GetComponent<Renderer>().bounds.center);
            yield return Click(WorldScreen(expert.GetComponent<Renderer>().bounds.center));
            Assert.That(controller.Npcs.Crew, Is.Empty, "A distant click must not rescue a NPC.");
            StringAssert.Contains("靠近 NPC", manager.Status);
            Assert.That(manager.Player.SetSpawnState(S3NpcRuntime.RescuePosition("repair_expert") + Vector3.back * 1.5f, Vector3.forward), Is.True);
            yield return PositionWorldAwayFromHud(expert.GetComponent<Renderer>().bounds.center);
            Set(mouse.position, WorldScreen(expert.GetComponent<Renderer>().bounds.center));
            yield return null; yield return Tap(Key.E);
            Assert.That(controller.Npcs.IsStationed("repair_expert"), Is.True, manager.Status);
            var cook = GameObject.Find("S3_TECH_GRAYBOX_NPC_cook");
            Assert.That(manager.Player.SetSpawnState(S3NpcRuntime.RescuePosition("cook") + Vector3.back * 1.5f, Vector3.forward), Is.True);
            yield return PositionWorldAwayFromHud(cook.GetComponent<Renderer>().bounds.center);
            yield return Click(WorldScreen(cook.GetComponent<Renderer>().bounds.center));
            Assert.That(controller.Npcs.IsStationed("cook"), Is.True, manager.Status);
            Assert.That(controller.FoodRecoveryMultiplier, Is.EqualTo(1f), "A recruited cook waits for a usable fire.");
            Assert.That(manager.Player.SetSpawnState(manager.PlayerBirthPosition, Vector3.forward), Is.True);
            BuildCampfire();
            Assert.That(controller.FoodRecoveryMultiplier, Is.EqualTo(1.25f));
            Assert.That(controller.Npcs.Crew.Count, Is.EqualTo(2));
            Assert.That(manager.SalvageCount, Is.Zero, "Rescue clicks must not throw the hook.");
        }

        [UnityTest]
        public IEnumerator NearbyCrewDoesNotStealExplicitChestInteraction()
        {
            yield return LoadRealScene();
            Object.FindFirstObjectByType<S2Ambusher>().enabled = false;
            S1GameManager.EncounterReadyOverride = () => false;
            Assert.That(manager.Player.SetSpawnState(S3NpcRuntime.RescuePosition("repair_expert"), Vector3.forward), Is.True);
            Assert.That(controller.RecruitNpc("repair_expert"), Is.True);
            Assert.That(manager.Player.SetSpawnState(manager.PlayerBirthPosition, Vector3.forward), Is.True);
            BuildFacility("purifier_basic"); BuildFacility("workbench_basic"); BuildFacility("storage_basic");
            var storage = controller.Construction.Modules.Single(record => record.Kind == S3ModuleKind.Storage);
            var expert = GameObject.Find("S3_TECH_GRAYBOX_NPC_repair_expert");
            var playerPosition = Vector3.Lerp(expert.transform.position, storage.View.transform.position, 0.4f);
            playerPosition.y = manager.PlayerBirthPosition.y;
            Assert.That(Vector2.Distance(new Vector2(playerPosition.x, playerPosition.z),
                new Vector2(expert.transform.position.x, expert.transform.position.z)), Is.LessThan(2f));
            Assert.That(Vector2.Distance(new Vector2(playerPosition.x, playerPosition.z),
                new Vector2(storage.View.transform.position.x, storage.View.transform.position.z)), Is.LessThan(3f));
            Assert.That(manager.Player.SetSpawnState(playerPosition, Vector3.forward), Is.True);
            yield return PositionModuleAwayFromHud(storage);
            Set(mouse.position, WorldScreen(storage.View.GetComponent<Collider>().bounds.center));
            yield return null; yield return Tap(Key.E);
            Assert.That(manager.StoragePanelOpen, Is.True, manager.Status);
            Assert.That(controller.Npcs.Crew.Count, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator LoadedPistolCanTriggerSharkEncounterWithoutCraftingMeleeTool()
        {
            yield return LoadRealScene();
            Object.FindFirstObjectByType<S2Ambusher>().enabled = false;
            var weapons = Object.FindFirstObjectByType<S2GameplayController>().Weapons;
            Assert.That(manager.Inventory.Count("basic_tool"), Is.Zero);
            Assert.That(weapons.MagRemaining, Is.GreaterThan(0));
            Assert.That(manager.ActiveEnemyCount, Is.Zero);
            Assert.That(manager.Player.SetSpawnState(new Vector3(5f, 0.15f, 0f), Vector3.forward), Is.True);
            yield return Until(() => manager.ActiveEnemyCount == 1, "Shark encounter with pistol but no tool");
            Assert.That(manager.EnemyEncountered, Is.True);
            Assert.That(Object.FindFirstObjectByType<S1Enemy>(), Is.Not.Null);
            yield return null; yield return null;
            Assert.That(manager.ActiveEnemyCount, Is.EqualTo(1), "The first-night concurrent-enemy limit must remain unchanged.");
        }

        [UnityTest]
        public IEnumerator RealDormantAndDisengagedAmbusherCanBeShotWithoutBeingHitFirst()
        {
            yield return LoadRealScene();
            S1GameManager.EncounterReadyOverride = () => false;
            var enemy = Object.FindFirstObjectByType<S2Ambusher>();
            var anchor = enemy.transform.position;
            enemy.enabled = false;
            var playerPosition = new Vector3(anchor.x, 0.15f, anchor.z - 3.6f);
            Assert.That(manager.Player.SetSpawnState(playerPosition, Vector3.forward), Is.True);
            var playerHealth = manager.Vitals.hp;
            var enemyHealth = enemy.Health;
            var visual = enemy.GetComponentInChildren<SpriteRenderer>();
            Assert.That(visual, Is.Not.Null);
            var shotDetails = string.Empty;
            Object.FindFirstObjectByType<S2GameplayController>().Weapons.ShotTraced += (origin, end) =>
            {
                var shotRay = new Ray(origin, (end - origin).normalized);
                shotDetails = "origin=" + origin + "; end=" + end + "; enemy=" + enemy.transform.position +
                    "; hits=" + string.Join(", ", Physics.RaycastAll(shotRay, 14f, Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore).Select(hit => hit.collider.name + ":" + hit.distance));
            };
            yield return PositionWorldAwayFromHud(visual.bounds.center);
            yield return Tap(Key.Digit2);
            Assert.That(new Rect(0f, 0f, Screen.width, Screen.height).Contains(WorldScreen(visual.bounds.center)), Is.True,
                "The visible enemy pointer must remain inside the real game viewport.");
            yield return Click(WorldScreen(visual.bounds.center));
            Assert.That(enemy.Health, Is.LessThan(enemyHealth), manager.Status + "; " + shotDetails);
            Assert.That(manager.Vitals.hp, Is.EqualTo(playerHealth));
            var beforeChase = enemy.transform.position;
            enemy.enabled = true;
            yield return Until(() => Vector3.Distance(enemy.transform.position, beforeChase) > 0.1f, "Enemy responds to first hit");
            Assert.That(manager.Player.SetSpawnState(new Vector3(anchor.x, 0.15f, anchor.z - 6f), Vector3.forward), Is.True);
            yield return Until(() => Vector3.Distance(enemy.transform.position, anchor) < 0.31f && !enemy.IsWindingUp, "Enemy disengages");
            yield return new WaitForSeconds(1.6f);
            enemy.enabled = false;
            Assert.That(manager.Player.SetSpawnState(playerPosition, Vector3.forward), Is.True);
            enemyHealth = enemy.Health;
            yield return PositionWorldAwayFromHud(visual.bounds.center);
            yield return Click(WorldScreen(visual.bounds.center));
            Assert.That(enemy.Health, Is.LessThan(enemyHealth), manager.Status + "; " + shotDetails);
            Assert.That(manager.Vitals.hp, Is.EqualTo(playerHealth), "Outgoing damage must not depend on enemy contact.");
        }

        [UnityTest]
        public IEnumerator BuildPreviewAndOngoingConstructionExposeConfiguredTiming()
        {
            yield return LoadRealScene();
            controller.EnterBuildMode();
            var config = S3RuntimeConfig.Load();
            Assert.That(controller.CurrentBuildSeconds, Is.EqualTo(config.BuildRecipe(controller.CurrentModuleKind).productionSeconds));
            StringAssert.Contains("秒", controller.BuildTimingHint);
            yield return null;
            yield return null;
            AssertVisibleConstructionText("建造耗时：");
            controller.SelectNextModule();
            Assert.That(controller.CurrentBuildSeconds, Is.EqualTo(config.BuildRecipe(controller.CurrentModuleKind).productionSeconds));
            yield return null;
            AssertVisibleConstructionText("建造耗时：");
            controller.ExitBuildMode();
            BuildCampfire();
            manager.Inventory.Clear();
            var recipe = config.BuildRecipe(S3ModuleKind.Purifier);
            foreach (var amount in recipe.inputs) Add(amount.itemId, amount.quantity);
            Assert.That(manager.TryBuildNextFacility(), Is.True, manager.Status);
            var job = controller.Queue.Jobs.Single();
            Assert.That(job.duration, Is.EqualTo(recipe.productionSeconds));
            StringAssert.Contains("净水器", controller.ConstructionTimingHint);
            StringAssert.Contains("剩余", controller.ConstructionTimingHint);
            manager.AdvanceGameTimeForTest(1f);
            Assert.That(job.remaining, Is.EqualTo(recipe.productionSeconds - 1f).Within(0.05f));
            StringAssert.Contains(job.remaining.ToString("0.0"), controller.ConstructionTimingHint);
            Assert.That(controller.IsBuildMode, Is.False, "Construction timing remains available after closing the preview.");
            yield return null;
            yield return null;
            AssertVisibleConstructionText("施工：净水器");
            manager.AdvanceGameTimeForTest(recipe.productionSeconds);
            Assert.That(controller.ConstructionTimingHint, Is.Empty);
        }

        [UnityTest]
        public IEnumerator SharkRecoveryAppearsAtDefeatPositionAndCanBeCollectedWithInteract()
        {
            yield return LoadRealScene();
            S1GameManager.EncounterReadyOverride = () => false;
            manager.Inventory.Clear();
            var fullScrap = 99 * manager.InventorySlotCapacity;
            Add("enemy_scrap", fullScrap);
            var deathPosition = new Vector3(10f, 0.55f, -5f);
            var enemyObject = new GameObject("S3RecoveryRegressionShark");
            enemyObject.transform.position = deathPosition;
            var shark = enemyObject.AddComponent<S1Enemy>();
            shark.Configure(manager);
            shark.ApplyDamage(shark.Health);
            yield return null;
            Assert.That(manager.RecoveryItemCount, Is.EqualTo(1));
            Assert.That(Vector3.Distance(manager.RecoveryPosition, deathPosition), Is.LessThan(0.01f));
            Assert.That(manager.TryClaimRecoveryForTest(), Is.False, "Distant loot must not teleport into the backpack.");
            Assert.That(manager.Player.SetSpawnState(deathPosition + Vector3.back, Vector3.forward), Is.True);
            yield return Tap(Key.E);
            Assert.That(manager.RecoveryItemCount, Is.EqualTo(1), "Full inventory must retain the loot.");
            StringAssert.Contains("背包格已满", manager.Status);
            Assert.That(manager.Inventory.TryRemove("enemy_scrap", 1, out _), Is.True);
            yield return Tap(Key.E);
            Assert.That(manager.RecoveryItemCount, Is.Zero, manager.Status);
            Assert.That(manager.Inventory.Count("enemy_scrap"), Is.EqualTo(fullScrap));
            Assert.That(GameObject.Find("S1_RecoveryCrate"), Is.Null);
        }

        [UnityTest]
        public IEnumerator WarehouseAboveBasePanelOwnsQuantityDiscardAndUpgradeClicks()
        {
            yield return LoadRealScene();
            BuildFacility("purifier_basic"); BuildFacility("workbench_basic"); BuildFacility("storage_basic");
            var storage = controller.Construction.Modules.Single(record => record.Kind == S3ModuleKind.Storage);
            Assert.That(manager.Player.SetSpawnState(storage.View.transform.position + Vector3.back, Vector3.forward), Is.True);
            manager.Inventory.Clear(); Add("wood", 20); Add("enemy_scrap", 6); Add("metal", 10);
            controller.SetBasePanelOpen(true);
            Assert.That(manager.OpenStoragePanel(), Is.True, manager.Status);
            var hud = Object.FindFirstObjectByType<S1HudController>();
            Assert.That(controller.IsBasePanelVisible, Is.False, "Warehouse must hide the interactive base panel behind it.");
            Assert.That(hud.StorageUpgradeRect.yMax, Is.LessThanOrEqualTo(Screen.height), "Upgrade must remain on screen in small windows.");
            yield return SelectInventoryGridItem(hud, "wood");
            yield return Click(GuiScreen(hud.ItemQuantityRect("wood")));
            Assert.That(hud.QuantityLabel("wood"), Is.EqualTo("1 |"));
            Assert.That(controller.PointerOnPanel, Is.False, "Hidden base UI must not intercept warehouse clicks.");
            yield return Tap(Key.Digit1); yield return Tap(Key.Digit0);
            Assert.That(hud.QuantityLabel("wood"), Is.EqualTo("10 |"));
            yield return Click(GuiScreen(hud.ItemButtonRect("wood", "deposit")));
            yield return Click(GuiScreen(hud.ItemButtonRect("wood", "discard")));
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(10));
            Assert.That(manager.StorageUsedSlots, Is.Zero, manager.Status);
            yield return Click(GuiScreen(hud.StorageUpgradeRect));
            Assert.That(manager.StorageSlotCapacity, Is.EqualTo(50), manager.Status);
            Assert.That(manager.Inventory.Count("enemy_scrap"), Is.EqualTo(3), "One click must charge materials only once.");
            yield return Tap(Key.Escape);
            Assert.That(manager.InventoryPanelOpen, Is.False);
            Assert.That(controller.IsBasePanelOpen, Is.True);
            yield return Tap(Key.Escape);
            Assert.That(controller.IsBasePanelOpen, Is.False);
            Assert.That(manager.IsPaused, Is.False);
        }

        [UnityTest]
        public IEnumerator RecoveryPointerAndInteractSelectChestInsteadOfNearbyStorage()
        {
            yield return LoadRealScene();
            BuildFacility("purifier_basic"); BuildFacility("workbench_basic"); BuildFacility("storage_basic");
            var storage = controller.Construction.Modules.Single(record => record.Kind == S3ModuleKind.Storage);
            Assert.That(manager.Player.SetSpawnState(storage.View.transform.position + Vector3.back, Vector3.forward), Is.True);
            yield return PositionModuleAwayFromHud(storage);
            manager.Inventory.Clear();
            var fullScrap = 99 * manager.InventorySlotCapacity;
            Add("enemy_scrap", fullScrap);
            var sharkObject = new GameObject("RecoveryBesideStorageShark");
            sharkObject.transform.position = storage.View.transform.position + Vector3.left;
            var shark = sharkObject.AddComponent<S1Enemy>();
            shark.Configure(manager); shark.ApplyDamage(shark.Health);
            yield return Until(() => GameObject.Find("S1_RecoveryCrate")?.GetComponentInChildren<SpriteRenderer>() != null, "Recovery presentation");
            var chest = GameObject.Find("S1_RecoveryCrate");
            var chestCollider = chest.GetComponent<Collider>();
            TestContext.WriteLine($"Recovery fixture before physics sync: position={chest.transform.position} bounds={chestCollider.bounds.center} camera={Camera.main.transform.position}");
            Physics.SyncTransforms();
            yield return WaitForStableProjection(chestCollider);
            TestContext.WriteLine($"Recovery fixture after physics sync: position={chest.transform.position} bounds={chestCollider.bounds.center} camera={Camera.main.transform.position}");
            var chestScreen = WorldScreen(chestCollider.bounds.center);
            Assert.That(chestCollider.Raycast(Camera.main.ScreenPointToRay(chestScreen), out _, 100f), Is.True,
                "The fixture must aim at the current chest collider before sending pointer input.");
            yield return Click(chestScreen);
            TestContext.WriteLine($"Recovery fixture after click: position={chest.transform.position} bounds={chestCollider.bounds.center} camera={Camera.main.transform.position} middleButton={mouse.middleButton.isPressed}");
            Assert.That(manager.RecoveryItemCount, Is.EqualTo(1));
            Assert.That(GameObject.Find("S1_RecoveryCrate"), Is.SameAs(chest), "Failed pickup must retain the chest and its presentation.");
            var aim = S0InputService.Instance.Aim;
            var ray = Camera.main.ScreenPointToRay(aim.ScreenPosition);
            StringAssert.Contains("背包格已满", manager.Status,
                $"Mouse={mouse.position.ReadValue()} Aim={aim.ScreenPosition} Valid={aim.HasScreenPosition} Chest={WorldScreen(chest.GetComponent<Collider>().bounds.center)} BoundsHit={chest.GetComponent<Collider>().bounds.IntersectRay(ray)} ColliderHit={chest.GetComponent<Collider>().Raycast(ray, out _, 100f)}");
            Assert.That(manager.Inventory.TryRemove("enemy_scrap", 1, out _), Is.True);
            yield return Tap(Key.E);
            Assert.That(manager.RecoveryItemCount, Is.Zero, manager.Status);
            Assert.That(manager.Inventory.Count("enemy_scrap"), Is.EqualTo(fullScrap));
            Assert.That(manager.InventoryPanelOpen, Is.False, "Aiming at the loot must not open adjacent storage.");
            Assert.That(manager.SalvageCount, Is.Zero);
        }

        [UnityTest]
        public IEnumerator WreckExplainsItsRoleAndPlayerRaftRepairActuallyCompletes()
        {
            yield return LoadRealScene();
            Object.FindFirstObjectByType<S2Ambusher>().enabled = false;
            Assert.That(manager.Player.SetSpawnState(new Vector3(8f, 0.15f, 8f), Vector3.forward), Is.True);
            yield return Tap(Key.E);
            StringAssert.Contains("不可维修", manager.Status);
            Assert.That(controller.IsSteering, Is.False);
            Assert.That(controller.RequestRepair(), Is.False);
            StringAssert.Contains("玩家木筏", manager.Status);
            Assert.That(manager.Player.SetSpawnState(manager.PlayerBirthPosition, Vector3.forward), Is.True);
            Assert.That(controller.RequestRepair(), Is.False);
            StringAssert.Contains("完成维修点", manager.Status);
            BuildFacility("purifier_basic");
            yield return PositionModuleAwayFromHud(controller.Construction.Modules.Single(record => record.Kind == S3ModuleKind.Purifier));
            var config = S3RuntimeConfig.Load();
            var recipe = config.BuildRecipe(S3ModuleKind.RepairPoint);
            manager.Inventory.Clear();
            foreach (var amount in recipe.inputs) Add(amount.itemId, amount.quantity);
            controller.EnterBuildMode();
            for (var attempt = 0; attempt < 8 && controller.CurrentModuleKind != S3ModuleKind.RepairPoint; attempt++) controller.SelectNextModule();
            Assert.That(controller.CurrentModuleKind, Is.EqualTo(S3ModuleKind.RepairPoint));
            var raft = GameObject.Find("S1_Raft").transform;
            Set(mouse.position, WorldScreen(raft.TransformPoint(S3GridCoordinates.CellCenterLocal(new Vector2Int(0, 2)))));
            yield return null; yield return null;
            Assert.That(controller.IsPreviewLegal, Is.True, manager.Status);
            yield return Tap(Key.E);
            controller.ExitBuildMode();
            manager.AdvanceGameTimeForTest(recipe.productionSeconds + 0.01f);
            var station = controller.Construction.Modules.Single(record => record.Kind == S3ModuleKind.RepairPoint);
            Assert.That(station.IsComplete, Is.True);
            Assert.That(controller.RequestRepair(), Is.False);
            StringAssert.Contains("无需维修", manager.Status);
            controller.Hull.Restore(50f);
            Assert.That(controller.SetModulePowered(station.Id, false), Is.True);
            Assert.That(controller.RequestRepair(), Is.False);
            StringAssert.Contains("已关闭", manager.Status);
            Assert.That(controller.SetModulePowered(station.Id, true), Is.True);
            foreach (var amount in config.repairInputs) Add(amount.itemId, amount.quantity);
            Assert.That(controller.RequestRepair(), Is.True, manager.Status);
            manager.AdvanceGameTimeForTest(config.repairSeconds + 0.01f);
            Assert.That(controller.Hull.Health, Is.EqualTo(50f + config.repairAmount));
            Assert.That(controller.Queue.Jobs, Is.Empty);
            // Continue through the reported failure: select the repair station,
            // re-enable steering, and feed real W/S/A/D after the repair queue.
            S0InputService.SetForceFocusedForTest(true);
            Assert.That(manager.FillResourcesForTest(),Is.True);
            Assert.That(controller.TryBuildDeckForTest(new Vector2Int(0,4),out var deckError),Is.True,deckError);
            manager.AdvanceGameTimeForTest(config.BuildRecipe(S3ModuleKind.DeckPanel).productionSeconds + .01f);
            yield return PositionModuleAwayFromHud(station);
            yield return Click(WorldScreen(station.View.GetComponent<Collider>().bounds.center));
            Assert.That(controller.SelectedModule,Is.SameAs(station));
            Assert.That(manager.Player.SetSpawnState(raft.TransformPoint(S3GridCoordinates.CellCenterLocal(new Vector2Int(0,0))),Vector3.forward),Is.True);
            Assert.That(controller.SetSteering(true),Is.True,manager.Status);
            Assert.That(controller.SelectedModule,Is.Null,"Steering clears the repair target selection.");
            foreach(var key in new[]{Key.W,Key.S,Key.A,Key.D})
            {
                var before=raft.position; Press(keyboard[key]);
                yield return new WaitForSeconds(.12f); Release(keyboard[key]); yield return null;
                Assert.That(Vector3.Distance(before,raft.position),Is.GreaterThan(.01f),key+":"+manager.Status);
            }
            // A second repair must advance with the real Update loop and allow driving again.
            Assert.That(controller.SetSteering(false), Is.True);
            controller.Hull.Restore(40f);
            foreach (var amount in config.repairInputs) Add(amount.itemId, amount.quantity);
            Assert.That(controller.RequestRepair(), Is.True, manager.Status);
            var remaining = controller.Queue.Jobs[0].remaining;
            yield return new WaitForSeconds(.35f);
            Assert.That(controller.Queue.Jobs[0].remaining, Is.LessThan(remaining - .2f), "Second repair countdown must tick in real frames.");
            yield return Until(() => controller.Queue.Jobs.Count == 0, "Second repair completes through Update");
            Assert.That(controller.Hull.Health, Is.EqualTo(40f + config.repairAmount));
            Assert.That(controller.SetSteering(true), Is.True, manager.Status);
            var afterRepair = raft.position;
            Press(keyboard[Key.D]); yield return new WaitForSeconds(.2f);
            var driveTrace = " move=" + S0InputService.Instance.Move + " pressed=" + keyboard.dKey.isPressed +
                " currentKeyboard=" + (Keyboard.current == keyboard) + " ready=" + S0InputService.Instance.IsReady +
                " canAct=" + manager.CanAct + " state=" + S0WorldState.Current + " scale=" + Time.timeScale +
                " clock=" + ((S1ClockRuntime)manager.Clock).InspectionRate + " hull=" + controller.Hull.Health +
                " multiplier=" + controller.Hull.EnvironmentMovementMultiplier;
            Release(keyboard[Key.D]); yield return null;
            Assert.That(Vector3.Distance(afterRepair, raft.position), Is.GreaterThan(.02f), manager.Status + driveTrace);
        }

        [UnityTest]
        public IEnumerator RealSalvageAmbusherWakesMovesAndDamagesNearbyPlayer()
        {
            yield return LoadRealScene();
            S1GameManager.EncounterReadyOverride = () => false;
            var ambusher = Object.FindFirstObjectByType<S2Ambusher>();
            Assert.That(ambusher, Is.Not.Null);
            var start = ambusher.transform.position;
            Assert.That(manager.Player.SetSpawnState(start + Vector3.back * 2.2f, Vector3.forward), Is.True);
            Physics.SyncTransforms();
            var blockers = string.Join(", ", Physics.RaycastAll(new Ray(start, Vector3.back), 2.2f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).Select(hit => hit.collider.name));
            var health = manager.Vitals.hp;
            yield return Until(() => ambusher.IsWindingUp, "Salvage ambusher activation; blockers=" + blockers);
            yield return new WaitForSeconds(2f);
            Assert.That(Vector3.Distance(ambusher.transform.position, start), Is.GreaterThan(0.1f),
                "Ambusher must move after windup; blockers=" + blockers);
            Assert.That(manager.Vitals.hp, Is.LessThan(health), manager.Status);
        }

        [UnityTest]
        public IEnumerator MiddleMousePanTranslatesCameraWithoutChangingFrozenAngle()
        {
            yield return LoadRealScene();
            var cameraController = Object.FindFirstObjectByType<S0IsoCamera>();
            var rotation = cameraController.transform.rotation;
            Set(mouse.position, new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));
            Press(mouse.middleButton); yield return null; yield return null;
            Set(mouse.position, new Vector2(Screen.width * 0.5f + 90f, Screen.height * 0.5f + 40f));
            yield return null; yield return null;
            Release(mouse.middleButton); yield return null;
            Assert.That(cameraController.PanOffset.sqrMagnitude, Is.GreaterThan(0.01f));
            Assert.That(Quaternion.Angle(rotation, cameraController.transform.rotation), Is.LessThan(0.01f));
            var offset = cameraController.PanOffset;
            Set(mouse.position, Vector2.zero); yield return null; yield return null;
            Assert.That(cameraController.PanOffset, Is.EqualTo(offset));
        }

        [UnityTest]
        public IEnumerator InvalidMoveRotationAndRecyclePreserveAtomicBuildingState()
        {
            yield return LoadRealScene();
            BuildFacility("purifier_basic");
            var module = controller.Construction.Modules.Single(record => record.Kind == S3ModuleKind.Purifier);
            var original = module.AnchorCell;
            var rotation = module.RotationQuarterTurns;
            yield return PositionModuleAwayFromHud(module);
            yield return Click(WorldScreen(module.View.GetComponent<Collider>().bounds.center), true);
            yield return Click(GuiScreen(controller.SelectionMenuActionRect(0)));
            Assert.That(module.RotationQuarterTurns, Is.EqualTo((rotation + 1) & 3), manager.Status);
            Assert.That(controller.IsSelectionMenuOpen, Is.False);
            Assert.That(manager.InventoryUsedSlots, Is.Zero);

            yield return OpenMoveMenu(module);
            yield return DragModule(module, new Vector2Int(-1, original.y));
            Assert.That(controller.IsMoveAwaitingConfirmation, Is.True);
            yield return Click(GuiScreen(controller.ConfirmMoveRect));
            Assert.That(controller.IsMovingModule, Is.True);
            Assert.That(module.AnchorCell, Is.EqualTo(original));
            yield return Click(GuiScreen(controller.CancelMoveRect));
            Assert.That(controller.IsMovingModule, Is.False);

            yield return Click(WorldScreen(module.View.GetComponent<Collider>().bounds.center), true);
            yield return Click(GuiScreen(controller.SelectionMenuActionRect(2)));
            Assert.That(controller.Construction.FindById(module.Id), Is.Null, manager.Status);
            Assert.That(controller.SelectedModule, Is.Null);
            Assert.That(manager.HasFacility("purifier_basic"), Is.False);
            Assert.That(manager.InventoryUsedSlots, Is.GreaterThan(0), "Recycle returns materials once.");
        }

        [UnityTest]
        public IEnumerator DragReleasedOverUiStillWaitsForConfirmationAndCanCancel()
        {
            yield return LoadRealScene();
            BuildFacility("purifier_basic");
            var module = controller.Construction.Modules.Single(record => record.Kind == S3ModuleKind.Purifier);
            var original = module.AnchorCell;
            yield return OpenMoveMenu(module);
            Set(mouse.position, WorldScreen(module.View.GetComponent<Collider>().bounds.center));
            Press(mouse.leftButton); yield return null; yield return null;
            Set(mouse.position, GuiScreen(AquaHudLayout.CommandPanel));
            yield return null; yield return null;
            Assert.That(controller.PointerOnPanel, Is.True);
            Release(mouse.leftButton); yield return null; yield return null;
            Assert.That(controller.IsMoveAwaitingConfirmation, Is.True, "Releasing over a panel must not lose the release event.");
            yield return Click(GuiScreen(controller.CancelMoveRect));
            Assert.That(controller.IsMovingModule, Is.False);
            Assert.That(module.AnchorCell, Is.EqualTo(original));
            Assert.That(manager.IsPaused, Is.False);
        }

        [UnityTest]
        public IEnumerator SalvageLabelsIdentifyContentsAndFollowClaimRestoreRefreshVisibility()
        {
            yield return LoadRealScene();
            var targetObject = new GameObject("AuditSalvage", typeof(MeshFilter), typeof(MeshRenderer), typeof(S1SalvageTarget));
            var target = targetObject.GetComponent<S1SalvageTarget>();
            target.Configure("audit_crate", new[] { new S1Amount { itemId = "wood", quantity = 2 },
                new S1Amount { itemId = "plastic", quantity = 1 }, new S1Amount { itemId = "metal", quantity = 1 } }, false);
            target.RestoreState(new S1SalvageState { claimed = true, refreshRemaining = 5f });
            yield return Until(() => target.GetComponentInChildren<AquaWorldLabel>() != null, "Salvage label skin");
            var label = target.GetComponentInChildren<AquaWorldLabel>();
            Assert.That(label.HoverOnly, Is.True, "Resource detail only appears on hover.");
            label.SetHoverOnly(false); // Isolate the gameplay claim/refresh visibility contract.
            var text = label.GetComponent<TextMesh>();
            var renderer = label.GetComponent<Renderer>();
            Assert.That(text.text, Is.EqualTo(target.ContentsLabel));
            Assert.That(renderer.sharedMaterial, Is.EqualTo(text.font.material));
            Assert.That(renderer.enabled, Is.False, "A target restored as claimed must not get a visible ghost label.");
            target.TickRefresh(6f); yield return null;
            Assert.That(renderer.enabled, Is.True);
            manager.Inventory.Clear();
            Assert.That(target.TryBeginClaim(manager), Is.True);
            Assert.That(target.CompleteClaim(manager), Is.True, manager.Status);
            yield return null;
            Assert.That(renderer.enabled, Is.False);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(2));
            target.TickRefresh(S1ConfigRuntime.Current.salvageCooldown + 0.1f); yield return null;
            Assert.That(renderer.enabled, Is.True);
            Object.Destroy(targetObject);
        }

        [UnityTest]
        public IEnumerator SceneConstructionQueueAndRestoreUseS3Authority()
        {
            yield return LoadRealScene();
            Assert.That(controller.IsInitialized, Is.True);
            Assert.That(controller.Construction.Modules.Count, Is.EqualTo(4));
            BuildCampfire();

            foreach (var facilityId in new[] { "purifier_basic", "workbench_basic", "storage_basic" })
            {
                manager.Inventory.Clear();
                var recipe = S1ConfigRuntime.Current.recipes.First(candidate => candidate.id == facilityId);
                foreach (var input in recipe.inputs) Add(input.itemId, input.quantity);
                Assert.That(manager.TryBuildNextFacility(), Is.True, manager.Status);
                Assert.That(controller.Queue.Jobs.Count, Is.EqualTo(1));
                Assert.That(manager.HasFacility(facilityId), Is.False);
                manager.AdvanceGameTimeForTest(recipe.productionSeconds + 0.01f);
                Assert.That(manager.HasFacility(facilityId), Is.True, facilityId);
            }

            manager.Inventory.Clear();
            Add("metal", 1);
            Assert.That(controller.TryProduceAmmoPack(), Is.True, manager.Status);
            Assert.That(manager.Status, Does.Contain("弹药包已加入生产队列"));
            Assert.That(controller.Queue.Jobs.Count, Is.EqualTo(1));
            Assert.That(manager.Inventory.Count("metal"), Is.EqualTo(1));
            manager.AdvanceGameTimeForTest(2.9f);
            Assert.That(manager.Inventory.Count("ammo"), Is.Zero);
            manager.AdvanceGameTimeForTest(0.2f);
            Assert.That(manager.Inventory.Count("metal"), Is.Zero);
            Assert.That(manager.Inventory.Count("ammo"), Is.EqualTo(6));

            manager.Inventory.Clear();
            Add("mangrove_herb", 2);
            Add("fiber", 1);
            Assert.That(controller.TryProduceHerbalMedkit(), Is.True, manager.Status);
            Assert.That(manager.Status, Does.Contain("草药医疗包已加入生产队列"));
            manager.AdvanceGameTimeForTest(7.9f);
            Assert.That(manager.Inventory.Count("medkit_basic"), Is.Zero);
            manager.AdvanceGameTimeForTest(0.2f);
            Assert.That(manager.Inventory.Count("mangrove_herb"), Is.Zero);
            Assert.That(manager.Inventory.Count("fiber"), Is.Zero);
            Assert.That(manager.Inventory.Count("medkit_basic"), Is.EqualTo(1));
            manager.Vitals.hp = 60f;
            Assert.That(manager.TryUseItem("medkit_basic").Succeeded, Is.True, manager.Status);
            Assert.That(manager.Vitals.hp, Is.EqualTo(85f));
            Assert.That(manager.Inventory.Count("medkit_basic"), Is.Zero);

            manager.Inventory.Clear();
            Add("copper_wire", 1);
            Add("battery_cell", 1);
            Assert.That(controller.TryProduceElectricalAmmoPack(), Is.True, manager.Status);
            manager.AdvanceGameTimeForTest(11.9f);
            Assert.That(manager.Inventory.Count("ammo"), Is.Zero);
            manager.AdvanceGameTimeForTest(0.2f);
            Assert.That(manager.Inventory.Count("copper_wire"), Is.Zero);
            Assert.That(manager.Inventory.Count("battery_cell"), Is.Zero);
            Assert.That(manager.Inventory.Count("ammo"), Is.EqualTo(12));

            manager.Inventory.Clear();
            Add("alloy_plate", 1);
            Assert.That(controller.TryReclaimAlloy(), Is.True, manager.Status);
            manager.AdvanceGameTimeForTest(6.1f);
            Assert.That(manager.Inventory.Count("alloy_plate"), Is.Zero);
            Assert.That(manager.Inventory.Count("metal"), Is.EqualTo(3));

            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Message);
            Assert.That(saved.Data.schemaVersion, Is.EqualTo(S1SaveService.BaseSchemaVersion));
            Assert.That(saved.Data.baseWorld, Is.Not.Null);
            var cancelled = controller.PrepareRestore(saved.Data);
            controller.CancelRestore();
            Assert.Throws<InvalidOperationException>(() => cancelled());
            Assert.That(controller.Queue.Jobs.Count, Is.Zero);

            var committed = controller.PrepareRestore(saved.Data);
            committed();
            Assert.That(controller.Construction.Modules.Count, Is.EqualTo(8));
            Assert.That(manager.HasFacility("purifier_basic"), Is.True);
            Assert.That(manager.HasFacility("workbench_basic"), Is.True);
            Assert.That(manager.HasFacility("storage_basic"), Is.True);
        }

        private IEnumerator LoadRealScene()
        {
            Time.timeScale = 1f;
            foreach (var bootstrap in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None))
                Object.Destroy(bootstrap.gameObject);
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None))
                Object.Destroy(input.gameObject);
            yield return null;
            savePath = Path.Combine(Path.GetTempPath(), "aqua-s3-scene-" + Guid.NewGuid().ToString("N") + ".json");
            saves = new S1SaveService(savePath);
            SceneManager.sceneLoaded += BindIsolatedSaveService;
            keyboard = InputSystem.AddDevice<Keyboard>();
            S1Session.PrepareNewGame();
            yield return SceneManager.LoadSceneAsync("Boot");
            yield return Until(() => SceneManager.GetActiveScene().name == "Title" &&
                S0WorldState.Current == GameStateId.Title && S0Bootstrap.Instance != null &&
                !S0Bootstrap.Instance.IsLoading && S0InputService.Instance != null && S0InputService.Instance.IsReady, "Boot -> Title");
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            keyboard = InputSystem.AddDevice<Keyboard>();
            yield return Tap(Key.Enter);
            yield return Until(() => SceneManager.GetActiveScene().name == "S1Gameplay" &&
                S0WorldState.Current == GameStateId.Gameplay &&
                Object.FindFirstObjectByType<S1GameManager>()?.Player != null, "Title -> S1Gameplay");
            manager = Object.FindFirstObjectByType<S1GameManager>();
            controller = Object.FindFirstObjectByType<S3BuildController>();
            yield return Until(() => controller != null && controller.IsInitialized, "S3 initialization");
            mouse = InputSystem.AddDevice<Mouse>();
            Assert.That(manager.Player.SetSpawnState(manager.PlayerBirthPosition, Vector3.forward), Is.True);
            yield return new WaitForSeconds(0.6f);
            TestContext.WriteLine($"Pointer test viewport: {Screen.width}x{Screen.height}");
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
            S0InputService.SetForceFocusedForTest(false);
            SceneManager.sceneLoaded -= BindIsolatedSaveService;
            Time.timeScale = 1f;
            S1Session.PrepareNewGame();
            var gameplay = SceneManager.GetSceneByName("S1Gameplay");
            if (gameplay.IsValid() && gameplay.isLoaded)
            {
                var cleanup = SceneManager.CreateScene("S3RegressionCleanup");
                SceneManager.SetActiveScene(cleanup);
                yield return SceneManager.UnloadSceneAsync(gameplay);
            }
            foreach (var bootstrap in Object.FindObjectsByType<S0Bootstrap>(FindObjectsSortMode.None))
                Object.Destroy(bootstrap.gameObject);
            foreach (var input in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None))
                Object.Destroy(input.gameObject);
            yield return null;
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (!string.IsNullOrEmpty(savePath))
            {
                if (File.Exists(savePath)) File.Delete(savePath);
                if (File.Exists(savePath + ".tmp")) File.Delete(savePath + ".tmp");
            }
        }

        public override void TearDown()
        {
            foreach (var service in Object.FindObjectsByType<S0InputService>(FindObjectsSortMode.None))
                Object.DestroyImmediate(service.gameObject);
            if (keyboard != null && InputSystem.devices.Contains(keyboard)) InputSystem.RemoveDevice(keyboard);
            keyboard = null;
            base.TearDown();
        }

        private void Add(string id, int count) => Assert.That(manager.Inventory.TryAdd(id, count, out var error), Is.True, id + ":" + error);

        private void BuildFacility(string id)
        {
            BuildCampfire();
            manager.Inventory.Clear();
            var recipe = S1ConfigRuntime.Current.recipes.Single(candidate => candidate.id == id);
            foreach (var amount in recipe.inputs) Add(amount.itemId, amount.quantity);
            Assert.That(manager.TryBuildNextFacility(), Is.True, manager.Status);
            manager.AdvanceGameTimeForTest(recipe.productionSeconds + 0.01f);
            Assert.That(manager.HasFacility(id), Is.True, manager.Status);
        }

        private void BuildCampfire()
        {
            if (controller.CampfireCompleted) return;
            manager.Inventory.Clear();
            var recipe = S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.Campfire);
            foreach (var amount in recipe.inputs) Add(amount.itemId, amount.quantity);
            Assert.That(controller.TryBuildLegacyCampfire(out var error), Is.True, error);
            manager.AdvanceGameTimeForTest(recipe.productionSeconds + 0.01f);
            Assert.That(controller.CampfireCompleted, Is.True, manager.Status);
        }

        private void AssertVisibleConstructionText(string prefix)
        {
            var canvasHud = controller.GetComponent<AquaS3BuildHudCanvas>();
            Assert.That(canvasHud, Is.Not.Null);
            var label = canvasHud.GetComponentsInChildren<Text>().Single(text => text.isActiveAndEnabled && text.text.StartsWith(prefix));
            Assert.That(label.GetComponentInParent<Canvas>().sortingOrder, Is.GreaterThan(50));
            var corners = new Vector3[4];
            label.rectTransform.GetWorldCorners(corners);
            foreach (var corner in corners)
            {
                Assert.That(corner.x, Is.InRange(0f, (float)Screen.width));
                Assert.That(corner.y, Is.InRange(0f, (float)Screen.height));
            }
            foreach (var activeLabel in canvasHud.GetComponentsInChildren<Text>().Where(text => text.isActiveAndEnabled))
            {
                activeLabel.rectTransform.GetWorldCorners(corners);
                foreach (var corner in corners)
                {
                    Assert.That(corner.x, Is.InRange(0f, (float)Screen.width), activeLabel.text + " horizontal bounds");
                    Assert.That(corner.y, Is.InRange(0f, (float)Screen.height), activeLabel.text + " vertical bounds");
                }
            }
        }

        private IEnumerator OpenMoveMenu(S3PlacedModuleRecord module)
        {
            yield return PositionModuleAwayFromHud(module);
            yield return Click(WorldScreen(module.View.GetComponent<Collider>().bounds.center), true);
            Assert.That(controller.IsSelectionMenuOpen, Is.True);
            yield return Click(GuiScreen(controller.SelectionMenuActionRect(1)));
            Assert.That(controller.IsMovingModule, Is.True, manager.Status);
        }

        private IEnumerator PositionModuleAwayFromHud(S3PlacedModuleRecord module)
        {
            yield return PositionWorldAwayFromHud(module.View.GetComponent<Collider>().bounds.center);
        }

        private IEnumerator PositionWorldAwayFromHud(Vector3 world)
        {
            yield return new WaitForSeconds(0.6f);
            var desired = new Vector2(Screen.width * .36f, Screen.height * .48f);
            var delta = desired - WorldScreen(world);
            var start = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            Set(mouse.position, start);
            Press(mouse.middleButton); yield return null; yield return null;
            Set(mouse.position, start + delta); yield return null; yield return null;
            Release(mouse.middleButton);
            yield return new WaitForSeconds(0.6f);
        }

        private IEnumerator DragModule(S3PlacedModuleRecord module, Vector2Int target)
        {
            Set(mouse.position, WorldScreen(module.View.GetComponent<Collider>().bounds.center));
            Press(mouse.leftButton); yield return null; yield return null;
            Set(mouse.position, WorldScreen(GameObject.Find("S1_Raft").transform.TransformPoint(S3GridCoordinates.CellCenterLocal(target))));
            yield return null; yield return null;
            Release(mouse.leftButton); yield return null; yield return null;
        }

        private IEnumerator WaitForStableProjection(Collider target)
        {
            var previous = WorldScreen(target.bounds.center);
            var deadline = Time.realtimeSinceStartup + 20f;
            var stableFrames = 0;
            while (stableFrames < 3 && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                Physics.SyncTransforms();
                var current = WorldScreen(target.bounds.center);
                stableFrames = Vector2.Distance(previous, current) < 0.25f ? stableFrames + 1 : 0;
                previous = current;
            }
            Assert.That(stableFrames, Is.EqualTo(3), "The fixture must wait for camera follow and spawned collider projection to settle.");
            Assert.That(mouse.middleButton.isPressed, Is.False, "Fixture panning must finish before clicking a world target.");
        }

        private IEnumerator Click(Vector2 position, bool right = false)
        {
            Set(mouse.position, position); yield return null;
            var button = right ? mouse.rightButton : mouse.leftButton;
            Press(button); yield return null; yield return null;
            Release(button); yield return null; yield return null;
        }

        private static Vector2 WorldScreen(Vector3 world) => Camera.main.WorldToScreenPoint(world);
        private static Vector2 GuiScreen(Rect rect) => new Vector2(rect.center.x, Screen.height - rect.center.y);

        private IEnumerator Tap(Key key)
        {
            Press(keyboard[key]);
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return null;
        }

        private static IEnumerator Until(Func<bool> predicate, string step)
        {
            var deadline = Time.realtimeSinceStartup + 20f;
            while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(predicate(), Is.True, step);
        }
    }
}
