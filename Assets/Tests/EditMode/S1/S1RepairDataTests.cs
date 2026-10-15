using System;
using System.Linq;
using Aqua.S1;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S1
{
    public sealed class S1RepairDataTests
    {
        private S1ConfigData config;

        [SetUp]
        public void SetUp()
        {
            config = JsonUtility.FromJson<S1ConfigData>(
                AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json").text);
            Assert.That(S1ConfigValidator.Validate(config), Is.Empty);
        }

        [Test]
        public void TestFillDoesNotOverwriteEarnedLootOrPersistBonusResources()
        {
            var inventory = new S1Inventory(config, null, 10, false);
            Assert.That(inventory.TryAdd("wood", 3, out _), Is.True);
            Assert.That(inventory.FillForTest(new[] { "wood", "enemy_scrap" }), Is.EqualTo(2));
            Assert.That(inventory.ToPersistentEntries().Single().quantity, Is.EqualTo(3));
            Assert.That(inventory.TryRemove("enemy_scrap", 1, out _), Is.True);
            Assert.That(inventory.TryAdd("enemy_scrap", 1, out _), Is.True);
            Assert.That(inventory.ToPersistentEntries().Single(entry => entry.itemId == "enemy_scrap").quantity, Is.EqualTo(1));
            inventory.FillForTest(new[] { "enemy_scrap" });
            Assert.That(inventory.ToPersistentEntries().Single(entry => entry.itemId == "enemy_scrap").quantity, Is.EqualTo(1));
            inventory.Clear();
            Assert.That(inventory.TryAdd("enemy_scrap", 1, out _), Is.True);
            Assert.That(inventory.ToPersistentEntries().Single().quantity, Is.EqualTo(1));
        }

        [Test]
        public void TestBonusTransferAndFailedExchangePreservePersistentCounts()
        {
            var inventory = new S1Inventory(config, null, 10, false);
            var storage = new S1Inventory(config, null, 20, false, false);
            inventory.TryAdd("wood", 3, out _);
            inventory.FillForTest(new[] { "wood" });
            var count = config.items.Single(entry => entry.id == "wood").maxStack;
            Assert.That(inventory.TryTransferTo(storage, "wood", count - 1, out _), Is.True);
            Assert.That(inventory.ToPersistentEntries().Single().quantity, Is.EqualTo(1));
            Assert.That(storage.ToPersistentEntries().Single().quantity, Is.EqualTo(2));
            Assert.That(storage.TryTransferTo(inventory, "wood", count - 1, out _), Is.True);
            Assert.That(inventory.ToPersistentEntries().Single().quantity, Is.EqualTo(3));
            Assert.That(inventory.TryExchange(new[] { new S1Amount { itemId = "wood", quantity = 2 } },
                new[] { new S1Amount { itemId = "missing_item", quantity = 1 } }, out _), Is.False);
            Assert.That(inventory.Count("wood"), Is.EqualTo(count));
            Assert.That(inventory.ToPersistentEntries().Single().quantity, Is.EqualTo(3));
        }

        [Test]
        public void BackpackSlotAndStackFailuresHaveDifferentCauses()
        {
            var inventory = new S1Inventory(config, null, 1, false);
            var scrapLimit = config.items.Single(entry => entry.id == "enemy_scrap").maxStack;
            inventory.TryAdd("enemy_scrap", scrapLimit, out _);
            Assert.That(inventory.TryAdd("enemy_scrap", 1, out var stackError), Is.False);
            Assert.That(stackError, Is.EqualTo("S1_STACK_LIMIT"));
            Assert.That(inventory.TryAdd("wood", 1, out var slotError), Is.False);
            Assert.That(slotError, Is.EqualTo("S1_INVENTORY_SLOTS_FULL"));
        }

        [Test]
        public void ActualEnemyWindupAndInvalidReferencesAreRejected()
        {
            config.enemies[0].attackWindup = 0.1f;
            config.recipes[0].inputs[0].itemId = "missing_resource";
            config.facilities[0].recipeId = "missing_recipe";
            var errors = S1ConfigValidator.Validate(config);
            Assert.That(errors, Has.Some.Contains("enemy.values.invalid"));
            Assert.That(errors, Has.Some.Contains("item.unknown"));
            Assert.That(errors, Has.Some.Contains("facility.recipe.unknown"));
        }

        [Test]
        public void NullArraysAndEntriesProduceDiagnosticsInsteadOfThrowing()
        {
            config.items = null;
            config.recipes[0] = null;
            config.enemies[0] = null;
            config.facilities[0] = null;
            var errors = S1ConfigValidator.Validate(config);
            Assert.That(errors, Does.Contain("item.null"));
            Assert.That(errors, Does.Contain("recipe.entry.null"));
            Assert.That(errors, Does.Contain("enemy.entry.null"));
            Assert.That(errors, Does.Contain("facility.entry.null"));
        }

        [Test]
        public void FailedRestoreKeepsTheCompleteOriginalInventory()
        {
            var inventory = new S1Inventory(config);
            Assert.That(inventory.TryAdd("wood", 3, out _), Is.True);
            var invalid = new[] { new S1InventoryEntry("plastic", 2), new S1InventoryEntry("unknown", 1) };
            Assert.That(inventory.TryRestore(invalid, out var error), Is.False);
            Assert.That(error, Is.EqualTo("S1_ITEM_UNKNOWN"));
            Assert.That(inventory.Count("wood"), Is.EqualTo(3));
            Assert.That(inventory.Count("plastic"), Is.Zero);
            Assert.Throws<InvalidOperationException>(() => inventory.Restore(invalid));
            Assert.That(inventory.Count("wood"), Is.EqualTo(3));
        }

        [Test]
        public void TestFillReachesConfiguredStacksWithoutChangingNormalAddRules()
        {
            var inventory = new S1Inventory(config);
            var filled = inventory.FillForTest(new[] { "wood", "metal", "basic_tool", "missing" });
            Assert.That(filled, Is.EqualTo(3));
            Assert.That(inventory.Count("wood"), Is.EqualTo(config.items.Single(x => x.id == "wood").maxStack));
            Assert.That(inventory.Count("metal"), Is.EqualTo(config.items.Single(x => x.id == "metal").maxStack));
            Assert.That(inventory.Count("basic_tool"), Is.EqualTo(1));
            Assert.That(inventory.TryAdd("wood", 1, out var error), Is.False);
            Assert.That(error, Is.EqualTo("S1_STACK_LIMIT"));
        }

        [Test]
        public void DuplicateAndNegativeRestoreEntriesAreRejectedWithoutMutation()
        {
            var inventory = new S1Inventory(config);
            inventory.TryAdd("wood", 3, out _);
            Assert.That(inventory.TryRestore(new[] { new S1InventoryEntry("wood", 1), new S1InventoryEntry("wood", 2) }, out _), Is.False);
            Assert.That(inventory.TryRestore(new[] { new S1InventoryEntry("wood", -1) }, out _), Is.False);
            Assert.That(inventory.Count("wood"), Is.EqualTo(3));
        }

        [Test]
        public void FullDestinationDoesNotRemoveItemsFromSource()
        {
            var backpack = new S1Inventory(config);
            var storage = new S1Inventory(config, config.storageCapacity);
            backpack.TryAdd("wood", 1, out _);
            storage.TryAdd("wood", 60, out _);
            Assert.That(backpack.TryTransferTo(storage, "wood", 1, out var error), Is.False);
            Assert.That(error, Is.EqualTo("S1_INVENTORY_FULL"));
            Assert.That(backpack.Count("wood"), Is.EqualTo(1));
            Assert.That(storage.Count("wood"), Is.EqualTo(60));
        }

        [Test]
        public void TransferAndStorageRestoreKeepSeparateCapacitiesAndTotals()
        {
            var backpack = new S1Inventory(config, 20f);
            var storage = new S1Inventory(config, config.storageCapacity);
            backpack.TryAdd("wood", 20, out _);
            storage.TryAdd("wood", 20, out _);
            Assert.That(backpack.TryTransferTo(storage, "wood", 7, out _), Is.True);
            Assert.That(backpack.Count("wood"), Is.EqualTo(13));
            Assert.That(storage.Count("wood"), Is.EqualTo(27));
            Assert.That(storage.TryExchange(null, new[] { new S1Amount { itemId = "plastic", quantity = 2 } }, out _), Is.True);
            Assert.That(storage.Capacity, Is.EqualTo(60f));
            Assert.That(storage.CurrentWeight, Is.EqualTo(28f));
            Assert.That(storage.TryTransferTo(backpack, "wood", 8, out _), Is.False);
            Assert.That(backpack.Count("wood") + storage.Count("wood"), Is.EqualTo(40));
        }

        [Test]
        public void ExchangeWithCombinedWeightFailureKeepsEveryItem()
        {
            var inventory = new S1Inventory(config, 20f);
            inventory.TryAdd("wood", 19, out _);
            var outputs = new[]
            {
                new S1Amount { itemId = "plastic", quantity = 1 },
                new S1Amount { itemId = "polluted_water", quantity = 1 }
            };
            Assert.That(inventory.TryExchange(null, outputs, out _), Is.False);
            Assert.That(inventory.Count("wood"), Is.EqualTo(19));
            Assert.That(inventory.Count("plastic"), Is.Zero);
            Assert.That(inventory.Count("polluted_water"), Is.Zero);
        }

        [Test]
        public void ScrapRecipeProducesUsableMetalByAtomicExchange()
        {
            var recipe = config.recipes.Single(x => x.id == "scrap_metal");
            var inventory = new S1Inventory(config);
            inventory.TryAdd("enemy_scrap", 1, out _);
            Assert.That(inventory.TryExchange(recipe.inputs, recipe.outputs, out var error), Is.True, error);
            Assert.That(inventory.Count("enemy_scrap"), Is.Zero);
            Assert.That(inventory.Count("metal"), Is.EqualTo(1));
        }

        [Test]
        public void IntegerOverflowCannotBypassStackLimit()
        {
            config.items.Single(x => x.id == "wood").maxStack = int.MaxValue;
            config.items.Single(x => x.id == "wood").weight = 0f;
            var inventory = new S1Inventory(config);
            Assert.That(inventory.TryAdd("wood", int.MaxValue, out _), Is.True);
            Assert.That(inventory.TryAdd("wood", 1, out var error), Is.False);
            Assert.That(error, Is.EqualTo("S1_STACK_LIMIT"));
            Assert.That(inventory.Count("wood"), Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void SameItemQuantityUsesOneSlotAndNewItemNeedsAnotherSlot()
        {
            config.inventoryCapacity = 100f;
            config.inventorySlotCapacity = 1;
            var inventory = new S1Inventory(config);
            Assert.That(inventory.TryAdd("wood", 50, out var firstError), Is.True, firstError);
            Assert.That(inventory.TryAdd("wood", 10, out var stackError), Is.True, stackError);
            Assert.That(inventory.UsedSlots, Is.EqualTo(1));
            Assert.That(inventory.TryAdd("metal", 1, out var slotError), Is.False);
            Assert.That(slotError, Is.EqualTo("S1_INVENTORY_SLOTS_FULL"));
            Assert.That(inventory.Count("wood"), Is.EqualTo(60));
        }

        [Test]
        public void SlotCapacityCanBeExpandedWithoutChangingItemQuantities()
        {
            var inventory = new S1Inventory(config);
            inventory.TryAdd("wood", 2, out _);
            Assert.That(inventory.TrySetSlotCapacity(21, out var error), Is.True, error);
            Assert.That(inventory.SlotCapacity, Is.EqualTo(21));
            Assert.That(inventory.Count("wood"), Is.EqualTo(2));
        }

        [Test]
        public void TenKindsFitWithoutEarlyWeightFailureAndExistingKindStillStacks()
        {
            Assert.That(config.inventorySlotCapacity, Is.EqualTo(10));
            var inventory = new S1Inventory(config, enforceWeightOverride: false);
            var kinds = config.items.Take(10).ToArray();
            foreach (var item in kinds)
                Assert.That(inventory.TryAdd(item.id, 1, out var error), Is.True, error);
            Assert.That(inventory.UsedSlots, Is.EqualTo(10));
            Assert.That(inventory.TryAdd("wood", 79, out var stackError), Is.True, stackError);
            Assert.That(inventory.TryAdd(config.items[10].id, 1, out var fullError), Is.False);
            Assert.That(fullError, Is.EqualTo("S1_INVENTORY_SLOTS_FULL"));
            Assert.That(inventory.Count("wood"), Is.EqualTo(80));
            Assert.That(inventory.TryRemove(kinds[1].id, 1, out _), Is.True);
            Assert.That(inventory.TryAdd(config.items[10].id, 1, out _), Is.True);
        }

        [Test]
        public void UnlimitedWarehouseStackSurvivesCloneTransferRestoreAndOverflow()
        {
            var storage = new S1Inventory(config, config.storageCapacity, 20, false, false);
            Assert.That(storage.TryAdd("wood", int.MaxValue, out var error), Is.True, error);
            Assert.That(storage.UsedSlots, Is.EqualTo(1));
            Assert.That(storage.TryAdd("wood", 1, out _), Is.False);
            Assert.That(storage.Count("wood"), Is.EqualTo(int.MaxValue));
            Assert.That(storage.TryExchange(null, new[] { new S1Amount { itemId = "metal", quantity = 5000 } }, out error), Is.True, error);
            var restored = new S1Inventory(config, config.storageCapacity, 20, false, false);
            Assert.That(restored.TryRestore(storage.ToEntries(), out error), Is.True, error);
            var backpack = new S1Inventory(config, enforceWeightOverride: false);
            Assert.That(restored.TryTransferTo(backpack, "wood", 50, out error), Is.True, error);
            Assert.That(restored.TryTransferTo(backpack, "wood", 50, out error), Is.False);
            Assert.That(restored.Count("wood"), Is.EqualTo(int.MaxValue - 50));
            Assert.That(backpack.Count("wood"), Is.EqualTo(50));
        }

        [Test]
        public void StorageExpansionCostsCommitOnlyOnSuccess()
        {
            var storage = new S1Inventory(config, config.storageCapacity, 20, false, false);
            var backpack = new S1Inventory(config, enforceWeightOverride: false);
            var cost = new[] { new S1Amount { itemId = "enemy_scrap", quantity = 3 }, new S1Amount { itemId = "metal", quantity = 5 } };
            backpack.TryAdd("enemy_scrap", 3, out _);
            backpack.TryAdd("metal", 4, out _);
            Assert.That(storage.TryExpandStorage(backpack, 5, cost, out _), Is.False);
            Assert.That(backpack.Count("enemy_scrap"), Is.EqualTo(3));
            Assert.That(storage.SlotCapacity, Is.EqualTo(20));
            backpack.TryAdd("metal", 1, out _);
            Assert.That(storage.TryExpandStorage(backpack, 5, cost, out var error), Is.True, error);
            Assert.That(storage.SlotCapacity, Is.EqualTo(25));
            Assert.That(backpack.UsedSlots, Is.Zero);
        }

        [Test]
        public void SalvageLabelUsesActualContentsInsteadOfObjectName()
        {
            var targetObject = new GameObject("generic_crate");
            try
            {
                var target = targetObject.AddComponent<S1SalvageTarget>();
                target.Configure("generic", new[] { new S1Amount { itemId = "wood", quantity = 8 },
                    new S1Amount { itemId = "plastic", quantity = 2 }, new S1Amount { itemId = "metal", quantity = 3 } }, true);
                Assert.That(target.ContentsLabel, Is.EqualTo("木材×8 · 塑料×2 · 金属×3 · 污染水×1"));
            }
            finally { UnityEngine.Object.DestroyImmediate(targetObject); }
        }

        [Test]
        public void ConsumptionEffectsAndWorldAnchorsAreConfigurationValues()
        {
            Assert.That(config.items.Single(x => x.id == "canned_food").hungerRestore, Is.EqualTo(20f));
            Assert.That(config.items.Single(x => x.id == "clean_water").thirstRestore, Is.EqualTo(30f));
            Assert.That(config.items.Single(x => x.id == "medkit_basic").hpRestore, Is.EqualTo(25f));
            Assert.That(config.facilities.All(x => x.interactionRadius == 3f), Is.True);
            config.facilities[0].localAnchor = new Vector3(float.NaN, 0f, 0f);
            Assert.That(S1ConfigValidator.Validate(config), Has.Some.Contains("facility.values.invalid"));
        }
    }
}
