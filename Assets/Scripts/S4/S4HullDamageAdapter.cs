using System;
using Aqua.S3;

namespace Aqua.S4
{
    [Serializable]
    public sealed class S4HullAdapterSnapshot
    {
        public string targetId;
        public S3HullRuntimeState hull;
        public bool deathSettled;
    }

    /// <summary>Uses the real S3 hull as the only health authority. Does not own rewards or repairs.</summary>
    public sealed class S4HullDamageAdapter : IS4DamageTarget
    {
        private readonly S3HullRuntime hull;
        private bool deathSettled;
        private float lastObservedHealth;
        public S4HullDamageAdapter(S3HullRuntime hull, string targetId)
        {
            this.hull = hull ?? throw new ArgumentNullException(nameof(hull));
            if (string.IsNullOrWhiteSpace(targetId)) throw new ArgumentException(nameof(targetId));
            TargetId = targetId; lastObservedHealth = hull.Health; deathSettled = hull.Health <= 0;
        }
        public string TargetId { get; }
        public float Health => hull.Health;
        public float MaxHealth => 100f;
        public bool IsDead => deathSettled || hull.Health <= 0;
        public event Action<S4DeathEvent> Died;

        public S4DamageResult ApplyDamage(S4DamagePacket packet)
        {
            var before = Health;
            if (!packet.IsValid) return Result(false, S4ErrorCodes.DamageInvalid, before, false);
            if (packet.TargetId != TargetId) return Result(false, S4ErrorCodes.DamageTargetUnknown, before, false);
            SynchronizeExternalDamage();
            if (IsDead) return Result(false, S4ErrorCodes.DamageAlreadySettled, before, false);
            if (!hull.TryApplyDamage(packet.Amount)) return Result(false, S4ErrorCodes.DamageInvalid, before, false);
            var killed = Health <= 0;
            lastObservedHealth = Health;
            if (killed)
            {
                deathSettled = true;
                Died?.Invoke(new S4DeathEvent(TargetId, packet.SourceId, packet.Type, before));
            }
            return Result(true, S4ErrorCodes.Ok, before, killed);
        }
        private S4DamageResult Result(bool succeeded, string code, float before, bool killed) =>
            new S4DamageResult(succeeded, code, TargetId, before, Health, killed, deathSettled);

        // S3 collision can damage the hull outside IS4DamageTarget. Observe it once, without applying more damage.
        public void SynchronizeExternalDamage()
        {
            if (!deathSettled && Health <= 0)
            {
                deathSettled = true;
                var before = lastObservedHealth; lastObservedHealth = Health;
                Died?.Invoke(new S4DeathEvent(TargetId, "collision:s3.hull", S4DamageType.Collision, before));
            }
            else lastObservedHealth = Health;
        }
        public S4HullAdapterSnapshot Capture() => new S4HullAdapterSnapshot
        { targetId = TargetId, hull = hull.CaptureState(), deathSettled = deathSettled };
        public bool IsValidSnapshot(S4HullAdapterSnapshot snapshot) => snapshot != null &&
            snapshot.targetId == TargetId && hull.IsValidState(snapshot.hull) &&
            snapshot.deathSettled == (snapshot.hull.health <= 0);
        public bool TryRestore(S4HullAdapterSnapshot snapshot)
        {
            if (!IsValidSnapshot(snapshot)) return false;
            hull.TryRestoreState(snapshot.hull);
            deathSettled = snapshot.deathSettled; lastObservedHealth = Health;
            return true; // Restore is not a new death event.
        }
    }
}
