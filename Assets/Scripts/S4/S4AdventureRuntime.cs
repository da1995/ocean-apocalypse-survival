using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Aqua.S4
{
    [Serializable]
    public sealed class S4LootDatabase
    {
        public int schemaVersion = 1;
        public string buildId;
        public S4ChestDefinition[] chests = Array.Empty<S4ChestDefinition>();
    }

    [Serializable]
    public sealed class S4ChestDefinition
    {
        public string id;
        public string regionId;
        public string nodeId;
        public string tier;
        public string dropTableId;
        public string repeatPolicy;
        public double refreshDays;
        public int maxRefreshes;
        public S4LootEntryDefinition[] rewards = Array.Empty<S4LootEntryDefinition>();
    }

    [Serializable]
    public sealed class S4LootEntryDefinition
    {
        public string itemId;
        public int quantity;
    }

    [Serializable]
    public sealed class S4ChestProgress
    {
        public string chestId;
        public bool generated;
        public bool opened;
        public int refreshCount;
        public double lastOpenedAt;
        public S4LootEntryDefinition[] remaining = Array.Empty<S4LootEntryDefinition>();
    }

    [Serializable]
    public sealed class S4RegionProgress
    {
        public string regionId;
        public bool discovered;
        public bool eliteDefeated;
        public bool bossDefeated;
        public float bossHealth;
        public int bossPhase;
        public float bossRetreatWindowRemaining;
        public double explorationSeconds;
        public S4ChestProgress[] chests = Array.Empty<S4ChestProgress>();
        public S4ResourceNodeProgress[] resourceNodes = Array.Empty<S4ResourceNodeProgress>();
    }

    [Serializable]
    public sealed class S4ResourceNodeDatabase
    {
        public int schemaVersion = 1;
        public string buildId;
        public S4ResourceNodeDefinition[] nodes = Array.Empty<S4ResourceNodeDefinition>();
    }

    [Serializable]
    public sealed class S4ResourceNodeDefinition
    {
        public string id;
        public string regionId;
        public string routeId;
        public string poiId;
        public Vector2 offset;
        public string label;
        public S4LootEntryDefinition[] rewards = Array.Empty<S4LootEntryDefinition>();
    }

    [Serializable]
    public sealed class S4ResourceNodeProgress
    {
        public string nodeId;
        public bool generated;
        public bool depleted;
        public S4LootEntryDefinition[] remaining = Array.Empty<S4LootEntryDefinition>();
    }

    [Serializable]
    public sealed class S4HazardDatabase
    {
        public int schemaVersion = 1;
        public string buildId;
        public S4HazardDefinition[] hazards = Array.Empty<S4HazardDefinition>();
    }

    [Serializable]
    public sealed class S4HazardDefinition
    {
        public string id;
        public string regionId;
        public string nodeId;
        public string warning;
        public string retreatHint;
        public float radius = 1.4f;
        public float warningSeconds = 2f;
        public float damageInterval = 4f;
        public float damage = 3f;
        public string counterItemId;
        public float protectedDamageMultiplier = 0.5f;
        public bool movementDisruption;
    }

    public static class S4AdventureContentValidator
    {
        private static readonly HashSet<string> tiers = new HashSet<string>(StringComparer.Ordinal)
            { "iron", "copper", "silver", "gold" };

        public static IReadOnlyList<string> ValidateLoot(S4LootDatabase database)
        {
            var errors = new List<string>();
            if (database == null) return new[] { "loot.null" };
            if (database.schemaVersion != 1 || string.IsNullOrWhiteSpace(database.buildId)) errors.Add("loot.identity");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var chest in database.chests ?? Array.Empty<S4ChestDefinition>())
            {
                if (chest == null) { errors.Add("chest.null"); continue; }
                if (string.IsNullOrWhiteSpace(chest.id) || !ids.Add(chest.id)) errors.Add("chest.id:" + chest.id);
                if (!S4RegionIds.IsKnown(chest.regionId)) errors.Add("chest.region:" + chest.id);
                if (!tiers.Contains(chest.tier)) errors.Add("chest.tier:" + chest.id);
                if (string.IsNullOrWhiteSpace(chest.nodeId) || string.IsNullOrWhiteSpace(chest.dropTableId)) errors.Add("chest.route:" + chest.id);
                if (chest.repeatPolicy != "once_per_save" && chest.repeatPolicy != "limited_refresh") errors.Add("chest.repeat:" + chest.id);
                if (chest.refreshDays < 0 || chest.maxRefreshes < 0 ||
                    (chest.repeatPolicy == "limited_refresh" && (chest.refreshDays <= 0 || chest.maxRefreshes == 0))) errors.Add("chest.refresh:" + chest.id);
                var rewards = chest.rewards ?? Array.Empty<S4LootEntryDefinition>();
                if (rewards.Length == 0 || rewards.Any(x => x == null || string.IsNullOrWhiteSpace(x.itemId) || x.quantity <= 0) ||
                    rewards.Select(x => x.itemId).Distinct(StringComparer.Ordinal).Count() != rewards.Length) errors.Add("chest.rewards:" + chest.id);
            }
            foreach (var region in S4RegionIds.All)
                if (!(database.chests ?? Array.Empty<S4ChestDefinition>()).Any(x => x != null && x.regionId == region)) errors.Add("chest.region.missing:" + region);
            return errors;
        }

        public static IReadOnlyList<string> ValidateHazards(S4HazardDatabase database)
        {
            var errors = new List<string>();
            if (database == null) return new[] { "hazard.null" };
            if (database.schemaVersion != 1 || string.IsNullOrWhiteSpace(database.buildId)) errors.Add("hazard.identity");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var hazard in database.hazards ?? Array.Empty<S4HazardDefinition>())
            {
                if (hazard == null) { errors.Add("hazard.entry.null"); continue; }
                if (string.IsNullOrWhiteSpace(hazard.id) || !ids.Add(hazard.id)) errors.Add("hazard.id:" + hazard.id);
                if (!S4RegionIds.IsKnown(hazard.regionId) || string.IsNullOrWhiteSpace(hazard.nodeId)) errors.Add("hazard.route:" + hazard.id);
                if (string.IsNullOrWhiteSpace(hazard.warning) || string.IsNullOrWhiteSpace(hazard.retreatHint)) errors.Add("hazard.warning:" + hazard.id);
                if (!FinitePositive(hazard.radius) || !FinitePositive(hazard.warningSeconds) ||
                    !FinitePositive(hazard.damageInterval) || !FinitePositive(hazard.damage) ||
                    !FinitePositive(hazard.protectedDamageMultiplier) || hazard.protectedDamageMultiplier > 1f) errors.Add("hazard.timing:" + hazard.id);
            }
            foreach (var region in S4RegionIds.All)
                if (!(database.hazards ?? Array.Empty<S4HazardDefinition>()).Any(x => x != null && x.regionId == region)) errors.Add("hazard.region.missing:" + region);
            return errors;
        }

        public static IReadOnlyList<string> ValidateResourceNodes(S4ResourceNodeDatabase database)
        {
            var errors = new List<string>();
            if (database == null) return new[] { "resource_nodes.null" };
            if (database.schemaVersion != 1 || string.IsNullOrWhiteSpace(database.buildId)) errors.Add("resource_nodes.identity");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in database.nodes ?? Array.Empty<S4ResourceNodeDefinition>())
            {
                if (node == null) { errors.Add("resource_node.null"); continue; }
                if (string.IsNullOrWhiteSpace(node.id) || !ids.Add(node.id)) errors.Add("resource_node.id:" + node.id);
                if (!S4RegionIds.IsKnown(node.regionId) || string.IsNullOrWhiteSpace(node.routeId) ||
                    string.IsNullOrWhiteSpace(node.poiId) || string.IsNullOrWhiteSpace(node.label))
                    errors.Add("resource_node.route:" + node.id);
                if (float.IsNaN(node.offset.x) || float.IsInfinity(node.offset.x) || float.IsNaN(node.offset.y) || float.IsInfinity(node.offset.y))
                    errors.Add("resource_node.position:" + node.id);
                var rewards = node.rewards ?? Array.Empty<S4LootEntryDefinition>();
                if (rewards.Length == 0 || rewards.Any(x => x == null || string.IsNullOrWhiteSpace(x.itemId) || x.quantity <= 0) ||
                    rewards.Select(x => x.itemId).Distinct(StringComparer.Ordinal).Count() != rewards.Length)
                    errors.Add("resource_node.rewards:" + node.id);
            }
            foreach (var region in S4RegionIds.All)
                if (!(database.nodes ?? Array.Empty<S4ResourceNodeDefinition>()).Any(x => x != null && x.regionId == region))
                    errors.Add("resource_node.region.missing:" + region);
            return errors;
        }

        /// <summary>Validates resource-point links against the authoritative region and route table.</summary>
        public static IReadOnlyList<string> ValidateResourceNodes(S4ResourceNodeDatabase database, S4RegionContentDatabase content)
        {
            var errors = ValidateResourceNodes(database).ToList();
            if (content == null)
            {
                errors.Add("resource_node.content.null");
                return errors;
            }

            var regions = (content.regions ?? Array.Empty<S4RegionContentDefinition>())
                .Where(x => x != null && !string.IsNullOrWhiteSpace(x.id))
                .GroupBy(x => x.id, StringComparer.Ordinal)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal);
            var routes = (content.routes ?? Array.Empty<S4RegionRouteDefinition>())
                .Where(x => x != null && !string.IsNullOrWhiteSpace(x.id))
                .GroupBy(x => x.id, StringComparer.Ordinal)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal);

            foreach (var node in database?.nodes ?? Array.Empty<S4ResourceNodeDefinition>())
            {
                if (node == null) continue;
                if (!regions.TryGetValue(node.regionId ?? string.Empty, out var region))
                {
                    errors.Add("resource_node.region.unknown:" + node.id);
                    continue;
                }
                if (!routes.TryGetValue(node.routeId ?? string.Empty, out var route) ||
                    !string.Equals(route.regionId, node.regionId, StringComparison.Ordinal))
                    errors.Add("resource_node.route.mismatch:" + node.id);
                if (!string.Equals(node.poiId, region.stablePoiId, StringComparison.Ordinal))
                    errors.Add("resource_node.poi.mismatch:" + node.id);
            }
            return errors;
        }

        private static bool FinitePositive(float value) => value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>Configuration-backed chest flow. A consumed/opened chest cannot mint another drop until an explicit, persisted refresh.</summary>
    public sealed class S4ChestSystem
    {
        private readonly Dictionary<string, S4ChestDefinition> definitions;
        private readonly Dictionary<string, S4ChestProgress> progress = new Dictionary<string, S4ChestProgress>(StringComparer.Ordinal);
        private readonly S4DropInstanceRegistry drops = new S4DropInstanceRegistry();
        private readonly double gameDaySeconds;

        public S4ChestSystem(S4LootDatabase database, double gameDaySeconds = 1440d)
        {
            if (double.IsNaN(gameDaySeconds) || double.IsInfinity(gameDaySeconds) || gameDaySeconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(gameDaySeconds));
            this.gameDaySeconds = gameDaySeconds;
            var errors = S4AdventureContentValidator.ValidateLoot(database);
            if (errors.Count != 0) throw new ArgumentException(string.Join(",", errors), nameof(database));
            definitions = database.chests.ToDictionary(x => x.id, StringComparer.Ordinal);
            foreach (var definition in database.chests)
                progress.Add(definition.id, new S4ChestProgress { chestId = definition.id });
        }

        public S4ChestSystem(S4LootDatabase database, IEnumerable<S4ChestProgress> saved, double gameDaySeconds = 1440d) : this(database, gameDaySeconds)
        {
            var candidate = new Dictionary<string, S4ChestProgress>(StringComparer.Ordinal);
            foreach (var state in saved ?? Enumerable.Empty<S4ChestProgress>())
            {
                if (state == null || !definitions.ContainsKey(state.chestId) || candidate.ContainsKey(state.chestId) ||
                    state.refreshCount < 0 || state.refreshCount > definitions[state.chestId].maxRefreshes ||
                    double.IsNaN(state.lastOpenedAt) || double.IsInfinity(state.lastOpenedAt) || state.lastOpenedAt < 0)
                    throw new ArgumentException("S4_SAVE_CHEST_INVALID", nameof(saved));
                var copy = Clone(state);
                foreach (var item in copy.remaining)
                    if (item == null || string.IsNullOrWhiteSpace(item.itemId) || item.quantity <= 0)
                        throw new ArgumentException("S4_SAVE_CHEST_LOOT_INVALID", nameof(saved));
                if (copy.generated)
                {
                    var entries = copy.remaining.Select(x => new S4DropEntry(x.itemId, x.quantity)).ToArray();
                    var eventId = "open_" + (copy.refreshCount + 1);
                    var source = definitions[state.chestId];
                    var snapshot = new S4DropInstanceSnapshot("drop:" + source.id + ":" + eventId,
                        source.id, source.dropTableId, entries);
                    if (!drops.Register(snapshot, out var error)) throw new ArgumentException(error, nameof(saved));
                }
                candidate.Add(state.chestId, copy);
            }
            foreach (var pair in candidate) progress[pair.Key] = pair.Value;
        }

        public IReadOnlyList<S4ChestDefinition> Definitions => definitions.Values.ToArray();
        public S4ChestProgress GetProgress(string chestId) => progress.TryGetValue(chestId ?? string.Empty, out var state) ? Clone(state) : null;

        public S4PickupResult TryOpen(string chestId, double gameSeconds, IS4InventoryPort inventory)
        {
            if (!definitions.TryGetValue(chestId ?? string.Empty, out var definition))
                return new S4PickupResult(false, S4ErrorCodes.DropUnknown, chestId, null, null);
            if (double.IsNaN(gameSeconds) || double.IsInfinity(gameSeconds) || gameSeconds < 0)
                return new S4PickupResult(false, S4ErrorCodes.DropRequestInvalid, chestId, null, null);
            var state = progress[definition.id];
            if (state.generated && state.opened)
            {
                // A consumed chest only mints again through an explicit, bounded
                // refresh; refreshCount counts re-generations, never the first open.
                if (definition.repeatPolicy != "limited_refresh" || state.refreshCount >= definition.maxRefreshes ||
                    gameSeconds - state.lastOpenedAt < definition.refreshDays * gameDaySeconds)
                    return new S4PickupResult(false, S4ErrorCodes.PickupConsumed, definition.id, null, Array.Empty<S4DropEntry>());
                state.generated = false; state.opened = false; state.remaining = Array.Empty<S4LootEntryDefinition>();
                state.refreshCount++;
            }
            var eventId = "open_" + (state.refreshCount + 1);
            if (!state.generated)
            {
                var table = new S4DropTable(definition.dropTableId,
                    definition.rewards.Select(x => new S4DropEntry(x.itemId, x.quantity)));
                var generated = drops.Generate(table, new S4DropGenerationRequest(definition.id, definition.dropTableId, eventId));
                if (!generated.Succeeded) return new S4PickupResult(false, generated.Code, definition.id, null, null);
                state.generated = true;
                state.lastOpenedAt = gameSeconds;
            }
            var result = drops.TryPickup("drop:" + definition.id + ":" + eventId, inventory);
            state.remaining = result.Remaining.Select(x => new S4LootEntryDefinition { itemId = x.ItemId, quantity = x.Quantity }).ToArray();
            state.opened = result.FullyConsumed;
            if (state.opened) state.lastOpenedAt = gameSeconds;
            return result;
        }

        public S4ChestProgress[] Capture() => progress.Values.OrderBy(x => x.chestId, StringComparer.Ordinal).Select(Clone).ToArray();

        private static S4ChestProgress Clone(S4ChestProgress source) => new S4ChestProgress
        {
            chestId = source.chestId, generated = source.generated, opened = source.opened,
            refreshCount = source.refreshCount, lastOpenedAt = source.lastOpenedAt,
            remaining = (source.remaining ?? Array.Empty<S4LootEntryDefinition>()).Where(x => x != null)
                .Select(x => new S4LootEntryDefinition { itemId = x.itemId, quantity = x.quantity }).ToArray()
        };
    }

    /// <summary>Fixed, finite harvest points. Partial pickups persist their remainder; a depleted point never respawns.</summary>
    public sealed class S4ResourceNodeSystem
    {
        private readonly Dictionary<string, S4ResourceNodeDefinition> definitions;
        private readonly Dictionary<string, S4ResourceNodeProgress> progress = new Dictionary<string, S4ResourceNodeProgress>(StringComparer.Ordinal);
        private readonly S4DropInstanceRegistry drops = new S4DropInstanceRegistry();

        public S4ResourceNodeSystem(S4ResourceNodeDatabase database) : this(database, null) { }

        public S4ResourceNodeSystem(S4ResourceNodeDatabase database, IEnumerable<S4ResourceNodeProgress> saved)
        {
            var errors = S4AdventureContentValidator.ValidateResourceNodes(database);
            if (errors.Count != 0) throw new ArgumentException(string.Join(",", errors), nameof(database));
            definitions = database.nodes.ToDictionary(x => x.id, StringComparer.Ordinal);
            foreach (var definition in database.nodes)
                progress.Add(definition.id, new S4ResourceNodeProgress { nodeId = definition.id });
            var candidate = new Dictionary<string, S4ResourceNodeProgress>(StringComparer.Ordinal);
            foreach (var state in saved ?? Enumerable.Empty<S4ResourceNodeProgress>())
            {
                if (state == null || !definitions.ContainsKey(state.nodeId) || candidate.ContainsKey(state.nodeId))
                    throw new ArgumentException("S4_SAVE_RESOURCE_NODE_INVALID", nameof(saved));
                var copy = Clone(state);
                foreach (var item in copy.remaining)
                    if (item == null || string.IsNullOrWhiteSpace(item.itemId) || item.quantity <= 0)
                        throw new ArgumentException("S4_SAVE_RESOURCE_LOOT_INVALID", nameof(saved));
                if (copy.generated && !copy.depleted)
                {
                    var definition = definitions[state.nodeId];
                    var remaining = copy.remaining.Select(x => new S4DropEntry(x.itemId, x.quantity)).ToArray();
                    if (remaining.Length == 0) throw new ArgumentException("S4_SAVE_RESOURCE_NODE_REMAINDER_MISSING", nameof(saved));
                    if (!drops.Register(new S4DropInstanceSnapshot("drop:" + state.nodeId + ":gather_1",
                        state.nodeId, "s4.resources." + state.nodeId, remaining), out var error))
                        throw new ArgumentException(error, nameof(saved));
                }
                candidate.Add(state.nodeId, copy);
            }
            foreach (var pair in candidate) progress[pair.Key] = pair.Value;
        }

        public IReadOnlyList<S4ResourceNodeDefinition> Definitions => definitions.Values.ToArray();
        public S4ResourceNodeProgress GetProgress(string nodeId) => progress.TryGetValue(nodeId ?? string.Empty, out var state) ? Clone(state) : null;

        public S4PickupResult TryGather(string nodeId, IS4InventoryPort inventory)
        {
            if (!definitions.TryGetValue(nodeId ?? string.Empty, out var definition))
                return new S4PickupResult(false, S4ErrorCodes.DropUnknown, nodeId, null, null);
            var state = progress[definition.id];
            if (state.generated && state.depleted)
                return new S4PickupResult(false, S4ErrorCodes.PickupConsumed, definition.id, null, Array.Empty<S4DropEntry>());
            if (!state.generated)
            {
                var tableId = "s4.resources." + definition.id;
                var table = new S4DropTable(tableId, definition.rewards.Select(x => new S4DropEntry(x.itemId, x.quantity)));
                var generated = drops.Generate(table, new S4DropGenerationRequest(definition.id, tableId, "gather_1"));
                if (!generated.Succeeded) return new S4PickupResult(false, generated.Code, definition.id, null, null);
                state.generated = true;
                state.remaining = definition.rewards.Select(x => new S4LootEntryDefinition { itemId = x.itemId, quantity = x.quantity }).ToArray();
            }
            var result = drops.TryPickup("drop:" + definition.id + ":gather_1", inventory);
            state.remaining = result.Remaining.Select(x => new S4LootEntryDefinition { itemId = x.ItemId, quantity = x.Quantity }).ToArray();
            state.depleted = result.FullyConsumed;
            return result;
        }

        public S4ResourceNodeProgress[] Capture() => progress.Values.OrderBy(x => x.nodeId, StringComparer.Ordinal).Select(Clone).ToArray();

        private static S4ResourceNodeProgress Clone(S4ResourceNodeProgress source) => new S4ResourceNodeProgress
        {
            nodeId = source.nodeId, generated = source.generated, depleted = source.depleted,
            remaining = (source.remaining ?? Array.Empty<S4LootEntryDefinition>()).Where(x => x != null)
                .Select(x => new S4LootEntryDefinition { itemId = x.itemId, quantity = x.quantity }).ToArray()
        };
    }

    /// <summary>Finite-phase boss state. The encounter is readable, has an explicit retreat window, and cannot reopen a settled reward.</summary>
    public sealed class S4BossEncounterState
    {
        private const float RetreatWindowSeconds = 12f;
        public int Phase { get; private set; } = 1;
        public bool RetreatWindowOpen { get; private set; }
        public bool Defeated { get; private set; }
        public float RetreatSecondsRemaining { get; private set; }
        public bool RewardSettled { get; private set; }

        public void Restore(int phase, float retreatRemaining, bool defeated, bool rewardSettled)
        {
            if (phase < 1 || phase > 2 || !Finite(retreatRemaining) || retreatRemaining < 0f || retreatRemaining > RetreatWindowSeconds)
                throw new ArgumentOutOfRangeException(nameof(phase));
            Phase = phase; RetreatSecondsRemaining = retreatRemaining;
            RetreatWindowOpen = retreatRemaining > 0f;
            Defeated = defeated; RewardSettled = rewardSettled || defeated;
        }

        public void Advance(float health, float maxHealth, float seconds)
        {
            if (Defeated || !Finite(health) || !Finite(maxHealth) || maxHealth <= 0f || !Finite(seconds) || seconds < 0f) return;
            if (health <= 0f) { Defeated = true; RetreatWindowOpen = false; RetreatSecondsRemaining = 0f; return; }
            if (Phase == 1 && health <= maxHealth * 0.5f)
            {
                Phase = 2; RetreatWindowOpen = true; RetreatSecondsRemaining = RetreatWindowSeconds;
            }
            else if (RetreatWindowOpen)
            {
                RetreatSecondsRemaining = Math.Max(0f, RetreatSecondsRemaining - seconds);
                RetreatWindowOpen = RetreatSecondsRemaining > 0f;
            }
        }

        public bool TrySettleReward()
        {
            if (!Defeated || RewardSettled) return false;
            RewardSettled = true; return true;
        }

        public bool TryUseEnvironment()
        {
            if (Defeated || !RetreatWindowOpen) return false;
            RetreatSecondsRemaining = Math.Min(30f, RetreatSecondsRemaining + 4f);
            return true;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
