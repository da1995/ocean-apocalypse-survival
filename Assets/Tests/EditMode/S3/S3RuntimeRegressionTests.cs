using System;
using System.Linq;
using Aqua.S1;
using Aqua.S3;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S3
{
    public sealed class S3RuntimeRegressionTests
    {
        private S3RuntimeConfig config;

        [SetUp]
        public void SetUp()
        {
            var s1Asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            Assert.That(S1ConfigRuntime.Initialize(s1Asset, out var s1Error), Is.True, s1Error);
            S3SaveCodec.RegisterValidator();
            config = S3RuntimeConfig.Load();
        }

        [Test]
        public void CraftWaitsForMaterialsThenPaysOnceAndCompletesInFifoOrder()
        {
            var inventory = CreateInventory();
            var queue = new S3ProductionQueue(config);
            var recipe = new S1RecipeDefinition
            {
                id = "test_recipe",
                productionSeconds = 3f,
                requiredFacility = "workbench_basic",
                inputs = new[] { new S1Amount { itemId = "wood", quantity = 2 } },
                outputs = new[] { new S1Amount { itemId = "metal", quantity = 1 } }
            };
            Assert.That(queue.EnqueueCraft(recipe, out var enqueueError), Is.True, enqueueError);

            queue.Tick(1f, inventory, _ => true, _ => recipe, _ => { });
            Assert.That(queue.Jobs[0].paid, Is.False);
            Assert.That(queue.Jobs[0].remaining, Is.EqualTo(3f));
            Add(inventory, "wood", 2);

            queue.Tick(1f, inventory, _ => true, _ => recipe, _ => { });
            Assert.That(queue.Jobs[0].paid, Is.True);
            Assert.That(inventory.Count("wood"), Is.EqualTo(0));
            Assert.That(queue.Jobs[0].remaining, Is.EqualTo(2f));
            queue.Tick(2f, inventory, _ => true, _ => recipe, _ => { });

            Assert.That(queue.Jobs, Is.Empty);
            Assert.That(inventory.Count("metal"), Is.EqualTo(1));
        }

        [Test]
        public void AuthoritativeAmmoPackRecipeRunsThroughS3QueueAndProducesSixRounds()
        {
            var recipe = S3SaveCodec.LookupRecipe("ammo_pack");
            Assert.That(recipe, Is.Not.Null);
            Assert.That(recipe.productionSeconds, Is.EqualTo(3f));
            var inventory = new S1Inventory(S1ConfigRuntime.Current);
            Add(inventory, "metal", 1);
            var queue = new S3ProductionQueue(config);

            Assert.That(queue.EnqueueCraft(recipe, out var enqueueError), Is.True, enqueueError);
            queue.Tick(2.99f, inventory, _ => true, S3SaveCodec.LookupRecipe, _ => { });
            Assert.That(queue.Jobs, Has.Count.EqualTo(1));
            Assert.That(inventory.Count("metal"), Is.Zero);
            Assert.That(inventory.Count("ammo"), Is.Zero);

            queue.Tick(0.01f, inventory, _ => true, S3SaveCodec.LookupRecipe, _ => { });
            Assert.That(queue.Jobs, Is.Empty);
            Assert.That(inventory.Count("ammo"), Is.EqualTo(6));
        }

        [Test]
        public void MangroveHerbCanBeProcessedIntoUsableMedkitThroughS3Queue()
        {
            var recipe = S3SaveCodec.LookupRecipe("medkit_herbal");
            Assert.That(recipe, Is.Not.Null);
            Assert.That(recipe.productionSeconds, Is.EqualTo(8f));
            var inventory = new S1Inventory(S1ConfigRuntime.Current);
            Add(inventory, "mangrove_herb", 2);
            Add(inventory, "fiber", 1);
            var queue = new S3ProductionQueue(config);

            Assert.That(queue.EnqueueCraft(recipe, out var enqueueError), Is.True, enqueueError);
            queue.Tick(8f, inventory, _ => true, S3SaveCodec.LookupRecipe, _ => { });

            Assert.That(queue.Jobs, Is.Empty);
            Assert.That(inventory.Count("mangrove_herb"), Is.Zero);
            Assert.That(inventory.Count("fiber"), Is.Zero);
            Assert.That(inventory.Count("medkit_basic"), Is.EqualTo(1));
            Assert.That(S1ConfigRuntime.Current.items.Single(x => x.id == "medkit_basic").hpRestore, Is.EqualTo(25f));
        }

        [TestCase("ammo_pack_electrical", new[] { "copper_wire", "battery_cell" }, new[] { 1, 1 }, "ammo", 12)]
        [TestCase("alloy_reclaim", new[] { "alloy_plate" }, new[] { 1 }, "metal", 3)]
        public void S4RareMaterialRecipesConsumeConfiguredInputsAndProduceUsefulS1Resources(string recipeId,
            string[] inputIds, int[] inputCounts, string outputId, int outputCount)
        {
            var recipe = S3SaveCodec.LookupRecipe(recipeId);
            Assert.That(recipe, Is.Not.Null);
            var inventory = new S1Inventory(S1ConfigRuntime.Current);
            for (var index = 0; index < inputIds.Length; index++) Add(inventory, inputIds[index], inputCounts[index]);
            var queue = new S3ProductionQueue(config);

            Assert.That(queue.EnqueueCraft(recipe, out var enqueueError), Is.True, enqueueError);
            queue.Tick(recipe.productionSeconds, inventory, _ => true, S3SaveCodec.LookupRecipe, _ => { });

            Assert.That(queue.Jobs, Is.Empty);
            for (var index = 0; index < inputIds.Length; index++) Assert.That(inventory.Count(inputIds[index]), Is.Zero);
            Assert.That(inventory.Count(outputId), Is.EqualTo(outputCount));
        }

        [Test]
        public void CancelPaidConstructionRefundsFloorEightyPercentAndRemovesJob()
        {
            var queue = new S3ProductionQueue(config);
            var inventory = CreateInventory();
            var module = new S3PlacedModuleRecord("test_module", S3ModuleKind.Storage, new Vector2Int(0, 0), 0,
                S3WallEdge.North, new[] { new S3MaterialAmount("wood", 6), new S3MaterialAmount("plastic", 4) },
                false, false, false);
            queue.EnqueueConstruction(module, 5f);

            Assert.That(queue.Cancel(queue.Jobs[0].id, inventory, _ => { }, out var error), Is.True, error);
            Assert.That(queue.Jobs, Is.Empty);
            Assert.That(inventory.Count("wood"), Is.EqualTo(4));
            Assert.That(inventory.Count("plastic"), Is.EqualTo(3));
        }

        [Test]
        public void HullCollisionUsesCooldownAndRepairsBothHullAndModule()
        {
            var hull = new S3HullRuntime(config);
            var module = new S3PlacedModuleRecord("test_module", S3ModuleKind.Storage, new Vector2Int(0, 0), 0,
                S3WallEdge.North, S3BuildCostCatalog.DefaultCosts(S3ModuleKind.Storage), false, false, true);
            Assert.That(hull.Collide(module), Is.True);
            Assert.That(hull.Health, Is.EqualTo(90f));
            Assert.That(module.Health, Is.EqualTo(90f));
            Assert.That(hull.Collide(module), Is.False);
            hull.Tick(config.collisionCooldown);
            Assert.That(hull.Collide(module), Is.True);
            hull.Repair(module);
            Assert.That(hull.Health, Is.EqualTo(100f));
            Assert.That(module.Health, Is.EqualTo(100f));
            Assert.That(hull.Movement(new Vector2(3f, 4f), 1f).magnitude, Is.EqualTo(config.moveSpeed).Within(0.0001f));
        }

        [Test]
        public void NpcRescueIsSingleUseAndStationedPassiveToggles()
        {
            var npcs = new S3NpcRuntime();
            Assert.That(npcs.Recruit("repair_expert", S3NpcRuntime.RescuePosition("repair_expert")), Is.True);
            Assert.That(npcs.Recruit("repair_expert", S3NpcRuntime.RescuePosition("repair_expert")), Is.False);
            Assert.That(npcs.IsStationed("repair_expert"), Is.True);
            Assert.That(npcs.FoodRecoveryMultiplier, Is.EqualTo(1f));
            Assert.That(npcs.Recruit("cook", S3NpcRuntime.RescuePosition("cook")), Is.True);
            Assert.That(npcs.FoodRecoveryMultiplier, Is.EqualTo(1.25f));
            npcs.ToggleStation("cook");
            Assert.That(npcs.FoodRecoveryMultiplier, Is.EqualTo(1f));
        }

        [Test]
        public void BasePayloadRejectsMissingNestedRuntimeFields()
        {
            var world = S3SaveCodec.Capture(new S3ConstructionRuntime(), new S3ProductionQueue(config),
                new S3NpcRuntime(), new Vector3(-4f, 0f, 2f), 100f);
            var payload = JsonUtility.ToJson(new S1SaveData { baseWorld = world });
            Assert.That(S3SaveCodec.ValidatePayload(payload), Is.Null);

            var missingPowered = payload.Replace("\"powered\":true,", string.Empty);
            Assert.That(S3SaveCodec.ValidatePayload(missingPowered), Is.EqualTo("save.base.payload.module.fields"));
        }

        [Test]
        public void TestFilledInventoryCanPayConstructionMaterials()
        {
            var runtime = new S3ConstructionRuntime();
            var inventory = CreateInventory();
            Assert.That(inventory.FillForTest(new[] { "wood", "plastic" }), Is.EqualTo(2));
            Assert.That(inventory.CurrentWeight, Is.GreaterThan(inventory.Capacity));

            var costs = S3BuildCostCatalog.DefaultCosts(S3ModuleKind.Storage).ToArray();
            Assert.That(runtime.TryCommitPlacement(S3ModuleKind.Storage, new Vector2Int(0, 0), 0,
                S3WallEdge.North, new Vector2Int(3, 3), true, costs, inventory,
                out _, out var validation), Is.True, validation.Message);
            Assert.That(inventory.Count("wood"), Is.EqualTo(999 - costs.Single(x => x.itemId == "wood").quantity));
            Assert.That(inventory.Count("plastic"), Is.EqualTo(999 - costs.Single(x => x.itemId == "plastic").quantity));
        }

        [Test]
        public void PurifierCompletesRequestedBatchesWithoutAddingQueueJobs()
        {
            var inventory = CreateInventory();
            Add(inventory, "polluted_water", 3);
            Add(inventory, "wood", 3);
            var queue = new S3ProductionQueue(config);
            var purifier = new S3PurifierRuntime(3f);
            var recipe = PurifierRecipe();

            Assert.That(purifier.TryStart(3, true, out var startError), Is.True, startError);
            Assert.That(queue.Jobs, Is.Empty);

            purifier.Tick(9f, inventory, () => true, recipe);

            Assert.That(queue.Jobs, Is.Empty);
            Assert.That(purifier.IsActive, Is.False);
            Assert.That(purifier.RemainingBatches, Is.Zero);
            Assert.That(inventory.Count("polluted_water"), Is.Zero);
            Assert.That(inventory.Count("wood"), Is.Zero);
            Assert.That(inventory.Count("clean_water"), Is.EqualTo(3));
        }

        [Test]
        public void PurifierStopsAndResumesRemainingBatches()
        {
            var inventory = CreateInventory();
            Add(inventory, "polluted_water", 2);
            Add(inventory, "wood", 2);
            var purifier = new S3PurifierRuntime(5f);
            var recipe = PurifierRecipe();

            Assert.That(purifier.TryStart(2, true, out var startError), Is.True, startError);
            purifier.Tick(2f, inventory, () => true, recipe);
            var remainingSeconds = purifier.RemainingSeconds;
            purifier.Stop();

            purifier.Tick(20f, inventory, () => true, recipe);
            Assert.That(purifier.RemainingBatches, Is.EqualTo(2));
            Assert.That(purifier.RemainingSeconds, Is.EqualTo(remainingSeconds).Within(0.0001f));
            Assert.That(inventory.Count("clean_water"), Is.Zero);

            Assert.That(purifier.TryStart(1, true, out var resumeError), Is.True, resumeError);
            purifier.Tick(remainingSeconds + 5f, inventory, () => true, recipe);

            Assert.That(purifier.IsActive, Is.False);
            Assert.That(purifier.RemainingBatches, Is.Zero);
            Assert.That(inventory.Count("clean_water"), Is.EqualTo(2));
        }

        [Test]
        public void PurifierDoesNotPartiallyConsumeWhenOutputExchangeFails()
        {
            var inventory = CreateInventory();
            Add(inventory, "polluted_water", 1);
            Add(inventory, "wood", 1);
            var purifier = new S3PurifierRuntime(1f);
            var recipe = PurifierRecipe();

            Assert.That(purifier.TryStart(1, true, out var startError), Is.True, startError);
            purifier.Tick(1f, inventory, () => true, recipe);
            Assert.That(inventory.Count("polluted_water"), Is.Zero);
            Assert.That(inventory.Count("wood"), Is.Zero);
            Assert.That(inventory.Count("clean_water"), Is.EqualTo(1));

            var blockedInventory = CreateInventory();
            Add(blockedInventory, "polluted_water", 1);
            Add(blockedInventory, "wood", 1);
            Add(blockedInventory, "clean_water", 10);
            var blockedPurifier = new S3PurifierRuntime(1f);
            Assert.That(blockedPurifier.TryStart(1, true, out var blockedStartError), Is.True, blockedStartError);
            blockedPurifier.Tick(1f, blockedInventory, () => true, recipe);

            Assert.That(blockedPurifier.IsActive, Is.True);
            Assert.That(blockedPurifier.RemainingBatches, Is.EqualTo(1));
            Assert.That(blockedInventory.Count("polluted_water"), Is.EqualTo(1));
            Assert.That(blockedInventory.Count("wood"), Is.EqualTo(1));
            Assert.That(blockedInventory.Count("clean_water"), Is.EqualTo(10));
        }

        [Test]
        public void PurifierSaveStateRestoresActiveBatchProgress()
        {
            var inventory = CreateInventory();
            Add(inventory, "polluted_water", 2);
            Add(inventory, "wood", 2);
            var purifier = new S3PurifierRuntime(8f);
            var recipe = PurifierRecipe();

            Assert.That(purifier.TryStart(2, true, out var startError), Is.True, startError);
            purifier.Tick(3f, inventory, () => true, recipe);
            var saved = purifier.Capture();
            var restored = new S3PurifierRuntime(8f);
            restored.Restore(saved);

            Assert.That(restored.IsActive, Is.True);
            Assert.That(restored.RemainingBatches, Is.EqualTo(purifier.RemainingBatches));
            Assert.That(restored.RemainingSeconds, Is.EqualTo(purifier.RemainingSeconds).Within(0.0001f));

            restored.Tick(13f, inventory, () => true, recipe);
            Assert.That(restored.IsActive, Is.False);
            Assert.That(inventory.Count("clean_water"), Is.EqualTo(2));
        }

        private static S1Inventory CreateInventory(float capacity = 20f)
        {
            var data = new S1ConfigData
            {
                inventoryCapacity = capacity,
                items = new[] { Item("wood"), Item("plastic"), Item("metal"), Item("polluted_water"), Item("clean_water", 10) }
            };
            return new S1Inventory(data, capacity);
        }

        private static S1RecipeDefinition PurifierRecipe() => new S1RecipeDefinition
        {
            id = "clean_water_batch",
            productionSeconds = 1f,
            requiredFacility = "purifier_basic",
            inputs = new[] { new S1Amount { itemId = "polluted_water", quantity = 1 }, new S1Amount { itemId = "wood", quantity = 1 } },
            outputs = new[] { new S1Amount { itemId = "clean_water", quantity = 1 } }
        };

        private static S1ItemDefinition Item(string id, int maxStack = 999)
        {
            return new S1ItemDefinition { id = id, weight = 1f, maxStack = maxStack, source = "test", purpose = "test" };
        }

        private static void Add(S1Inventory inventory, string id, int quantity)
        {
            Assert.That(inventory.TryAdd(id, quantity, out var error), Is.True, error);
        }
    }
}
