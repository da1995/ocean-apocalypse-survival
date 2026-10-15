using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Aqua.S4;

namespace Aqua.Tests.S4
{
    public sealed class S4ContractTests
    {
        [Test]
        public void RegionIdsAreStableUniqueAndLifecycleTransitionsAreExplicit()
        {
            Assert.That(S4RegionIds.All.Count, Is.EqualTo(4));
            Assert.That(S4RegionIds.All.Distinct(StringComparer.Ordinal).Count(), Is.EqualTo(4));
            Assert.That(S4RegionIds.All, Is.EqualTo(new[]
            {
                "shallows", "mangrove", "garbage_current", "skyline_ruins"
            }));

            var lifecycle = new S4RegionLifecycle();
            Assert.That(lifecycle.GetState("not-a-region"), Is.EqualTo(S4RegionState.Unloaded));
            Assert.That(lifecycle.BeginLoad("not-a-region").Succeeded, Is.False);
            Assert.That(lifecycle.BeginLoad(S4RegionIds.Mangrove).To, Is.EqualTo(S4RegionState.Loading));
            Assert.That(lifecycle.Activate(S4RegionIds.Mangrove).Succeeded, Is.False);
            Assert.That(lifecycle.CompleteLoad(S4RegionIds.Mangrove).Succeeded, Is.True);
            Assert.That(lifecycle.Activate(S4RegionIds.Mangrove).Succeeded, Is.True);
            Assert.That(lifecycle.ActiveRegionId, Is.EqualTo(S4RegionIds.Mangrove));
            Assert.That(lifecycle.Hibernate(S4RegionIds.Mangrove).To, Is.EqualTo(S4RegionState.Dormant));
            Assert.That(lifecycle.BeginUnload(S4RegionIds.Mangrove).To, Is.EqualTo(S4RegionState.Unloading));
            Assert.That(lifecycle.CompleteUnload(S4RegionIds.Mangrove).To, Is.EqualTo(S4RegionState.Unloaded));
        }

        [Test]
        public void DamageRejectsInvalidValuesAndDeathIsSettledOnce()
        {
            var target = new S4DamageTarget("enemy.elite.01", 100f);
            var deathCount = 0;
            S4DeathEvent lastDeath = default;
            target.Died += death => { deathCount++; lastDeath = death; };

            Assert.That(new S4DamagePacket("player", target.TargetId, S4DamageType.Projectile, -1f).IsValid, Is.False);
            Assert.That(new S4DamagePacket("player", target.TargetId, S4DamageType.Projectile, float.NaN).IsValid, Is.False);
            Assert.That(new S4DamagePacket("player", target.TargetId, S4DamageType.Projectile, float.PositiveInfinity).IsValid, Is.False);

            var first = target.ApplyDamage(new S4DamagePacket("player", target.TargetId,
                S4DamageType.Projectile, 40f));
            Assert.That(first.Succeeded, Is.True);
            Assert.That(first.Killed, Is.False);
            Assert.That(target.Health, Is.EqualTo(60f));

            var mismatch = target.ApplyDamage(new S4DamagePacket("player", "other-target",
                S4DamageType.Projectile, 1f));
            Assert.That(mismatch.Succeeded, Is.False);
            Assert.That(mismatch.Code, Is.EqualTo(S4ErrorCodes.DamageTargetUnknown));

            var kill = target.ApplyDamage(new S4DamagePacket("player", target.TargetId,
                S4DamageType.Projectile, 100f));
            Assert.That(kill.Succeeded, Is.True);
            Assert.That(kill.Killed, Is.True);
            Assert.That(target.IsDead, Is.True);
            Assert.That(deathCount, Is.EqualTo(1));
            Assert.That(lastDeath.TargetId, Is.EqualTo(target.TargetId));

            var repeat = target.ApplyDamage(new S4DamagePacket("player", target.TargetId,
                S4DamageType.Projectile, 1f));
            Assert.That(repeat.Succeeded, Is.False);
            Assert.That(repeat.Code, Is.EqualTo(S4ErrorCodes.DamageAlreadySettled));
            Assert.That(deathCount, Is.EqualTo(1));
        }

