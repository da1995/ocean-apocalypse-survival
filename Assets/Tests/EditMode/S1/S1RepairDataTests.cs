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
            var backpack = new S1Inventory(config);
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
            var inventory = new S1Inventory(config);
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
