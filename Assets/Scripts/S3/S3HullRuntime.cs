using UnityEngine;

namespace Aqua.S3
{
    [System.Serializable]
    public sealed class S3HullRuntimeState
    {
        public int version;
        public float health;
        public float collisionCooldown;
    }

    public sealed class S3HullRuntime
    {
        private readonly S3RuntimeConfig config;
        private float collisionCooldown;
        public float Health { get; private set; } = 100f;
        public float EnvironmentMovementMultiplier { get; private set; } = 1f;
        public S3HullRuntime(S3RuntimeConfig config) { this.config = config; }
        public void Tick(float seconds)
        {
            if (!Finite(seconds) || seconds < 0) return;
            collisionCooldown = Mathf.Max(0, collisionCooldown - seconds);
        }
        public Vector3 Movement(Vector2 direction, float seconds) => Health <= 0 || seconds <= 0 || float.IsNaN(seconds) || float.IsInfinity(seconds)
            || !Finite(direction.x) || !Finite(direction.y)
            ? Vector3.zero : Vector3.ClampMagnitude(new Vector3(direction.x, 0, direction.y), 1f) * config.moveSpeed * seconds * EnvironmentMovementMultiplier;
        public bool Collide(S3PlacedModuleRecord target) => Collide(target, 1f);
        // Guard NPC lowers the damage the raft takes; the multiplier is clamped to [0,1]
        // so a crew bonus can only mitigate collision wear, never amplify it.
        public bool Collide(S3PlacedModuleRecord target, float damageMultiplier)
        {
            if (collisionCooldown > 0) return false;
            var damage = config.collisionDamage * Mathf.Clamp(damageMultiplier, 0f, 1f);
            Health = Mathf.Max(0, Health - damage);
            if (target != null) target.Health = Mathf.Max(0, target.Health - damage);
            collisionCooldown = config.collisionCooldown;
            return true;
        }
        public void Repair(S3PlacedModuleRecord target)
        {
            Health = Mathf.Min(100, Health + config.repairAmount);
            if (target != null) target.Health = Mathf.Min(100, target.Health + config.repairAmount);
        }
        public void Restore(float health)
        {
            if (!Finite(health) || health < 0 || health > 100) throw new System.ArgumentOutOfRangeException(nameof(health));
            Health = health; collisionCooldown = 0;
        }
        // S4 integration is opt-in; existing S3 steering/collision behavior remains unchanged at multiplier 1.
        public bool TryApplyDamage(float amount)
        {
            if (!Finite(amount) || amount <= 0 || Health <= 0) return false;
            Health = Mathf.Max(0, Health - amount);
            return true; // Unlike Restore, damage must not clear the collision cooldown.
        }
        public bool TrySetEnvironmentMovementMultiplier(float multiplier)
        {
            if (!Finite(multiplier) || multiplier < 0 || multiplier > 1) return false;
            EnvironmentMovementMultiplier = multiplier;
            return true;
        }
        public S3HullRuntimeState CaptureState() => new S3HullRuntimeState
        { version = 1, health = Health, collisionCooldown = collisionCooldown };
        public bool IsValidState(S3HullRuntimeState state) => state != null && state.version == 1 &&
            Finite(state.health) && state.health >= 0 && state.health <= 100 &&
            Finite(state.collisionCooldown) && state.collisionCooldown >= 0 && state.collisionCooldown <= config.collisionCooldown;
        public bool TryRestoreState(S3HullRuntimeState state)
        {
            if (!IsValidState(state)) return false;
            Health = state.health; collisionCooldown = state.collisionCooldown;
            return true; // Environment movement is derived from the paired S4 tide snapshot.
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
