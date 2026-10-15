using System;
using System.Runtime.CompilerServices;
using Aqua.S3;

namespace Aqua.S4
{
    [Serializable]
    public sealed class S4HullTideSnapshot
    {
        public int version;
        public string contractVersion;
        public int regionState;
        public S4HullAdapterSnapshot ship;
        public S4TideHazardSnapshot tide;
    }

    /// <summary>
    /// S4-003 backend integration: paired hull/tide state. Does not load scene assets, teleport the player,
    /// tick S3 collision cooldown, replace the full player save, or award expedition rewards.
    /// One session owns the environmental multiplier on one hull; dispose it before rebinding after S3 restore.
    /// </summary>
    public sealed class S4HullTideSession : IDisposable
    {
        public const string SnapshotInvalid = "S4_HULL_TIDE_SNAPSHOT_INVALID";
        public const string SessionClosed = "S4_HULL_TIDE_SESSION_CLOSED";
        private static readonly ConditionalWeakTable<S3HullRuntime, S4HullTideSession> Owners =
            new ConditionalWeakTable<S3HullRuntime, S4HullTideSession>();
        private readonly S3HullRuntime hull;
        private readonly S4TideHazardDefinition definition;
        private bool disposed;
        private S4RegionLifecycle regions;
        private S4TideHazardRuntime tide;
        public S4HullDamageAdapter Target { get; }
        public IS4RegionLifecycle Regions => regions;
        public S4TideHazardRuntime Tide => tide;
        public S4HullTideSession(S3HullRuntime hull, S4TideHazardDefinition definition,
            string targetId = "s3.player.hull", S4RegionLifecycle sharedRegions = null)
        {
            this.hull = hull ?? throw new ArgumentNullException(nameof(hull));
            if (definition == null || definition.Validate().Count != 0) throw new ArgumentException(nameof(definition));
            if (Owners.TryGetValue(hull, out _)) throw new InvalidOperationException("S4_HULL_TIDE_OWNER_EXISTS");
            this.definition = definition.Copy();
            Target = new S4HullDamageAdapter(hull, targetId);
            regions = sharedRegions ?? new S4RegionLifecycle();
            tide = new S4TideHazardRuntime(this.definition, regions, Target);
            Owners.Add(hull, this);
        }
        public bool TryEnter(out string error)
        {
            error = null;
            if (disposed) { error = SessionClosed; return false; }
            Target.SynchronizeExternalDamage();
            if (Target.IsDead) { error = S4ErrorCodes.DamageTargetDead; return false; }
            var state = regions.GetState(definition.regionId);
            if (state == S4RegionState.Unloaded)
            { regions.BeginLoad(definition.regionId); regions.CompleteLoad(definition.regionId); }
            var result = regions.Activate(definition.regionId);
            if (!result.Succeeded) { error = result.Code; return false; }
            ApplyMovement(); return true;
        }
        public bool TryHibernate(out string error)
        {
            error = null;
            if (disposed) { error = SessionClosed; return false; }
            if (regions.GetState(definition.regionId) != S4RegionState.Unloaded)
            {
                var result = regions.Hibernate(definition.regionId);
                if (!result.Succeeded) { error = result.Code; return false; }
            }
            hull.TrySetEnvironmentMovementMultiplier(1f); return true;
        }
        public bool TryAdvance(double seconds, bool exposed, bool paused, out string error)
        {
            error = null;
            if (disposed) { error = SessionClosed; return false; }
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0 || seconds > S4TideHazardRuntime.MaxStepSeconds)
            { error = S4TideHazardRuntime.InvalidStep; return false; }
            if (paused) return true; // Caller supplies manager pause/focus status; no wall-clock catch-up.
            Target.SynchronizeExternalDamage();
            if (!tide.TryAdvance(seconds, exposed, out error)) return false;
            ApplyMovement(); return true;
        }
        private void ApplyMovement() => hull.TrySetEnvironmentMovementMultiplier(
            regions.ActiveRegionId == definition.regionId ? tide.MovementMultiplier : 1f);
        public S4HullTideSnapshot Capture()
        {
            if (disposed) throw new ObjectDisposedException(nameof(S4HullTideSession));
            Target.SynchronizeExternalDamage();
            return new S4HullTideSnapshot { version = 1, contractVersion = S4ContractVersion.InterfaceVersion,
                regionState = (int)regions.GetState(definition.regionId), ship = Target.Capture(), tide = tide.Capture() };
        }
        public bool TryValidate(S4HullTideSnapshot snapshot, out string error) => TryPrepare(snapshot, out _, out error);
        private bool TryPrepare(S4HullTideSnapshot snapshot, out S4RegionLifecycle candidateRegions, out string error)
        {
            error = SnapshotInvalid; candidateRegions = null;
            if (disposed) { error = SessionClosed; return false; }
            if (snapshot == null || snapshot.version != 1 || snapshot.contractVersion != S4ContractVersion.InterfaceVersion ||
                !Target.IsValidSnapshot(snapshot.ship) || snapshot.tide == null ||
                (snapshot.regionState != (int)S4RegionState.Unloaded && snapshot.regionState != (int)S4RegionState.Active &&
                 snapshot.regionState != (int)S4RegionState.Dormant)) return false;
            if (snapshot.regionState == (int)S4RegionState.Unloaded &&
                (snapshot.tide.elapsedSeconds != 0 || snapshot.tide.exposureSeconds != 0 || snapshot.tide.inDanger)) return false;
            var candidate = new S4RegionLifecycle();
            if (snapshot.regionState != (int)S4RegionState.Unloaded)
            {
                candidate.BeginLoad(definition.regionId); candidate.CompleteLoad(definition.regionId);
                candidate.Activate(definition.regionId);
                if (snapshot.regionState == (int)S4RegionState.Dormant) candidate.Hibernate(definition.regionId);
            }
            var validationTarget = new S4DamageTarget(Target.TargetId, Target.MaxHealth);
            var validationTide = new S4TideHazardRuntime(definition, candidate, validationTarget);
            if (!validationTide.TryRestore(snapshot.tide, out _)) return false;
            candidateRegions = candidate; error = null; return true;
        }
        public bool TryRestore(S4HullTideSnapshot snapshot, out string error)
        {
            if (!TryPrepare(snapshot, out _, out error)) return false;
            // Copy caller-owned data before validation/commit, so later mutations cannot change the live state.
            var copy = snapshot == null ? null : UnityEngine.JsonUtility.FromJson<S4HullTideSnapshot>(UnityEngine.JsonUtility.ToJson(snapshot));
            if (!TryPrepare(copy, out var candidateRegions, out error)) return false;
            var candidateTide = new S4TideHazardRuntime(definition, candidateRegions, Target);
            candidateTide.TryRestore(copy.tide, out _);
            // All fallible validation precedes commit; no callbacks or scene creation during commit.
            Target.TryRestore(copy.ship); regions = candidateRegions; tide = candidateTide;
            ApplyMovement(); return true;
        }
        public void Dispose()
        {
            if (disposed) return;
            hull.TrySetEnvironmentMovementMultiplier(1f); Owners.Remove(hull); disposed = true;
        }
    }
}