        [Test]
        public void DropPickupRetainsBlockedStacksAndIsIdempotent()
        {
            var service = new S4DropInstanceRegistry();
            var table = new S4DropTable("elite_default", new[]
            {
                new S4DropEntry("wood", 2),
                new S4DropEntry("metal", 1)
            });
            var generated = service.Generate(table, new S4DropGenerationRequest(
                "enemy.elite.01", table.DropTableId, "death-01"));
            Assert.That(generated.Succeeded, Is.True);
            Assert.That(generated.Instance.InstanceId, Is.EqualTo("drop:enemy.elite.01:death-01"));
            Assert.That(service.Register(generated.Instance, out var registerError), Is.False);
            Assert.That(registerError, Is.EqualTo(S4ErrorCodes.DropAlreadyGenerated));
            Assert.That(service.Register(generated.Instance, out registerError), Is.False);
            Assert.That(registerError, Is.EqualTo(S4ErrorCodes.DropAlreadyGenerated));

            var inventory = new FakeInventory("metal");
            var partial = service.TryPickup(generated.Instance.InstanceId, inventory);
            Assert.That(partial.Succeeded, Is.True);
            Assert.That(partial.Code, Is.EqualTo(S4ErrorCodes.PickupPartial));
            Assert.That(partial.Granted.Single().ItemId, Is.EqualTo("wood"));
            Assert.That(partial.Remaining.Single().ItemId, Is.EqualTo("metal"));
            Assert.That(inventory.Count("wood"), Is.EqualTo(2));
            Assert.That(inventory.Count("metal"), Is.EqualTo(0));

            var blocked = service.TryPickup(generated.Instance.InstanceId, inventory);
            Assert.That(blocked.Succeeded, Is.False);
            Assert.That(blocked.Code, Is.EqualTo(S4ErrorCodes.PickupNoSpace));
            inventory.Unblock("metal");
            var completed = service.TryPickup(generated.Instance.InstanceId, inventory);
            Assert.That(completed.Succeeded, Is.True);
            Assert.That(completed.FullyConsumed, Is.True);
            Assert.That(inventory.Count("metal"), Is.EqualTo(1));

            var repeated = service.TryPickup(generated.Instance.InstanceId, inventory);
            Assert.That(repeated.Succeeded, Is.False);
            Assert.That(repeated.Code, Is.EqualTo(S4ErrorCodes.PickupConsumed));
            Assert.That(inventory.Count("wood"), Is.EqualTo(2));

            var partialStack = new S4DropInstanceRegistry();
            var stack = partialStack.Generate(new S4DropTable("stack_test",
                new[] { new S4DropEntry("wood", 5) }),
                new S4DropGenerationRequest("crate.01", "stack_test", "open-01"));
            var capped = new FakeInventory(2);
            var stackPickup = partialStack.TryPickup(stack.Instance.InstanceId, capped);
            Assert.That(stackPickup.Code, Is.EqualTo(S4ErrorCodes.PickupPartial));
            Assert.That(stackPickup.Granted.Single().Quantity, Is.EqualTo(2));
            Assert.That(stackPickup.Remaining.Single().Quantity, Is.EqualTo(3));
        }

