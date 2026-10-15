using System;
using System.Collections.Generic;
using System.Linq;

namespace Aqua.S4
{
    public static class S4ContractVersion
    {
        public const string InterfaceVersion = "S4-IF-1.0";
        public const int MapSaveVersion = 1;
    }

    public static class S4ErrorCodes
    {
        public const string Ok = "OK";
        public const string InvalidId = "S4_ID_INVALID";
        public const string RegionUnknown = "S4_REGION_UNKNOWN";
        public const string RegionTransitionRejected = "S4_REGION_TRANSITION_REJECTED";
        public const string RegionAlreadyInState = "S4_REGION_ALREADY_IN_STATE";
        public const string DamageInvalid = "S4_DAMAGE_INVALID";
        public const string DamageTargetUnknown = "S4_DAMAGE_TARGET_UNKNOWN";
        public const string DamageTargetDead = "S4_DAMAGE_TARGET_DEAD";
        public const string DamageAlreadySettled = "S4_DAMAGE_ALREADY_SETTLED";
        public const string DropRequestInvalid = "S4_DROP_REQUEST_INVALID";
        public const string DropTableUnknown = "S4_DROP_TABLE_UNKNOWN";
        public const string DropAlreadyGenerated = "S4_DROP_ALREADY_GENERATED";
        public const string DropUnknown = "S4_DROP_UNKNOWN";
        public const string PickupInventoryMissing = "S4_PICKUP_INVENTORY_MISSING";
        public const string PickupNoSpace = "S4_PICKUP_NO_SPACE";
        public const string PickupPartial = "S4_PICKUP_PARTIAL";
        public const string PickupConsumed = "S4_PICKUP_CONSUMED";
        public const string PoiUnknown = "S4_POI_UNKNOWN";
        public const string PoiAlreadyDiscovered = "S4_POI_ALREADY_DISCOVERED";
        public const string PoiStateInvalid = "S4_POI_STATE_INVALID";
        public const string SaveMissing = "S4_SAVE_MISSING";
        public const string SaveVersionUnsupported = "S4_SAVE_VERSION_UNSUPPORTED";
        public const string SaveDuplicatePoi = "S4_SAVE_DUPLICATE_POI";
        public const string SaveRegionInvalid = "S4_SAVE_REGION_INVALID";
    }

    public static class S4RegionIds
    {
        public const string Shallows = "shallows";
        public const string Mangrove = "mangrove";
        public const string GarbageCurrent = "garbage_current";
        public const string SkylineRuins = "skyline_ruins";

        private static readonly string[] StableValues =
        {
            Shallows, Mangrove, GarbageCurrent, SkylineRuins
        };

        public static IReadOnlyList<string> All => Array.AsReadOnly(StableValues);

        public static bool IsKnown(string id) => !string.IsNullOrWhiteSpace(id) &&
            StableValues.Contains(id, StringComparer.Ordinal);
    }

    public enum S4RegionState
    {
        Unloaded = 0,
        Loading = 1,
        Loaded = 2,
        Active = 3,
        Dormant = 4,
        Unloading = 5
    }

    public readonly struct S4RegionTransition
    {
        public readonly bool Succeeded;
        public readonly string Code;
        public readonly string RegionId;
        public readonly S4RegionState From;
        public readonly S4RegionState To;

        public S4RegionTransition(bool succeeded, string code, string regionId,
            S4RegionState from, S4RegionState to)
        {
            Succeeded = succeeded;
            Code = code;
            RegionId = regionId;
            From = from;
            To = to;
        }

        public static S4RegionTransition Success(string id, S4RegionState from, S4RegionState to) =>
            new S4RegionTransition(true, S4ErrorCodes.Ok, id, from, to);

        public static S4RegionTransition Failure(string code, string id, S4RegionState from) =>
            new S4RegionTransition(false, code, id, from, from);
    }

    public enum S4DamageType
    {
        Unknown = 0,
        Melee = 1,
        Projectile = 2,
        Collision = 3,
        Environment = 4,
        Status = 5
    }

