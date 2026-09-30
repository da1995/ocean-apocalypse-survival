using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Aqua.Data
{
    public enum S0RuntimeConfigStatus
    {
        NotInitialized,
        Ready,
        Failed
    }

    public static class S0RuntimeConfig
    {
        private static readonly string[] RequiredFields =
        {
            "configVersion", "buildId", "worldUnitMeters", "playerMoveSpeed", "playerAcceleration",
            "playerDeceleration", "stickDeadZone", "interactionRadius", "interactionPromptDistance",
            "minX", "maxX", "minZ", "maxZ", "boundaryMargin", "cameraYaw", "cameraPitch",
            "cameraDistance", "cameraMinDistance", "cameraMaxDistance"
        };

        public static S0ConfigData Current { get; private set; }
        public static S0RuntimeConfigStatus Status { get; private set; }
        public static string LastError { get; private set; }
        public static bool IsReady => Status == S0RuntimeConfigStatus.Ready && Current != null;

        public static bool Initialize(TextAsset asset, out string error)
        {
            if (asset == null)
                return Fail("config.asset.missing", out error);
            return Initialize(asset.text, out error);
        }

        public static bool Initialize(string json, out string error)
        {
            Current = null;
            LastError = null;
            Status = S0RuntimeConfigStatus.NotInitialized;

            if (!TryParse(json, out var parsed, out error))
            {
                Status = S0RuntimeConfigStatus.Failed;
                LastError = error;
                return false;
            }

            Current = parsed;
            Status = S0RuntimeConfigStatus.Ready;
            LastError = null;
            error = null;
            return true;
        }

        public static bool TryParse(string json, out S0ConfigData config, out string error)
        {
            config = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "config.json.empty";
                return false;
            }

            var trimmed = json.Trim();
            if (trimmed[0] != '{' || trimmed[trimmed.Length - 1] != '}')
            {
                error = "config.json.invalidRoot";
                return false;
            }

            var missingOrDuplicate = new List<string>();
            foreach (var field in RequiredFields)
            {
                var pattern = "\\\"" + Regex.Escape(field) + "\\\"\\s*:";
                if (Regex.Matches(json, pattern).Count != 1)
                    missingOrDuplicate.Add(field);
            }
            if (missingOrDuplicate.Count > 0)
            {
                error = "config.json.fields.invalid:" + string.Join(",", missingOrDuplicate);
                return false;
            }

            try
            {
                config = JsonUtility.FromJson<S0ConfigData>(json);
            }
            catch (Exception ex)
            {
                error = "config.json.parse.failed:" + ex.GetType().Name;
                return false;
            }

            var errors = S0DataValidator.ValidateConfig(config);
            if (errors.Count > 0)
            {
                config = null;
                error = "config.validation.failed:" + string.Join(",", errors);
                return false;
            }
            return true;
        }

        private static bool Fail(string message, out string error)
        {
            Current = null;
            Status = S0RuntimeConfigStatus.Failed;
            LastError = message;
            error = message;
            return false;
        }
    }
}
