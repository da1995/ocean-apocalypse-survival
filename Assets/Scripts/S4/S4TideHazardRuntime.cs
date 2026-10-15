using System;

namespace Aqua.S4
{
    public enum S4TidePhase { Dormant, Normal, Warning, LowTide }

    [Serializable]
    public sealed class S4TideHazardSnapshot
    {
        public int version = 1;
        public string hazardId;
        public string regionId;
        public string profileId;
        public string targetId;
        public double elapsedSeconds;
        public double exposureSeconds;
        public double damageRemainderSeconds;
        public bool inDanger;
    }

    /// <summary>
    /// Single-actor, deterministic technical prototype. No scene, inventory, file IO or reward side effects.
    /// Damage/death and regional activity stay behind the frozen S4-IF-1.0 interfaces.
    /// </summary>
    public sealed class S4TideHazardRuntime
    {
        public const double MaxStepSeconds = 1d;
        public const double MaxElapsedSeconds = 1000000000d;
        public const string InvalidStep = "S4_TIDE_STEP_INVALID";
        public const string InvalidSnapshot = "S4_TIDE_SNAPSHOT_INVALID";
        private readonly S4TideHazardDefinition definition;
        private readonly IS4RegionLifecycle regions;
        private readonly IS4DamageTarget target;
        private double elapsed;
        private double exposure;
        private double damageRemainder;
        private bool inDanger;

        public S4TideHazardRuntime(S4TideHazardDefinition definition, IS4RegionLifecycle regions,
            IS4DamageTarget target)
        {
            if (definition == null || definition.Validate().Count != 0)
                throw new ArgumentException("Invalid tide hazard definition.", nameof(definition));
            this.definition = definition.Copy();
            this.regions = regions ?? throw new ArgumentNullException(nameof(regions));
            this.target = target ?? throw new ArgumentNullException(nameof(target));
        }

        private double CycleSeconds => (double)definition.normalSeconds + definition.warningSeconds + definition.lowTideSeconds;
        private double LowTideStart => (double)definition.normalSeconds + definition.warningSeconds;
        private bool Active => regions.ActiveRegionId == definition.regionId;
        private S4TidePhase PhaseAt(double seconds)
        {
            var withinCycle = seconds % CycleSeconds;
            return withinCycle < definition.normalSeconds ? S4TidePhase.Normal :
                withinCycle < LowTideStart ? S4TidePhase.Warning : S4TidePhase.LowTide;
        }

        public S4TidePhase Phase => Active ? PhaseAt(elapsed) : S4TidePhase.Dormant;
        public double ElapsedSeconds => elapsed;
        public double ExposureSeconds => exposure;
        public double SecondsUntilPhaseChange
        {
            get
            {
                var phase = PhaseAt(elapsed);
                var end = phase == S4TidePhase.Normal ? definition.normalSeconds :
                    phase == S4TidePhase.Warning ? LowTideStart : CycleSeconds;
                return end - elapsed % CycleSeconds;
            }
        }
        public double ContactWarningSeconds => Phase == S4TidePhase.LowTide && inDanger && !target.IsDead ?
            Math.Max(0d, definition.contactGraceSeconds - exposure) : 0d;
        public float MovementMultiplier => target.IsDead ? 0f : Phase == S4TidePhase.LowTide && inDanger &&
            exposure >= definition.contactGraceSeconds ? definition.groundedMoveMultiplier : 1f;

