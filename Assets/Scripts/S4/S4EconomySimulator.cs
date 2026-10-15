using System;
using System.Collections.Generic;
using System.Linq;

namespace Aqua.S4
{
    [Serializable]
    public sealed class S4EconomyProfileResult
    {
        public string profileId;
        public float meanNetValue, meanGrossValue, meanCostValue;
        public float meanDisposableNetValue, meanFinalStockValue, meanStartStockValue, maxConservationError;
        public float meanDeaths, meanRecoveryAttempts, meanRecoveredValue, meanDroppedValue;
        public float meanPendingRecoveryValue, recoveryRate, meanRareItems, meanCompletedRoutes;
        public float meanRepairJobs, meanOutstandingHullDamage;
        public int runsWithUnaffordableRoute, runs;
    }

    [Serializable]
    public sealed class S4EconomyRepeatResult
    {
        public string routeId;
        public int horizonDays, extraExpeditions, oneTimeRefreshesAvailable;
        public float expectedGrossValue, expectedCostValue, expectedNetValue;
    }

    [Serializable]
    public sealed class S4EconomySimulationResult
    {
        public int days, seed, runsPerProfile;
        // Route minutes, return costs and death-recovery odds are authored design assumptions, not
        // instrumented from a real playthrough. This flag travels with every result so consumers and
        // reports never present the modeled numbers as S4-007 field-calibrated acceptance data.
        public string calibrationStatus = S4EconomySimulator.AssumedUncalibrated;
        public S4EconomyProfileResult[] profiles = Array.Empty<S4EconomyProfileResult>();
        public S4EconomyRepeatResult[] repeatScenarios = Array.Empty<S4EconomyRepeatResult>();
    }

    public static class S4EconomySimulator
    {
        public const string AssumedUncalibrated = "assumed_uncalibrated";

        private static readonly HashSet<string> Protected = new HashSet<string>(StringComparer.Ordinal)
            { "hook", "basic_tool", "raincoat" };

        private sealed class Trial
        {
            public readonly Dictionary<string, int> stock = new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly Dictionary<string, int> cache = new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly HashSet<string> once = new HashSet<string>(StringComparer.Ordinal);
            public readonly Dictionary<string, int> refreshes = new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly Dictionary<string, int> nextRefreshDay = new Dictionary<string, int>(StringComparer.Ordinal);
            public double gross, costs, recovered, dropped, deaths, recoveryAttempts, rareItems, startValue;
            public float hullDamage;
            public int completed, unaffordable, repairJobs;
        }

