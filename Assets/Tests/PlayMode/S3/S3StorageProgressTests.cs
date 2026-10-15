using System.Collections;
using System.Linq;
using System.Reflection;
using Aqua.Core;
using Aqua.Presentation;
using Aqua.S1;
using Aqua.S3;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S3
{
    public sealed partial class S3SceneRegressionTests
    {
        private IEnumerator SelectInventoryGridItem(S1HudController hud, string id)
        {
            yield return null;
            if (hud.SelectedBackpackItem == id) yield break;
            if (manager.StoragePanelOpen)
            {
                var backpack = manager.Inventory.Count(id) > 0;
                if (hud.StorageShowingBackpack != backpack) yield return Click(GuiScreen(hud.StorageTabRect(backpack ? 1 : 0)));
            }
            var index = hud.GridSlots.FindIndex(entry => entry.itemId == id);
            Assert.That(index, Is.InRange(0, 24), "Fixture cargo must appear on page one: " + id);
            yield return Click(GuiScreen(hud.BackpackSlotRect(index)));
        }

        [UnityTest]
        public IEnumerator StorageGridHasRealStackLimitsUpgradesTwiceAndKeepsFeedbackVisible()
        {
            yield return LoadRealScene();
            BuildFacility("purifier_basic"); BuildFacility("workbench_basic"); BuildFacility("storage_basic");
            var chest = controller.Construction.Modules.Single(x => x.Kind == S3ModuleKind.Storage);
            manager.Player.SetSpawnState(chest.View.transform.position + Vector3.back, Vector3.forward);
            manager.Inventory.Clear(); Add("wood", 2476);
            Assert.That(manager.StorageSlotCapacity, Is.EqualTo(25));
            Assert.That(manager.TryTransferStorage("wood", 2475, true), Is.True);
            Assert.That(manager.StorageUsedSlots, Is.EqualTo(25));
            Assert.That(manager.TryTransferStorage("wood", 1, true), Is.False);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(1), "Full-box transfer is atomic.");
            Assert.That(manager.OpenStoragePanel(), Is.True);
            yield return null;
            var hud = Object.FindFirstObjectByType<S1HudController>();
            Assert.That(hud.GridSlots.Count, Is.EqualTo(25));
            Assert.That(hud.BackpackVisibleSlots, Is.EqualTo(25));
            Assert.That(manager.TryExpandStorageWithMaterials(), Is.False);
            StringAssert.Contains("缺", manager.Status);
            yield return null;
            Assert.That(hud.GetComponentsInChildren<Text>().Any(x => x.isActiveAndEnabled && x.text.Contains("材料不足")), Is.True);
            Add("enemy_scrap", 3); Add("metal", 5);
            yield return Click(GuiScreen(hud.StorageUpgradeRect));
            Assert.That(manager.StorageSlotCapacity, Is.EqualTo(50));
            Assert.That(manager.StorageLevel, Is.EqualTo(2));
            Assert.That(hud.BackpackPageCount, Is.EqualTo(2));
            Add("wood", 20); Add("enemy_scrap", 6); Add("metal", 10);
            yield return Click(GuiScreen(hud.StorageUpgradeRect));
            Assert.That(manager.StorageSlotCapacity, Is.EqualTo(100));
            Assert.That(manager.StorageLevel, Is.EqualTo(3));
            Assert.That(manager.TryTransferStorage("wood", 1, false), Is.True);
            Assert.That(manager.Save().Succeeded, Is.True);
            var data = saves.Load().Data;
            Assert.That(data.storageGridVersion, Is.EqualTo(1));
            typeof(S1GameManager).GetMethod("Restore", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(manager, new object[] { data });
            yield return null;
            Assert.That(manager.StorageSlotCapacity, Is.EqualTo(100));
            Assert.That(manager.StorageEntries.Single(x => x.itemId == "wood").quantity, Is.EqualTo(2474));
        }

        [UnityTest]
        public IEnumerator LegacyTwentySlotBoxMigratesWithoutDroppingOversizedStacks()
        {
            yield return LoadRealScene();
            BuildFacility("purifier_basic"); BuildFacility("workbench_basic"); BuildFacility("storage_basic");
            Assert.That(manager.Save().Succeeded, Is.True);
            var legacy = saves.Load().Data;
            legacy.storageGridVersion = 0; legacy.storageSlotCapacity = 20;
            legacy.storageContainersVersion = 0; legacy.storageContainers.Clear(); legacy.selectedStorageContainerId = null;
            legacy.storage = new System.Collections.Generic.List<S1InventoryEntry> { new S1InventoryEntry("wood", 5000) };
            Assert.That(saves.Save(legacy).Succeeded, Is.True);
            typeof(S1GameManager).GetMethod("Restore", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(manager, new object[] { saves.Load().Data });
            yield return null;
            Assert.That(manager.StorageSlotCapacity, Is.EqualTo(51));
            Assert.That(manager.StorageUsedSlots, Is.EqualTo(51));
            Assert.That(manager.StorageEntries.Single().quantity, Is.EqualTo(5000));
            Assert.That(manager.Save().Succeeded, Is.True);
            Assert.That(saves.Load().Data.storageGridVersion, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator TwoStorageBoxesKeepSeparateItemsLevelsAndSaveIdentity()
        {
            yield return LoadRealScene();
            BuildFacility("purifier_basic"); BuildFacility("workbench_basic"); BuildFacility("storage_basic");
            var first = controller.Construction.Modules.Single(module => module.Kind == S3ModuleKind.Storage);
            var firstId = first.Id;
            manager.Player.SetSpawnState(first.View.transform.position + Vector3.back, Vector3.forward);
            manager.Inventory.Clear(); Add("wood", 150); Add("enemy_scrap", 3); Add("metal", 5);
            Assert.That(manager.OpenStoragePanel(firstId), Is.True);
            Assert.That(manager.TryTransferStorage("wood", 150, true), Is.True);
            Assert.That(manager.TryExpandStorageWithMaterials(), Is.True);
            Assert.That(manager.StorageSlotCapacity, Is.EqualTo(50));
            manager.CloseInventoryPanel();
            manager.FillResourcesForTest();
            manager.Player.SetSpawnState(controller.RaftRoot.TransformPoint(Aqua.S3.S3GridCoordinates.CellCenterLocal(new Vector2Int(0, 0))), Vector3.forward);
            controller.EnterBuildMode();
            for (var attempt = 0; attempt < 10 && controller.CurrentModuleKind != S3ModuleKind.Storage; attempt++) controller.SelectNextModule();
            var secondCell = Enumerable.Range(0, 4).SelectMany(x => Enumerable.Range(0, 4).Select(y => new Vector2Int(x, y)))
                .First(cell => controller.Construction.ValidatePlacement(S3ModuleKind.Storage, cell, 0, S3WallEdge.North,
                    new Vector2Int(0, 0), true).IsValid);
            for (var frame = 0; frame < 12; frame++)
            {
                Set(mouse.position, (Vector2)Camera.main.WorldToScreenPoint(controller.RaftRoot.TransformPoint(S3GridCoordinates.CellCenterLocal(secondCell))));
                yield return null;
            }
            Assert.That(controller.IsPreviewLegal, Is.True, manager.Status);
            Press(keyboard.eKey); yield return null; Release(keyboard.eKey); yield return null;
            controller.ExitBuildMode();
            manager.AdvanceGameTimeForTest(S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.Storage).productionSeconds + .1f);
            var second = controller.Construction.Modules.Single(module => module.Kind == S3ModuleKind.Storage && module.Id != firstId);
            var secondId = second.Id;
            manager.Player.SetSpawnState(second.View.transform.position + Vector3.back, Vector3.forward);
            manager.Inventory.Clear(); Add("metal", 2);
            Assert.That(manager.OpenStoragePanel(secondId), Is.True);
            Assert.That(manager.StorageSlotCapacity, Is.EqualTo(25));
            Assert.That(manager.StorageUsedSlots, Is.EqualTo(0));
            Assert.That(manager.StorageLevelForContainer(firstId), Is.EqualTo(2));
            Assert.That(manager.StoredItemCountForContainer(firstId), Is.EqualTo(150));
            Assert.That(manager.TryTransferStorage("metal", 2, true), Is.True);
            Assert.That(manager.Save().Succeeded, Is.True);
            var saved = saves.Load().Data;
            Assert.That(saved.storageContainersVersion, Is.EqualTo(1));
            Assert.That(saved.storageContainers.Count, Is.EqualTo(2));
            var bytes = System.IO.File.ReadAllBytes(savePath);
            var invalid = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(saved));
            invalid.storageContainers[1].id = invalid.storageContainers[0].id;
            Assert.That(saves.Save(invalid).Succeeded, Is.False, "Duplicate container identities cannot overwrite a valid save.");
            CollectionAssert.AreEqual(bytes, System.IO.File.ReadAllBytes(savePath));
            Assert.That(manager.TryTransferStorage("metal", 2, false), Is.True);
            typeof(S1GameManager).GetMethod("Restore", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(manager, new object[] { saved });
            yield return null;
            Assert.That(manager.StorageContainerId, Is.EqualTo(secondId));
            Assert.That(manager.StorageEntries.Single().itemId, Is.EqualTo("metal"));
            Assert.That(manager.StorageEntries.Single().quantity, Is.EqualTo(2));
            first = controller.Construction.FindById(firstId);
            manager.Player.SetSpawnState(first.View.transform.position + Vector3.back, Vector3.forward);
            Assert.That(manager.OpenStoragePanel(firstId), Is.True);
            Assert.That(manager.StorageSlotCapacity, Is.EqualTo(50));
            Assert.That(manager.StorageEntries.Single().itemId, Is.EqualTo("wood"));
            Assert.That(manager.StorageEntries.Single().quantity, Is.EqualTo(150));
            Assert.That(manager.StoredItemCountForContainer(secondId), Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator ConstructionAndPurificationBarsTrackRealJobsAndBundledFontHasDeckGlyphs()
        {
            yield return LoadRealScene();
            var bundled = Resources.Load<Font>("Fonts/AquaCjkSC-Regular");
            Assert.That(bundled, Is.Not.Null);
            bundled.RequestCharactersInTexture("甲板", 64);
            foreach (var glyph in "甲板") Assert.That(bundled.HasCharacter(glyph), Is.True);
            yield return null;
            var deck = controller.Construction.Modules.First(module => module.IsCore);
            var label = deck.View.GetComponentInChildren<AquaWorldLabel>();
            Assert.That(label, Is.Not.Null);
            var right = label.transform.TransformVector(Vector3.right);
            var up = label.transform.TransformVector(Vector3.up);
            Assert.That(right.magnitude, Is.EqualTo(1f).Within(.001f), "Deck scale must not stretch the label width.");
            Assert.That(up.magnitude, Is.EqualTo(1f).Within(.001f), "Thin deck scale must not stretch the label height.");
            Assert.That(Vector3.Dot(right, up), Is.EqualTo(0f).Within(.001f), "Billboarding must preserve square glyph axes.");
            manager.FillResourcesForTest();
            Assert.That(controller.TryBuildLegacyCampfire(out var error), Is.True, error);
            yield return null;
            var job = controller.ConstructionJob;
            Assert.That(job, Is.Not.Null);
            var original = job.remaining;
            manager.AdvanceGameTimeForTest(1f);
            Assert.That(job.remaining, Is.LessThan(original));
            yield return null;
            Assert.That(controller.GetComponentsInChildren<Text>().Any(x => x.isActiveAndEnabled && x.text == "施工进度"), Is.True);
            manager.AdvanceGameTimeForTest(job.duration + .1f);
            BuildFacility("purifier_basic");
            var purifier = controller.Construction.Modules.Single(x => x.Kind == S3ModuleKind.Purifier);
            manager.Player.SetSpawnState(purifier.View.transform.position + Vector3.back, Vector3.forward);
            manager.Inventory.Clear(); Add("polluted_water", 1); Add("wood", 1);
            Assert.That(controller.TryStartPurifier(1, out error), Is.True, error);
            controller.OpenFacilityPanel(S3FacilityPanelKind.Purifier);
            manager.AdvanceGameTimeForTest(1f);
            var remaining = controller.Purifier.RemainingSeconds;
            Assert.That(remaining, Is.GreaterThan(0).And.LessThan(controller.Purifier.BatchDuration));
            yield return null;
            Assert.That(controller.GetComponentsInChildren<Text>().Any(x => x.isActiveAndEnabled && x.text == "净水进度"), Is.True);
            remaining = controller.Purifier.RemainingSeconds;
            manager.SetPausedForTest(true); manager.AdvanceGameTimeForTest(2f);
            Assert.That(controller.Purifier.RemainingSeconds, Is.EqualTo(remaining));
            manager.SetPausedForTest(false);
            Assert.That(controller.StopPurifier(out error), Is.True);
            manager.AdvanceGameTimeForTest(1f);
            Assert.That(controller.Purifier.RemainingSeconds, Is.EqualTo(remaining));
        }
    }
}
