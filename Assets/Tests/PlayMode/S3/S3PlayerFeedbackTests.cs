using System.Collections;
using System.IO;
using System.Linq;
using Aqua.Core;
using Aqua.Input;
using Aqua.S1;
using Aqua.S3;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S3
{
    public sealed partial class S3SceneRegressionTests
    {
        [UnityTest] public IEnumerator PauseQuitWithoutSavingSkipsApplicationQuitAutosave()
        {
            yield return LoadRealScene();
            Assert.That(manager.Save().Succeeded, Is.True);
            var original = File.ReadAllBytes(savePath);
            Add("wood", 1);
            manager.SetPausedForTest(true);
            var hud = Object.FindFirstObjectByType<S1HudController>();
            yield return Click(GuiScreen(hud.PauseButtonRect(6)));
            typeof(S1GameManager).GetMethod("OnApplicationQuit", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(manager, null);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(savePath));
            manager.SetPausedForTest(false);
        }

        [UnityTest] public IEnumerator PauseMouseWorksWithoutSavingAndDiscardReturnsToTitle()
        {
            yield return LoadRealScene(); S0InputService.SetForceFocusedForTest(true);
            Assert.That(manager.Save().Succeeded,Is.True); var bytes=File.ReadAllBytes(savePath);
            Add("wood",5); manager.SetPausedForTest(true); yield return null;
            CollectionAssert.AreEqual(bytes,File.ReadAllBytes(savePath),"Opening Esc must not replace the saved progress.");
            var hud=Object.FindFirstObjectByType<S1HudController>();
            Assert.That(hud.PauseOptions,Is.EqualTo(7));
            Assert.That(S0InputService.Instance.Aim.HasScreenPosition,Is.False,"Gameplay aiming remains suppressed in pause.");
            yield return Click(GuiScreen(hud.PauseButtonRect(0)));
            Assert.That(manager.IsPaused,Is.False,"Mouse must activate Continue while gameplay aim is blocked.");
            manager.SetPausedForTest(true); yield return null;
            yield return Click(GuiScreen(hud.PauseButtonRect(5)));
            yield return Until(()=>S0WorldState.Current==GameStateId.Title,"discard return to title");
            yield return null;
            Assert.That(Object.FindObjectsByType<Text>(FindObjectsSortMode.None).Any(text => text.isActiveAndEnabled && text.text == "暂停"), Is.False);
            CollectionAssert.AreEqual(bytes,File.ReadAllBytes(savePath),"Discard returns to title without touching the primary or backup save.");
        }

        [UnityTest] public IEnumerator ClickingSelectedBuildingAgainClearsSelection()
        {
            yield return LoadRealScene(); S0InputService.SetForceFocusedForTest(true);
            BuildFacility("purifier_basic");
            var module=controller.Construction.Modules.Single(record=>record.Kind==S3ModuleKind.Purifier);
            yield return PositionModuleAwayFromHud(module);
            var point=WorldScreen(module.View.GetComponent<Collider>().bounds.center);
            yield return Click(point); Assert.That(controller.SelectedModule,Is.SameAs(module));
            yield return Click(point); Assert.That(controller.SelectedModule,Is.Null);
            yield return Click(point); Assert.That(controller.SelectedModule,Is.SameAs(module));
        }

        [UnityTest] public IEnumerator BackpackShows25CellsPerPageUnlocksWithMaterialsAndRestoresWeight()
        {
            yield return LoadRealScene(); S0InputService.SetForceFocusedForTest(true);
            manager.Inventory.Clear(); Add("wood",100);
            Assert.That(manager.InventoryUsedSlots,Is.EqualTo(2)); Assert.That(manager.InventorySlotCapacity,Is.EqualTo(30));
            Assert.That(manager.Inventory.Capacity, Is.EqualTo(50f));
            yield return Tap(Key.Tab);
            var hud=Object.FindFirstObjectByType<S1HudController>();
            var labels=hud.GetComponentsInChildren<Text>().Where(text=>text.isActiveAndEnabled).ToArray();
            Assert.That(hud.BackpackVisibleSlots, Is.EqualTo(25));
            Assert.That(hud.BackpackPageCount, Is.EqualTo(2));
            Assert.That(labels.Count(text=>text.text=="锁定"),Is.EqualTo(0), "The first 25 slots are visible on page one; locked cells are on later pages.");
            Assert.That(labels.Any(text=>text.text==AquaPlayerText.ItemName("wood")+"\n×99"),Is.True);
            Assert.That(labels.Any(text=>text.text==AquaPlayerText.ItemName("wood")+"\n×1"),Is.True);
            var before=manager.Inventory.Count("wood");
            yield return Click(GuiScreen(hud.BackpackUpgradeRect));
            Assert.That(manager.InventorySlotCapacity,Is.EqualTo(30)); Assert.That(manager.Inventory.Count("wood"),Is.EqualTo(before));
            Add("plastic",10); Add("fiber",10);
            yield return Click(GuiScreen(hud.BackpackUpgradeRect));
            Assert.That(manager.InventorySlotCapacity,Is.EqualTo(50)); Assert.That(manager.Inventory.Count("wood"),Is.EqualTo(80));
            Assert.That(manager.Inventory.Capacity, Is.EqualTo(100f));
            Add("metal",20); Add("fiber",20);
            yield return Click(GuiScreen(hud.BackpackUpgradeRect));
            Assert.That(manager.InventorySlotCapacity,Is.EqualTo(100));
            Assert.That(manager.Inventory.Capacity, Is.EqualTo(300f));
            Assert.That(manager.Inventory.CurrentWeight,Is.EqualTo(40f));
            yield return Tap(Key.Tab); yield return null;
            Assert.That(manager.Player.MovementSpeedMultiplier,Is.EqualTo(1f).Within(.001f));
            Assert.That(manager.Save().Succeeded,Is.True);
            var data=saves.Load().Data;
            typeof(S1GameManager).GetMethod("Restore",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(manager,new object[]{data});
            yield return null;
            Assert.That(manager.InventorySlotCapacity,Is.EqualTo(100));
            Assert.That(manager.Inventory.Capacity, Is.EqualTo(300f));
            Assert.That(manager.Inventory.Count("wood"),Is.EqualTo(40));
            Assert.That(manager.Player.MovementSpeedMultiplier,Is.EqualTo(1f).Within(.001f));
            manager.Inventory.Clear(); yield return null;
            Assert.That(manager.Player.MovementSpeedMultiplier,Is.EqualTo(1f));
        }

        [UnityTest] public IEnumerator RightClickWalksOnFreeDeckAndZoomReturnsToDefault()
        {
            yield return LoadRealScene(); S0InputService.SetForceFocusedForTest(true);
            manager.Inventory.Clear();
            var start = manager.Player.Position;
            var destination = start + Vector3.right * 1.5f;
            yield return PositionWorldAwayFromHud(destination);
            yield return Click(WorldScreen(destination), true);
            yield return Until(() => Vector3.Distance(manager.Player.Position, destination) < .35f, "Right-click deck walking destination");
            Assert.That(controller.IsSelectionMenuOpen, Is.False, "An unselected deck must accept a movement command.");
            var camera = Camera.main;
            var originalSize = camera.orthographicSize;
            for (var i = 0; i < 6; i++) { Set(mouse.scroll, new Vector2(0, 120)); yield return null; }
            Assert.That(camera.orthographicSize, Is.LessThan(originalSize));
            for (var i = 0; i < 12; i++) { Set(mouse.scroll, new Vector2(0, -120)); yield return null; }
            Assert.That(camera.orthographicSize, Is.EqualTo(originalSize).Within(.001f));
            Set(mouse.scroll, Vector2.zero);
            Assert.That(manager.OpenInventoryPanel(), Is.True);
            var inventory = Object.FindFirstObjectByType<S1HudController>().InventoryPanelRect;
            Set(mouse.position, new Vector2(inventory.center.x, Screen.height - inventory.center.y));
            for (var i = 0; i < 3; i++) { Set(mouse.scroll, new Vector2(0, 120)); yield return null; }
            Assert.That(camera.orthographicSize, Is.EqualTo(originalSize).Within(.001f),
                "Scrolling the backpack pages must not zoom the world camera.");
            Set(mouse.scroll, Vector2.zero);
            manager.CloseInventoryPanel();
        }

        [UnityTest] public IEnumerator RestoredDeckKeepsItsOwnOpaqueMaterialAcrossRepeatedLoads()
        {
            yield return LoadRealScene();
            var saved = manager.Save(); Assert.That(saved.Succeeded, Is.True, saved.Message);
            for (var cycle = 0; cycle < 2; cycle++)
            {
                var originals = controller.Construction.Modules.Where(module => module.IsCore)
                    .Select(module => module.View.GetComponent<MeshRenderer>().sharedMaterial).ToArray();
                typeof(S1GameManager).GetMethod("Restore", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(manager, new object[] { saved.Data });
                yield return null; yield return null;
                foreach (var deck in controller.Construction.Modules.Where(module => module.IsCore))
                {
                    var renderer = deck.View.GetComponent<MeshRenderer>();
                    Assert.That(renderer.forceRenderingOff, Is.False);
                    Assert.That(renderer.sharedMaterial != null, Is.True, "Source material release must not erase restored deck.");
                    Assert.That(originals.Contains(renderer.sharedMaterial), Is.False, "Each restored surface owns its material.");
                    Assert.That(renderer.sharedMaterial.GetFloat("_ZWrite"), Is.EqualTo(1f));
                }
            }
        }
    }
}