        public static S4EconomySimulationResult Run(S4BalanceDatabase db, int seed = 41007, int runsPerProfile = 100)
        {
            var validation = S4BalanceValidator.Validate(db);
            if (validation.Count > 0) throw new ArgumentException(string.Join(",", validation), nameof(db));
            if (runsPerProfile <= 0 || runsPerProfile > 10000) throw new ArgumentOutOfRangeException(nameof(runsPerProfile));
            var values = db.itemValues.ToDictionary(x => x.itemId, StringComparer.Ordinal);
            var profiles = new List<S4EconomyProfileResult>();
            foreach (var profile in db.profiles)
            {
                var aggregate = new S4EconomyProfileResult { profileId = profile.id, runs = runsPerProfile };
                for (var run = 0; run < runsPerProfile; run++)
                {
                    var t = Simulate(db, profile, values, new Random(unchecked(seed + StableHash(profile.id) * 397 + run)));
                    var pending = Value(t.cache, values);
                    var final = Value(t.stock, values);
                    aggregate.meanNetValue += (float)(t.gross - t.costs);
                    aggregate.meanDisposableNetValue += (float)(final - t.startValue);
                    aggregate.meanStartStockValue += (float)t.startValue;
                    aggregate.meanFinalStockValue += (float)final;
                    aggregate.maxConservationError = Math.Max(aggregate.maxConservationError,
                        (float)Math.Abs(final + pending - t.startValue - t.gross + t.costs));
                    aggregate.meanGrossValue += (float)t.gross;
                    aggregate.meanCostValue += (float)t.costs;
                    aggregate.meanDeaths += (float)t.deaths;
                    aggregate.meanRecoveryAttempts += (float)t.recoveryAttempts;
                    aggregate.meanRecoveredValue += (float)t.recovered;
                    aggregate.meanDroppedValue += (float)t.dropped;
                    aggregate.meanPendingRecoveryValue += (float)pending;
                    aggregate.meanRareItems += (float)t.rareItems;
                    aggregate.meanCompletedRoutes += t.completed;
                    aggregate.meanRepairJobs += t.repairJobs;
                    aggregate.meanOutstandingHullDamage += t.hullDamage;
                    aggregate.runsWithUnaffordableRoute += t.unaffordable > 0 ? 1 : 0;
                }
                aggregate.meanNetValue /= runsPerProfile;
                aggregate.meanDisposableNetValue /= runsPerProfile;
                aggregate.meanStartStockValue /= runsPerProfile;
                aggregate.meanFinalStockValue /= runsPerProfile;
                aggregate.meanGrossValue /= runsPerProfile;
                aggregate.meanCostValue /= runsPerProfile;
                aggregate.meanDeaths /= runsPerProfile;
                aggregate.meanRecoveryAttempts /= runsPerProfile;
                aggregate.meanRecoveredValue /= runsPerProfile;
                aggregate.meanDroppedValue /= runsPerProfile;
                aggregate.meanPendingRecoveryValue /= runsPerProfile;
                aggregate.meanRareItems /= runsPerProfile;
                aggregate.meanCompletedRoutes /= runsPerProfile;
                aggregate.meanRepairJobs /= runsPerProfile;
                aggregate.meanOutstandingHullDamage /= runsPerProfile;
                aggregate.recoveryRate = aggregate.meanDroppedValue <= 0 ? 1 : aggregate.meanRecoveredValue / aggregate.meanDroppedValue;
                profiles.Add(aggregate);
            }
            return new S4EconomySimulationResult
            {
                days = db.simulationDays, seed = seed, runsPerProfile = runsPerProfile,
                profiles = profiles.ToArray(), repeatScenarios = RepeatScenarios(db, values)
            };
        }