        [Test]
        public void MapDiscoveryIsIdempotentAndPreservesUnknownPoiOnRestore()
        {
            var map = new S4MapDiscoveryState();
            Assert.That(map.Discover(S4PoiIds.MangroveCamp).Succeeded, Is.True);
            Assert.That(map.Discover(S4PoiIds.MangroveCamp).Code, Is.EqualTo(S4ErrorCodes.PoiAlreadyDiscovered));
            Assert.That(map.SetMarked(S4PoiIds.MangroveCamp, true).Succeeded, Is.True);
            Assert.That(map.SetMarked(S4PoiIds.GarbageCurrentWreck, true).Succeeded, Is.False);
            Assert.That(map.TrySetActiveRegion(S4RegionIds.Mangrove, out var regionError), Is.True, regionError);

            var captured = map.Capture();
            var withFuturePoi = captured.PoiStates.Concat(new[]
            {
                new S4PoiStateSnapshot("future.poi.99", true, true, true, false)
            });
            var futureSnapshot = new S4MapSaveSnapshot(captured.FormatVersion,
                captured.ActiveRegionId, withFuturePoi);
            var restored = new S4MapDiscoveryState();
            var result = restored.Restore(futureSnapshot);
            Assert.That(result.Succeeded, Is.True);
            Assert.That(restored.GetState(S4PoiIds.MangroveCamp).Discovered, Is.True);
            Assert.That(restored.GetState(S4PoiIds.MangroveCamp).Marked, Is.True);
            Assert.That(restored.GetState("future.poi.99"), Is.Not.Null);
            Assert.That(restored.GetState("future.poi.99").Known, Is.False);
            Assert.That(restored.ActiveRegionId, Is.EqualTo(S4RegionIds.Mangrove));

            var unsupported = new S4MapSaveSnapshot(99, null, captured.PoiStates);
            Assert.That(restored.Restore(unsupported).Succeeded, Is.False);
            var legacy = new S4MapDiscoveryState();
            Assert.That(legacy.ImportS2(new S4LegacyS2AreaSnapshot(true, true)).Succeeded, Is.True);
            Assert.That(legacy.GetState(S4PoiIds.ShallowsSalvage).Discovered, Is.True);
            Assert.That(legacy.GetState(S4PoiIds.GarbageCurrentWreck).Discovered, Is.True);
        }

        [Test]
        public void VersionZeroMapSnapshotMigratesWithoutDroppingState()
        {
            var legacy = new S4MapSaveSnapshot(0, S4RegionIds.Shallows, new[]
            {
                new S4PoiStateSnapshot(S4PoiIds.ShallowsSalvage, true, false, false, true),
                new S4PoiStateSnapshot("future.poi.legacy", false, false, false, false)
            });
            var migrator = new S4MapSaveMigration();
            Assert.That(migrator.TryMigrate(legacy, out var migrated, out var error), Is.True, error);
            Assert.That(migrated.FormatVersion, Is.EqualTo(S4ContractVersion.MapSaveVersion));
            Assert.That(migrated.PoiStates.Count, Is.EqualTo(2));
        }

        private sealed class FakeInventory : IS4InventoryPort
        {
            private readonly HashSet<string> blocked;
            private readonly Dictionary<string, int> items = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly int? perItemCapacity;

            public FakeInventory(params string[] blockedIds)
            {
                blocked = new HashSet<string>(blockedIds ?? new string[0], StringComparer.Ordinal);
            }

            public FakeInventory(int perItemCapacity)
            {
                if (perItemCapacity < 0) throw new ArgumentOutOfRangeException(nameof(perItemCapacity));
                blocked = new HashSet<string>(StringComparer.Ordinal);
                this.perItemCapacity = perItemCapacity;
            }

            public int Count(string itemId) => items.TryGetValue(itemId, out var count) ? count : 0;

            public bool TryAdd(string itemId, int quantity, out string error)
            {
                if (blocked.Contains(itemId))
                {
                    error = S4ErrorCodes.PickupNoSpace;
                    return false;
                }
                if (quantity <= 0)
                {
                    error = S4ErrorCodes.InvalidId;
                    return false;
                }
                if (perItemCapacity.HasValue && Count(itemId) + quantity > perItemCapacity.Value)
                {
                    error = S4ErrorCodes.PickupNoSpace;
                    return false;
                }
                items[itemId] = Count(itemId) + quantity;
                error = null;
                return true;
            }

            public void Unblock(string itemId) => blocked.Remove(itemId);
        }
    }
}

