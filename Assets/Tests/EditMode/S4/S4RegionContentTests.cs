using System;
using System.IO;
using System.Linq;
using Aqua.S4;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S4
{
    public sealed class S4RegionContentTests
    {
        private const string AssetPath = "Assets/Data/S4/S4RegionContent.json";

        private S4RegionContentDatabase LoadDatabase()
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(AssetPath);
            Assert.That(asset, Is.Not.Null, "S4-001 content asset is missing: " + AssetPath);
            var database = JsonUtility.FromJson<S4RegionContentDatabase>(asset.text);
            Assert.That(database, Is.Not.Null);
            return database;
        }

        [Test]
        public void FrozenS4001ContentPassesSchemaAndCrossReferenceValidation()
        {
            var database = LoadDatabase();
            var errors = S4RegionContentValidator.Validate(database);
            Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors));
            Assert.That(database.regions.Select(region => region.id), Is.EquivalentTo(S4RegionIds.All));
            Assert.That(database.regions.Select(region => region.stablePoiId),
                Is.EquivalentTo(S4PoiIds.All));
        }

        [Test]
        public void EveryRegionHasRequiredRouteNodesAndAStablePoi()
        {
            var database = LoadDatabase();
            foreach (var region in database.regions)
            {
                Assert.That(region.entryNodeId, Is.Not.Empty);
                Assert.That(region.ordinaryNodeId, Is.Not.Empty);
                Assert.That(region.dangerNodeId, Is.Not.Empty);
                Assert.That(region.highValueNodeId, Is.Not.Empty);
                Assert.That(region.exitNodeId, Is.Not.Empty);
                Assert.That(S4PoiIds.IsKnown(region.stablePoiId), Is.True);
                Assert.That(region.explorationMinutesMax, Is.GreaterThanOrEqualTo(region.explorationMinutesMin));
            }
        }

        [Test]
        public void HighValueRoutesHaveBothHigherRewardAndHigherRisk()
        {
            var database = LoadDatabase();
            foreach (var region in database.regions)
            {
                var safe = database.routes.Single(route => route.id == region.safeRouteId);
                var high = database.routes.Single(route => route.id == region.highValueRouteId);
                Assert.That(high.routeType, Is.EqualTo("high_value"));
                Assert.That(high.expectedMinutes, Is.GreaterThanOrEqualTo(safe.expectedMinutes));
                Assert.That(high.rewardBand, Is.Not.EqualTo(safe.rewardBand));
                Assert.That(high.riskLevel, Is.Not.EqualTo(safe.riskLevel));
            }
        }

        [Test]
        public void EveryConfiguredChestAndEncounterIsReachableOnAnAuthoredRoute()
        {
            var database = LoadDatabase();
            var lootAsset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Resources/S4LootTables.json");
            Assert.That(lootAsset, Is.Not.Null);
            var loot = JsonUtility.FromJson<S4LootDatabase>(lootAsset.text);
            var routes = database.routes.ToDictionary(route => route.id, StringComparer.Ordinal);
            foreach (var chest in loot.chests)
            {
                var reachable = database.routes.Any(route => route.regionId == chest.regionId &&
                    (route.nodeSequence ?? Array.Empty<string>()).Contains(chest.nodeId));
                Assert.That(reachable, Is.True, chest.id + " is not present on any authored route: " + chest.nodeId);
            }

            var skyline = database.regions.Single(region => region.id == S4RegionIds.SkylineRuins);
            var highValue = routes[skyline.highValueRouteId];
            foreach (var node in skyline.encounterNodeIds ?? Array.Empty<string>())
                Assert.That(highValue.nodeSequence, Does.Contain(node), "High-value route omits encounter " + node);
        }

        [Test]
        public void InvalidCrossReferenceProducesDiagnosticsWithoutThrowing()
        {
            var database = LoadDatabase();
            database.regions[0].safeRouteId = "missing.route";
            database.regions[0].ordinaryResources[0] = "missing_resource";
            database.gates[0].regionId = "missing_region";

            var errors = S4RegionContentValidator.Validate(database);
            Assert.That(errors, Does.Contain("region.safeRoute.invalid:shallows"));
            Assert.That(errors, Has.Some.Contains("region.resource.unknown:shallows"));
            Assert.That(errors, Has.Some.Contains("gate.region.unknown:s4_gate_shallows_hook"));
        }

        [Test]
        public void DuplicateRegionIdAndInvalidRouteRiskAreRejected()
        {
            var database = LoadDatabase();
            database.regions[1].id = database.regions[0].id;
            database.routes[0].riskLevel = "unbounded";

            var errors = S4RegionContentValidator.Validate(database);
            Assert.That(errors, Has.Some.Contains("region.id.duplicate:shallows"));
            Assert.That(errors, Has.Some.Contains("route.risk.invalid:"));
        }
    }
}
