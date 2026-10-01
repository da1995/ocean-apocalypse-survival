using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.Data;
using Aqua.S1;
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
        // At 2/min, 120s reaches 96 and enters cold (<=96, approved boundary rule).
        // The former <90 threshold could not trigger even after a full 300s rain.
        public float coldThreshold = 96f;
        public float severeThreshold = 70f;
        public float severeHpPerMin = 1.5f;
    }

    [Serializable]
    public sealed class S2WeaponsConfig
    {
        public float pistolDamage = 15f;
        public float pistolRange = 14f;
        public float fireInterval = 1.5f;
        public float meleeRange = 2.3f;
        public float meleeInterval = 1f;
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
        public float hp = 40f;
        public float damage = 15f;
        public float alertRadius = 4f;
        public float windupSeconds = 1f;
        public float pounceSpeed = 5f;
        public float pounceSeconds = 0.6f;
        public float chaseSeconds = 6f;
        public float chaseSpeed = 2.8f;
        public float rainAttractFactor = 2f;
        public float respawnSeconds = 90f;
        public float contactRange = 1.3f;
        public int dropAmmo = 3;
        public int dropScrap = 1;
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
        public Vector3 localAnchor = new Vector3(-2f, 0.3f, 3f);
    }

    [Serializable]
    public sealed class S2AreasConfig
    {
        public Vector2 shallowsCenter = new Vector2(3f, 4f);
        public float shallowsRadius = 3f;
        public Vector2 poiCenter = new Vector2(8f, 8f);
        public float poiRadius = 3f;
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
        public S1RecipeDefinition[] recipes = Array.Empty<S1RecipeDefinition>();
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
        public static List<string> Validate(S2ConfigData c) =>
            Validate(c, S1ConfigRuntime.Current, S0RuntimeConfig.Current);

        // Explicit dependencies also allow asset validation without changing runtime singletons.
        public static List<string> Validate(S2ConfigData c, S1ConfigData s1, S0ConfigData world)
        {
            var errors = new List<string>();
            if (c == null) { errors.Add("config.null"); return errors; }
            if (c.schemaVersion != 1) errors.Add("config.version");
            if (string.IsNullOrWhiteSpace(c.buildId)) errors.Add("config.buildId");
            if (s1 == null) errors.Add("dependencies.s1");
            if (world == null) errors.Add("dependencies.s0");

            var w = c.weather;
            if (w == null || !Finite(w.firstRainEarliest) || w.firstRainEarliest < 480f) errors.Add("weather.firstRain");
            if (w == null || !Finite(w.warnSeconds) || w.warnSeconds < 30f ||
                w.warnSeconds > w.firstRainEarliest || w.warnSeconds > w.clearDurationMin) errors.Add("weather.warn");
            if (w == null || !Finite(w.rainDurationMin) || !Finite(w.rainDurationMax) ||
                w.rainDurationMin < 120f || w.rainDurationMax > 300f || w.rainDurationMin > w.rainDurationMax)
                errors.Add("weather.rainDuration");
            if (w == null || !Finite(w.clearDurationMin) || !Finite(w.clearDurationMax) ||
                w.clearDurationMin < 480f || w.clearDurationMax > 900f || w.clearDurationMin > w.clearDurationMax)
                errors.Add("weather.clearDuration");
            if (w == null || !Finite(w.rainAttractFactor) || w.rainAttractFactor < 1f)
                errors.Add("weather.rainAttractFactor");

            var cold = c.cold;
            if (cold == null || !Positive(cold.tempMax) || cold.tempMax > 100f) errors.Add("cold.tempMax");
            if (cold == null || !Finite(cold.rainDrainPerMin) || cold.rainDrainPerMin < 1f || cold.rainDrainPerMin > 2f)
                errors.Add("cold.rainDrain");
            if (cold == null || !Finite(cold.coldThreshold) || !Finite(cold.severeThreshold) ||
                cold.coldThreshold <= cold.severeThreshold || cold.severeThreshold <= 0f ||
                cold.coldThreshold >= cold.tempMax)
                errors.Add("cold.thresholds");
            if (cold == null || !Finite(cold.coatDrainPerMin) || cold.coatDrainPerMin < 0f ||
                cold.coatDrainPerMin >= cold.rainDrainPerMin) errors.Add("cold.coatDrain");
            if (cold == null || !Positive(cold.recoverPerMin)) errors.Add("cold.recover");
            if (cold == null || !Positive(cold.fireRecoverPerMin) || cold.fireRecoverPerMin <= cold.rainDrainPerMin ||
                !Positive(cold.fireRadius)) errors.Add("cold.fire");
            if (cold == null || !Positive(cold.severeHpPerMin)) errors.Add("cold.severeHp");
            if (cold != null && w != null &&
                cold.tempMax - cold.rainDrainPerMin * w.rainDurationMax / 60f > cold.coldThreshold)
                errors.Add("cold.unreachableWarning");

            var wp = c.weapons;
            if (wp == null || wp.magSize < 1 || wp.startingAmmo < 0 || !Positive(wp.pistolDamage) ||
                !Positive(wp.pistolRange) || !Positive(wp.fireInterval) || !Positive(wp.reloadSeconds) ||
                !Positive(wp.meleeRange) || !Positive(wp.meleeInterval) || wp.meleeRange >= wp.pistolRange)
                errors.Add("weapons.config");

            var amb = c.ambusher;
            if (amb == null || !Finite(amb.windupSeconds) || amb.windupSeconds < 0.7f) errors.Add("ambusher.windup");
            if (amb == null || !Positive(amb.hp) || !Positive(amb.damage)) errors.Add("ambusher.stats");
            if (amb == null || !Positive(amb.alertRadius) || !Positive(amb.contactRange) ||
                amb.contactRange >= amb.alertRadius || (wp != null && amb.contactRange >= wp.meleeRange))
                errors.Add("ambusher.range");
            if (amb == null || !Positive(amb.pounceSpeed) || !Positive(amb.chaseSpeed) ||
                amb.pounceSpeed < amb.chaseSpeed || !Positive(amb.pounceSeconds) || !Positive(amb.chaseSeconds) ||
                amb.pounceSeconds > amb.chaseSeconds) errors.Add("ambusher.movement");
            if (amb == null || !Positive(amb.respawnSeconds) || !Finite(amb.rainAttractFactor) || amb.rainAttractFactor < 1f ||
                amb.respawnSeconds / amb.rainAttractFactor < amb.windupSeconds)
                errors.Add("ambusher.respawn");
            if (amb == null || amb.dropAmmo < 0 || amb.dropScrap < 0) errors.Add("ambusher.drops");
            if (amb != null && w != null && amb.rainAttractFactor != w.rainAttractFactor)
                errors.Add("weather.ambusherAttractMismatch");

            var dodge = c.dodge;
            if (dodge == null || !Positive(dodge.staminaCost) || !Positive(dodge.duration) ||
                !Finite(dodge.speedFactor) || dodge.speedFactor <= 1f || !Positive(dodge.cooldown) ||
                dodge.cooldown < dodge.duration || !Positive(dodge.staminaRegenPerSec) ||
                (s1 != null && dodge.staminaCost > s1.staminaMax))
                errors.Add("dodge.config");

            var vision = c.vision;
            if (vision == null || !Positive(vision.dayRadius) || !Positive(vision.nightRadius) ||
                !Positive(vision.rainRadius) || !Positive(vision.fireRadius) ||
                vision.nightRadius > vision.dayRadius || vision.rainRadius > vision.dayRadius ||
                vision.fireRadius > vision.dayRadius || !Finite(vision.maxDarkness) ||
                vision.maxDarkness < 0f || vision.maxDarkness >= 1f) errors.Add("vision.config");

            var fire = c.campfire;
            // costWood stays float for serialized compatibility; reject fractional/int-overflow costs.
            if (fire == null || !Positive(fire.costWood) || fire.costWood >= int.MaxValue ||
                fire.costWood != Math.Floor(fire.costWood)) errors.Add("campfire.costWood");
            if (fire == null || !Finite(fire.localAnchor.x) || !Finite(fire.localAnchor.y) ||
                !Finite(fire.localAnchor.z)) errors.Add("campfire.anchor");

            var a = c.areas;
            if (a == null || !Positive(a.shallowsRadius) || !Positive(a.poiRadius)) errors.Add("areas.radius");
            if (a == null || !Finite(a.shallowsCenter.x) || !Finite(a.shallowsCenter.y) ||
                !Finite(a.poiCenter.x) || !Finite(a.poiCenter.y)) errors.Add("areas.center");
            if (a != null && amb != null &&
                (Vector2.Distance(a.shallowsCenter, a.poiCenter) <= a.shallowsRadius + a.poiRadius ||
                 Vector2.Distance(a.shallowsCenter, a.poiCenter) <= amb.alertRadius)) errors.Add("areas.safeRoute");
            if (world != null)
            {
                if (fire != null && !Inside(fire.localAnchor.x, fire.localAnchor.z, world)) errors.Add("campfire.bounds");
                if (a != null && (!Inside(a.shallowsCenter.x, a.shallowsCenter.y, world) ||
                    !Inside(a.poiCenter.x, a.poiCenter.y, world))) errors.Add("areas.bounds");
            }
            ValidateRecipes(c.recipes, s1, errors);
            var ammo = s1?.items?.FirstOrDefault(x => x != null && x.id == "ammo");
            var scrap = s1?.items?.FirstOrDefault(x => x != null && x.id == "enemy_scrap");
            var wood = s1?.items?.FirstOrDefault(x => x != null && x.id == "wood");
            if (ammo != null && wp != null && (wp.magSize > ammo.maxStack || wp.startingAmmo > ammo.maxStack))
                errors.Add("weapons.ammoStack");
            if (amb != null && ((ammo != null && amb.dropAmmo > ammo.maxStack) ||
                (scrap != null && amb.dropScrap > scrap.maxStack))) errors.Add("ambusher.dropStack");
            if (wood != null && fire != null && (fire.costWood > wood.maxStack ||
                fire.costWood * wood.weight > s1.inventoryCapacity)) errors.Add("campfire.unaffordable");
            return errors;
        }

        private static void ValidateRecipes(S1RecipeDefinition[] recipes, S1ConfigData s1, List<string> errors)
        {
            if (recipes == null) { errors.Add("recipes.null"); return; }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var itemIds = new HashSet<string>((s1?.items ?? Array.Empty<S1ItemDefinition>())
                .Where(x => x != null).Select(x => x.id), StringComparer.Ordinal);
            var facilities = new HashSet<string>((s1?.facilities ?? Array.Empty<S1FacilityDefinition>())
                .Where(x => x != null).Select(x => x.id), StringComparer.Ordinal);
            foreach (var recipe in recipes)
            {
                if (recipe == null) { errors.Add("recipe.null"); continue; }
                if (string.IsNullOrWhiteSpace(recipe.id)) errors.Add("recipe.id.empty");
                else if (!ids.Add(recipe.id)) errors.Add("recipe.id.duplicate:" + recipe.id);
                // S2 crafting is an immediate atomic exchange in this delivery scope.
                // A positive duration must not be silently accepted and then ignored.
                if (!Finite(recipe.productionSeconds) || recipe.productionSeconds != 0f) errors.Add("recipe.productionSeconds");
                if (string.IsNullOrWhiteSpace(recipe.requiredFacility) || !facilities.Contains(recipe.requiredFacility))
                    errors.Add("recipe.facility:" + recipe.id);
                ValidateAmounts(recipe.inputs, itemIds, "recipe.inputs:" + recipe.id, errors);
                ValidateAmounts(recipe.outputs, itemIds, "recipe.outputs:" + recipe.id, errors);
                foreach (var amounts in new[] { recipe.inputs, recipe.outputs })
                {
                    if (amounts == null || s1?.items == null) continue;
                    var weight = 0d;
                    foreach (var amount in amounts)
                    {
                        if (amount == null) continue;
                        var item = s1.items.FirstOrDefault(x => x != null && x.id == amount.itemId);
                        if (item == null) continue;
                        if (amount.quantity > item.maxStack) errors.Add("recipe.stack:" + recipe.id);
                        weight += (double)item.weight * amount.quantity;
                    }
                    if (weight > s1.inventoryCapacity) errors.Add("recipe.capacity:" + recipe.id);
                }
                if (recipe.id == "ammo_pack" || recipe.id == "raincoat")
                {
                    var output = recipe.id == "ammo_pack" ? "ammo" : "raincoat";
                    if (recipe.requiredFacility != "workbench_basic" || recipe.outputs == null || recipe.outputs.Length != 1 ||
                        recipe.outputs[0] == null || recipe.outputs[0].itemId != output)
                        errors.Add("recipe.contract:" + recipe.id);
                }
            }
            foreach (var required in new[] { "ammo_pack", "raincoat" })
                if (!ids.Contains(required)) errors.Add("recipe.missing:" + required);
            foreach (var required in new[] { "wood", "ammo", "raincoat", "enemy_scrap" })
                if (!itemIds.Contains(required)) errors.Add("item.missing:" + required);
        }

        private static void ValidateAmounts(S1Amount[] amounts, HashSet<string> items, string key, List<string> errors)
        {
            if (amounts == null || amounts.Length == 0) { errors.Add(key); return; }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var amount in amounts)
                if (amount == null || string.IsNullOrWhiteSpace(amount.itemId) || !items.Contains(amount.itemId) ||
                    amount.quantity <= 0 || !seen.Add(amount.itemId)) errors.Add(key);
        }

        private static bool Inside(float x, float z, S0ConfigData world) =>
            Finite(x) && Finite(z) && x >= world.minX && x <= world.maxX && z >= world.minZ && z <= world.maxZ;
        private static bool Positive(float v) => Finite(v) && v > 0f;
        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