        public bool TryAdvance(double deltaSeconds, bool exposed, out string error)
        {
            error = null;
            if (!Finite(deltaSeconds) || deltaSeconds < 0d || deltaSeconds > MaxStepSeconds ||
                elapsed + deltaSeconds > MaxElapsedSeconds)
            {
                error = InvalidStep;
                return false;
            }
            if (!Active || target.IsDead) return true; // Hibernate/death freezes time, not just damage.
            inDanger = exposed;
            var next = elapsed + deltaSeconds;
            var cycleStart = Math.Floor(elapsed / CycleSeconds) * CycleSeconds;
            var activeOverlap = Math.Max(0d, Math.Min(next, cycleStart + CycleSeconds) -
                Math.Max(elapsed, cycleStart + LowTideStart));
            if (!exposed)
            {
                exposure = 0d;
                damageRemainder = 0d; // No delayed damage after reaching a safe route.
            }
            else if (activeOverlap > 0d)
            {
                var before = Math.Max(0d, exposure - definition.contactGraceSeconds);
                exposure += activeOverlap;
                damageRemainder += Math.Max(0d, exposure - definition.contactGraceSeconds) - before;
                while (damageRemainder + 1e-8d >= definition.damageIntervalSeconds && !target.IsDead)
                {
                    var result = target.ApplyDamage(new S4DamagePacket("hazard:" + definition.regionId + ":" +
                        definition.hazardId, target.TargetId, S4DamageType.Environment, definition.damagePerTick));
                    if (!result.Succeeded)
                    {
                        error = result.Code;
                        damageRemainder = Math.Min(damageRemainder, definition.damageIntervalSeconds);
                        break;
                    }
                    damageRemainder = Math.Max(0d, damageRemainder - definition.damageIntervalSeconds);
                }
            }
            if (target.IsDead) damageRemainder = 0d;
            elapsed = next;
            if (PhaseAt(elapsed) != S4TidePhase.LowTide)
            {
                exposure = 0d;
                damageRemainder = 0d;
                inDanger = false;
            }
            return error == null;
        }

        public S4TideHazardSnapshot Capture() => new S4TideHazardSnapshot
        {
            hazardId = definition.hazardId, regionId = definition.regionId, profileId = definition.profileId,
            targetId = target.TargetId, elapsedSeconds = elapsed, exposureSeconds = exposure,
            damageRemainderSeconds = damageRemainder, inDanger = inDanger
        };

        public bool TryRestore(S4TideHazardSnapshot snapshot, out string error)
        {
            error = InvalidSnapshot;
            if (snapshot == null || snapshot.version != 1 || snapshot.hazardId != definition.hazardId ||
                snapshot.regionId != definition.regionId || snapshot.profileId != definition.profileId ||
                snapshot.targetId != target.TargetId || !Finite(snapshot.elapsedSeconds) ||
                snapshot.elapsedSeconds < 0d || snapshot.elapsedSeconds > MaxElapsedSeconds ||
                !Finite(snapshot.exposureSeconds) || snapshot.exposureSeconds < 0d ||
                !Finite(snapshot.damageRemainderSeconds) || snapshot.damageRemainderSeconds < 0d ||
                snapshot.damageRemainderSeconds > definition.damageIntervalSeconds) return false;
            var low = PhaseAt(snapshot.elapsedSeconds) == S4TidePhase.LowTide;
            var lowElapsed = low ? snapshot.elapsedSeconds % CycleSeconds - LowTideStart : 0d;
            var damagingExposure = Math.Max(0d, snapshot.exposureSeconds - definition.contactGraceSeconds);
            if (snapshot.exposureSeconds > lowElapsed + 1e-8d ||
                snapshot.damageRemainderSeconds > damagingExposure + 1e-8d ||
                (!snapshot.inDanger && (snapshot.exposureSeconds != 0d || snapshot.damageRemainderSeconds != 0d)) ||
                (!low && (snapshot.inDanger || snapshot.exposureSeconds != 0d || snapshot.damageRemainderSeconds != 0d)))
                return false;
            // Commit only after all checks. Hull health belongs to IS4DamageTarget, not this snapshot.
            elapsed = snapshot.elapsedSeconds;
            exposure = snapshot.exposureSeconds;
            damageRemainder = snapshot.damageRemainderSeconds;
            inDanger = snapshot.inDanger;
            error = null;
            return true;
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
