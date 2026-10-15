using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Aqua.S4
{
    [Serializable]
    public sealed class S4BalanceDatabase
    {
        public int schemaVersion = 2;
        public string buildId;
        public int simulationDays = 30;
        public float gameMinutesPerDay = 24f;
        public float dailyNeedsDrain = 35f;
        public float foodHungerRestore = 20f;
        public float waterThirstRestore = 30f;
        public float hullRepairAmount = 25f;
        public S4BalanceCost[] hullRepairInputs = Array.Empty<S4BalanceCost>();
        public float recoveryTripMinutes = 6f;
        public S4BalanceReward[] recoveryTripCosts = Array.Empty<S4BalanceReward>();
        public S4BalanceReward[] carriedReserve = Array.Empty<S4BalanceReward>();
        public float defaultRecoveryAttemptChance = 0.75f;
        public S4BalanceItemValue[] itemValues = Array.Empty<S4BalanceItemValue>();
        public S4BalanceRouteDefinition[] routes = Array.Empty<S4BalanceRouteDefinition>();
        public S4BalanceProfileDefinition[] profiles = Array.Empty<S4BalanceProfileDefinition>();
    }

    [Serializable]
    public sealed class S4BalanceItemValue
    {
        public string itemId;
        public float value;
        public bool rare;
    }

    [Serializable]
    public sealed class S4BalanceReward
    {
        public string itemId;
        public int quantity;
    }

    [Serializable]
    public sealed class S4BalanceCost
    {
        public string itemId;
        public int quantity;
    }

    [Serializable]
    public sealed class S4BalanceRouteDefinition
    {
        public string id;
        public string regionId;
        public string routeType;
        // Short in-region loops are authored in seconds. expectedMinutes is kept
        // as a coarse day-budget summary for legacy reports and save data.
        public int expectedSeconds;
        public int expectedMinutes;
        public float failureChance;
        public float deathChance;
        public float hazardDamage;
        public float returnDamage;
        public float bossFightSeconds;
        public float bossRewardChance = 1f;
        public float repeatCooldownDays;
        public int maxRefreshes;
        public string[] requiredEquipmentIds = Array.Empty<string>();
        public S4BalanceReward[] entryCost = Array.Empty<S4BalanceReward>();
        public S4BalanceReward[] returnCost = Array.Empty<S4BalanceReward>();
        public S4BalanceReward[] combatCost = Array.Empty<S4BalanceReward>();
        public S4BalanceReward[] repeatableRewards = Array.Empty<S4BalanceReward>();
        public S4BalanceReward[] oneTimeRewards = Array.Empty<S4BalanceReward>();
        public S4BalanceReward[] bossRewards = Array.Empty<S4BalanceReward>();
    }

    [Serializable]
    public sealed class S4BalanceProfileDefinition
    {
        public string id;
        public float routeSpeedMultiplier = 1f;
        public float successMultiplier = 1f;
        public float deathChanceMultiplier = 1f;
        public float recoveryAttemptChance = 0.75f;
        public float dailyMinutes;
        public bool prefersHighValue;
        public bool hoardsRareItems;
        public S4BalanceReward[] startingItems = Array.Empty<S4BalanceReward>();
    }

    public static class S4BalanceValidator
    {
        private static readonly HashSet<string> RouteTypes = new HashSet<string>(StringComparer.Ordinal) { "safe", "high_value" };
        private static readonly HashSet<string> KnownItems = new HashSet<string>(StringComparer.Ordinal)
        {
            "wood", "plastic", "fiber", "polluted_water", "metal", "ammo", "medkit_basic",
            "mangrove_herb", "copper_wire", "battery_cell", "alloy_plate", "blueprint_fragment",
            "canned_food", "clean_water", "hook", "basic_tool", "raincoat", "enemy_scrap"
        };

        public static IReadOnlyList<string> Validate(S4BalanceDatabase database, S4RegionContentDatabase content = null)
        {
            var errors = new List<string>();
            if (database == null) return new[] { "balance.null" };
            if (database.schemaVersion != 2 || string.IsNullOrWhiteSpace(database.buildId)) errors.Add("balance.identity");
            if (database.simulationDays <= 0 || database.simulationDays > 365) errors.Add("balance.days");
            if (!FinitePositive(database.gameMinutesPerDay) || !FinitePositive(database.dailyNeedsDrain) ||
                !FinitePositive(database.foodHungerRestore) || !FinitePositive(database.waterThirstRestore) ||
                !FinitePositive(database.hullRepairAmount) || !FinitePositive(database.recoveryTripMinutes) ||
                !FiniteNonNegative(database.defaultRecoveryAttemptChance) || database.defaultRecoveryAttemptChance > 1f)
                errors.Add("balance.clock");
            var values = new Dictionary<string, S4BalanceItemValue>(StringComparer.Ordinal);
            foreach (var value in database.itemValues ?? Array.Empty<S4BalanceItemValue>())
            {
                if (value == null || string.IsNullOrWhiteSpace(value.itemId) || !KnownItems.Contains(value.itemId) ||
                    !FinitePositive(value.value) || values.ContainsKey(value.itemId)) errors.Add("balance.item:" + (value?.itemId ?? "null"));
                else values.Add(value.itemId, value);
            }
            var routes = new Dictionary<string, S4BalanceRouteDefinition>(StringComparer.Ordinal);
            foreach (var route in database.routes ?? Array.Empty<S4BalanceRouteDefinition>())
            {
                if (route == null || string.IsNullOrWhiteSpace(route.id) || !routes.TryAdd(route.id, route)) { errors.Add("balance.route.id"); continue; }
                if (!S4RegionIds.IsKnown(route.regionId) || !RouteTypes.Contains(route.routeType)) errors.Add("balance.route.ref:" + route.id);
                var routeSeconds = RouteSeconds(route);
                var minuteSummary = (routeSeconds + 59) / 60;
                if (routeSeconds <= 0 || routeSeconds > 7200 || route.expectedMinutes <= 0 ||
                    route.expectedMinutes != minuteSummary)
                    errors.Add("balance.route.time:" + route.id);
                if (!FiniteNonNegative(route.failureChance) || route.failureChance > 1f ||
                    !FiniteNonNegative(route.deathChance) || route.deathChance > 1f || !FiniteNonNegative(route.hazardDamage) ||
                    !FiniteNonNegative(route.returnDamage) || !FiniteNonNegative(route.bossFightSeconds) ||
                    !FiniteNonNegative(route.repeatCooldownDays) || !FiniteNonNegative(route.bossRewardChance) || route.bossRewardChance > 1f)
                    errors.Add("balance.route.range:" + route.id);
                if (route.maxRefreshes < 0 || (route.maxRefreshes == 0) != (route.repeatCooldownDays <= 0f) ||
                    (route.maxRefreshes > 0 && (route.repeatableRewards == null || route.repeatableRewards.Length == 0)))
                    errors.Add("balance.route.refresh:" + route.id);
                if (route.requiredEquipmentIds != null && route.requiredEquipmentIds.Any(x => !KnownItems.Contains(x))) errors.Add("balance.route.equipment:" + route.id);
                ValidateRewards(route.id + ".entry", route.entryCost, values, errors, false);
                ValidateRewards(route.id + ".return", route.returnCost, values, errors, false);
                ValidateRewards(route.id + ".combat", route.combatCost, values, errors, false);
                ValidateRewards(route.id + ".repeat", route.repeatableRewards, values, errors, true);
                ValidateRewards(route.id + ".once", route.oneTimeRewards, values, errors, true);
                ValidateRewards(route.id + ".boss", route.bossRewards, values, errors, true);
            }
            ValidateCosts("hull.repair", database.hullRepairInputs, values, errors);
            ValidateRewards("death.recovery", database.recoveryTripCosts, values, errors, false);
            ValidateRewards("trip.reserve", database.carriedReserve, values, errors, false);
            foreach (var region in S4RegionIds.All)
            {
                var safe = (database.routes ?? Array.Empty<S4BalanceRouteDefinition>()).Where(x => x != null && x.regionId == region && x.routeType == "safe").ToArray();
                var high = (database.routes ?? Array.Empty<S4BalanceRouteDefinition>()).Where(x => x != null && x.regionId == region && x.routeType == "high_value").ToArray();
                if (safe.Length != 1 || high.Length != 1) errors.Add("balance.region.routes:" + region);
                else
                {
                var safeNet = ExpectedNetValue(safe[0], values, database);
                    var highNet = ExpectedNetValue(high[0], values, database);
                    if (highNet <= safeNet) errors.Add("balance.high.netNotHigher:" + region);
                    if (RouteSeconds(high[0]) < RouteSeconds(safe[0]) || high[0].hazardDamage < safe[0].hazardDamage)
                        errors.Add("balance.high.riskNotHigher:" + region);
                }
            }
            foreach (var profile in database.profiles ?? Array.Empty<S4BalanceProfileDefinition>())
            {
                if (profile == null || string.IsNullOrWhiteSpace(profile.id) || !FinitePositive(profile.routeSpeedMultiplier) ||
                    !FinitePositive(profile.successMultiplier) || !FinitePositive(profile.deathChanceMultiplier) || !FinitePositive(profile.dailyMinutes) ||
                    !FiniteNonNegative(profile.recoveryAttemptChance) || profile.recoveryAttemptChance > 1f || profile.dailyMinutes > database.gameMinutesPerDay)
                    errors.Add("balance.profile:" + (profile?.id ?? "null"));
                else ValidateRewards("profile.start:" + profile.id, profile.startingItems, values, errors, true);
            }
            if (content != null)
            {
                var authored = new HashSet<string>((content.routes ?? Array.Empty<S4RegionRouteDefinition>()).Where(x => x != null).Select(x => x.id), StringComparer.Ordinal);
                foreach (var route in database.routes ?? Array.Empty<S4BalanceRouteDefinition>())
                    if (route != null && !authored.Contains(route.id)) errors.Add("balance.route.authoredMissing:" + route.id);
            }
            return errors;
        }

        /// <summary>Cross-checks the balance ledger against finite harvest points and chest refresh policy.</summary>
        public static IReadOnlyList<string> ValidateRewardSources(S4BalanceDatabase database,
            S4RegionContentDatabase content, S4ResourceNodeDatabase resources, S4LootDatabase loot)
        {
            var errors = new List<string>();
            if (database == null || content == null || resources == null || loot == null)
                return new[] { "balance.sources.missing" };
            var routes = (content.routes ?? Array.Empty<S4RegionRouteDefinition>())
                .Where(x => x != null).ToDictionary(x => x.id, StringComparer.Ordinal);
            foreach (var route in database.routes ?? Array.Empty<S4BalanceRouteDefinition>())
            {
                if (route == null || !routes.TryGetValue(route.id, out var authored)) continue;
                var routeNodes = new HashSet<string>(authored.nodeSequence ?? Array.Empty<string>(), StringComparer.Ordinal);
                var sourceOnce = new Dictionary<string, int>(StringComparer.Ordinal);
                var sourceRefresh = new Dictionary<string, int>(StringComparer.Ordinal);
                void AddSource(IEnumerable<S4LootEntryDefinition> entries, IDictionary<string, int> destination)
                {
                    foreach (var item in entries ?? Array.Empty<S4LootEntryDefinition>())
                    {
                        if (item == null) continue;
                        destination.TryGetValue(item.itemId, out var count);
                        destination[item.itemId] = count + item.quantity;
                    }
                }
                foreach (var node in resources.nodes ?? Array.Empty<S4ResourceNodeDefinition>())
                    if (node != null && node.routeId == route.id) AddSource(node.rewards, sourceOnce);
                foreach (var chest in loot.chests ?? Array.Empty<S4ChestDefinition>())
                {
                    if (chest == null || chest.regionId != route.regionId || !routeNodes.Contains(chest.nodeId)) continue;
                    AddSource(chest.rewards, chest.repeatPolicy == "limited_refresh" ? sourceRefresh : sourceOnce);
                }
                // The boss reward is the reward in the gold archive. It is conditional on the boss gate,
                // so keep it in the boss column while comparing the combined source ledger.
                if (!SameRewards((route.oneTimeRewards ?? Array.Empty<S4BalanceReward>())
                    .Concat(route.bossRewards ?? Array.Empty<S4BalanceReward>()), sourceOnce)) errors.Add("balance.sources.once:" + route.id);
                if (!SameRewards(route.repeatableRewards, sourceRefresh)) errors.Add("balance.sources.refresh:" + route.id);
                var refreshChests = (loot.chests ?? Array.Empty<S4ChestDefinition>())
                    .Where(x => x != null && x.regionId == route.regionId && routeNodes.Contains(x.nodeId) && x.repeatPolicy == "limited_refresh").ToArray();
                if (refreshChests.Any(x => x.refreshDays != route.repeatCooldownDays || x.maxRefreshes != route.maxRefreshes) ||
                    (refreshChests.Length == 0 && route.maxRefreshes != 0)) errors.Add("balance.sources.refreshPolicy:" + route.id);
                if (RouteSeconds(route) != authored.ExpectedSeconds) errors.Add("balance.sources.time:" + route.id);
                var gates = (content.gates ?? Array.Empty<S4RegionGateDefinition>()).Where(x => x != null && x.regionId == route.regionId)
                    .SelectMany(x => x.requiredItemIds ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray();
                if (!gates.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual((route.requiredEquipmentIds ?? Array.Empty<string>())
                    .OrderBy(x => x, StringComparer.Ordinal))) errors.Add("balance.sources.gates:" + route.id);

                var routeMinutes = RouteMinutes(route);
                var expectedWater = Math.Max(1, (int)Math.Ceiling(database.dailyNeedsDrain * routeMinutes /
                    database.gameMinutesPerDay / database.waterThirstRestore));
                var expectedFood = Math.Max(1, (int)Math.Ceiling(database.dailyNeedsDrain * routeMinutes /
                    database.gameMinutesPerDay / database.foodHungerRestore));
                if (Quantity(route.entryCost, "clean_water") != expectedWater) errors.Add("balance.cost.water:" + route.id);
                if (Quantity(route.returnCost, "canned_food") != expectedFood) errors.Add("balance.cost.food:" + route.id);
                if ((route.returnCost ?? Array.Empty<S4BalanceReward>()).Any(x => x != null && x.itemId != "canned_food")) errors.Add("balance.cost.return.category:" + route.id);
            }
            return errors;
        }

        private static bool SameRewards(IEnumerable<S4BalanceReward> actual, IReadOnlyDictionary<string, int> expected)
        {
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var item in actual ?? Array.Empty<S4BalanceReward>())
            {
                if (item == null) continue;
                map.TryGetValue(item.itemId, out var count);
                map[item.itemId] = count + item.quantity;
            }
            return map.Count == expected.Count && map.All(x => expected.TryGetValue(x.Key, out var n) && n == x.Value);
        }

        private static int Quantity(IEnumerable<S4BalanceReward> rewards, string itemId) =>
            (rewards ?? Array.Empty<S4BalanceReward>()).Where(x => x != null && x.itemId == itemId).Sum(x => x.quantity);

        public static int RouteSeconds(S4BalanceRouteDefinition route) =>
            route == null ? 0 : route.expectedSeconds > 0 ? route.expectedSeconds : route.expectedMinutes * 60;

        public static float RouteMinutes(S4BalanceRouteDefinition route) => RouteSeconds(route) / 60f;

        private static void ValidateCosts(string key, IEnumerable<S4BalanceCost> costs,
            IReadOnlyDictionary<string, S4BalanceItemValue> values, List<string> errors)
        {
            foreach (var cost in costs ?? Array.Empty<S4BalanceCost>())
                if (cost == null || string.IsNullOrWhiteSpace(cost.itemId) || !values.ContainsKey(cost.itemId) ||
                    !FinitePositive(cost.quantity)) errors.Add("balance.cost:" + key);
        }

        private static float ExpectedNetValue(S4BalanceRouteDefinition route,
            IReadOnlyDictionary<string, S4BalanceItemValue> values, S4BalanceDatabase database)
        {
            var gross = RewardValue(route.repeatableRewards, values) + RewardValue(route.oneTimeRewards, values) +
                RewardValue(route.bossRewards, values) * route.bossRewardChance;
            var costs = RewardValue(route.entryCost, values) + RewardValue(route.returnCost, values) +
                RewardValue(route.combatCost, values) +
                route.returnDamage / database.hullRepairAmount * CostValue(database.hullRepairInputs, values);
            var success = (1f - route.failureChance) * (1f - route.deathChance);
            return gross * success - costs;
        }

        public static float CostValue(IEnumerable<S4BalanceCost> costs, IReadOnlyDictionary<string, S4BalanceItemValue> values) =>
            (costs ?? Array.Empty<S4BalanceCost>()).Where(x => x != null && values.ContainsKey(x.itemId))
                .Sum(x => x.quantity * values[x.itemId].value);

        public static float RewardValue(IEnumerable<S4BalanceReward> rewards, IReadOnlyDictionary<string, S4BalanceItemValue> values)
        {
            return (rewards ?? Array.Empty<S4BalanceReward>()).Where(x => x != null && values.ContainsKey(x.itemId)).Sum(x => x.quantity * values[x.itemId].value);
        }

        private static void ValidateRewards(string key, IEnumerable<S4BalanceReward> rewards, IReadOnlyDictionary<string, S4BalanceItemValue> values, List<string> errors, bool allowZero)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var reward in rewards ?? Array.Empty<S4BalanceReward>())
            {
                if (reward == null || string.IsNullOrWhiteSpace(reward.itemId) || !values.ContainsKey(reward.itemId) ||
                    (!allowZero && reward.quantity <= 0) || (allowZero && reward.quantity < 0) || !seen.Add(reward.itemId)) errors.Add("balance.reward:" + key);
            }
        }

        private static bool FinitePositive(float value) => value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool FiniteNonNegative(float value) => value >= 0f && !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public sealed class S4BalanceRuntime
    {
        public S4BalanceDatabase Database { get; }
        public IReadOnlyList<string> ValidationErrors { get; }
        public bool IsValid => ValidationErrors.Count == 0;
        public S4BalanceRuntime(S4BalanceDatabase database, S4RegionContentDatabase content = null)
        {
            Database = database ?? throw new ArgumentNullException(nameof(database));
            ValidationErrors = S4BalanceValidator.Validate(database, content);
        }

        public S4BalanceRouteDefinition FindRoute(string routeId) =>
            (Database.routes ?? Array.Empty<S4BalanceRouteDefinition>()).FirstOrDefault(x => x != null && x.id == routeId);

        public float ExpectedGrossValue(string routeId)
        {
            var route = FindRoute(routeId);
            if (route == null) return 0f;
            var values = (Database.itemValues ?? Array.Empty<S4BalanceItemValue>()).Where(x => x != null).ToDictionary(x => x.itemId, StringComparer.Ordinal);
            return S4BalanceValidator.RewardValue(route.repeatableRewards, values) + S4BalanceValidator.RewardValue(route.oneTimeRewards, values) +
                S4BalanceValidator.RewardValue(route.bossRewards, values) * route.bossRewardChance;
        }

        public float ExpectedCostValue(string routeId)
        {
            var route = FindRoute(routeId);
            if (route == null) return 0f;
            var values = (Database.itemValues ?? Array.Empty<S4BalanceItemValue>()).Where(x => x != null).ToDictionary(x => x.itemId, StringComparer.Ordinal);
            return S4BalanceValidator.RewardValue(route.entryCost, values) + S4BalanceValidator.RewardValue(route.returnCost, values) +
                S4BalanceValidator.RewardValue(route.combatCost, values) +
                route.returnDamage / Database.hullRepairAmount * S4BalanceValidator.CostValue(Database.hullRepairInputs, values);
        }

        public float ExpectedNetValue(string routeId)
        {
            var route = FindRoute(routeId);
            return route == null ? 0f : ExpectedGrossValue(routeId) * (1f - route.failureChance) * (1f - route.deathChance) -
                ExpectedCostValue(routeId);
        }
    }
}