        private static Trial Simulate(S4BalanceDatabase db, S4BalanceProfileDefinition profile,
            IReadOnlyDictionary<string, S4BalanceItemValue> values, Random random)
        {
            var t = new Trial();
            foreach (var item in profile.startingItems ?? Array.Empty<S4BalanceReward>()) Add(t.stock, item.itemId, item.quantity);
            t.startValue = Value(t.stock, values);
            var routes = (db.routes ?? Array.Empty<S4BalanceRouteDefinition>())
                .OrderBy(r => profile.prefersHighValue || profile.hoardsRareItems ? (r.routeType == "high_value" ? 0 : 1) : (r.routeType == "safe" ? 0 : 1))
                .ThenBy(r => Array.IndexOf(S4RegionIds.All.ToArray(), r.regionId)).ThenBy(r => r.id, StringComparer.Ordinal).ToArray();
            for (var day = 0; day < db.simulationDays; day++)
            {
                var budget = profile.dailyMinutes;
                Recover(db, profile, values, random, t, ref budget);
                foreach (var route in routes)
                {
                    // Economy uses the same authored in-region duration as the
                    // player-facing route forecast. Convert seconds to the
                    // simulation's day-budget minutes at the boundary.
                    var minutes = S4BalanceValidator.RouteMinutes(route) * profile.routeSpeedMultiplier;
                    if (minutes > budget) continue;
                    var refresh = t.once.Contains(route.id);
                    if (refresh && (route.maxRefreshes <= 0 || !t.refreshes.ContainsKey(route.id) ||
                        t.refreshes[route.id] >= route.maxRefreshes || !t.nextRefreshDay.ContainsKey(route.id) ||
                        day < t.nextRefreshDay[route.id])) continue;
                    if ((route.requiredEquipmentIds ?? Array.Empty<string>()).Any(id => Count(t.stock, id) < 1)) continue;
                    var expedition = Group((route.entryCost ?? Array.Empty<S4BalanceReward>())
                        .Concat(route.returnCost ?? Array.Empty<S4BalanceReward>())
                        .Concat(route.combatCost ?? Array.Empty<S4BalanceReward>()));
                    var jobs = (int)Math.Floor((t.hullDamage + route.returnDamage) / db.hullRepairAmount);
                    foreach (var repair in db.hullRepairInputs) Add(expedition, repair.itemId, repair.quantity * jobs);
                    var packed = new Dictionary<string, int>(expedition, StringComparer.Ordinal);
                    foreach (var reserve in db.carriedReserve) Add(packed, reserve.itemId, reserve.quantity);
                    if (!Affordable(t.stock, packed)) { t.unaffordable++; continue; }
                    budget -= minutes;
                    Charge(t, expedition, values);
                    t.repairJobs += jobs;
                    t.hullDamage = t.hullDamage + route.returnDamage - jobs * db.hullRepairAmount;
                    if (random.NextDouble() < Clamp01(route.deathChance * profile.deathChanceMultiplier))
                    {
                        t.deaths++;
                        var before = Value(t.cache, values);
                        DepositDeathRecovery(t.stock, t.cache, db.carriedReserve);
                        t.dropped += Value(t.cache, values) - before;
                        continue;
                    }
                    if (random.NextDouble() < Clamp01(route.failureChance * profile.successMultiplier)) continue;
                    t.completed++;
                    foreach (var reward in route.repeatableRewards ?? Array.Empty<S4BalanceReward>()) Grant(t, reward, values);
                    if (!refresh)
                    {
                        foreach (var reward in route.oneTimeRewards ?? Array.Empty<S4BalanceReward>()) Grant(t, reward, values);
                        if (random.NextDouble() < route.bossRewardChance)
                            foreach (var reward in route.bossRewards ?? Array.Empty<S4BalanceReward>()) Grant(t, reward, values);
                        t.once.Add(route.id);
                        t.refreshes[route.id] = 0;
                    }
                    else t.refreshes[route.id]++;
                    if (route.maxRefreshes > 0) t.nextRefreshDay[route.id] = day + (int)Math.Ceiling(route.repeatCooldownDays);
                }
            }
            return t;
        }

        public static void DepositDeathRecovery(IDictionary<string, int> inventory, IDictionary<string, int> cache,
            IEnumerable<S4BalanceReward> carried)
        {
            var packed = Group(carried);
            if (!Affordable(inventory, packed)) throw new InvalidOperationException("S4_MODEL_CARRY_UNAFFORDABLE");
            foreach (var item in packed)
            {
                if (Protected.Contains(item.Key)) continue;
                var dropped = item.Value / 2;
                Add(inventory, item.Key, -dropped);
                Add(cache, item.Key, dropped);
            }
        }

        private static void Recover(S4BalanceDatabase db, S4BalanceProfileDefinition profile,
            IReadOnlyDictionary<string, S4BalanceItemValue> values, Random random, Trial t, ref float budget)
        {
            if (t.cache.Count == 0 || db.recoveryTripMinutes > budget) return;
            var costs = Group(db.recoveryTripCosts);
            if (!Affordable(t.stock, costs)) return;
            Charge(t, costs, values);
            budget -= db.recoveryTripMinutes;
            t.recoveryAttempts++;
            if (random.NextDouble() >= profile.recoveryAttemptChance) return;
            foreach (var item in t.cache) Add(t.stock, item.Key, item.Value);
            t.recovered += Value(t.cache, values);
            t.cache.Clear();
        }

