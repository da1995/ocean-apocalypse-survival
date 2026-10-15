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
        public float hpRestore;
        public float hungerRestore;
        public float thirstRestore;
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
        // Historical field name: S1 anchors are world-space coordinates.
        public float interactionRadius = 3f;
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
        public float inventoryCapacity = 50f;
        public float storageCapacity = 60f;
        public int inventorySlotCapacity = 10;
        public int storageSlotCapacity = 25;
        public float overweightMaxPenalty = 0.35f;
        public Vector3 playerSpawnPosition = new Vector3(-4f, 0.15f, 2f);
        public float respawnHp = 60f;
        public float respawnHunger = 50f;
        public float respawnThirst = 50f;
        public float respawnStamina = 100f;
        public float respawnTemperature = 100f;
        public float dangerStaminaMultiplier = 0.5f;
        public float recoveryPerSecond = 8f;
        public float gameDaySeconds = 1440f;
        public float daySeconds = 840f;
        public float salvageRange = 10f;
        public float salvageDuration = 3f;
        public float salvageCooldown = 15f;
        public float salvageAimHalfAngle = 30f;
        public float buildInteractionRadius = 6f;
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
        public float weaponRange = 2.3f;
        public float weaponCooldown = 0.45f;
        public float retreatRange = 10f;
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
            if (c.dailyDrain <= 0f || c.dangerThreshold <= c.severeThreshold || c.severeThreshold < 0f ||
                c.dangerThreshold >= Mathf.Min(c.hungerMax, c.thirstMax) || c.severeDamagePerMinute < 0f) errors.Add("config.thresholds.invalid");
            if (!Finite(c.storageCapacity) || c.storageCapacity <= 0f || c.inventoryCapacity <= 0f ||
                c.inventorySlotCapacity <= 0 || c.inventorySlotCapacity > 999 ||
                c.storageSlotCapacity <= 0 || c.storageSlotCapacity > 999 ||
                c.overweightMaxPenalty < 0f || c.overweightMaxPenalty > 0.35f) errors.Add("config.inventory.invalid");
            if (c.gameDaySeconds <= 0f || c.daySeconds <= 0f || c.daySeconds >= c.gameDaySeconds) errors.Add("config.clock.invalid");
            if (c.salvageRange < 8f || c.salvageRange > 12f || c.salvageDuration < 2f || c.salvageDuration > 5f) errors.Add("config.salvage.invalid");
            if (c.enemyAttackWindup < 0.7f || c.enemyHealth < 30f || c.enemyHealth > 45f) errors.Add("config.enemy.invalid");
            if (!Finite(c.playerSpawnPosition) || !InRange(c.respawnHp, c.hpMax) || c.respawnHp <= 0f ||
                !InRange(c.respawnHunger, c.hungerMax) || !InRange(c.respawnThirst, c.thirstMax) ||
                !InRange(c.respawnStamina, c.staminaMax) || !InRange(c.respawnTemperature, 100f)) errors.Add("config.respawn.invalid");
            if (!InRange(c.dangerStaminaMultiplier, 1f) || !Finite(c.recoveryPerSecond) || c.recoveryPerSecond < 0f)
                errors.Add("config.stamina.invalid");
            if (!Finite(c.salvageAimHalfAngle) || c.salvageAimHalfAngle <= 0f || c.salvageAimHalfAngle >= 90f ||
                !Finite(c.salvageCooldown) || c.salvageCooldown <= 0f ||
                !Finite(c.buildInteractionRadius) || c.buildInteractionRadius <= 0f || c.baseRadius <= 0f)
                errors.Add("config.interaction.invalid");
            if (!Finite(c.weaponRange) || c.weaponRange <= 0f || !Finite(c.weaponCooldown) || c.weaponCooldown <= 0f ||
                !Finite(c.retreatRange) || c.retreatRange <= c.weaponRange || c.weaponDamage <= 0f || c.firstNightEnemyLimit < 1 || c.firstNightEnemyLimit > 2)
                errors.Add("config.combat.invalid");
            if (!Finite(c.dayVisionRadius) || !Finite(c.nightVisionRadius) || !Finite(c.lightVisionRadius) ||
                c.nightVisionRadius <= 0f || c.nightVisionRadius >= c.dayVisionRadius || c.lightVisionRadius < c.nightVisionRadius)
                errors.Add("config.vision.invalid");
            errors.AddRange(ValidateIds(c.items, x => x.id, "item"));
            errors.AddRange(ValidateIds(c.recipes, x => x.id, "recipe"));
            errors.AddRange(ValidateIds(c.enemies, x => x.id, "enemy"));
            errors.AddRange(ValidateIds(c.facilities, x => x.id, "facility"));
            if (c.items != null && c.items.Length == 0) errors.Add("item.empty");
            if (c.recipes != null && c.recipes.Length == 0) errors.Add("recipe.empty");
            if (c.enemies != null && c.enemies.Length == 0) errors.Add("enemy.empty");
            if (c.facilities != null && c.facilities.Length == 0) errors.Add("facility.empty");
            var itemIds = new HashSet<string>((c.items ?? Array.Empty<S1ItemDefinition>()).Where(x => x != null).Select(x => x.id), StringComparer.Ordinal);
            var recipeIds = new HashSet<string>((c.recipes ?? Array.Empty<S1RecipeDefinition>()).Where(x => x != null).Select(x => x.id), StringComparer.Ordinal);
            var facilityIds = new HashSet<string>((c.facilities ?? Array.Empty<S1FacilityDefinition>()).Where(x => x != null).Select(x => x.id), StringComparer.Ordinal);
            foreach (var item in c.items ?? Array.Empty<S1ItemDefinition>())
            {
                if (item == null) continue;
                if (!Finite(item.weight) || item.weight < 0f || item.maxStack <= 0 ||
                    !InRange(item.hpRestore, c.hpMax) || !InRange(item.hungerRestore, c.hungerMax) || !InRange(item.thirstRestore, c.thirstMax))
                    errors.Add("item.values.invalid:" + item.id);
                if (string.IsNullOrWhiteSpace(item.source) || string.IsNullOrWhiteSpace(item.purpose)) errors.Add("item.metadata.invalid:" + item.id);
                if (item.polluted && (item.drinkable || item.hpRestore > 0f || item.hungerRestore > 0f || item.thirstRestore > 0f))
                    errors.Add("item.polluted.effect.invalid:" + item.id);
            }
            foreach (var recipe in c.recipes ?? Array.Empty<S1RecipeDefinition>())
            {
                if (recipe == null) continue;
                if (!Finite(recipe.productionSeconds) || recipe.productionSeconds < 0f) errors.Add("recipe.duration.invalid:" + recipe.id);
                ValidateAmounts(recipe.inputs, itemIds, "recipe.inputs:" + recipe.id, errors);
                ValidateAmounts(recipe.outputs, itemIds, "recipe.outputs:" + recipe.id, errors);
                if (string.IsNullOrWhiteSpace(recipe.requiredFacility) ||
                    (recipe.requiredFacility != "raft" && !facilityIds.Contains(recipe.requiredFacility))) errors.Add("recipe.facility.unknown:" + recipe.id);
                if (recipe.inputs != null && recipe.inputs.Length == 0) errors.Add("recipe.inputs.empty:" + recipe.id);
                if (recipe.outputs != null && recipe.outputs.Length == 0 &&
                    !(c.facilities ?? Array.Empty<S1FacilityDefinition>()).Any(f => f != null && f.recipeId == recipe.id)) errors.Add("recipe.outputs.empty:" + recipe.id);
            }
            var anchors = new List<Vector3>();
            foreach (var facility in c.facilities ?? Array.Empty<S1FacilityDefinition>())
            {
                if (facility == null) continue;
                if (!recipeIds.Contains(facility.recipeId)) errors.Add("facility.recipe.unknown:" + facility.id);
                if (!Finite(facility.localAnchor) || !Finite(facility.interactionRadius) || facility.interactionRadius <= 0f)
                    errors.Add("facility.values.invalid:" + facility.id);
                if (anchors.Any(p => Vector3.Distance(p, facility.localAnchor) < 0.01f)) errors.Add("facility.anchor.duplicate:" + facility.id);
                anchors.Add(facility.localAnchor);
            }
            foreach (var enemy in c.enemies ?? Array.Empty<S1EnemyDefinition>())
            {
                if (enemy == null) continue;
                if (!Finite(enemy.health) || enemy.health < 30f || enemy.health > 45f || !Finite(enemy.moveSpeed) || enemy.moveSpeed <= 0f ||
                    !Finite(enemy.attackRange) || enemy.attackRange <= 0f || !Finite(enemy.attackDamage) || enemy.attackDamage <= 0f ||
                    !Finite(enemy.attackWindup) || enemy.attackWindup < 0.7f || enemy.maxFirstNight < 1 || enemy.maxFirstNight > 2)
                    errors.Add("enemy.values.invalid:" + enemy.id);
            }
            return errors;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
        private static bool InRange(float value, float maximum) => Finite(value) && value >= 0f && value <= maximum;

        private static void ValidateAmounts(S1Amount[] amounts, HashSet<string> itemIds, string location, List<string> errors)
        {
            if (amounts == null) { errors.Add(location + ".null"); return; }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var amount in amounts)
            {
                if (amount == null || amount.quantity <= 0 || string.IsNullOrWhiteSpace(amount.itemId))
                { errors.Add(location + ".invalid"); continue; }
                if (!itemIds.Contains(amount.itemId)) errors.Add(location + ".item.unknown:" + amount.itemId);
                if (!seen.Add(amount.itemId)) errors.Add(location + ".item.duplicate:" + amount.itemId);
            }
        }

        private static IEnumerable<string> ValidateIds<T>(IEnumerable<T> values, Func<T, string> selector, string kind)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (values == null) { yield return kind + ".null"; yield break; }
            foreach (var value in values)
            {
                if (value == null) { yield return kind + ".entry.null"; continue; }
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
        public string facilityId;
        public Vector3 anchor;
        public bool readyToClaim;
    }

    [Serializable]
    public sealed class S1SalvageState
    {
        public string targetId;
        public bool claimed;
        public float refreshRemaining;
    }

    [Serializable]
    public sealed class S1RecoveryCrateState
    {
        public bool active;
        public bool claimed;
        public Vector3 position;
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
        public bool nightEncountered;
        public bool returnedToRaft;
        public bool firstNightSurvived;
    }

    [Serializable]
    public sealed class S1SaveData
    {
        public S1BaseWorldData baseWorld;
        public int schemaVersion = 201;
        public string buildId;
        public string sceneId = "S1Gameplay";
        public Vector3 position;
        public Vector3 facing;
        public double gameSeconds;
        public int salvageCount;
        public int returnCount;
        public bool playerDead;
        public int deathCount;
        public bool hasObtainedPollutedWater;
        public bool observedNight;
        public int nightDeaths;
        public bool firstNightSurvived;
        public bool recoveryClaimed = true;
        public S1VitalsData vitals = new S1VitalsData();
        public List<S1InventoryEntry> inventory = new List<S1InventoryEntry>();
        public List<S1InventoryEntry> storage = new List<S1InventoryEntry>();
        public int inventorySlotCapacity = 10;
        // Persisted backpack weight tier. Legacy saves derive this from their slot tier.
        public float inventoryWeightCapacity;
        public int storageSlotCapacity = 25;
        // Absent in older saves: legacy storage counted types instead of 99-item stacks.
        public int storageGridVersion;
        public int storageContainersVersion;
        public string selectedStorageContainerId;
        public List<S1StorageContainerData> storageContainers = new List<S1StorageContainerData>();
        public List<S1SalvageState> salvageTargets = CreateDefaultSalvageStates();
        public List<S1FacilityState> facilities = new List<S1FacilityState>();
        public List<S1InventoryEntry> recoveryItems = new List<S1InventoryEntry>();
        public string weatherPhase = "Clear";
        public float weatherRemaining = 480f;
        public int weaponSlot = 1;
        // Legacy schema 200 reserve-ammo snapshot only; inventory is authoritative.
        // Never infer loaded rounds from this value.
        public int ammoCount;
        public int magRemaining;
        public float reloadRemaining = -1f;
        public float fireCooldown;
        public float meleeCooldown;
        public bool shallowsDiscovered;
        public bool poiDiscovered;
        public bool campfireBuilt;
        public S1ProductionState production = new S1ProductionState();
        public S1RecoveryCrateState recoveryCrate = new S1RecoveryCrateState();
        public S1ProgressFlags progressFlags = new S1ProgressFlags();
        // S4 owns this versioned payload but it travels inside the atomic S1 envelope.
        // Keeping the field opaque preserves the S1/S3 schema contract while allowing
        // S4 to validate and migrate its own MapSaveVersion independently.
        public string s4ExpeditionPayload;
        public string s5BasePayload;

        public static List<S1SalvageState> CreateDefaultSalvageStates() => new List<S1SalvageState>
        {
            new S1SalvageState { targetId = "S1_Salvage_01" },
            new S1SalvageState { targetId = "S1_Salvage_02" },
            new S1SalvageState { targetId = "S1_Salvage_03" },
            new S1SalvageState { targetId = "S1_Salvage_04" },
            new S1SalvageState { targetId = "S1_Salvage_05" },
            new S1SalvageState { targetId = "S2_AmmoBox" },
            new S1SalvageState { targetId = "S2_MedkitCrate" }
        };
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
