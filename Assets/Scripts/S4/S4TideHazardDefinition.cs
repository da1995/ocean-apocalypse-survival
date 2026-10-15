using System;
using System.Collections.Generic;
using System.Linq;

namespace Aqua.S4
{
    [Serializable]
    public sealed class S4TideHazardDefinition
    {
        public int schemaVersion;
        public string contractVersion;
        public string profileId;
        public string hazardId;
        public string regionId;
        public string dangerNodeId;
        public string highValueNodeId;
        public string escapeNodeId;
        public string escapeRouteId;
        public float normalSeconds;
        public float warningSeconds;
        public float lowTideSeconds;
        public float contactGraceSeconds;
        public float damageIntervalSeconds;
        public float damagePerTick;
        public float groundedMoveMultiplier;
        public float dangerRadius;
        public float baseMoveSpeed;
        public float testHullHealth;

        public S4TideHazardDefinition Copy() => (S4TideHazardDefinition)MemberwiseClone();

        public IReadOnlyList<string> Validate(S4RegionContentDatabase content = null)
        {
            var errors = new List<string>();
            if (schemaVersion != 1 || contractVersion != S4ContractVersion.InterfaceVersion)
                errors.Add("Unsupported hazard schema/contract.");
            if (hazardId != "tidal_grounding" || regionId != S4RegionIds.Shallows ||
                string.IsNullOrWhiteSpace(profileId)) errors.Add("Invalid hazard/region/profile ID.");
            if (new[] { dangerNodeId, highValueNodeId, escapeNodeId, escapeRouteId }
                .Any(string.IsNullOrWhiteSpace)) errors.Add("Missing node/escape route ID.");
            var values = new[] { normalSeconds, warningSeconds, lowTideSeconds, contactGraceSeconds,
                damageIntervalSeconds, damagePerTick, groundedMoveMultiplier, dangerRadius,
                baseMoveSpeed, testHullHealth };
            if (values.Any(value => float.IsNaN(value) || float.IsInfinity(value) || value <= 0f))
                errors.Add("All numeric values must be positive and finite.");
            if (normalSeconds < 1f || warningSeconds < 3f || contactGraceSeconds < 2f ||
                damageIntervalSeconds < 0.25f || lowTideSeconds < contactGraceSeconds + damageIntervalSeconds)
                errors.Add("Insufficient warning/grace/low-tide window.");
            if (groundedMoveMultiplier >= 1f) errors.Add("Grounding must slow, never immobilize, the actor.");
            if (content != null)
            {
                var region = content.regions?.FirstOrDefault(item => item != null && item.id == regionId);
                if (region == null || region.threats == null || !region.threats.Contains(hazardId) ||
                    region.dangerNodeId != dangerNodeId || region.highValueNodeId != highValueNodeId ||
                    region.exitNodeId != escapeNodeId || region.safeRouteId != escapeRouteId)
                    errors.Add("Hazard IDs must match the frozen S4-001 content.");
            }
            return errors.AsReadOnly();
        }
    }
}
