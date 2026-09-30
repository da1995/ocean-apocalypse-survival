using System;
using System.Collections.Generic;

namespace Aqua.Data
{
    public static class S0NumericConstants
    {
        public const int TargetFrameRate = 60;
        public const float MinX = -12f;
        public const float MaxX = 12f;
        public const float MinZ = -8f;
        public const float MaxZ = 12f;
        public const float PositionTolerance = 0.01f;
        public const float CharacterRadius = 0.35f;
        public const float CharacterHeight = 1.8f;
        public const float CameraFollowSmoothTime = 0.08f;
        public const float CameraZoomSpeed = 6f;
    }

    [Serializable]
    public sealed class S0ItemDefinition
    {
        public string id;
        public int schemaVersion = 1;
        public string source;
        public string purpose;
    }

    [Serializable]
    public sealed class S0RecipeDefinition
    {
        public string id;
        public int schemaVersion = 1;
        public string source;
        public string purpose;
    }

    [Serializable]
    public sealed class S0PlayerStatDefinition
    {
        public string id;
        public int schemaVersion = 1;
        public string source;
        public string purpose;
    }

    [Serializable]
    public sealed class S0EnemyDefinition
    {
        public string id;
        public int schemaVersion = 1;
        public string source;
        public string purpose;
    }

    [Serializable]
    public sealed class S0RegionDefinition
    {
        public string id;
        public int schemaVersion = 1;
        public string source;
        public string purpose;
    }

    [Serializable]
    public sealed class S0DropDefinition
    {
        public string id;
        public int schemaVersion = 1;
        public string source;
        public string purpose;
    }

    [Serializable]
    public sealed class S0BuildingDefinition
    {
        public string id;
        public int schemaVersion = 1;
        public string source;
        public string purpose;
    }

    [Serializable]
    public sealed class S0ConfigData
    {
        public int configVersion = 1;
        public string buildId = "S0-LOCAL";
        public float worldUnitMeters = 1f;
        public float playerMoveSpeed = 4f;
        public float playerAcceleration = 24f;
        public float playerDeceleration = 32f;
        public float stickDeadZone = 0.20f;
        public float interactionRadius = 2f;
        public float interactionPromptDistance = 2.5f;
        public float minX = S0NumericConstants.MinX;
        public float maxX = S0NumericConstants.MaxX;
        public float minZ = S0NumericConstants.MinZ;
        public float maxZ = S0NumericConstants.MaxZ;
        public float boundaryMargin = 0.35f;
        public float cameraYaw = 45f;
        public float cameraPitch = 55f;
        public float cameraDistance = 12f;
        public float cameraMinDistance = 8f;
        public float cameraMaxDistance = 18f;
    }

    public static class S0DataValidator
    {
        public static IReadOnlyList<string> ValidateConfig(S0ConfigData config)
        {
            var errors = new List<string>();
            if (config == null) { errors.Add("config.null"); return errors; }
            if (!IsFinite(config.worldUnitMeters) || !IsFinite(config.playerMoveSpeed) ||
                !IsFinite(config.playerAcceleration) || !IsFinite(config.playerDeceleration) ||
                !IsFinite(config.stickDeadZone) || !IsFinite(config.interactionRadius) ||
                !IsFinite(config.interactionPromptDistance) || !IsFinite(config.minX) ||
                !IsFinite(config.maxX) || !IsFinite(config.minZ) || !IsFinite(config.maxZ) ||
                !IsFinite(config.boundaryMargin) || !IsFinite(config.cameraYaw) ||
                !IsFinite(config.cameraPitch) || !IsFinite(config.cameraDistance) ||
                !IsFinite(config.cameraMinDistance) || !IsFinite(config.cameraMaxDistance))
                errors.Add("config.number.nonFinite");
            if (config.configVersion <= 0) errors.Add("config.version.invalid");
            if (string.IsNullOrWhiteSpace(config.buildId)) errors.Add("config.buildId.empty");
            if (config.worldUnitMeters <= 0f) errors.Add("config.worldUnitMeters.negative");
            if (config.playerMoveSpeed < 2f || config.playerMoveSpeed > 6f ||
                config.playerAcceleration < 12f || config.playerAcceleration > 36f ||
                config.playerDeceleration < 16f || config.playerDeceleration > 48f)
                errors.Add("config.movement.outOfRange");
            if (config.stickDeadZone < 0.12f || config.stickDeadZone > 0.28f) errors.Add("config.deadZone.outOfRange");
            if (config.interactionRadius < 1.5f || config.interactionRadius > 2.5f ||
                config.interactionPromptDistance < 2f || config.interactionPromptDistance > 3f ||
                config.interactionPromptDistance < config.interactionRadius)
                errors.Add("config.interaction.invalid");
            if (config.minX != S0NumericConstants.MinX || config.maxX != S0NumericConstants.MaxX ||
                config.minZ != S0NumericConstants.MinZ || config.maxZ != S0NumericConstants.MaxZ ||
                config.boundaryMargin < 0.25f || config.boundaryMargin > 0.5f)
                errors.Add("config.bounds.invalid");
            if (config.cameraMinDistance < 6f || config.cameraMinDistance > 10f ||
                config.cameraDistance < 8f || config.cameraDistance > 18f ||
                config.cameraMaxDistance < 14f || config.cameraMaxDistance > 24f ||
                config.cameraMinDistance > config.cameraDistance || config.cameraDistance > config.cameraMaxDistance)
                errors.Add("config.camera.distance.invalid");
            if (config.cameraPitch < 45f || config.cameraPitch > 60f || config.cameraYaw < 45f || config.cameraYaw > 60f)
                errors.Add("config.camera.angle.outOfRange");
            return errors;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        public static IReadOnlyList<string> ValidateStableIds<T>(IEnumerable<T> definitions, Func<T, string> idSelector)
        {
            var errors = new List<string>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (definitions == null) { errors.Add("definitions.null"); return errors; }
            foreach (var definition in definitions)
            {
                var id = idSelector(definition);
                if (string.IsNullOrWhiteSpace(id)) errors.Add("definition.id.empty");
                else if (!ids.Add(id)) errors.Add("definition.id.duplicate:" + id);
            }
            return errors;
        }
    }
}
