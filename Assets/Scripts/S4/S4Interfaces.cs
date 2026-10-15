using System;
using System.Collections.Generic;

namespace Aqua.S4
{
    public interface IS4RegionLifecycle
    {
        string ActiveRegionId { get; }
        IReadOnlyList<string> RegionIds { get; }
        S4RegionState GetState(string regionId);
        S4RegionTransition BeginLoad(string regionId);
        S4RegionTransition CompleteLoad(string regionId);
        S4RegionTransition Activate(string regionId);
        S4RegionTransition Hibernate(string regionId);
        S4RegionTransition BeginUnload(string regionId);
        S4RegionTransition CompleteUnload(string regionId);
    }

    public interface IS4DamageTarget
    {
        string TargetId { get; }
        float Health { get; }
        float MaxHealth { get; }
        bool IsDead { get; }
        S4DamageResult ApplyDamage(S4DamagePacket packet);
        event Action<S4DeathEvent> Died;
    }

    public interface IS4InventoryPort
    {
        int Count(string itemId);
        bool TryAdd(string itemId, int quantity, out string error);
    }

    public interface IS4DropService
    {
        S4DropGenerationResult Generate(S4DropTable table, S4DropGenerationRequest request);
        bool Register(S4DropInstanceSnapshot instance, out string error);
        S4PickupResult TryPickup(string instanceId, IS4InventoryPort inventory);
    }

    public interface IS4MapDiscovery
    {
        string ActiveRegionId { get; }
        IReadOnlyList<string> PoiIds { get; }
        IReadOnlyList<S4PoiStateSnapshot> UnknownPoiStates { get; }
        S4PoiStateSnapshot GetState(string poiId);
        S4PoiResult Discover(string poiId);
        S4PoiResult SetMarked(string poiId, bool marked);
        S4MapSaveSnapshot Capture();
        bool TrySetActiveRegion(string regionId, out string error);
        S4MapRestoreResult Restore(S4MapSaveSnapshot snapshot);
        S4MapRestoreResult ImportS2(S4LegacyS2AreaSnapshot legacy);
    }

    public interface IS4SaveMigration
    {
        bool TryMigrate(S4MapSaveSnapshot source, out S4MapSaveSnapshot migrated, out string error);
    }
}



