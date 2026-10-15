using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Aqua.S4
{
    public sealed class S4RegionLifecycle : IS4RegionLifecycle
    {
        private readonly Dictionary<string, S4RegionState> states =
            new Dictionary<string, S4RegionState>(StringComparer.Ordinal);
        private readonly IReadOnlyList<string> regionIds;
        private string activeRegionId;

        public S4RegionLifecycle()
        {
            var ids = S4RegionIds.All.ToArray();
            regionIds = Array.AsReadOnly(ids);
            foreach (var id in ids) states.Add(id, S4RegionState.Unloaded);
        }

        public string ActiveRegionId => activeRegionId;
        public IReadOnlyList<string> RegionIds => regionIds;

        public S4RegionState GetState(string regionId) =>
            states.TryGetValue(regionId ?? string.Empty, out var state) ? state : S4RegionState.Unloaded;

        public S4RegionTransition BeginLoad(string regionId)
        {
            if (!TryGet(regionId, out var current, out var invalid)) return invalid;
            if (current == S4RegionState.Unloaded)
            {
                states[regionId] = S4RegionState.Loading;
                return S4RegionTransition.Success(regionId, current, S4RegionState.Loading);
            }
            if (current == S4RegionState.Loading || current == S4RegionState.Loaded || current == S4RegionState.Dormant || current == S4RegionState.Active)
                return S4RegionTransition.Success(regionId, current, current);
            return S4RegionTransition.Failure(S4ErrorCodes.RegionTransitionRejected, regionId, current);
        }

        public S4RegionTransition CompleteLoad(string regionId)
        {
            if (!TryGet(regionId, out var current, out var invalid)) return invalid;
            if (current != S4RegionState.Loading && current != S4RegionState.Loaded)
                return S4RegionTransition.Failure(S4ErrorCodes.RegionTransitionRejected, regionId, current);
            states[regionId] = S4RegionState.Loaded;
            return S4RegionTransition.Success(regionId, current, S4RegionState.Loaded);
        }

        public S4RegionTransition Activate(string regionId)
        {
            if (!TryGet(regionId, out var current, out var invalid)) return invalid;
            if (current == S4RegionState.Active)
            {
                activeRegionId = regionId;
                return S4RegionTransition.Success(regionId, current, current);
            }
            if (current != S4RegionState.Loaded && current != S4RegionState.Dormant)
                return S4RegionTransition.Failure(S4ErrorCodes.RegionTransitionRejected, regionId, current);
            if (!string.IsNullOrWhiteSpace(activeRegionId) && activeRegionId != regionId)
                return S4RegionTransition.Failure(S4ErrorCodes.RegionTransitionRejected, regionId, current);
            states[regionId] = S4RegionState.Active;
            activeRegionId = regionId;
            return S4RegionTransition.Success(regionId, current, S4RegionState.Active);
        }

        public S4RegionTransition Hibernate(string regionId)
        {
            if (!TryGet(regionId, out var current, out var invalid)) return invalid;
            if (current == S4RegionState.Dormant)
                return S4RegionTransition.Success(regionId, current, current);
            if (current != S4RegionState.Active)
                return S4RegionTransition.Failure(S4ErrorCodes.RegionTransitionRejected, regionId, current);
            states[regionId] = S4RegionState.Dormant;
            if (activeRegionId == regionId) activeRegionId = null;
            return S4RegionTransition.Success(regionId, current, S4RegionState.Dormant);
        }

        public S4RegionTransition BeginUnload(string regionId)
        {
            if (!TryGet(regionId, out var current, out var invalid)) return invalid;
            if (current == S4RegionState.Unloaded)
                return S4RegionTransition.Success(regionId, current, current);
            if (current == S4RegionState.Active)
            {
                var hibernated = Hibernate(regionId);
                if (!hibernated.Succeeded) return hibernated;
                current = S4RegionState.Dormant;
            }
            if (current != S4RegionState.Loaded && current != S4RegionState.Dormant)
                return S4RegionTransition.Failure(S4ErrorCodes.RegionTransitionRejected, regionId, current);
            states[regionId] = S4RegionState.Unloading;
            return S4RegionTransition.Success(regionId, current, S4RegionState.Unloading);
        }

        public S4RegionTransition CompleteUnload(string regionId)
        {
            if (!TryGet(regionId, out var current, out var invalid)) return invalid;
            if (current != S4RegionState.Unloading && current != S4RegionState.Unloaded)
                return S4RegionTransition.Failure(S4ErrorCodes.RegionTransitionRejected, regionId, current);
            states[regionId] = S4RegionState.Unloaded;
            if (activeRegionId == regionId) activeRegionId = null;
            return S4RegionTransition.Success(regionId, current, S4RegionState.Unloaded);
        }

        private bool TryGet(string regionId, out S4RegionState state, out S4RegionTransition invalid)
        {
            if (states.TryGetValue(regionId ?? string.Empty, out state))
            {
                invalid = default;
                return true;
            }
            state = S4RegionState.Unloaded;
            invalid = S4RegionTransition.Failure(S4ErrorCodes.RegionUnknown,
                regionId, S4RegionState.Unloaded);
            return false;
        }
    }

    public sealed class S4DamageTarget : IS4DamageTarget
    {
        private readonly float maxHealth;
        private float health;
        private bool deathSettled;

        public S4DamageTarget(string targetId, float maxHealth)
        {
            if (string.IsNullOrWhiteSpace(targetId)) throw new ArgumentException(nameof(targetId));
            if (float.IsNaN(maxHealth) || float.IsInfinity(maxHealth) || maxHealth <= 0f)
                throw new ArgumentOutOfRangeException(nameof(maxHealth));
            TargetId = targetId;
            this.maxHealth = maxHealth;
            health = maxHealth;
        }

        public string TargetId { get; }
        public float Health => health;
        public float MaxHealth => maxHealth;
        public bool IsDead => deathSettled;
        public event Action<S4DeathEvent> Died;

        public S4DamageResult ApplyDamage(S4DamagePacket packet)
        {
            if (!packet.IsValid)
                return new S4DamageResult(false, S4ErrorCodes.DamageInvalid, TargetId,
                    health, health, false, deathSettled);
            if (!string.Equals(packet.TargetId, TargetId, StringComparison.Ordinal))
                return new S4DamageResult(false, S4ErrorCodes.DamageTargetUnknown, TargetId,
                    health, health, false, deathSettled);
            if (deathSettled)
                return new S4DamageResult(false, S4ErrorCodes.DamageAlreadySettled, TargetId,
                    health, health, false, true);

            var before = health;
            health = Math.Max(0f, health - packet.Amount);
            var killed = health <= 0f;
            if (!killed)
                return new S4DamageResult(true, S4ErrorCodes.Ok, TargetId,
                    before, health, false, false);

            deathSettled = true;
            Died?.Invoke(new S4DeathEvent(TargetId, packet.SourceId, packet.Type, before));
            return new S4DamageResult(true, S4ErrorCodes.Ok, TargetId,
                before, health, true, true);
        }

        public S4TargetSnapshot Capture() =>
            new S4TargetSnapshot(TargetId, health, maxHealth, IsDead, deathSettled);
    }

    public sealed class S4DropInstanceRegistry : IS4DropService
    {
        private readonly Dictionary<string, S4DropInstanceSnapshot> instances =
            new Dictionary<string, S4DropInstanceSnapshot>(StringComparer.Ordinal);

        public S4DropGenerationResult Generate(S4DropTable table, S4DropGenerationRequest request)
        {
            if (table == null || !request.IsValid ||
                !string.Equals(table.DropTableId, request.DropTableId, StringComparison.Ordinal))
                return new S4DropGenerationResult(false, S4ErrorCodes.DropRequestInvalid, null);
            var id = "drop:" + request.SourceId + ":" + request.EventId;
            if (instances.TryGetValue(id, out var existing))
                return new S4DropGenerationResult(false, S4ErrorCodes.DropAlreadyGenerated, existing);
            var instance = new S4DropInstanceSnapshot(id, request.SourceId, request.DropTableId,
                table.Entries);
            instances.Add(id, instance);
            return new S4DropGenerationResult(true, S4ErrorCodes.Ok, instance);
        }

        public bool Register(S4DropInstanceSnapshot instance, out string error)
        {
            error = null;
            if (instance == null || string.IsNullOrWhiteSpace(instance.InstanceId) ||
                string.IsNullOrWhiteSpace(instance.SourceId) || string.IsNullOrWhiteSpace(instance.DropTableId))
            {
                error = S4ErrorCodes.DropRequestInvalid;
                return false;
            }
            if (instances.ContainsKey(instance.InstanceId))
            {
                error = S4ErrorCodes.DropAlreadyGenerated;
                return false;
            }
            instances.Add(instance.InstanceId, instance);
            return true;
        }

        public S4PickupResult TryPickup(string instanceId, IS4InventoryPort inventory)
        {
            if (!instances.TryGetValue(instanceId ?? string.Empty, out var instance))
                return new S4PickupResult(false, S4ErrorCodes.DropUnknown, instanceId, null, null);
            if (inventory == null)
                return new S4PickupResult(false, S4ErrorCodes.PickupInventoryMissing,
                    instanceId, null, instance.Remaining);
            if (instance.IsConsumed)
                return new S4PickupResult(false, S4ErrorCodes.PickupConsumed,
                    instanceId, null, instance.Remaining);

            var granted = new List<S4DropEntry>();
            var remaining = new List<S4DropEntry>();
            foreach (var entry in instance.Remaining)
            {
                var accepted = TryAddMaximum(inventory, entry.ItemId, entry.Quantity);
                if (accepted == entry.Quantity)
                    granted.Add(entry);
                else
                {
                    if (accepted > 0) granted.Add(new S4DropEntry(entry.ItemId, accepted));
                    if (entry.Quantity - accepted > 0)
                        remaining.Add(new S4DropEntry(entry.ItemId, entry.Quantity - accepted));
                }
            }

            var updated = new S4DropInstanceSnapshot(instance.InstanceId, instance.SourceId,
                instance.DropTableId, remaining);
            instances[instance.InstanceId] = updated;
            var code = granted.Count == 0
                ? S4ErrorCodes.PickupNoSpace
                : remaining.Count == 0 ? S4ErrorCodes.Ok : S4ErrorCodes.PickupPartial;
            return new S4PickupResult(granted.Count > 0, code, instanceId, granted, remaining);
        }

        private static int TryAddMaximum(IS4InventoryPort inventory, string itemId, int quantity)
        {
            if (quantity <= 0) return 0;
            if (inventory.TryAdd(itemId, quantity, out _)) return quantity;
            var accepted = 0;
            var low = 0;
            var high = quantity;
            while (low < high)
            {
                var candidate = low + ((high - low + 1) / 2);
                var delta = candidate - accepted;
                if (delta > 0 && inventory.TryAdd(itemId, delta, out _))
                {
                    accepted = candidate;
                    low = candidate;
                }
                else
                    high = candidate - 1;
            }
            return accepted;
        }
    }

    public sealed class S4MapSaveMigration : IS4SaveMigration
    {
        public bool TryMigrate(S4MapSaveSnapshot source, out S4MapSaveSnapshot migrated, out string error)
        {
            migrated = null;
            if (source == null)
            {
                error = S4ErrorCodes.SaveMissing;
                return false;
            }
            if (source.FormatVersion != 0 && source.FormatVersion != S4ContractVersion.MapSaveVersion)
            {
                error = S4ErrorCodes.SaveVersionUnsupported;
                return false;
            }
            migrated = new S4MapSaveSnapshot(S4ContractVersion.MapSaveVersion,
                source.ActiveRegionId, source.PoiStates);
            error = null;
            return true;
        }
    }

    public sealed class S4MapDiscoveryState : IS4MapDiscovery
    {
        private readonly Dictionary<string, S4PoiStateSnapshot> known =
            new Dictionary<string, S4PoiStateSnapshot>(StringComparer.Ordinal);
        private readonly Dictionary<string, S4PoiStateSnapshot> unknown =
            new Dictionary<string, S4PoiStateSnapshot>(StringComparer.Ordinal);
        private readonly IReadOnlyList<string> poiIds;
        private string activeRegionId;

        public S4MapDiscoveryState()
        {
            var definitions = new[]
            {
                new S4PoiStateSnapshot(S4PoiIds.ShallowsSalvage, false, false, false, true),
                new S4PoiStateSnapshot(S4PoiIds.MangroveCamp, false, false, false, true),
                new S4PoiStateSnapshot(S4PoiIds.GarbageCurrentWreck, false, false, true, true),
                new S4PoiStateSnapshot(S4PoiIds.SkylineRuinsLandmark, false, false, true, true)
            };
            foreach (var state in definitions) known.Add(state.PoiId, state);
            poiIds = Array.AsReadOnly(known.Keys.ToArray());
        }

        public string ActiveRegionId => activeRegionId;
        public IReadOnlyList<string> PoiIds => poiIds;
        public IReadOnlyList<S4PoiStateSnapshot> UnknownPoiStates =>
            new ReadOnlyCollection<S4PoiStateSnapshot>(unknown.Values.ToArray());

        public S4PoiStateSnapshot GetState(string poiId)
        {
            if (known.TryGetValue(poiId ?? string.Empty, out var state)) return state;
            if (unknown.TryGetValue(poiId ?? string.Empty, out state)) return state;
            return null;
        }

        public S4PoiResult Discover(string poiId)
        {
            if (!known.TryGetValue(poiId ?? string.Empty, out var state))
                return new S4PoiResult(false, S4ErrorCodes.PoiUnknown, null);
            if (state.Discovered)
                return new S4PoiResult(false, S4ErrorCodes.PoiAlreadyDiscovered, state);
            state = new S4PoiStateSnapshot(state.PoiId, true, state.Marked, state.Dangerous, true);
            known[poiId] = state;
            return new S4PoiResult(true, S4ErrorCodes.Ok, state);
        }

        public S4PoiResult SetMarked(string poiId, bool marked)
        {
            if (!known.TryGetValue(poiId ?? string.Empty, out var state))
                return new S4PoiResult(false, S4ErrorCodes.PoiUnknown, null);
            if (marked && !state.Discovered)
                return new S4PoiResult(false, S4ErrorCodes.PoiStateInvalid, state);
            state = new S4PoiStateSnapshot(state.PoiId, state.Discovered, marked, state.Dangerous, true);
            known[poiId] = state;
            return new S4PoiResult(true, S4ErrorCodes.Ok, state);
        }

        public S4MapSaveSnapshot Capture() => new S4MapSaveSnapshot(
            S4ContractVersion.MapSaveVersion, activeRegionId, known.Values.Concat(unknown.Values));

        public bool TrySetActiveRegion(string regionId, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(regionId))
            {
                activeRegionId = null;
                return true;
            }
            if (!S4RegionIds.IsKnown(regionId))
            {
                error = S4ErrorCodes.RegionUnknown;
                return false;
            }
            activeRegionId = regionId;
            return true;
        }

        public S4MapRestoreResult Restore(S4MapSaveSnapshot snapshot)
        {
            var migration = new S4MapSaveMigration();
            if (!migration.TryMigrate(snapshot, out var migrated, out var error))
                return new S4MapRestoreResult(false, error, snapshot?.FormatVersion ?? -1, 0);

            if (!string.IsNullOrWhiteSpace(migrated.ActiveRegionId) &&
                !S4RegionIds.IsKnown(migrated.ActiveRegionId))
                return new S4MapRestoreResult(false, S4ErrorCodes.SaveRegionInvalid,
                    snapshot.FormatVersion, 0);
            var candidateKnown = new Dictionary<string, S4PoiStateSnapshot>(StringComparer.Ordinal);
            var candidateUnknown = new Dictionary<string, S4PoiStateSnapshot>(StringComparer.Ordinal);
            foreach (var state in migrated.PoiStates)
            {
                if (state == null || string.IsNullOrWhiteSpace(state.PoiId))
                    return new S4MapRestoreResult(false, S4ErrorCodes.PoiStateInvalid,
                        snapshot.FormatVersion, 0);
                if (candidateKnown.ContainsKey(state.PoiId) || candidateUnknown.ContainsKey(state.PoiId))
                    return new S4MapRestoreResult(false, S4ErrorCodes.SaveDuplicatePoi,
                        snapshot.FormatVersion, 0);
                if (known.ContainsKey(state.PoiId))
                    candidateKnown.Add(state.PoiId, new S4PoiStateSnapshot(state.PoiId,
                        state.Discovered, state.Marked, state.Dangerous, true));
                else
                    candidateUnknown.Add(state.PoiId, new S4PoiStateSnapshot(state.PoiId,
                        state.Discovered, state.Marked, state.Dangerous, false));
            }
            foreach (var state in known.Values)
                if (!candidateKnown.ContainsKey(state.PoiId))
                    candidateKnown.Add(state.PoiId, new S4PoiStateSnapshot(state.PoiId,
                        false, false, state.Dangerous, true));

            known.Clear();
            foreach (var pair in candidateKnown) known.Add(pair.Key, pair.Value);
            unknown.Clear();
            foreach (var pair in candidateUnknown) unknown.Add(pair.Key, pair.Value);
            activeRegionId = string.IsNullOrWhiteSpace(migrated.ActiveRegionId) ? null : migrated.ActiveRegionId;
            return new S4MapRestoreResult(true, S4ErrorCodes.Ok,
                snapshot.FormatVersion, S4ContractVersion.MapSaveVersion);
        }

        public S4MapRestoreResult ImportS2(S4LegacyS2AreaSnapshot legacy)
        {
            var discovered = 0;
            if (legacy.ShallowsDiscovered && !known[S4PoiIds.ShallowsSalvage].Discovered)
            {
                Discover(S4PoiIds.ShallowsSalvage);
                discovered++;
            }
            if (legacy.PoiDiscovered && !known[S4PoiIds.GarbageCurrentWreck].Discovered)
            {
                Discover(S4PoiIds.GarbageCurrentWreck);
                discovered++;
            }
            return new S4MapRestoreResult(true, discovered == 0 ? S4ErrorCodes.PoiAlreadyDiscovered : S4ErrorCodes.Ok,
                0, S4ContractVersion.MapSaveVersion);
        }
    }

    public readonly struct S4LegacyS2AreaSnapshot
    {
        public readonly bool ShallowsDiscovered;
        public readonly bool PoiDiscovered;

        public S4LegacyS2AreaSnapshot(bool shallowsDiscovered, bool poiDiscovered)
        {
            ShallowsDiscovered = shallowsDiscovered;
            PoiDiscovered = poiDiscovered;
        }
    }
}


