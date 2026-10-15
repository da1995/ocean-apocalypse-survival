using System.Linq;
using Aqua.S4;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S4
{
    public sealed class S4ResourceNodeTests
    {
        private sealed class Inventory : IS4InventoryPort
        {
            public int Capacity { get; set; } = 999;
            public System.Collections.Generic.Dictionary<string, int> Items { get; } = new();
            public int Count(string itemId) => Items.TryGetValue(itemId, out var count) ? count : 0;
            public bool TryAdd(string itemId, int quantity, out string error)
            {
                error = null;
                if (quantity <= 0 || Items.Values.Sum() + quantity > Capacity) { error = "full"; return false; }
                Items[itemId] = Count(itemId) + quantity;
                return true;
            }
        }

        private static S4ResourceNodeDatabase Database() => new S4ResourceNodeDatabase
        {
            schemaVersion = 1, buildId = "tests",
            nodes = S4RegionIds.All.Select(id => new S4ResourceNodeDefinition
            {
                id = id + ".resource", regionId = id, routeId = id + ".safe", poiId = id + ".poi", label = id,
                rewards = new[] { new S4LootEntryDefinition { itemId = "wood", quantity = 5 } }
            }).ToArray()
        };

        private static S4RegionContentDatabase Content() => new S4RegionContentDatabase
        {
            regions = S4RegionIds.All.Select(id => new S4RegionContentDefinition { id = id, stablePoiId = id + ".poi" }).ToArray(),
            routes = S4RegionIds.All.SelectMany(id => new[]
            {
                new S4RegionRouteDefinition { id = id + ".safe", regionId = id },
                new S4RegionRouteDefinition { id = id + ".high", regionId = id }
            }).ToArray()
        };

        [Test]
        public void FixedNodeCanBePartiallyCollectedAndNeverMintsDuplicateReward()
        {
            var node = Database().nodes[0];
            var system = new S4ResourceNodeSystem(Database());
            var inventory = new Inventory { Capacity = 2 };
            var partial = system.TryGather(node.id, inventory);
            Assert.That(partial.Code, Is.EqualTo(S4ErrorCodes.PickupPartial));
            Assert.That(inventory.Count("wood"), Is.EqualTo(2));
            Assert.That(system.GetProgress(node.id).depleted, Is.False);
            var remainder = system.GetProgress(node.id);
            var restored = new S4ResourceNodeSystem(Database(), new[] { remainder });
            inventory.Capacity = 10;
            var collected = restored.TryGather(node.id, inventory);
            Assert.That(collected.FullyConsumed, Is.True);
            Assert.That(inventory.Count("wood"), Is.EqualTo(5));
            Assert.That(restored.TryGather(node.id, inventory).Code, Is.EqualTo(S4ErrorCodes.PickupConsumed));
            Assert.That(inventory.Count("wood"), Is.EqualTo(5));
        }

        [Test]
        public void ResourceNodeDatabaseRequiresEveryRegionAndPositiveConfiguredRewards()
        {
            var database = Database();
            Assert.That(S4AdventureContentValidator.ValidateResourceNodes(database), Is.Empty);
            database.nodes[0].rewards[0].quantity = 0;
            Assert.That(S4AdventureContentValidator.ValidateResourceNodes(database), Does.Contain("resource_node.rewards:" + database.nodes[0].id));
        }

        [Test]
        public void ResourceNodesMustReferenceRoutesAndPoisFromTheirOwnRegion()
        {
            var database = Database();
            var content = Content();
            Assert.That(S4AdventureContentValidator.ValidateResourceNodes(database, content), Is.Empty);

            database.nodes[0].routeId = S4RegionIds.Mangrove + ".safe";
            Assert.That(S4AdventureContentValidator.ValidateResourceNodes(database, content),
                Does.Contain("resource_node.route.mismatch:" + database.nodes[0].id));
            database.nodes[0].routeId = S4RegionIds.Shallows + ".safe";
            database.nodes[0].poiId = S4RegionIds.Mangrove + ".poi";
            Assert.That(S4AdventureContentValidator.ValidateResourceNodes(database, content),
                Does.Contain("resource_node.poi.mismatch:" + database.nodes[0].id));
        }

        [Test]
        public void AuthoredResourceNodeJsonMatchesTheAuthoritativeRegionRoutes()
        {
            var nodesAsset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Resources/S4ResourceNodes.json");
            var contentAsset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Resources/S4RegionContent.json");
            Assert.That(nodesAsset, Is.Not.Null);
            Assert.That(contentAsset, Is.Not.Null);
            var nodes = JsonUtility.FromJson<S4ResourceNodeDatabase>(nodesAsset.text);
            var content = JsonUtility.FromJson<S4RegionContentDatabase>(contentAsset.text);
            var errors = S4AdventureContentValidator.ValidateResourceNodes(nodes, content);
            Assert.That(errors, Is.Empty, string.Join(System.Environment.NewLine, errors));
        }
    }
}
