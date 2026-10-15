using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Aqua.S4
{
    /// <summary>
    /// Authoritative data contract for S4-001. The JSON asset is intentionally flat and
    /// configuration-driven so S4-002 graybox and later runtime systems can consume the
    /// same stable IDs without duplicating design values in MonoBehaviours.
    /// </summary>
    [Serializable]
    public sealed class S4RegionContentDatabase
    {
        public int schemaVersion;
        public string buildId;
        public string contractVersion;
        public S4RegionContentDefinition[] regions;
        public S4ResourceSourceDefinition[] resources;
        public S4RegionGateDefinition[] gates;
        public S4RegionRouteDefinition[] routes;
    }

    [Serializable]
    public sealed class S4RegionContentDefinition
    {
        public string id;
        public string displayName;
        public string theme;
        public string entryDescription;
        public string returnReason;
        public string landmark;
        public string stablePoiId;
        public string entryNodeId;
        public string ordinaryNodeId;
        public string dangerNodeId;
        public string highValueNodeId;
        public string[] encounterNodeIds;
        public string exitNodeId;
        public string[] ordinaryResources;
        public string[] scarceResources;
        public string[] threats;
        public string[] enemies;
        public string[] chestTiers;
        public string[] gearGateIds;
        // Exploration timing is authored in seconds because these are short, local
        // area loops. The minute fields remain as a compatibility/balance summary
        // for older tools and are derived upward from the seconds in the data files.
        public int explorationSecondsMin;
        public int explorationSecondsMax;
        public int explorationMinutesMin;
        public int explorationMinutesMax;
        public string safeRouteId;
        public string highValueRouteId;
        public string safeRouteDescription;
        public string highValueRouteDescription;
        public string riskSummary;
        public string rewardSummary;

        public int ExplorationSecondsMin => explorationSecondsMin > 0 ? explorationSecondsMin : explorationMinutesMin * 60;
        public int ExplorationSecondsMax => explorationSecondsMax > 0 ? explorationSecondsMax : explorationMinutesMax * 60;
    }

    [Serializable]
    public sealed class S4ResourceSourceDefinition
    {
        public string id;
        public string displayName;
        public string introducedIn;
        public string sourceType;
        public string repeatPolicy;
        public string[] sourceRegionIds;
        public string[] sourcePoiIds;
        public int minPerRun;
        public int maxPerRun;
        public string notes;
    }

    [Serializable]
    public sealed class S4RegionGateDefinition
    {
        public string id;
        public string regionId;
        public string requirementKind;
        public string[] requiredItemIds;
        public int requiredTier;
        public string explanation;
        public string unlocks;
    }

    [Serializable]
    public sealed class S4RegionRouteDefinition
    {
        public string id;
        public string regionId;
        public string routeType;
        public string label;
        public string[] nodeSequence;
        public string riskLevel;
        // See S4RegionContentDefinition: authored route duration is seconds.
        public int expectedSeconds;
        public int expectedMinutes;
        public string rewardBand;
        public string retreatTrigger;
        public string exitNodeId;

        public int ExpectedSeconds => expectedSeconds > 0 ? expectedSeconds : expectedMinutes * 60;
    }

    public static class S4RegionContentValidator
    {
        private static readonly HashSet<string> ChestTiers = new HashSet<string>(StringComparer.Ordinal)
        {
            "iron", "copper", "silver", "gold"
        };

        private static readonly HashSet<string> SourceTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "salvage", "poi", "enemy", "chest", "environment"
        };

        private static readonly HashSet<string> RouteTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "safe", "high_value"
        };

        private static readonly HashSet<string> RiskLevels = new HashSet<string>(StringComparer.Ordinal)
        {
            "low", "medium", "high", "extreme"
        };

        private static readonly Dictionary<string, int> RewardRanks = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            { "low", 1 }, { "medium", 2 }, { "high", 3 }, { "very_high", 4 }
        };

        public static IReadOnlyList<string> Validate(S4RegionContentDatabase database)
        {
            var errors = new List<string>();
            if (database == null)
            {
                errors.Add("database.null");
                return errors;
            }

            if (database.schemaVersion != 1) errors.Add("database.schemaVersion");
            if (string.IsNullOrWhiteSpace(database.buildId)) errors.Add("database.buildId");
            if (!string.Equals(database.contractVersion, S4ContractVersion.InterfaceVersion, StringComparison.Ordinal))
                errors.Add("database.contractVersion");

            var regions = database.regions ?? Array.Empty<S4RegionContentDefinition>();
            var resources = database.resources ?? Array.Empty<S4ResourceSourceDefinition>();
            var gates = database.gates ?? Array.Empty<S4RegionGateDefinition>();
            var routes = database.routes ?? Array.Empty<S4RegionRouteDefinition>();

            ValidateRegions(regions, resources, gates, routes, errors);
            ValidateResources(resources, errors);
            ValidateGates(gates, regions, errors);
            ValidateRoutes(routes, regions, errors);
            ValidateCrossReferences(regions, resources, gates, routes, errors);
            return errors;
        }

        private static void ValidateRegions(
            S4RegionContentDefinition[] regions,
            S4ResourceSourceDefinition[] resources,
            S4RegionGateDefinition[] gates,
            S4RegionRouteDefinition[] routes,
            List<string> errors)
        {
            if (regions.Length != S4RegionIds.All.Count)
                errors.Add("regions.count");

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var requiredNodes = new Func<S4RegionContentDefinition, string[]>[]
            {
                region => new[] { region.entryNodeId, region.ordinaryNodeId, region.dangerNodeId,
                    region.highValueNodeId, region.exitNodeId }
            };

            foreach (var region in regions)
            {
                if (region == null)
                {
                    errors.Add("region.null");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(region.id) || !S4RegionIds.IsKnown(region.id))
                    errors.Add("region.id:" + (region.id ?? "<null>"));
                else if (!ids.Add(region.id))
                    errors.Add("region.id.duplicate:" + region.id);

                RequireText(region.displayName, "region.displayName:" + region.id, errors);
                RequireText(region.theme, "region.theme:" + region.id, errors);
                RequireText(region.entryDescription, "region.entry:" + region.id, errors);
                RequireText(region.returnReason, "region.returnReason:" + region.id, errors);
                RequireText(region.landmark, "region.landmark:" + region.id, errors);
                RequireText(region.stablePoiId, "region.poi:" + region.id, errors);
                RequireText(region.safeRouteId, "region.safeRoute:" + region.id, errors);
                RequireText(region.highValueRouteId, "region.highValueRoute:" + region.id, errors);
                RequireText(region.riskSummary, "region.risk:" + region.id, errors);
                RequireText(region.rewardSummary, "region.reward:" + region.id, errors);

                if (!S4PoiIds.IsKnown(region.stablePoiId))
                    errors.Add("region.poi.unknown:" + region.id);
                if (region.entryNodeId == region.exitNodeId || string.IsNullOrWhiteSpace(region.exitNodeId))
                    errors.Add("region.nodes.entryExit:" + region.id);
                foreach (var node in requiredNodes[0](region))
                    RequireText(node, "region.node:" + region.id, errors);

                ValidateStringArray(region.ordinaryResources, "region.ordinaryResources:" + region.id, errors);
                ValidateStringArray(region.scarceResources, "region.scarceResources:" + region.id, errors);
                ValidateStringArray(region.threats, "region.threats:" + region.id, errors);
                ValidateStringArray(region.enemies, "region.enemies:" + region.id, errors);
                ValidateStringArray(region.chestTiers, "region.chestTiers:" + region.id, errors);
                ValidateStringArray(region.gearGateIds, "region.gearGateIds:" + region.id, errors);

                if (region.ordinaryResources != null && region.scarceResources != null &&
                    region.ordinaryResources.Intersect(region.scarceResources, StringComparer.Ordinal).Any())
                    errors.Add("region.resources.overlap:" + region.id);
                if (region.threats == null || region.threats.Length == 0)
                    errors.Add("region.threats.empty:" + region.id);
                if (region.enemies == null || region.enemies.Length == 0)
                    errors.Add("region.enemies.empty:" + region.id);
                if (region.chestTiers == null || region.chestTiers.Length == 0 ||
                    region.chestTiers.Any(tier => !ChestTiers.Contains(tier)))
                    errors.Add("region.chestTiers.invalid:" + region.id);

                if (region.ExplorationSecondsMin <= 0 || region.ExplorationSecondsMax < region.ExplorationSecondsMin ||
                    region.explorationMinutesMin <= 0 || region.explorationMinutesMax < region.explorationMinutesMin)
                    errors.Add("region.exploration:" + region.id);
                if (region.safeRouteId == region.highValueRouteId)
                    errors.Add("region.routes.same:" + region.id);
            }

            foreach (var expected in S4RegionIds.All)
                if (!ids.Contains(expected)) errors.Add("region.missing:" + expected);
        }

        private static void ValidateResources(S4ResourceSourceDefinition[] resources, List<string> errors)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var resource in resources)
            {
                if (resource == null)
                {
                    errors.Add("resource.null");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(resource.id)) errors.Add("resource.id.empty");
                else if (!ids.Add(resource.id)) errors.Add("resource.id.duplicate:" + resource.id);
                RequireText(resource.displayName, "resource.displayName:" + resource.id, errors);
                RequireText(resource.introducedIn, "resource.introducedIn:" + resource.id, errors);
                RequireText(resource.repeatPolicy, "resource.repeatPolicy:" + resource.id, errors);
                if (!SourceTypes.Contains(resource.sourceType)) errors.Add("resource.sourceType:" + resource.id);
                if (resource.minPerRun <= 0 || resource.maxPerRun < resource.minPerRun)
                    errors.Add("resource.quantity:" + resource.id);
                if (resource.sourceRegionIds == null || resource.sourceRegionIds.Length == 0)
                    errors.Add("resource.regions:" + resource.id);
                if (resource.sourceRegionIds != null)
                    foreach (var regionId in resource.sourceRegionIds)
                        if (!S4RegionIds.IsKnown(regionId)) errors.Add("resource.region.unknown:" + resource.id);
                if (resource.sourcePoiIds != null)
                    foreach (var poiId in resource.sourcePoiIds)
                        if (!S4PoiIds.IsKnown(poiId)) errors.Add("resource.poi.unknown:" + resource.id);
            }
        }

        private static void ValidateGates(S4RegionGateDefinition[] gates,
            S4RegionContentDefinition[] regions, List<string> errors)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var gate in gates)
            {
                if (gate == null)
                {
                    errors.Add("gate.null");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(gate.id)) errors.Add("gate.id.empty");
                else if (!ids.Add(gate.id)) errors.Add("gate.id.duplicate:" + gate.id);
                if (!S4RegionIds.IsKnown(gate.regionId)) errors.Add("gate.region.unknown:" + gate.id);
                RequireText(gate.requirementKind, "gate.requirementKind:" + gate.id, errors);
                RequireText(gate.explanation, "gate.explanation:" + gate.id, errors);
                RequireText(gate.unlocks, "gate.unlocks:" + gate.id, errors);
                if (gate.requiredTier < 0 || gate.requiredTier > 4)
                    errors.Add("gate.tier:" + gate.id);
                if (!string.Equals(gate.requirementKind, "none", StringComparison.Ordinal) &&
                    (gate.requiredItemIds == null || gate.requiredItemIds.Length == 0))
                    errors.Add("gate.items.empty:" + gate.id);
            }
        }

        private static void ValidateRoutes(S4RegionRouteDefinition[] routes,
            S4RegionContentDefinition[] regions, List<string> errors)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var route in routes)
            {
                if (route == null)
                {
                    errors.Add("route.null");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(route.id)) errors.Add("route.id.empty");
                else if (!ids.Add(route.id)) errors.Add("route.id.duplicate:" + route.id);
                if (!S4RegionIds.IsKnown(route.regionId)) errors.Add("route.region.unknown:" + route.id);
                if (!RouteTypes.Contains(route.routeType)) errors.Add("route.type:" + route.id);
                RequireText(route.label, "route.label:" + route.id, errors);
                RequireText(route.riskLevel, "route.risk:" + route.id, errors);
                RequireText(route.rewardBand, "route.reward:" + route.id, errors);
                RequireText(route.retreatTrigger, "route.retreat:" + route.id, errors);
                if (!RiskLevels.Contains(route.riskLevel)) errors.Add("route.risk.invalid:" + route.id);
                if (!RewardRanks.ContainsKey(route.rewardBand)) errors.Add("route.reward.invalid:" + route.id);
                if (route.nodeSequence == null || route.nodeSequence.Length < 2)
                    errors.Add("route.nodes:" + route.id);
                var expectedMinutesSummary = (route.ExpectedSeconds + 59) / 60;
                if (route.ExpectedSeconds <= 0 || route.expectedMinutes <= 0 ||
                    route.expectedMinutes != expectedMinutesSummary) errors.Add("route.seconds:" + route.id);
                if (string.IsNullOrWhiteSpace(route.exitNodeId)) errors.Add("route.exit:" + route.id);
            }
        }

        private static void ValidateCrossReferences(
            S4RegionContentDefinition[] regions,
            S4ResourceSourceDefinition[] resources,
            S4RegionGateDefinition[] gates,
            S4RegionRouteDefinition[] routes,
            List<string> errors)
        {
            // Build indexes defensively. Duplicate IDs are reported by the dedicated validators;
            // cross-reference validation must still return diagnostics instead of throwing.
            var regionById = BuildIndex(regions);
            var resourceById = BuildIndex(resources);
            var gateById = BuildIndex(gates);
            var routeById = BuildIndex(routes);
            var nodes = new HashSet<string>(StringComparer.Ordinal);

            foreach (var region in regions.Where(x => x != null && regionById.ContainsKey(x.id)))
            {
                foreach (var resourceId in (region.ordinaryResources ?? Array.Empty<string>())
                    .Concat(region.scarceResources ?? Array.Empty<string>()))
                    if (!resourceById.ContainsKey(resourceId)) errors.Add("region.resource.unknown:" + region.id);
                foreach (var gateId in region.gearGateIds ?? Array.Empty<string>())
                    if (!gateById.TryGetValue(gateId, out var gate) || gate.regionId != region.id)
                        errors.Add("region.gate.unknown:" + region.id);
                if (!routeById.TryGetValue(region.safeRouteId ?? string.Empty, out var safe) || safe.regionId != region.id || safe.routeType != "safe")
                    errors.Add("region.safeRoute.invalid:" + region.id);
                if (!routeById.TryGetValue(region.highValueRouteId ?? string.Empty, out var high) || high.regionId != region.id || high.routeType != "high_value")
                    errors.Add("region.highRoute.invalid:" + region.id);
                if (safe != null && high != null)
                {
                    if (!RewardRanks.TryGetValue(safe.rewardBand, out var safeReward) ||
                        !RewardRanks.TryGetValue(high.rewardBand, out var highReward) || highReward <= safeReward)
                        errors.Add("region.highRoute.rewardNotHigher:" + region.id);
                    if (RiskRank(high.riskLevel) <= RiskRank(safe.riskLevel))
                        errors.Add("region.highRoute.riskNotHigher:" + region.id);
                }

                foreach (var node in new[] { region.entryNodeId, region.ordinaryNodeId, region.dangerNodeId,
                    region.highValueNodeId, region.exitNodeId }.Concat(region.encounterNodeIds ?? Array.Empty<string>()))
                    if (!string.IsNullOrWhiteSpace(node) && !nodes.Add(region.id + ":" + node))
                        errors.Add("region.node.duplicate:" + region.id + ":" + node);
            }

            foreach (var route in routes.Where(x => x != null && !string.IsNullOrWhiteSpace(x.id)))
            {
                if (!regionById.TryGetValue(route.regionId ?? string.Empty, out var region)) continue;
                var validNodes = new HashSet<string>(new[] { region.entryNodeId, region.ordinaryNodeId,
                    region.dangerNodeId, region.highValueNodeId, region.exitNodeId }
                    .Concat(region.encounterNodeIds ?? Array.Empty<string>()), StringComparer.Ordinal);
                foreach (var node in route.nodeSequence ?? Array.Empty<string>())
                    if (!validNodes.Contains(node)) errors.Add("route.node.unknown:" + route.id);
                if (!string.Equals(route.exitNodeId, region.exitNodeId, StringComparison.Ordinal))
                    errors.Add("route.exit.mismatch:" + route.id);
                if (route.ExpectedSeconds < region.ExplorationSecondsMin ||
                    route.ExpectedSeconds > region.ExplorationSecondsMax)
                    errors.Add("route.seconds.outsideRegion:" + route.id);
                if (route.expectedMinutes < region.explorationMinutesMin ||
                    route.expectedMinutes > region.explorationMinutesMax)
                    errors.Add("route.minutes.outsideRegion:" + route.id);
            }
        }

        private static Dictionary<string, T> BuildIndex<T>(IEnumerable<T> values) where T : class
        {
            var index = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var value in values ?? Enumerable.Empty<T>())
            {
                if (value == null) continue;
                var id = GetId(value);
                if (string.IsNullOrWhiteSpace(id) || index.ContainsKey(id)) continue;
                index.Add(id, value);
            }
            return index;
        }

        private static string GetId<T>(T value) where T : class
        {
            if (value is S4RegionContentDefinition region) return region.id;
            if (value is S4ResourceSourceDefinition resource) return resource.id;
            if (value is S4RegionGateDefinition gate) return gate.id;
            if (value is S4RegionRouteDefinition route) return route.id;
            return null;
        }
        private static int RiskRank(string value)
        {
            switch (value)
            {
                case "low": return 1;
                case "medium": return 2;
                case "high": return 3;
                case "extreme": return 4;
                default: return 0;
            }
        }

        private static void ValidateStringArray(IEnumerable<string> values, string key, List<string> errors)
        {
            if (values == null || !values.Any() || values.Any(string.IsNullOrWhiteSpace)) errors.Add(key);
        }

        private static void RequireText(string value, string key, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(value)) errors.Add(key);
        }
    }
}