    public readonly struct S4DamagePacket
    {
        public readonly string SourceId;
        public readonly string TargetId;
        public readonly S4DamageType Type;
        public readonly float Amount;

        public S4DamagePacket(string sourceId, string targetId, S4DamageType type, float amount)
        {
            SourceId = sourceId;
            TargetId = targetId;
            Type = type;
            Amount = amount;
        }

        public bool IsValid => !string.IsNullOrWhiteSpace(SourceId) &&
            !string.IsNullOrWhiteSpace(TargetId) && Type != S4DamageType.Unknown &&
            !float.IsNaN(Amount) && !float.IsInfinity(Amount) && Amount > 0f;

        public static bool TryCreate(string sourceId, string targetId, S4DamageType type,
            float amount, out S4DamagePacket packet, out string error)
        {
            packet = new S4DamagePacket(sourceId, targetId, type, amount);
            if (!packet.IsValid)
            {
                error = S4ErrorCodes.DamageInvalid;
                return false;
            }

            error = null;
            return true;
        }
    }

    public readonly struct S4TargetSnapshot
    {
        public readonly string TargetId;
        public readonly float Health;
        public readonly float MaxHealth;
        public readonly bool IsDead;
        public readonly bool DeathSettled;

        public S4TargetSnapshot(string targetId, float health, float maxHealth,
            bool isDead, bool deathSettled)
        {
            TargetId = targetId;
            Health = health;
            MaxHealth = maxHealth;
            IsDead = isDead;
            DeathSettled = deathSettled;
        }
    }

    public readonly struct S4DamageResult
    {
        public readonly bool Succeeded;
        public readonly string Code;
        public readonly string TargetId;
        public readonly float HealthBefore;
        public readonly float HealthAfter;
        public readonly bool Killed;
        public readonly bool DeathAlreadySettled;

        public S4DamageResult(bool succeeded, string code, string targetId,
            float healthBefore, float healthAfter, bool killed, bool deathAlreadySettled)
        {
            Succeeded = succeeded;
            Code = code;
            TargetId = targetId;
            HealthBefore = healthBefore;
            HealthAfter = healthAfter;
            Killed = killed;
            DeathAlreadySettled = deathAlreadySettled;
        }
    }

    public readonly struct S4DeathEvent
    {
        public readonly string TargetId;
        public readonly string SourceId;
        public readonly S4DamageType DamageType;
        public readonly float HealthBefore;

        public S4DeathEvent(string targetId, string sourceId, S4DamageType damageType, float healthBefore)
        {
            TargetId = targetId;
            SourceId = sourceId;
            DamageType = damageType;
            HealthBefore = healthBefore;
        }
    }

    public readonly struct S4DropEntry
    {
        public readonly string ItemId;
        public readonly int Quantity;

        public S4DropEntry(string itemId, int quantity)
        {
            ItemId = itemId;
            Quantity = quantity;
        }

        public bool IsValid => !string.IsNullOrWhiteSpace(ItemId) && Quantity > 0;
    }

    public sealed class S4DropTable
    {
        private readonly IReadOnlyList<S4DropEntry> entries;

        public string DropTableId { get; }
        public IReadOnlyList<S4DropEntry> Entries => entries;

        public S4DropTable(string dropTableId, IEnumerable<S4DropEntry> entries)
        {
            if (string.IsNullOrWhiteSpace(dropTableId)) throw new ArgumentException(nameof(dropTableId));
            var copy = (entries ?? throw new ArgumentNullException(nameof(entries))).ToArray();
            if (copy.Length == 0 || copy.Any(entry => !entry.IsValid) ||
                copy.Select(entry => entry.ItemId).Distinct(StringComparer.Ordinal).Count() != copy.Length)
                throw new ArgumentException("Drop table entries must be non-empty, positive, and unique.", nameof(entries));
            DropTableId = dropTableId;
            this.entries = Array.AsReadOnly(copy);
        }
    }

    public readonly struct S4DropGenerationRequest
    {
        public readonly string SourceId;
        public readonly string DropTableId;
        public readonly string EventId;

        public S4DropGenerationRequest(string sourceId, string dropTableId, string eventId)
        {
            SourceId = sourceId;
            DropTableId = dropTableId;
            EventId = eventId;
        }

        public bool IsValid => !string.IsNullOrWhiteSpace(SourceId) &&
            !string.IsNullOrWhiteSpace(DropTableId) && !string.IsNullOrWhiteSpace(EventId);
    }

    public sealed class S4DropInstanceSnapshot
    {
        public string InstanceId { get; }
        public string SourceId { get; }
        public string DropTableId { get; }
        public IReadOnlyList<S4DropEntry> Remaining { get; }
        public bool IsConsumed => Remaining.Count == 0;