        private static void Charge(Trial t, IDictionary<string, int> costs, IReadOnlyDictionary<string, S4BalanceItemValue> values)
        {
            if (!Affordable(t.stock, costs)) throw new InvalidOperationException("S4_MODEL_COST_UNAFFORDABLE");
            foreach (var item in costs) { Add(t.stock, item.Key, -item.Value); t.costs += item.Value * values[item.Key].value; }
        }

        private static void Grant(Trial t, S4BalanceReward reward, IReadOnlyDictionary<string, S4BalanceItemValue> values)
        {
            Add(t.stock, reward.itemId, reward.quantity);
            t.gross += reward.quantity * values[reward.itemId].value;
            if (values[reward.itemId].rare) t.rareItems += reward.quantity;
        }

        private static S4EconomyRepeatResult[] RepeatScenarios(S4BalanceDatabase db, IReadOnlyDictionary<string, S4BalanceItemValue> values)
        {
            var list = new List<S4EconomyRepeatResult>();
            foreach (var route in db.routes ?? Array.Empty<S4BalanceRouteDefinition>())
            foreach (var horizon in new[] { 30, 100 })
            foreach (var trips in new[] { 1, 3, 10 })
            {
                var refreshes = route.repeatCooldownDays <= 0 ? 0 :
                    Math.Min(trips, Math.Min(route.maxRefreshes, (int)Math.Floor((horizon - 1) / route.repeatCooldownDays)));
                var gross = S4BalanceValidator.RewardValue(route.repeatableRewards, values) *
                    (1 - route.failureChance) * (1 - route.deathChance) * refreshes;
                var cost = S4BalanceRuntimeCost(db, route, values) * trips;
                list.Add(new S4EconomyRepeatResult { routeId = route.id, horizonDays = horizon,
                    extraExpeditions = trips, oneTimeRefreshesAvailable = refreshes,
                    expectedGrossValue = gross, expectedCostValue = cost, expectedNetValue = gross - cost });
            }
            return list.ToArray();
        }

        private static float S4BalanceRuntimeCost(S4BalanceDatabase db, S4BalanceRouteDefinition route,
            IReadOnlyDictionary<string, S4BalanceItemValue> values) =>
            S4BalanceValidator.RewardValue((route.entryCost ?? Array.Empty<S4BalanceReward>())
                .Concat(route.returnCost ?? Array.Empty<S4BalanceReward>()).Concat(route.combatCost ?? Array.Empty<S4BalanceReward>()), values) +
            route.returnDamage / db.hullRepairAmount * S4BalanceValidator.CostValue(db.hullRepairInputs, values);

        private static Dictionary<string, int> Group(IEnumerable<S4BalanceReward> items)
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var item in items ?? Array.Empty<S4BalanceReward>()) if (item != null) Add(result, item.itemId, item.quantity);
            return result;
        }

        public static bool Affordable(IDictionary<string, int> stock, IDictionary<string, int> costs) =>
            costs.All(x => Count(stock, x.Key) >= x.Value);
        private static int Count(IDictionary<string, int> stock, string id) => stock.TryGetValue(id, out var n) ? n : 0;
        private static void Add(IDictionary<string, int> stock, string id, int quantity)
        {
            var next = checked(Count(stock, id) + quantity);
            if (next < 0) throw new InvalidOperationException("S4_MODEL_NEGATIVE_STOCK");
            stock[id] = next;
        }

        private static double Value(IReadOnlyDictionary<string, int> stock, IReadOnlyDictionary<string, S4BalanceItemValue> values) =>
            stock.Sum(x => (double)x.Value * values[x.Key].value);
        private static double Clamp01(double n) => Math.Max(0, Math.Min(1, n));
        private static int StableHash(string value)
        {
            unchecked { var hash = (int)2166136261; foreach (var c in value) hash = (hash ^ c) * 16777619; return hash; }
        }
    }
}
