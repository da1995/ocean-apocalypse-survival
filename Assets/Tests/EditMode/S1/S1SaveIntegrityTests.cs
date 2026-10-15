using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Aqua.Core;
using Aqua.Data;
using Aqua.S1;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S1
{
    public sealed class S1SaveIntegrityTests
    {
        [Serializable]
        private sealed class Envelope
        {
            public int envelopeVersion = 1;
            public string payload;
            public string checksum;
        }

        private string directory;
        private string path;
        private S1SaveService service;

        [SetUp]
        public void SetUp()
        {
            InitializeConfig();
            directory = Path.Combine(Path.GetTempPath(), "aqua-s1-integrity-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory, "slot.json");
            service = new S1SaveService(path, Array.Empty<string>());
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var file in Directory.GetFiles(directory)) File.Delete(file);
            if (Directory.Exists(path + ".tmp")) Directory.Delete(path + ".tmp");
            Directory.Delete(directory);
            InitializeConfig();
        }

        private static void InitializeConfig()
        {
            Assert.That(S0RuntimeConfig.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json"), out var error), Is.True, error);
            Assert.That(S1ConfigRuntime.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json"), out error), Is.True, error);
        }

        [TestCase(30, 50f)]
        [TestCase(50, 100f)]
        [TestCase(100, 300f)]
        public void OlderBackpackSaveRestoresWeightFromUnlockedTier(int slots, float capacity)
        {
            var data = ValidData();
            data.inventorySlotCapacity = slots;
            var payload = JsonUtility.ToJson(data).Replace("\"inventoryWeightCapacity\":0.0,", "").Replace("\"inventoryWeightCapacity\":0,", "");
            Assert.That(payload, Does.Not.Contain("inventoryWeightCapacity"));
            WriteEnvelope(payload);
            var loaded = service.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            Assert.That(loaded.Data.inventoryWeightCapacity, Is.EqualTo(capacity));
        }

        [Test]
        public void DeletingSlotAlsoDeletesRecoveryFilesAndCannotResumeOldProgress()
        {
            Assert.That(service.Save(ValidData()).Succeeded, Is.True);
            Assert.That(service.Save(ValidData()).Succeeded, Is.True);
            File.WriteAllText(path + ".tmp", "partial-write");
            Assert.That(service.HasFiles, Is.True);
            Assert.That(service.Delete().Succeeded, Is.True);
            Assert.That(new[] { path, path + ".bak", path + ".tmp" }.Any(File.Exists), Is.False);
            Assert.That(service.HasFiles, Is.False);
            Assert.That(service.Load().Code, Is.EqualTo("S1_SAVE_MISSING"));
        }

        [TestCase(20f)]
        [TestCase(999f)]
        [TestCase(-1f)]
        public void InvalidBackpackWeightDoesNotReplaceSavedProgress(float capacity)
        {
            Assert.That(service.Save(ValidData()).Succeeded, Is.True);
            var bytes = File.ReadAllBytes(path);
            var data = ValidData(); data.inventoryWeightCapacity = capacity;
            Assert.That(service.Save(data).Succeeded, Is.False);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path));
        }

        [TestCase("inventory")]
        [TestCase("storage")]
        [TestCase("recoveryItems")]
        [TestCase("recoveryCrate")]
        public void UnknownItemAnywhereIsRejectedWithoutReplacingFile(string container)
        {
            Assert.That(service.Save(ValidData()).Succeeded, Is.True);
            var original = File.ReadAllBytes(path);
            var invalid = ValidData();
            var entries = container == "inventory" ? invalid.inventory : container == "storage" ? invalid.storage :
                container == "recoveryItems" ? invalid.recoveryItems : invalid.recoveryCrate.items;
            entries.Add(new S1InventoryEntry("not_in_config", 1));
            Assert.That(service.Save(invalid).Succeeded, Is.False);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
        }

        [TestCase("wood", 991)]
        [TestCase("hook", 991)]
        [TestCase("wood", int.MaxValue)]
        public void InventoryMustMeetCapacityAndStackLimits(string itemId, int quantity)
        {
            var data = ValidData();
            data.inventory.Add(new S1InventoryEntry(itemId, quantity));
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.inventory"));
        }

        [Test]
        public void StorageRequiresItsFacilityAndHasIndependentCapacity()
        {
            var data = ValidData();
            data.storage.Add(new S1InventoryEntry("wood", 60));
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.storage"));
            AddFacility(data, "storage_basic");
            Assert.That(service.Validate(data).Succeeded, Is.True);
            data.storage[0].quantity = 5000;
            Assert.That(service.Save(data).Succeeded, Is.True);
            Assert.That(service.Load().Data.storage[0].quantity, Is.EqualTo(5000));
            data.storage.Clear();
            data.storage.Add(new S1InventoryEntry("hook", 2));
            Assert.That(service.Validate(data).Succeeded, Is.True);
        }

        [Test]
        public void SlotCapacitiesRoundTripForFutureExpansion()
        {
            var data = ValidData();
            data.inventorySlotCapacity = 24;
            data.storageSlotCapacity = 28;
            Assert.That(service.Save(data).Succeeded, Is.True);
            var loaded = service.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            Assert.That(loaded.Data.inventorySlotCapacity, Is.EqualTo(24));
            Assert.That(loaded.Data.storageSlotCapacity, Is.EqualTo(28));
        }

        [Test]
        public void AggregateRecoveryMayExceedInventoryCapacityAndStackLimit()
        {
            var data = ValidData();
            data.recoveryCrate.active = true;
            data.recoveryCrate.claimed = false;
            data.recoveryClaimed = false;
            data.recoveryItems.Add(new S1InventoryEntry("wood", 250));
            data.recoveryCrate.items.Add(new S1InventoryEntry("wood", 250));
            Assert.That(service.Save(data).Succeeded, Is.True);
            var loaded = service.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            Assert.That(loaded.Data.recoveryCrate.items[0].quantity, Is.EqualTo(250));
        }

        [TestCase(float.NaN, 0f, 1f)]
        [TestCase(float.PositiveInfinity, 0f, 1f)]
        [TestCase(0f, 0f, 0f)]
        [TestCase(0f, 0f, 3f)]
        [TestCase(0f, 1f, 1f)]
        public void FacingMustBeFiniteNormalizedAndHorizontal(float x, float y, float z)
        {
            var data = ValidData();
            data.facing = new Vector3(x, y, z);
            Assert.That(service.Validate(data).Succeeded, Is.False);
        }

        [Test]
        public void FacilitiesMustExistAndRemainAtTheirConfiguredAnchors()
        {
            var data = ValidData();
            data.facilities.Add(new S1FacilityState { facilityId = "made_up", active = true });
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.references"));
            data.facilities.Clear();
            AddFacility(data, "purifier_basic");
            Assert.That(service.Validate(data).Succeeded, Is.True);
            data.facilities[0].position += Vector3.right;
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.references"));
        }

        [Test]
        public void ProductionRequiresRecipeActiveFacilityAndLegalRemainingTime()
        {
            var data = ValidData();
            SetProduction(data, "clean_water_batch", 5f);
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.production"));
            AddFacility(data, "purifier_basic");
            Assert.That(service.Validate(data).Succeeded, Is.True);
            data.production.productionId = "missing_recipe";
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.production"));
            data.production.productionId = "clean_water_batch";
            data.production.remainingSeconds = 1000f;
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.production"));
            data.production.remainingSeconds = 0f;
            data.production.readyToClaim = true;
            Assert.That(service.Validate(data).Succeeded, Is.True, "Completed production may wait for inventory capacity.");
            data.production.active = false;
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.production"));
        }

        [Test]
        public void ConstructionCannotRestoreADuplicateFacilityInProgress()
        {
            var data = ValidData();
            SetProduction(data, "purifier_basic", 4f);
            Assert.That(service.Validate(data).Succeeded, Is.True);
            AddFacility(data, "purifier_basic");
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.production"));
        }

        [Test]
        public void RecoveryPositionAndDeathCountAreValidated()
        {
            var data = ValidData();
            data.deathCount = -1;
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.recovery"));
            data.deathCount = 1;
            data.recoveryCrate.position = new Vector3(999f, 0f, 0f);
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.recovery"));
        }

        [TestCase("\"playerDead\":false,")]
        [TestCase("\"deathCount\":0,")]
        [TestCase("\"hasObtainedPollutedWater\":false,")]
        [TestCase("\"observedNight\":false,")]
        [TestCase("\"nightDeaths\":0,")]
        [TestCase("\"storage\":[],")]
        public void Schema201RequiresNewFieldsInsteadOfDefaultingThem(string fragment)
        {
            var payload = JsonUtility.ToJson(ValidData());
            Assert.That(payload, Does.Contain(fragment));
            WriteEnvelope(payload.Replace(fragment, ""));
            var bytes = File.ReadAllBytes(path);
            Assert.That(service.Load().Succeeded, Is.False);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        }

        [Test]
        public void PreviousSchemaMigrationPreservesS2StateAndDoesNotMarkCrateOwnerDead()
        {
            var data = ValidData();
            data.schemaVersion = S1SaveService.PreviousSchemaVersion;
            data.weatherPhase = "Rain";
            data.weatherRemaining = 42f;
            data.weaponSlot = 2;
            data.magRemaining = 3;
            data.fireCooldown = 0.5f;
            data.meleeCooldown = 0.3f;
            data.reloadRemaining = 1f;
            data.recoveryCrate.active = true;
            data.recoveryCrate.claimed = false;
            data.recoveryItems.Add(new S1InventoryEntry("wood", 2));
            data.recoveryCrate.items.Add(new S1InventoryEntry("wood", 2));
            var payload = JsonUtility.ToJson(data).Replace("\"playerDead\":false,", "").Replace("\"deathCount\":0,", "").Replace("\"storage\":[],", "");
            WriteEnvelope(payload);
            var original = File.ReadAllBytes(path);
            var loaded = service.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            Assert.That(loaded.Data.schemaVersion, Is.EqualTo(201));
            Assert.That(loaded.Data.playerDead, Is.False);
            Assert.That(loaded.Data.storage, Is.Empty);
            Assert.That(loaded.Data.recoveryCrate.position, Is.EqualTo(S1ConfigRuntime.Current.playerSpawnPosition));
            Assert.That(loaded.Data.weatherPhase, Is.EqualTo("Rain"));
            Assert.That(loaded.Data.weatherRemaining, Is.EqualTo(42f));
            Assert.That(loaded.Data.weaponSlot, Is.EqualTo(2));
            Assert.That(loaded.Data.magRemaining, Is.EqualTo(3));
            Assert.That(loaded.Data.reloadRemaining, Is.EqualTo(1f));
            Assert.That(loaded.Data.fireCooldown, Is.EqualTo(0.5f));
            Assert.That(loaded.Data.meleeCooldown, Is.EqualTo(0.3f));
            Assert.That(loaded.Data.recoveryItems[0].quantity, Is.EqualTo(2));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
        }

        [Test]
        public void MissingConfigCannotTurnValidationIntoPermissiveMode()
        {
            S1ConfigRuntime.Initialize(null, out _);
            Assert.That(service.Validate(ValidData()).Message, Is.EqualTo("save.config.unavailable"));
        }

        [Test]
        public void LegacyZeroHpReturnsAliveAtSpawnWithConfiguredRespawnVitals()
        {
            var data = ValidData();
            data.schemaVersion = S1SaveService.PreviousSchemaVersion;
            data.vitals.hp = 0f;
            data.position = new Vector3(8f, 0.15f, 7f);
            WriteEnvelope(JsonUtility.ToJson(data));
            var bytes = File.ReadAllBytes(path);
            var loaded = service.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            Assert.That(loaded.Data.playerDead, Is.False);
            Assert.That(loaded.Data.position, Is.EqualTo(S1ConfigRuntime.Current.playerSpawnPosition));
            Assert.That(loaded.Data.vitals.hp, Is.EqualTo(S1ConfigRuntime.Current.respawnHp));
            Assert.That(loaded.Data.vitals.hunger, Is.EqualTo(S1ConfigRuntime.Current.respawnHunger));
            Assert.That(loaded.Data.vitals.thirst, Is.EqualTo(S1ConfigRuntime.Current.respawnThirst));
            Assert.That(loaded.Data.vitals.stamina, Is.EqualTo(S1ConfigRuntime.Current.respawnStamina));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        }

        [Test]
        public void LegacyRespawnMigrationCannotHideInvalidOriginalVitals()
        {
            var data = ValidData();
            data.schemaVersion = S1SaveService.PreviousSchemaVersion;
            data.vitals.hp = 0f;
            data.vitals.hunger = -1f;
            WriteEnvelope(JsonUtility.ToJson(data));
            Assert.That(service.Load().Succeeded, Is.False);
        }

        [Test]
        public void CurrentSchemaRejectsConflictingRecoveryCopiesAndLegacySingleCopyIsPreserved()
        {
            var data = ValidData();
            data.recoveryCrate.items.Add(new S1InventoryEntry("wood", 2));
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.recovery.mismatch"));
            data.schemaVersion = S1SaveService.PreviousSchemaVersion;
            WriteEnvelope(JsonUtility.ToJson(data));
            var result = service.Load();
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(result.Data.recoveryItems[0].itemId, Is.EqualTo("wood"));
            Assert.That(result.Data.recoveryItems[0].quantity, Is.EqualTo(2));
        }

        [Test]
        public void NightDeathBaselineSurvivesRoundTripAndInconsistentTrackingIsRejected()
        {
            var data = ValidData();
            data.gameSeconds = S1ConfigRuntime.Current.daySeconds + 10f;
            data.observedNight = true;
            data.deathCount = 2;
            data.nightDeaths = 1;
            Assert.That(service.Save(data).Succeeded, Is.True);
            var result = service.Load();
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(result.Data.observedNight, Is.True);
            Assert.That(result.Data.nightDeaths, Is.EqualTo(1));
            Assert.That(result.Data.deathCount, Is.EqualTo(2));
            data.observedNight = false;
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.night"));
            data.observedNight = true;
            data.nightDeaths = 3;
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.night"));
            data.gameSeconds = 0d;
            data.observedNight = false;
            data.nightDeaths = 1;
            Assert.That(service.Validate(data).Succeeded, Is.True, "A daytime state may retain the previous night's death baseline.");
        }

        [Test]
        public void SalvageCooldownRoundTripsAndRejectsUnknownDuplicateOrContradictoryEntries()
        {
            var data = ValidData();
            data.salvageTargets[0].claimed = true;
            data.salvageTargets[0].refreshRemaining = 8f;
            Assert.That(service.Save(data).Succeeded, Is.True);
            var result = service.Load();
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(result.Data.salvageTargets[0].refreshRemaining, Is.EqualTo(8f));
            Assert.That(result.Data.salvageTargets[0].claimed, Is.True);
            data.salvageTargets[0].claimed = false;
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.salvage"));
            data.salvageTargets[0].claimed = true;
            data.salvageTargets[0].refreshRemaining = float.NaN;
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.salvage"));
            data.salvageTargets[0].refreshRemaining = S1ConfigRuntime.Current.salvageCooldown + 1f;
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.salvage"));
            data.salvageTargets[0].refreshRemaining = 8f;
            data.salvageTargets[1].targetId = "S1_Salvage_01";
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.salvage"));
            data.salvageTargets[1].targetId = "unknown_target";
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.salvage"));
            data.salvageTargets = S1SaveData.CreateDefaultSalvageStates();
            data.salvageTargets.RemoveAt(0);
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.salvage"));
        }

        [Test]
        public void MissingSalvageRegistryCannotAcquireFreshDefaultsOnRead()
        {
            var payload = JsonUtility.ToJson(ValidData());
            var start = payload.IndexOf("\"salvageTargets\":", StringComparison.Ordinal);
            var end = payload.IndexOf(']', start) + 1;
            Assert.That(payload[end], Is.EqualTo(','));
            WriteEnvelope(payload.Remove(start, end - start + 1));
            Assert.That(service.Load().Succeeded, Is.False);
        }

        [Test]
        public void SaveWriteFailureAndReadValidationNeverAlterLastGoodFileOrCallerState()
        {
            var data = ValidData();
            var before = JsonUtility.ToJson(data);
            var state = S0WorldState.Current;
            Assert.That(service.Validate(data).Succeeded, Is.True);
            Assert.That(JsonUtility.ToJson(data), Is.EqualTo(before));
            Assert.That(service.Save(data).Succeeded, Is.True);
            var bytes = File.ReadAllBytes(path);
            Assert.That(service.Load().Succeeded, Is.True);
            Assert.That(S0WorldState.Current, Is.EqualTo(state));
            Directory.CreateDirectory(path + ".tmp");
            data.gameSeconds = 500d;
            Assert.That(service.Save(data).Succeeded, Is.False);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        }

        [Test]
        public void DamagedPrimaryRecoversPreviousValidBackupWithoutChangingEitherFile()
        {
            var first = ValidData(); first.gameSeconds = 12d;
            Assert.That(service.Save(first).Succeeded, Is.True);
            var second = ValidData(); second.gameSeconds = 40d;
            Assert.That(service.Save(second).Succeeded, Is.True);
            var backupBytes = File.ReadAllBytes(path + ".bak");
            File.WriteAllText(path, "corrupt-primary");
            var damaged = File.ReadAllBytes(path);
            var loaded = service.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            Assert.That(loaded.Message, Does.Contain("recovered.backup"));
            Assert.That(loaded.Data.gameSeconds, Is.EqualTo(12d));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(damaged));
            Assert.That(File.ReadAllBytes(path + ".bak"), Is.EqualTo(backupBytes));
            File.WriteAllText(path + ".bak", "corrupt-backup");
            Assert.That(service.Load().Succeeded, Is.False);
        }

        [Test]
        public void DamagedPrimaryCannotReplaceTheOnlyValidBackupDuringNextSave()
        {
            var first = ValidData(); first.gameSeconds = 12d;
            Assert.That(service.Save(first).Succeeded, Is.True);
            var second = ValidData(); second.gameSeconds = 40d;
            Assert.That(service.Save(second).Succeeded, Is.True);
            var backupBytes = File.ReadAllBytes(path + ".bak");
            File.WriteAllText(path, "corrupt-primary");
            second.gameSeconds = 70d;
            Assert.That(service.Save(second).Succeeded, Is.True);
            Assert.That(File.ReadAllBytes(path + ".bak"), Is.EqualTo(backupBytes));
            File.Delete(path);
            var loaded = service.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            Assert.That(loaded.Data.gameSeconds, Is.EqualTo(12d));
        }

        private static S1SaveData ValidData() => new S1SaveData
        {
            buildId = "S1-INTEGRITY", position = new Vector3(1f, 0.15f, 2f), facing = Vector3.forward,
            vitals = new S1VitalsData { hp = 80f, hunger = 70f, thirst = 60f, stamina = 90f }
        };

        private static void AddFacility(S1SaveData data, string id)
        {
            var definition = S1ConfigRuntime.Current.facilities.Single(x => x.id == id);
            data.facilities.Add(new S1FacilityState { facilityId = id, active = true, position = definition.localAnchor });
        }

        private static void SetProduction(S1SaveData data, string id, float remaining)
        {
            var config = S1ConfigRuntime.Current;
            var recipe = config.recipes.Single(x => x.id == id);
            var facility = recipe.requiredFacility == "raft" ? config.facilities.Single(x => x.recipeId == id) :
                config.facilities.Single(x => x.id == recipe.requiredFacility);
            data.production = new S1ProductionState
            {
                active = true, productionId = id, remainingSeconds = remaining,
                facilityId = recipe.requiredFacility, anchor = facility.localAnchor, readyToClaim = remaining == 0f
            };
        }

        private void WriteEnvelope(string payload)
        {
            using var sha = SHA256.Create();
            File.WriteAllText(path, JsonUtility.ToJson(new Envelope
            {
                payload = payload,
                checksum = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", "")
            }), Encoding.UTF8);
        }
    }
}