        public S4DropInstanceSnapshot(string instanceId, string sourceId, string dropTableId,
            IEnumerable<S4DropEntry> remaining)
        {
            InstanceId = instanceId;
            SourceId = sourceId;
            DropTableId = dropTableId;
            Remaining = Array.AsReadOnly((remaining ?? Enumerable.Empty<S4DropEntry>()).ToArray());
        }
    }

    public readonly struct S4DropGenerationResult
    {
        public readonly bool Succeeded;
        public readonly string Code;
        public readonly S4DropInstanceSnapshot Instance;

        public S4DropGenerationResult(bool succeeded, string code, S4DropInstanceSnapshot instance)
        {
            Succeeded = succeeded;
            Code = code;
            Instance = instance;
        }
    }

    public sealed class S4PickupResult
    {
        public bool Succeeded { get; }
        public string Code { get; }
        public string InstanceId { get; }
        public IReadOnlyList<S4DropEntry> Granted { get; }
        public IReadOnlyList<S4DropEntry> Remaining { get; }
        public bool FullyConsumed => Remaining.Count == 0;

        public S4PickupResult(bool succeeded, string code, string instanceId,
            IEnumerable<S4DropEntry> granted, IEnumerable<S4DropEntry> remaining)
        {
            Succeeded = succeeded;
            Code = code;
            InstanceId = instanceId;
            Granted = Array.AsReadOnly((granted ?? Enumerable.Empty<S4DropEntry>()).ToArray());
            Remaining = Array.AsReadOnly((remaining ?? Enumerable.Empty<S4DropEntry>()).ToArray());
        }
    }

    public static class S4PoiIds
    {
        public const string ShallowsSalvage = "s4.shallows.salvage_01";
        public const string MangroveCamp = "s4.mangrove.camp_01";
        public const string GarbageCurrentWreck = "s4.garbage_current.wreck_01";
        public const string SkylineRuinsLandmark = "s4.skyline_ruins.landmark_01";

        private static readonly string[] StableValues =
        {
            ShallowsSalvage, MangroveCamp, GarbageCurrentWreck, SkylineRuinsLandmark
        };

        public static IReadOnlyList<string> All => Array.AsReadOnly(StableValues);

        public static bool IsKnown(string id) => !string.IsNullOrWhiteSpace(id) &&
            StableValues.Contains(id, StringComparer.Ordinal);
    }

    public sealed class S4PoiStateSnapshot
    {
        public string PoiId { get; }
        public bool Discovered { get; }
        public bool Marked { get; }
        public bool Dangerous { get; }
        public bool Known { get; }

        public S4PoiStateSnapshot(string poiId, bool discovered, bool marked, bool dangerous, bool known)
        {
            PoiId = poiId;
            Discovered = discovered;
            Marked = marked;
            Dangerous = dangerous;
            Known = known;
        }
    }

    public sealed class S4MapSaveSnapshot
    {
        public int FormatVersion { get; }
        public string ActiveRegionId { get; }
        public IReadOnlyList<S4PoiStateSnapshot> PoiStates { get; }

        public S4MapSaveSnapshot(int formatVersion, string activeRegionId,
            IEnumerable<S4PoiStateSnapshot> poiStates)
        {
            FormatVersion = formatVersion;
            ActiveRegionId = activeRegionId;
            PoiStates = Array.AsReadOnly((poiStates ?? Enumerable.Empty<S4PoiStateSnapshot>()).ToArray());
        }
    }

    public readonly struct S4PoiResult
    {
        public readonly bool Succeeded;
        public readonly string Code;
        public readonly S4PoiStateSnapshot State;

        public S4PoiResult(bool succeeded, string code, S4PoiStateSnapshot state)
        {
            Succeeded = succeeded;
            Code = code;
            State = state;
        }
    }

    public readonly struct S4MapRestoreResult
    {
        public readonly bool Succeeded;
        public readonly string Code;
        public readonly int MigratedFromVersion;
        public readonly int AppliedVersion;

        public S4MapRestoreResult(bool succeeded, string code, int migratedFromVersion, int appliedVersion)
        {
            Succeeded = succeeded;
            Code = code;
            MigratedFromVersion = migratedFromVersion;
            AppliedVersion = appliedVersion;
        }
    }
}

