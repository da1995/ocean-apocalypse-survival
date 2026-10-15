using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aqua.Data;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Aqua.S1
{
    [Serializable]
    internal sealed class S1SaveEnvelope
    {
        public int envelopeVersion = 1;
        public string payload;
        public string checksum;
    }

    public readonly struct S1SaveResult
    {
        public readonly bool Succeeded;
        public readonly string Code;
        public readonly string Message;
        public readonly S1SaveData Data;
        public S1SaveResult(bool succeeded, string code, string message, S1SaveData data = null)
        {
            Succeeded = succeeded; Code = code; Message = message; Data = data;
        }
    }

    public sealed class S1SaveService : IS1SaveService
    {
        public const int CurrentSchemaVersion = 201;
        public const int BaseSchemaVersion = 202;
        public static Func<S1SaveData, string> BaseSaveValidator;
        public static Func<string, string> BaseSavePayloadValidator;
        public static Func<S1SaveData, string> OptionalStateValidator;
        public const int PreviousSchemaVersion = 200;
        public const int LegacySchemaVersion = 100;
        private static readonly HashSet<string> SceneSalvageIds = new HashSet<string>(
            S1SaveData.CreateDefaultSalvageStates().Select(x => x.targetId), StringComparer.Ordinal);
        private readonly string pathOverride;
        private readonly string[] commandLineArgs;
        public S1SaveService(string path = null, string[] commandLineArgs = null)
        {
            pathOverride = path;
            this.commandLineArgs = (string[])(commandLineArgs ?? Environment.GetCommandLineArgs()).Clone();
        }
        public string DefaultPath => CommandLineSavePath() ?? Path.Combine(Application.persistentDataPath, "s1_slot0.json");
        public bool HasFiles => File.Exists(Resolve(null)) || File.Exists(Resolve(null) + ".bak");

        public S1SaveResult Save(S1SaveData data, string path = null)
        {
            var valid = Validate(data);
            if (!valid.Succeeded) return valid;
            string temp = null;
            try
            {
                var target = Resolve(path);
                temp = target + ".tmp";
                var payload = JsonUtility.ToJson(data, false);
                var envelope = new S1SaveEnvelope { payload = payload, checksum = Checksum(payload) };
                var dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                WriteDurably(temp, JsonUtility.ToJson(envelope, true));
                if (File.Exists(target))
                {
                    // Never replace the only valid backup with a corrupt primary.
                    var backup = ReadFile(target).Succeeded ? target + ".bak" : null;
                    File.Replace(temp, target, backup);
                }
                else File.Move(temp, target);
                return new S1SaveResult(true, "OK", "save.ok", data);
            }
            catch (Exception ex)
            {
                TryDelete(temp);
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.write:" + ex.GetType().Name);
            }
        }

        public S1SaveResult Load(string path = null)
        {
            try
            {
                var target = Resolve(path);
                var primary = ReadFile(target);
                if (primary.Succeeded || primary.Code == "S1_SAVE_VERSION_UNSUPPORTED") return primary;
                var backup = ReadFile(target + ".bak");
                return backup.Succeeded ? new S1SaveResult(true, "OK", "load.recovered.backup;" + backup.Message, backup.Data) : primary;
            }
            catch (ArgumentException ex) when (ex.ParamName == "-aquaSavePath")
            { return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.path.invalid"); }
            catch (Exception ex) { return new S1SaveResult(false, "S1_SAVE_CORRUPT", "save.read:" + ex.GetType().Name); }
        }

        public S1SaveResult Delete(string path = null)
        {
            try
            {
                var target = Resolve(path);
                var existed = File.Exists(target) || File.Exists(target + ".bak");
                // Delete the whole slot, including recovery files, so Load cannot resurrect it.
                foreach (var file in new[] { target, target + ".bak", target + ".tmp" })
                    if (File.Exists(file)) File.Delete(file);
                return new S1SaveResult(true, "OK", existed ? "save.deleted" : "save.missing");
            }
            catch (ArgumentException ex) when (ex.ParamName == "-aquaSavePath")
            { return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.path.invalid"); }
            catch (Exception ex) { return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.delete:" + ex.GetType().Name); }
        }

        private S1SaveResult ReadFile(string target)
        {
            try
            {
                if (!File.Exists(target)) return new S1SaveResult(false, "S1_SAVE_MISSING", "save.missing");
                var envelope = JsonUtility.FromJson<S1SaveEnvelope>(File.ReadAllText(target, Encoding.UTF8));
                if (envelope == null || envelope.envelopeVersion != 1 ||
                    string.IsNullOrWhiteSpace(envelope.payload) || string.IsNullOrWhiteSpace(envelope.checksum))
                    return new S1SaveResult(false, "S1_SAVE_CORRUPT", "save.envelope.invalid");
                if (!string.Equals(envelope.checksum, Checksum(envelope.payload), StringComparison.OrdinalIgnoreCase))
                    return new S1SaveResult(false, "S1_SAVE_CORRUPT", "save.checksum.invalid");
                // Overwrite an explicit read seed: omitted required fields must not be
                // silently accepted through new-game field initializers. Only the three
                // newly added weapon fields may default to zero in an older schema 200.
                var data = CreateReadSeed();
                JsonUtility.FromJsonOverwrite(envelope.payload, data);
                if (!HasRootMember(envelope.payload, "inventoryWeightCapacity"))
                    data.inventoryWeightCapacity = S1Inventory.BackpackWeightForSlots(data.inventorySlotCapacity);
                var sourceVersion = data.schemaVersion;
                if (sourceVersion < BaseSchemaVersion) data.baseWorld = null;
                if (data.schemaVersion != BaseSchemaVersion && data.schemaVersion != CurrentSchemaVersion && data.schemaVersion != PreviousSchemaVersion &&
                    data.schemaVersion != LegacySchemaVersion)
                    return new S1SaveResult(false, "S1_SAVE_VERSION_UNSUPPORTED", "save.version");
                if (!HasRequiredMembers(envelope.payload))
                    return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.fields");
                if (data.schemaVersion >= CurrentSchemaVersion &&
                    (!HasRootMember(envelope.payload, "playerDead") || !HasRootMember(envelope.payload, "deathCount") ||
                     !HasRootMember(envelope.payload, "hasObtainedPollutedWater") || !HasRootMember(envelope.payload, "storage") ||
                     !HasRootMember(envelope.payload, "observedNight") || !HasRootMember(envelope.payload, "nightDeaths") ||
                     !HasRootMember(envelope.payload, "salvageTargets") || !HasRootMember(envelope.payload, "progressFlags", "nightEncountered") ||
                     !HasSchema201Members(envelope.payload)))
                    return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.fields");
                if (data.schemaVersion == BaseSchemaVersion &&
                    (!HasRootMember(envelope.payload, "baseWorld", "version") ||
                     !HasRootMember(envelope.payload, "baseWorld", "hullHealth") ||
                     !HasRootMember(envelope.payload, "baseWorld", "modules") ||
                     !HasRootMember(envelope.payload, "baseWorld", "jobs") ||
                     !HasRootMember(envelope.payload, "baseWorld", "npcs") ||
                     new[] { "x", "y", "z" }.Any(component => !HasRootMember(envelope.payload, "baseWorld", "hullPosition", component))))
                    return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.base.fields");
                if (data.schemaVersion == BaseSchemaVersion && BaseSavePayloadValidator != null)
                {
                    var payloadError = BaseSavePayloadValidator(envelope.payload);
                    if (!string.IsNullOrWhiteSpace(payloadError))
                        return new S1SaveResult(false, "S1_SAVE_REJECTED", payloadError);
                }
                if (data.schemaVersion < CurrentSchemaVersion)
                {
                    var legacyValidation = Validate(data);
                    if (!legacyValidation.Succeeded) return legacyValidation;
                }
                if (data.schemaVersion == LegacySchemaVersion) MigrateLegacy100(data);
                if (data.schemaVersion == PreviousSchemaVersion) MigrateLegacy200(data);
                var valid = Validate(data);
                return valid.Succeeded ? new S1SaveResult(true, "OK", sourceVersion >= CurrentSchemaVersion ? "load.ok" :
                    "load.ok.migrated:" + sourceVersion + "->" + CurrentSchemaVersion + ";salvage.cooldowns.reset", data) : valid;
            }
            catch (ArgumentException ex) when (ex.ParamName == "-aquaSavePath")
            { return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.path.invalid"); }
            catch (Exception ex) { return new S1SaveResult(false, "S1_SAVE_CORRUPT", "save.read:" + ex.GetType().Name); }
        }

        public S1SaveResult Validate(S1SaveData data)
        {
            if (data == null || (data.schemaVersion != BaseSchemaVersion && data.schemaVersion != CurrentSchemaVersion &&
                data.schemaVersion != PreviousSchemaVersion && data.schemaVersion != LegacySchemaVersion))
                return new S1SaveResult(false, "S1_SAVE_VERSION_UNSUPPORTED", "save.version");
            var config = S1ConfigRuntime.Current;
            var bounds = S0RuntimeConfig.Current;
            if (config == null || bounds == null)
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.config.unavailable");
            if (S0DataValidator.ValidateConfig(bounds).Count != 0 || S1ConfigValidator.Validate(config).Count != 0)
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.config.invalid");
            if (string.IsNullOrWhiteSpace(data.buildId))
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.identity");
            if (!string.Equals(data.sceneId, "S1Gameplay", StringComparison.Ordinal)) return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.scene");
            if (data.vitals == null || data.inventory == null || data.facilities == null || data.recoveryItems == null ||
                data.production == null || data.recoveryCrate == null || data.progressFlags == null)
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.fields");
            if (data.production.remainingSeconds < 0f || !Finite(data.production.remainingSeconds) ||
                data.recoveryCrate.items == null)
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.production");
            if (!InRange(data.vitals.hp, config.hpMax) ||
                !InRange(data.vitals.hunger, config.hungerMax) ||
                !InRange(data.vitals.thirst, config.thirstMax) ||
                !InRange(data.vitals.stamina, config.staminaMax))
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.vitals.numeric");
            if (!ValidEntries(data.inventory) || !ValidEntries(data.recoveryItems) || !ValidEntries(data.recoveryCrate.items) ||
                !ValidFacilities(data.facilities, data.schemaVersion == BaseSchemaVersion))
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.entries");
            if (!Finite(data.position) || !Finite(data.facing) ||
                double.IsNaN(data.gameSeconds) || double.IsInfinity(data.gameSeconds) || data.gameSeconds < 0d ||
                data.salvageCount < 0 || data.returnCount < 0)
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.numeric");
            var facingLength = new Vector2(data.facing.x, data.facing.z).magnitude;
            if (!Finite(facingLength) || facingLength < 0.99f || facingLength > 1.01f || Mathf.Abs(data.facing.y) > 0.0001f)
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.facing");
            if (!(data.baseWorld?.oceanWorld == true ? Aqua.Core.AquaOceanWorld.Contains(data.position, bounds.boundaryMargin) : WithinBounds(data.position, bounds)))
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.bounds");
            if (data.inventorySlotCapacity < config.inventorySlotCapacity || data.inventorySlotCapacity > 100 ||
                data.storageSlotCapacity < (data.storageGridVersion == 0 ? 20 : config.storageSlotCapacity) || data.storageSlotCapacity > 999 ||
                data.storageGridVersion < 0 || data.storageGridVersion > 1)
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.slots");
            var weightCapacity = S1Inventory.BackpackWeightForSlots(data.inventorySlotCapacity);
            if (!Finite(data.inventoryWeightCapacity) || data.inventoryWeightCapacity < 0f ||
                (data.inventoryWeightCapacity != 0f && data.inventoryWeightCapacity != weightCapacity))
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.weight.capacity");
            if (!ValidInventory(data.inventory, config, weightCapacity, data.inventorySlotCapacity, false))
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.inventory");
            if (data.recoveryItems.Concat(data.recoveryCrate.items).Any(x => !config.items.Any(item => item.id == x.itemId)) ||
                !ValidFacilityReferences(data.facilities, config, bounds, data.schemaVersion == BaseSchemaVersion, data.baseWorld?.oceanWorld == true))
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.references");
            if ((data.schemaVersion >= CurrentSchemaVersion || (data.recoveryItems.Count > 0 && data.recoveryCrate.items.Count > 0)) &&
                !SameEntries(data.recoveryItems, data.recoveryCrate.items))
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.recovery.mismatch");
            if (!ValidProduction(data.production, data.facilities, config, data.schemaVersion >= CurrentSchemaVersion))
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.production");
            if (data.schemaVersion >= CurrentSchemaVersion)
            {
                if (data.deathCount < 0)
                    return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.recovery");
                if (data.nightDeaths < 0 || data.nightDeaths > data.deathCount ||
                    data.observedNight != (data.gameSeconds % config.gameDaySeconds >= config.daySeconds))
                    return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.night");
                if (!ValidSalvageTargets(data.salvageTargets, config))
                    return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.salvage");
                if (data.storage == null || !ValidEntries(data.storage) ||
                    !ValidInventory(data.storage, config, config.storageCapacity, data.storageSlotCapacity, false, data.storageGridVersion == 1) ||
                    (data.storage.Count > 0 && !(data.schemaVersion == BaseSchemaVersion
                        ? data.baseWorld?.modules?.Any(module => module != null && module.kind == 2 && module.complete) == true
                        : data.facilities.Any(x => x.active && x.facilityId == "storage_basic"))))
                    return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.storage");
                if (data.deathCount < 0 || !Finite(data.recoveryCrate.position) ||
                    !(data.baseWorld?.oceanWorld == true ? Aqua.Core.AquaOceanWorld.Contains(data.recoveryCrate.position, bounds.boundaryMargin) : WithinBounds(data.recoveryCrate.position, bounds)))
                    return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.recovery");
            }
            if (data.schemaVersion != LegacySchemaVersion)
            {
                if (!InRange(data.vitals.temperature, 100f))
                    return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.temperature");
                if ((data.weatherPhase != "Clear" && data.weatherPhase != "Warning" && data.weatherPhase != "Rain") ||
                    !NonNegative(data.weatherRemaining))
                    return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.weather");
                if ((data.weaponSlot != 1 && data.weaponSlot != 2) || data.ammoCount < 0 || data.magRemaining < 0 ||
                    !Finite(data.reloadRemaining) || (data.reloadRemaining != -1f && data.reloadRemaining < 0f) ||
                    !NonNegative(data.fireCooldown) || !NonNegative(data.meleeCooldown))
                    return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.weapon");
            }
            if (data.schemaVersion != BaseSchemaVersion && (data.storageContainersVersion != 0 ||
                data.storageContainers?.Count > 0 || !string.IsNullOrEmpty(data.selectedStorageContainerId)))
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.storage.containers.version");
            if (data.schemaVersion == BaseSchemaVersion)
            {
                if (!ValidStorageContainers(data, config))
                    return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.storage.containers");
                var baseError = BaseSaveValidator != null ? BaseSaveValidator(data) : "save.base.validator.unavailable";
                if (baseError != null) return new S1SaveResult(false, "S1_SAVE_REJECTED", baseError);
            }
            else if (data.baseWorld != null) return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.base.version");
            if (!string.IsNullOrWhiteSpace(data.s5BasePayload))
            {
                var optionalError = OptionalStateValidator?.Invoke(data) ?? (OptionalStateValidator == null ? "save.optional.validator.unavailable" : null);
                if (optionalError != null) return new S1SaveResult(false, "S1_SAVE_REJECTED", optionalError);
            }
            return new S1SaveResult(true, "OK", "save.valid", data);
        }

        private static bool ValidStorageContainers(S1SaveData data, S1ConfigData config)
        {
            if (data.storageContainersVersion == 0)
                return (data.storageContainers == null || data.storageContainers.Count == 0) &&
                    string.IsNullOrEmpty(data.selectedStorageContainerId);
            if (data.storageContainersVersion != 1 || data.storageGridVersion != 1 || data.storageContainers == null ||
                data.storageContainers.Count == 0 || data.baseWorld?.modules == null) return false;
            var boxes = data.baseWorld.modules.Where(module => module != null && module.kind == 2 && module.complete).ToArray();
            if (boxes.Length != data.storageContainers.Count || data.storageContainers.Any(box => box == null ||
                string.IsNullOrWhiteSpace(box.id) || box.slotCapacity < 25 || box.slotCapacity > 999 ||
                !ValidEntries(box.items) || !ValidInventory(box.items, config, config.storageCapacity, box.slotCapacity, false, true) ||
                !boxes.Any(module => module.id == box.id))) return false;
            if (data.storageContainers.Select(box => box.id).Distinct(StringComparer.Ordinal).Count() != boxes.Length) return false;
            var selected = data.storageContainers.FirstOrDefault(box => box.id == data.selectedStorageContainerId);
            return selected != null && selected.slotCapacity == data.storageSlotCapacity && SameEntries(selected.items, data.storage);
        }

        private static S1SaveData CreateReadSeed() => new S1SaveData
        {
            schemaVersion = 0,
            buildId = null,
            sceneId = null,
            position = new Vector3(float.NaN, float.NaN, float.NaN),
            facing = new Vector3(float.NaN, float.NaN, float.NaN),
            gameSeconds = double.NaN,
            vitals = new S1VitalsData
            {
                hp = float.NaN, hunger = float.NaN, thirst = float.NaN,
                stamina = float.NaN, temperature = float.NaN
            },
            inventory = null,
            facilities = null,
            recoveryItems = null,
            production = null,
            recoveryCrate = null,
            storage = null,
            deathCount = -1,
            nightDeaths = -1,
            salvageTargets = null,
            progressFlags = null,
            weatherPhase = null,
            weatherRemaining = float.NaN,
            weaponSlot = 0,
            reloadRemaining = float.NaN
        };

        private static void MigrateLegacy100(S1SaveData data)
        {
            // Migration is in memory only. Load never rewrites the original envelope.
            if (data.vitals != null) data.vitals.temperature = 100f;
            data.weatherPhase = "Clear";
            data.weatherRemaining = 480f;
            data.weaponSlot = 1;
            data.ammoCount = 0;
            data.magRemaining = 0;
            data.reloadRemaining = -1f;
            data.fireCooldown = 0f;
            data.meleeCooldown = 0f;
            data.shallowsDiscovered = false;
            data.poiDiscovered = false;
            data.campfireBuilt = false;
            data.schemaVersion = PreviousSchemaVersion;
        }

        private static void MigrateLegacy200(S1SaveData data)
        {
            // A crate is not evidence that its owner is still dead. The previous
            // schema had no player-death field; keep the owner alive on migration.
            data.playerDead = false;
            data.deathCount = 0;
            data.nightDeaths = 0;
            data.storage = new List<S1InventoryEntry>();
            data.salvageTargets = S1SaveData.CreateDefaultSalvageStates();
            var config = S1ConfigRuntime.Current;
            data.observedNight = config != null && data.gameSeconds % config.gameDaySeconds >= config.daySeconds;
            if (data.progressFlags != null) data.progressFlags.nightEncountered = false;
            if (data.recoveryCrate != null)
            {
                data.recoveryCrate.position = config?.playerSpawnPosition ?? Vector3.zero;
                if (data.recoveryItems.Count == 0 && data.recoveryCrate.items.Count > 0)
                    data.recoveryItems = data.recoveryCrate.items.Select(x => new S1InventoryEntry(x.itemId, x.quantity)).ToList();
                else if (data.recoveryCrate.items.Count == 0 && data.recoveryItems.Count > 0)
                    data.recoveryCrate.items = data.recoveryItems.Select(x => new S1InventoryEntry(x.itemId, x.quantity)).ToList();
            }
            data.hasObtainedPollutedWater = new[] { data.inventory, data.recoveryItems, data.recoveryCrate?.items }
                .Where(x => x != null).SelectMany(x => x).Any(x => x != null &&
                    (x.itemId == "polluted_water" || x.itemId == "clean_water") && x.quantity > 0) ||
                (data.facilities != null && data.facilities.Any(x => x != null && x.active && x.facilityId == "purifier_basic"));
            if (config != null && data.vitals != null && data.vitals.hp == 0f)
            {
                data.vitals.hp = config.respawnHp;
                data.vitals.hunger = config.respawnHunger;
                data.vitals.thirst = config.respawnThirst;
                data.vitals.stamina = config.respawnStamina;
                data.vitals.temperature = config.respawnTemperature;
                data.position = config.playerSpawnPosition;
            }
            if (data.production != null && config != null)
            {
                var recipe = config.recipes.FirstOrDefault(x => x.id == data.production.productionId);
                data.production.facilityId = data.production.active ? recipe?.requiredFacility : null;
                data.production.anchor = data.production.active && recipe != null ? ProductionAnchor(recipe, config) : Vector3.zero;
                data.production.readyToClaim = data.production.active && data.production.remainingSeconds == 0f;
            }
            data.schemaVersion = CurrentSchemaVersion;
        }

        private static bool ValidInventory(List<S1InventoryEntry> entries, S1ConfigData config, float capacity, int slotCapacity,
            bool enforceWeightCapacity, bool enforceStackLimit = true)
        {
            if ((enforceStackLimit ? entries.Sum(entry => ((long)entry.quantity + 98) / 99) : entries.Count) > slotCapacity) return false;
            double weight = 0d;
            foreach (var entry in entries)
            {
                var definition = config.items.FirstOrDefault(x => x.id == entry.itemId);
                if (definition == null) return false;
                weight += (double)definition.weight * entry.quantity;
            }
            return !enforceWeightCapacity || weight <= capacity + 0.0001d;
        }

        private static bool SameEntries(List<S1InventoryEntry> left, List<S1InventoryEntry> right) =>
            left.Count == right.Count && left.All(entry => right.Any(other => other.itemId == entry.itemId && other.quantity == entry.quantity));

        private static bool ValidSalvageTargets(List<S1SalvageState> targets, S1ConfigData config)
        {
            if (targets == null) return false;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var target in targets)
            {
                if (target == null || string.IsNullOrWhiteSpace(target.targetId) || !SceneSalvageIds.Contains(target.targetId) ||
                    !ids.Add(target.targetId) || !InRange(target.refreshRemaining, config.salvageCooldown) ||
                    (!target.claimed && target.refreshRemaining != 0f)) return false;
            }
            return ids.SetEquals(SceneSalvageIds);
        }

        private static bool ValidFacilityReferences(List<S1FacilityState> facilities, S1ConfigData config, S0ConfigData bounds, bool movable, bool oceanWorld)
        {
            foreach (var facility in facilities)
            {
                var definition = config.facilities.FirstOrDefault(x => x.id == facility.facilityId);
                if (definition == null || !(oceanWorld ? Aqua.Core.AquaOceanWorld.Contains(facility.position, bounds.boundaryMargin) : WithinBounds(facility.position, bounds)) ||
                    (!movable && Vector3.Distance(facility.position, definition.localAnchor) > S0NumericConstants.PositionTolerance))
                    return false;
            }
            return true;
        }

        private static bool ValidProduction(S1ProductionState production, List<S1FacilityState> facilities, S1ConfigData config, bool strict)
        {
            if (!production.active) return string.IsNullOrEmpty(production.productionId) && production.remainingSeconds == 0f &&
                (!strict || (string.IsNullOrEmpty(production.facilityId) && production.anchor == Vector3.zero && !production.readyToClaim));
            var recipe = config.recipes.FirstOrDefault(x => x.id == production.productionId);
            if (recipe == null || production.remainingSeconds > recipe.productionSeconds + 0.0001f) return false;
            if (!string.IsNullOrEmpty(recipe.requiredFacility) && recipe.requiredFacility != "raft" &&
                !facilities.Any(x => x.active && x.facilityId == recipe.requiredFacility)) return false;
            var building = config.facilities.FirstOrDefault(x => x.recipeId == recipe.id);
            if (building != null && facilities.Any(x => x.active && x.facilityId == building.id)) return false;
            return !strict || (production.facilityId == recipe.requiredFacility && Finite(production.anchor) &&
                Vector3.Distance(production.anchor, ProductionAnchor(recipe, config)) <= S0NumericConstants.PositionTolerance &&
                production.readyToClaim == (production.remainingSeconds == 0f));
        }

        private static Vector3 ProductionAnchor(S1RecipeDefinition recipe, S1ConfigData config)
        {
            var facility = recipe.requiredFacility == "raft"
                ? config.facilities.FirstOrDefault(x => x.recipeId == recipe.id)
                : config.facilities.FirstOrDefault(x => x.id == recipe.requiredFacility);
            return facility?.localAnchor ?? Vector3.zero;
        }

        private static bool WithinBounds(Vector3 position, S0ConfigData bounds) =>
            position.x >= bounds.minX + bounds.boundaryMargin - S0NumericConstants.PositionTolerance &&
            position.x <= bounds.maxX - bounds.boundaryMargin + S0NumericConstants.PositionTolerance &&
            position.z >= bounds.minZ + bounds.boundaryMargin - S0NumericConstants.PositionTolerance &&
            position.z <= bounds.maxZ - bounds.boundaryMargin + S0NumericConstants.PositionTolerance;

        // JsonUtility has no nullable bool support. Inspect member names at the
        // requested object depth so nested keys or text cannot fake a required field.
        private static bool HasRequiredMembers(string payload)
        {
            foreach (var name in new[] { "schemaVersion", "buildId", "sceneId", "position", "facing", "gameSeconds",
                "salvageCount", "returnCount", "vitals", "inventory", "facilities", "production", "recoveryItems", "recoveryCrate", "progressFlags" })
                if (!HasRootMember(payload, name)) return false;
            foreach (var name in new[] { "x", "y", "z" })
                if (!HasRootMember(payload, "position", name) || !HasRootMember(payload, "facing", name)) return false;
            foreach (var name in new[] { "hp", "hunger", "thirst", "stamina" })
                if (!HasRootMember(payload, "vitals", name)) return false;
            foreach (var name in new[] { "active", "productionId", "remainingSeconds" })
                if (!HasRootMember(payload, "production", name)) return false;
            foreach (var name in new[] { "active", "claimed", "items" })
                if (!HasRootMember(payload, "recoveryCrate", name)) return false;
            return true;
        }

        private static bool HasSchema201Members(string payload)
        {
            foreach (var name in new[] { "facilityId", "anchor", "readyToClaim" })
                if (!HasRootMember(payload, "production", name)) return false;
            foreach (var component in new[] { "x", "y", "z" })
                if (!HasRootMember(payload, "production", "anchor", component) ||
                    !HasRootMember(payload, "recoveryCrate", "position", component)) return false;
            return true;
        }

        private static bool HasRootMember(string json, string name, string childName = null, string grandchildName = null)
        {
            var depth = 0;
            for (var i = 0; i < json.Length; i++)
            {
                if (json[i] == '{' || json[i] == '[') { depth++; continue; }
                if (json[i] == '}' || json[i] == ']') { depth--; continue; }
                if (json[i] != '"') continue;
                var start = ++i;
                while (i < json.Length && json[i] != '"')
                {
                    if (json[i] == '\\') i++;
                    i++;
                }
                var end = i;
                var next = i + 1;
                while (next < json.Length && char.IsWhiteSpace(json[next])) next++;
                if (depth != 1 || next >= json.Length || json[next] != ':' || json.Substring(start, end - start) != name) continue;
                if (childName == null) return true;
                next++;
                while (next < json.Length && char.IsWhiteSpace(json[next])) next++;
                if (next >= json.Length || json[next] != '{') return false;
                var objectStart = next;
                var childDepth = 1;
                for (next++; next < json.Length && childDepth > 0; next++)
                {
                    if (json[next] == '"')
                    {
                        for (next++; next < json.Length && json[next] != '"'; next++) if (json[next] == '\\') next++;
                    }
                    else if (json[next] == '{') childDepth++;
                    else if (json[next] == '}') childDepth--;
                }
                return childDepth == 0 && HasRootMember(json.Substring(objectStart, next - objectStart), childName, grandchildName);
            }
            return false;
        }

        private static bool ValidEntries(List<S1InventoryEntry> entries)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
                if (entry == null || string.IsNullOrWhiteSpace(entry.itemId) || entry.quantity <= 0 || !ids.Add(entry.itemId))
                    return false;
            return true;
        }

        private static bool ValidFacilities(List<S1FacilityState> facilities, bool allowMultipleStorage)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var storagePositions = new HashSet<Vector3>();
            foreach (var facility in facilities)
            {
                if (facility == null || string.IsNullOrWhiteSpace(facility.facilityId) ||
                    !Finite(facility.position)) return false;
                var uniqueId = ids.Add(facility.facilityId);
                if (allowMultipleStorage && facility.facilityId == "storage_basic")
                { if (!storagePositions.Add(facility.position)) return false; }
                else if (!uniqueId) return false;
            }
            return true;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
        private static bool NonNegative(float value) => Finite(value) && value >= 0f;
        private static bool InRange(float value, float maximum) => NonNegative(value) && value <= maximum;

        private string CommandLineSavePath()
        {
            string result = null;
            for (var i = 0; i < commandLineArgs.Length; i++)
            {
                if (!string.Equals(commandLineArgs[i], "-aquaSavePath", StringComparison.Ordinal)) continue;
                if (result != null || ++i >= commandLineArgs.Length || string.IsNullOrWhiteSpace(commandLineArgs[i]) ||
                    !Path.IsPathFullyQualified(commandLineArgs[i]) ||
                    !string.Equals(Path.GetExtension(commandLineArgs[i]), ".json", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("-aquaSavePath requires one absolute .json path.", "-aquaSavePath");
                result = Path.GetFullPath(commandLineArgs[i]);
            }
            return result;
        }

        private string Resolve(string path) => string.IsNullOrWhiteSpace(path) ? (string.IsNullOrWhiteSpace(pathOverride) ? DefaultPath : pathOverride) : path;
        private static string Checksum(string payload)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", string.Empty);
        }
        private static void WriteDurably(string path, string json)
        {
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
            using var writer = new StreamWriter(stream, new UTF8Encoding(true), 1024, true);
            writer.Write(json);
            writer.Flush();
            stream.Flush(true);
        }
        private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    }
}
