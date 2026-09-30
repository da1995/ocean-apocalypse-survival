using System;
using System.Linq;
using Aqua.Data;
using UnityEngine;

namespace Aqua.S2
{
    [Serializable]
    public sealed class S2WeatherConfig
    {
        public float firstRainEarliest = 480f;
        public float warnSeconds = 30f;
        public float rainDurationMin = 120f;
        public float rainDurationMax = 300f;
        public float clearDurationMin = 480f;
        public float clearDurationMax = 900f;
        public float rainAttractFactor = 2f;
    }

    [Serializable]
    public sealed class S2ColdConfig
    {
        public float tempMax = 100f;
        public float rainDrainPerMin = 2f;
        public float coatDrainPerMin = 1f;
        public float recoverPerMin = 0.5f;
        public float fireRecoverPerMin = 6f;
        public float fireRadius = 4f;
        public float coldThreshold = 90f;
        public float severeThreshold = 70f;
        public float severeHpPerMin = 1.5f;
    }

    [Serializable]
    public sealed class S2WeaponsConfig
    {
        public float pistolDamage = 15f;
        public float pistolRange = 14f;
        public float fireInterval = 0.5f;
        public int magSize = 6;
        public float reloadSeconds = 2f;
        public int startingAmmo = 6;
    }

    [Serializable]
    public sealed class S2DodgeConfig
    {
        public float staminaCost = 20f;
        public float duration = 0.25f;
        public float speedFactor = 2.6f;
        public float cooldown = 2f;
        public float staminaRegenPerSec = 6f;
    }

    [Serializable]
    public sealed class S2AmbusherConfig
    {
        public float hp = 30f;
        public float damage = 15f;
        public float alertRadius = 8f;
        public float windupSeconds = 1f;
        public float pounceSpeed = 5f;
        public float pounceSeconds = 0.6f;
        public float chaseSeconds = 6f;
        public float chaseSpeed = 2.8f;
        public float rainAttractFactor = 2f;
        public float respawnSeconds = 90f;
    }

    [Serializable]
    public sealed class S2VisionConfig
    {
        public float dayRadius = 18f;
        public float nightRadius = 9f;
        public float rainRadius = 12f;
        public float fireRadius = 4f;
        public float maxDarkness = 0.85f;
    }

    [Serializable]
    public sealed class S2CampfireConfig
    {
        public float costWood = 4f;
        public Vector3 localAnchor = new Vector3(-1f, 0.3f, 1f);
    }

    [Serializable]
    public sealed class S2AreasConfig
    {
        public Vector2 shallowsCenter = new Vector2(7f, 5f);
        public float shallowsRadius = 7f;
        public Vector2 poiCenter = new Vector2(8f, 8f);
        public float poiRadius = 5f;
    }

    [Serializable]
    public sealed class S2ConfigData
    {
        public int schemaVersion = 1;
        public string buildId = "S2-LOCAL";
        public S2WeatherConfig weather = new S2WeatherConfig();
        public S2ColdConfig cold = new S2ColdConfig();
        public S2WeaponsConfig weapons = new S2WeaponsConfig();
        public S2DodgeConfig dodge = new S2DodgeConfig();
        public S2AmbusherConfig ambusher = new S2AmbusherConfig();
        public S2VisionConfig vision = new S2VisionConfig();
        public S2CampfireConfig campfire = new S2CampfireConfig();
        public S2AreasConfig areas = new S2AreasConfig();
    }

    public static class S2ConfigRuntime
    {
        public static S2ConfigData Current { get; private set; }
        public static bool IsReady => Current != null;

        public static bool Initialize(TextAsset asset, out string error)
        {
            Current = null;
            error = null;
            if (asset == null) { error = "s2.config.missing"; return false; }
            try
            {
                var parsed = JsonUtility.FromJson<S2ConfigData>(asset.text);
                var errors = S2ConfigValidator.Validate(parsed);
                if (errors.Count > 0) { error = string.Join(",", errors); return false; }
                Current = parsed;
                return true;
            }
            catch (Exception ex) { error = "s2.config.parse:" + ex.GetType().Name; return false; }
        }
    }

    public static class S2ConfigValidator
    {
        public static System.Collections.Generic.List<string> Validate(S2ConfigData c)
        {
            var errors = new System.Collections.Generic.List<string>();
            if (c == null) { errors.Add("config.null"); return errors; }
            if (c.schemaVersion != 1) errors.Add("config.version");

            var w = c.weather;
            if (w == null || !Finite(w.firstRainEarliest) || w.firstRainEarliest < 60f) errors.Add("weather.firstRain");
            if (w == null || !Finite(w.warnSeconds) || w.warnSeconds < 30f) errors.Add("weather.warn");
            if (w == null || !Finite(w.rainDurationMin) || !Finite(w.rainDurationMax) ||
                w.rainDurationMin < 120f || w.rainDurationMax > 300f || w.rainDurationMin > w.rainDurationMax)
                errors.Add("weather.rainDuration");
            if (w == null || !Finite(w.clearDurationMin) || !Finite(w.clearDurationMax) ||
                w.clearDurationMin < 480f || w.clearDurationMin > w.clearDurationMax)
                errors.Add("weather.clearDuration");

            var cold = c.cold;
            if (cold == null || !Finite(cold.rainDrainPerMin) || cold.rainDrainPerMin < 1f || cold.rainDrainPerMin > 2f)
                errors.Add("cold.rainDrain");
            if (cold == null || cold.coldThreshold <= cold.severeThreshold || cold.severeThreshold <= 0f)
                errors.Add("cold.thresholds");
            if (cold == null || !Finite(cold.fireRadius) || cold.fireRadius <= 0f) errors.Add("cold.fire");

            var wp = c.weapons;
            if (wp == null || wp.magSize < 1 || !Finite(wp.pistolDamage) || wp.pistolDamage <= 0f ||
                !Finite(wp.fireInterval) || wp.fireInterval <= 0f || !Finite(wp.reloadSeconds) || wp.reloadSeconds <= 0f)
                errors.Add("weapons.config");

            var amb = c.ambusher;
            if (amb == null || !Finite(amb.windupSeconds) || amb.windupSeconds < 0.7f) errors.Add("ambusher.windup");
            if (amb == null || amb.hp <= 0f || amb.damage <= 0f) errors.Add("ambusher.stats");

            var dodge = c.dodge;
            if (dodge == null || dodge.staminaCost <= 0f || dodge.speedFactor <= 1f || dodge.cooldown < 0f)
                errors.Add("dodge.config");

            var a = c.areas;
            if (a == null || a.shallowsRadius <= 0f || a.poiRadius <= 0f) errors.Add("areas.radius");
            return errors;
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
