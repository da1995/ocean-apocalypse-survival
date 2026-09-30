using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Aqua.S1
{
    public enum S1Phase { NewGame, Salvage, Purifier, Crafting, Encounter, Return, Night, Complete, Dead }
    public enum S1DayPhase { Day, Night }

    [Serializable]
    public sealed class S1ItemDefinition
    {
        public string id;
        public float weight;
        public int maxStack = 99;
        public string source;
        public string purpose;
        public bool drinkable;
        public bool polluted;
    }

    [Serializable]
    public sealed class S1Amount
    {
        public string itemId;
        public int quantity;
    }

    [Serializable]
    public sealed class S1RecipeDefinition
    {
        public string id;
        public S1Amount[] inputs = Array.Empty<S1Amount>();
        public S1Amount[] outputs = Array.Empty<S1Amount>();
        public float productionSeconds;
        public string requiredFacility;
    }

    [Serializable]
    public sealed class S1EnemyDefinition
    {
        public string id;
        public float health;
        public float moveSpeed;
        public float attackRange;
        public float attackDamage;
        public float attackWindup;
        public int maxFirstNight;
    }

    [Serializable]
    public sealed class S1FacilityDefinition
    {
        public string id;
        public string recipeId;
        public string displayName;
        public Vector3 localAnchor;
        public float interactionRadius = 2f;
    }

    [Serializable]
    public sealed class S1ConfigData
    {
        public int schemaVersion = 1;
        public string buildId = "S1-LOCAL";
        public float hpMax = 100f;
        public float hungerMax = 100f;
        public float thirstMax = 100f;
        public float staminaMax = 100f;
        public float dailyDrain = 35f;
        public float dangerThreshold = 20f;
        public float severeThreshold = 5f;
        public float severeDamagePerMinute = 1.5f;
        public float inventoryCapacity = 20f;
        public float overweightMaxPenalty = 0.35f;
        public float gameDaySeconds = 1440f;
        public float daySeconds = 840f;
        public float salvageRange = 10f;
        public float salvageDuration = 3f;
        public float salvageCooldown = 15f;
        public float baseRadius = 3f;
        public float nightVisionRadius = 9f;
        public float dayVisionRadius = 18f;
        public float lightVisionRadius = 14f;
        public float enemyHealth = 40f;
        public float enemyDamage = 20f;
        public float enemyAttackWindup = 0.9f;
        public float enemyAttackRange = 1.6f;
        public float enemyMoveSpeed = 2.6f;
        public float weaponDamage = 7f;
        public int firstNightEnemyLimit = 1;
        public S1ItemDefinition[] items = Array.Empty<S1ItemDefinition>();
        public S1RecipeDefinition[] recipes = Array.Empty<S1RecipeDefinition>();
        public S1EnemyDefinition[] enemies = Array.Empty<S1EnemyDefinition>();
        public S1FacilityDefinition[] facilities = Array.Empty<S1FacilityDefinition>();
    }

    public static class S1ConfigValidator
    {
        public static IReadOnlyList<string> Validate(S1ConfigData c)
        {
            var errors = new List<string>();
            if (c == null) { errors.Add("config.null"); return errors; }
            if (c.schemaVersion <= 0 || string.IsNullOrWhiteSpace(c.buildId)) errors.Add("config.identity.invalid");
            if (!Finite(c.hpMax) || !Finite(c.hungerMax) || !Finite(c.thirstMax) || !Finite(c.staminaMax) ||
                !Finite(c.dailyDrain) || !Finite(c.dangerThreshold) || !Finite(c.severeThreshold) ||
                !Finite(c.severeDamagePerMinute) || !Finite(c.inventoryCapacity) || !Finite(c.overweightMaxPenalty) ||
                !Finite(c.gameDaySeconds) || !Finite(c.daySeconds) || !Finite(c.salvageRange) || !Finite(c.salvageDuration) ||
                !Finite(c.salvageCooldown) || !Finite(c.baseRadius) || !Finite(c.enemyAttackWindup) ||
                !Finite(c.enemyHealth) || !Finite(c.weaponDamage)) errors.Add("config.nonfinite");
            if (c.hpMax <= 0f || c.hungerMax <= 0f || c.thirstMax <= 0f || c.staminaMax <= 0f) errors.Add("config.vitals.invalid");
            if (c.dailyDrain <= 0f || c.dangerThreshold <= c.severeThreshold || c.severeThreshold < 0f) errors.Add("config.thresholds.invalid");
            if (c.inventoryCapacity <= 0f || c.overweightMaxPenalty <= 0f || c.overweightMaxPenalty > 0.35f) errors.Add("config.inventory.invalid");
            if (c.gameDaySeconds <= 0f || c.daySeconds <= 0f || c.daySeconds >= c.gameDaySeconds) errors.Add("config.clock.invalid");
            if (c.salvageRange < 8f || c.salvageRange > 12f || c.salvageDuration < 2f || c.salvageDuration > 5f) errors.Add("config.salvage.invalid");
            if (c.enemyAttackWindup < 0.7f || c.enemyHealth < 30f || c.enemyHealth > 45f) errors.Add("config.enemy.invalid");
            errors.AddRange(ValidateIds(c.items, x => x.id, "item"));
            errors.AddRange(ValidateIds(c.recipes, x => x.id, "recipe"));
            errors.AddRange(ValidateIds(c.enemies, x => x.id, "enemy"));
            errors.AddRange(ValidateIds(c.facilities, x => x.id, "facility"));
            if (c.items.Any(x => x == null || !Finite(x.weight) || x.weight < 0f || x.maxStack <= 0)) errors.Add("item.values.invalid");
            if (c.recipes.Any(x => x == null || !Finite(x.productionSeconds) || x.productionSeconds < 0f || x.inputs == null || x.outputs == null || x.inputs.Any(a => a == null || a.quantity <= 0) || x.outputs.Any(a => a == null || a.quantity <= 0))) errors.Add("recipe.values.invalid");
            return errors;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static IEnumerable<string> ValidateIds<T>(IEnumerable<T> values, Func<T, string> selector, string kind)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (values == null) { yield return kind + ".null"; yield break; }
            foreach (var value in values)
            {
                var id = selector(value);
                if (string.IsNullOrWhiteSpace(id)) yield return kind + ".id.empty";
                else if (!set.Add(id)) yield return kind + ".id.duplicate:" + id;
            }
        }
    }

    public static class S1ConfigRuntime
    {
        public static S1ConfigData Current { get; private set; }
        public static bool IsReady => Current != null;
        public static bool Initialize(TextAsset asset, out string error)
        {
            Current = null;
            error = null;
            if (asset == null) { error = "s1.config.missing"; return false; }
            try
            {
                var parsed = JsonUtility.FromJson<S1ConfigData>(asset.text);
                var errors = S1ConfigValidator.Validate(parsed);
                if (errors.Count > 0) { error = string.Join(",", errors); return false; }
                Current = parsed;
                return true;
            }
            catch (Exception ex) { error = "s1.config.parse:" + ex.GetType().Name; return false; }
        }
    }

    [Serializable]
    public sealed class S1InventoryEntry
    {
        public string itemId;
        public int quantity;
        public S1InventoryEntry() { }
        public S1InventoryEntry(string id, int count) { itemId = id; quantity = count; }
    }

    [Serializable]
    public sealed class S1FacilityState
    {
        public string facilityId;
        public Vector3 position;
        public bool active;
    }

    [Serializable]
    public sealed class S1VitalsData
    {
        public float hp;
        public float hunger;
        public float thirst;
        public float stamina;
        public float temperature = 100f;
    }

    [Serializable]
    public sealed class S1ProductionState
    {
        public bool active;
        public string productionId;
        public float remainingSeconds;
    }

    [Serializable]
    public sealed class S1RecoveryCrateState
    {
        public bool active;
        public bool claimed;
        public List<S1InventoryEntry> items = new List<S1InventoryEntry>();
    }

    [Serializable]
    public sealed class S1ProgressFlags
    {
        public bool purifierBuilt;
        public bool workbenchBuilt;
        public bool storageBuilt;
        public bool toolCrafted;
        public bool enemyEncountered;
        public bool enemyResolved;
        public bool returnedToRaft;
        public bool firstNightSurvived;
    }

    [Serializable]
    public sealed class S1SaveData
    {
        public int schemaVersion = 200;
        public string buildId;
        public string sceneId = "S1Gameplay";
        public Vector3 position;
        public Vector3 facing;
        public double gameSeconds;
        public int salvageCount;
        public int returnCount;
        public bool firstNightSurvived;
        public bool recoveryClaimed = true;
        public S1VitalsData vitals = new S1VitalsData();
        public List<S1InventoryEntry> inventory = new List<S1InventoryEntry>();
        public List<S1FacilityState> facilities = new List<S1FacilityState>();
        public List<S1InventoryEntry> recoveryItems = new List<S1InventoryEntry>();
        public string weatherPhase = "Clear";
        public float weatherRemaining;
        public int weaponSlot = 1;
        public int ammoCount;
        public float reloadRemaining;
        public bool shallowsDiscovered;
        public bool poiDiscovered;
        public bool campfireBuilt;
        public S1ProductionState production = new S1ProductionState();
        public S1RecoveryCrateState recoveryCrate = new S1RecoveryCrateState();
        public S1ProgressFlags progressFlags = new S1ProgressFlags();
    }

    public readonly struct S1ActionResult
    {
        public readonly bool Succeeded;
        public readonly string Code;
        public readonly string Message;
        public S1ActionResult(bool succeeded, string code, string message) { Succeeded = succeeded; Code = code; Message = message; }
        public static S1ActionResult Ok(string message = "OK") => new S1ActionResult(true, "OK", message);
        public static S1ActionResult Fail(string code, string message = null) => new S1ActionResult(false, code, message ?? code);
    }
}
