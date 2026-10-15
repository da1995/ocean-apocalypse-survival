using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Aqua.S4;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S4
{
    public sealed class S4EconomyBalanceTests
    {
        private static S4BalanceDatabase Load(string path)
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
            Assert.That(asset, Is.Not.Null, "Missing S4 balance asset: " + path);
            var database = JsonUtility.FromJson<S4BalanceDatabase>(asset.text);
            Assert.That(database, Is.Not.Null);
            return database;
        }

        [Test]
        public void BalanceConfigHasValidRoutesProfilesAndCrossReferences()
        {
            var database = Load("Assets/Data/S4/S4Balance.json");
            var contentAsset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S4/S4RegionContent.json");
            var content = JsonUtility.FromJson<S4RegionContentDatabase>(contentAsset.text);
            var errors = S4BalanceValidator.Validate(database, content);
            Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors));
            Assert.That(database.routes, Has.Length.EqualTo(8));
            Assert.That(database.profiles.Select(x => x.id), Is.EquivalentTo(new[] { "beginner", "normal", "efficient", "hoarder" }));
        }

        [Test]
        public void HighValueRoutesHaveHigherGrossValueAndRisk()
        {
            var database = Load("Assets/Data/S4/S4Balance.json");
            var runtime = new S4BalanceRuntime(database);
            foreach (var region in S4RegionIds.All)
            {
                var safe = database.routes.Single(x => x.regionId == region && x.routeType == "safe");
                var high = database.routes.Single(x => x.regionId == region && x.routeType == "high_value");
                Assert.That(runtime.ExpectedGrossValue(high.id), Is.GreaterThan(runtime.ExpectedGrossValue(safe.id)), region);
                Assert.That(high.failureChance, Is.GreaterThan(safe.failureChance), region);
                Assert.That(high.expectedMinutes, Is.GreaterThanOrEqualTo(safe.expectedMinutes), region);
                Assert.That(runtime.ExpectedNetValue(high.id), Is.GreaterThan(runtime.ExpectedNetValue(safe.id)), region);
            }
        }

        [Test]
        public void ThirtyDaySimulationRemainsFiniteAndReportsAllSkillProfiles()
        {
            var database = Load("Assets/Data/S4/S4Balance.json");
            var result = S4EconomySimulator.Run(database, 41007, 24);
            Assert.That(result.days, Is.EqualTo(30));
            Assert.That(result.profiles, Has.Length.EqualTo(database.profiles.Length));
            Assert.That(result.profiles.All(x => x.runs == 24 && !float.IsNaN(x.meanNetValue) && !float.IsInfinity(x.meanNetValue)), Is.True);
            Assert.That(result.profiles.Any(x => x.meanCompletedRoutes > 0), Is.True);
            Assert.That(result.profiles.All(x => x.runsWithUnaffordableRoute <= x.runs), Is.True);
        }

        [Test]
        public void DataAndResourcesCopiesStayByteIdentical()
        {
            var data = File.ReadAllBytes(Path.GetFullPath("Assets/Data/S4/S4Balance.json"));
            var resources = File.ReadAllBytes(Path.GetFullPath("Assets/Resources/S4Balance.json"));
            Assert.That(resources, Is.EqualTo(data));
        }

        [Test]
        public void ResourcesRuntimeCopyLoadsWithAllEightRoutes()
        {
            var asset = Resources.Load<TextAsset>("S4Balance");
            Assert.That(asset, Is.Not.Null);
            var database = JsonUtility.FromJson<S4BalanceDatabase>(asset.text);
            var runtime = new S4BalanceRuntime(database);
            Assert.That(runtime.IsValid, Is.True, string.Join(Environment.NewLine, runtime.ValidationErrors));
            Assert.That(runtime.FindRoute("s4.skyline_ruins.route_archive_floor"), Is.Not.Null);
            Assert.That(runtime.ExpectedNetValue("s4.skyline_ruins.route_archive_floor"), Is.GreaterThan(0));
        }

        [Test]
        public void DeterministicSeedProducesIdenticalThirtyDayResults()
        {
            var database = Load("Assets/Data/S4/S4Balance.json");
            var first = JsonUtility.ToJson(S4EconomySimulator.Run(database, 41007, 40));
            var second = JsonUtility.ToJson(S4EconomySimulator.Run(database, 41007, 40));
            Assert.That(second, Is.EqualTo(first));
            Assert.That(first, Does.Contain("meanCompletedRoutes"));
            Assert.That(JsonUtility.FromJson<S4EconomySimulationResult>(first).profiles, Has.Length.EqualTo(4));
        }

        [Test]
        public void SimulationResultIsFlaggedAsAssumedUncalibratedSoItIsNotMistakenForFieldData()
        {
            var database = Load("Assets/Data/S4/S4Balance.json");
            var result = S4EconomySimulator.Run(database, 41007, 8);
            Assert.That(result.calibrationStatus, Is.EqualTo(S4EconomySimulator.AssumedUncalibrated));
            Assert.That(JsonUtility.ToJson(result), Does.Contain("assumed_uncalibrated"));
        }

        private static T Asset<T>(string path) => JsonUtility.FromJson<T>(AssetDatabase.LoadAssetAtPath<TextAsset>(path).text);

        [Test]
        public void SourceLedgerMatchesRealHarvestChestsTimesGatesAndRefreshCaps()
        {
            var db = Load("Assets/Data/S4/S4Balance.json");
            var errors = S4BalanceValidator.ValidateRewardSources(db,
                Asset<S4RegionContentDatabase>("Assets/Data/S4/S4RegionContent.json"),
                Asset<S4ResourceNodeDatabase>("Assets/Resources/S4ResourceNodes.json"),
                Asset<S4LootDatabase>("Assets/Resources/S4LootTables.json"));
            Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors));
            db.routes[0].oneTimeRewards[0].quantity++;
            Assert.That(S4BalanceValidator.ValidateRewardSources(db,
                Asset<S4RegionContentDatabase>("Assets/Data/S4/S4RegionContent.json"),
                Asset<S4ResourceNodeDatabase>("Assets/Resources/S4ResourceNodes.json"),
                Asset<S4LootDatabase>("Assets/Resources/S4LootTables.json")), Has.Some.Contains("balance.sources.once"));
        }

        [Test]
        public void DeathDropsHalfCarriedStacksProtectsGearAndLeavesStorageUntouched()
        {
            var stock = new Dictionary<string, int> { ["wood"] = 20, ["ammo"] = 30, ["hook"] = 1, ["raincoat"] = 1, ["basic_tool"] = 1 };
            var cache = new Dictionary<string, int>();
            S4EconomySimulator.DepositDeathRecovery(stock, cache, new[] {
                new S4BalanceReward { itemId = "ammo", quantity = 5 },
                new S4BalanceReward { itemId = "hook", quantity = 1 },
                new S4BalanceReward { itemId = "basic_tool", quantity = 1 },
                new S4BalanceReward { itemId = "raincoat", quantity = 1 }
            });
            Assert.That(stock["wood"], Is.EqualTo(20));
            Assert.That(stock["ammo"], Is.EqualTo(28));
            Assert.That(cache["ammo"], Is.EqualTo(2));
            Assert.That(cache.Keys, Is.EquivalentTo(new[] { "ammo" }));
        }

        [Test]
        public void CampaignLedgerConservesValueAcrossCostsAndPersistentRecovery()
        {
            var db = Load("Assets/Data/S4/S4Balance.json");
            foreach (var days in new[] { 30, 100 })
            {
                db.simulationDays = days;
                foreach (var p in S4EconomySimulator.Run(db, 41007, 64).profiles)
                {
                    Assert.That(p.maxConservationError, Is.LessThan(0.001), p.profileId);
                    Assert.That(p.meanDisposableNetValue + p.meanPendingRecoveryValue, Is.EqualTo(p.meanNetValue).Within(0.005));
                    Assert.That(p.meanRecoveredValue + p.meanPendingRecoveryValue, Is.EqualTo(p.meanDroppedValue).Within(0.005));
                    Assert.That(p.meanFinalStockValue, Is.GreaterThanOrEqualTo(0));
                }
            }
        }

        [Test]
        public void DepletedRoutesCannotMintUnboundedRewardsInRepeatStressCases()
        {
            var result = S4EconomySimulator.Run(Load("Assets/Data/S4/S4Balance.json"), 1, 1);
            foreach (var r in result.repeatScenarios)
            {
                Assert.That(r.oneTimeRefreshesAvailable, Is.LessThanOrEqualTo(1));
                if (r.horizonDays == 30) Assert.That(r.expectedGrossValue, Is.Zero);
                if (r.extraExpeditions == 10) Assert.That(r.expectedNetValue, Is.LessThan(0));
            }
        }

        private sealed class ChestInventory : IS4InventoryPort
        {
            private readonly Dictionary<string, int> items = new();
            public int Count(string id) => items.TryGetValue(id, out var n) ? n : 0;
            public bool TryAdd(string id, int n, out string error) { error = null; items[id] = Count(id) + n; return true; }
        }

        [TestCase(1440d)]
        [TestCase(600d)]
        public void ChestRefreshUsesConfiguredGameDaysAndPreservesSavedOpenTime(double daySeconds)
        {
            var db = Asset<S4LootDatabase>("Assets/Resources/S4LootTables.json");
            var chest = new S4ChestSystem(db, daySeconds);
            var inv = new ChestInventory();
            const string id = "s4.shallows.iron_supply";
            chest.TryOpen(id, 123d, inv);
            chest = new S4ChestSystem(db, chest.Capture(), daySeconds);
            chest.TryOpen(id, 123d + 30d * daySeconds - 0.01d, inv);
            Assert.That(inv.Count("wood"), Is.EqualTo(3));
            chest.TryOpen(id, 123d + 30d * daySeconds, inv);
            Assert.That(inv.Count("wood"), Is.EqualTo(6));
            chest.TryOpen(id, 123d + 90d * daySeconds, inv);
            Assert.That(inv.Count("wood"), Is.EqualTo(6));
            Assert.That(chest.GetProgress(id).refreshCount, Is.EqualTo(1));
        }

        [Test]
        public void InvalidDeathRecoveryAndUnknownCostAreRejected()
        {
            var database = Load("Assets/Data/S4/S4Balance.json");
            database.profiles[0].recoveryAttemptChance = 1.1f;
            database.routes[0].entryCost[0].itemId = "missing_item";
            var errors = S4BalanceValidator.Validate(database);
            Assert.That(errors, Has.Some.Contains("balance.profile"));
            Assert.That(errors, Has.Some.Contains("balance.reward"));
        }
    }
}
