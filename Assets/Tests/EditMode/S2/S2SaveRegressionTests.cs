using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Aqua.S1;
using Aqua.Data;
using UnityEditor;
using NUnit.Framework;
using UnityEngine;

namespace Aqua.Tests.S2
{
    public sealed class S2SaveRegressionTests
    {
        // A real pre-S2 payload: none of the S2 fields exist in this JSON.
        private const string Legacy100Payload = @"{
            ""schemaVersion"":100,""buildId"":""S1-LOCAL"",""sceneId"":""S1Gameplay"",
            ""position"":{""x"":1,""y"":0.15,""z"":2},""facing"":{""x"":0,""y"":0,""z"":1},
            ""gameSeconds"":1234.5,""salvageCount"":7,""returnCount"":2,
            ""firstNightSurvived"":true,""recoveryClaimed"":false,
            ""vitals"":{""hp"":60,""hunger"":50,""thirst"":40,""stamina"":90},
            ""inventory"":[{""itemId"":""hook"",""quantity"":1},{""itemId"":""wood"",""quantity"":3}],
            ""facilities"":[{""facilityId"":""purifier_basic"",""position"":{""x"":-3,""y"":0.3,""z"":2},""active"":true}],
            ""recoveryItems"":[{""itemId"":""wood"",""quantity"":2}],
            ""production"":{""active"":true,""productionId"":""clean_water_batch"",""remainingSeconds"":12.5},
            ""recoveryCrate"":{""active"":true,""claimed"":false,""items"":[{""itemId"":""wood"",""quantity"":2}]},
            ""progressFlags"":{""purifierBuilt"":true,""enemyEncountered"":true,""enemyResolved"":true,""firstNightSurvived"":true}
        }";

        private static string Legacy200Payload => Legacy100Payload
            .Replace("\"schemaVersion\":100", "\"schemaVersion\":200")
            .Replace("\"stamina\":90", "\"stamina\":90,\"temperature\":84.5")
            .TrimEnd().TrimEnd('}') +
            ",\"weatherPhase\":\"Rain\",\"weatherRemaining\":42,\"weaponSlot\":2,\"ammoCount\":12," +
            "\"reloadRemaining\":0,\"shallowsDiscovered\":true,\"poiDiscovered\":true,\"campfireBuilt\":true}";

        [Serializable]
        private sealed class Envelope
        {
            public int envelopeVersion = 1;
            public string payload;
            public string checksum;
        }

        private string directory;
        private string savePath;
        private S1SaveService service;

        [SetUp]
        public void SetUp()
        {
            Assert.That(S0RuntimeConfig.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json"), out _), Is.True);
            Assert.That(S1ConfigRuntime.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json"), out _), Is.True);
            directory = Path.Combine(Path.GetTempPath(), "aqua-s2-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            savePath = Path.Combine(directory, "slot.json");
            service = new S1SaveService(savePath, Array.Empty<string>());
        }

        [TearDown]
        public void TearDown()
        {
            // Only files created by this test, never a player save or shared test path.
            foreach (var path in Directory.GetFiles(directory)) File.Delete(path);
            Directory.Delete(directory);
        }

        [Test]
        public void RealSchema100MigratesInMemoryWithoutChangingTheOriginalFile()
        {
            Assert.That(Legacy100Payload, Does.Not.Contain("temperature"));
            WriteEnvelope(Legacy100Payload);
            var original = File.ReadAllBytes(savePath);
            var result = service.Load();
            Assert.That(result.Succeeded, Is.True, result.Message);
            var data = result.Data;
            Assert.That(data.schemaVersion, Is.EqualTo(S1SaveService.CurrentSchemaVersion));
            Assert.That(data.observedNight, Is.True);
            Assert.That(data.nightDeaths, Is.Zero);
            Assert.That(data.playerDead, Is.False);
            Assert.That(data.storage, Is.Empty);
            Assert.That(result.Message, Does.Contain("100->" + S1SaveService.CurrentSchemaVersion));
            Assert.That(data.vitals.temperature, Is.EqualTo(100f));
            Assert.That(data.weatherPhase, Is.EqualTo("Clear"));
            Assert.That(data.weatherRemaining, Is.EqualTo(480f));
            Assert.That(data.weaponSlot, Is.EqualTo(1));
            Assert.That(data.reloadRemaining, Is.EqualTo(-1f));
            Assert.That(data.magRemaining, Is.Zero);
            Assert.That(data.fireCooldown, Is.Zero);
            Assert.That(data.meleeCooldown, Is.Zero);
            Assert.That(data.shallowsDiscovered || data.poiDiscovered || data.campfireBuilt, Is.False);
            Assert.That(data.gameSeconds, Is.EqualTo(1234.5));
            Assert.That(data.position, Is.EqualTo(new Vector3(1f, 0.15f, 2f)));
            Assert.That(data.vitals.hp, Is.EqualTo(60f));
            Assert.That(data.inventory[1].quantity, Is.EqualTo(3));
            Assert.That(data.facilities[0].active, Is.True);
            Assert.That(data.production.remainingSeconds, Is.EqualTo(12.5f));
            Assert.That(data.progressFlags.enemyResolved, Is.True);
            Assert.That(data.recoveryItems[0].quantity, Is.EqualTo(2));
            Assert.That(data.recoveryCrate.claimed, Is.False);
            Assert.That(data.recoveryCrate.items[0].quantity, Is.EqualTo(2));
            Assert.That(service.Load().Data.weatherRemaining, Is.EqualTo(480f));
            Assert.That(File.ReadAllBytes(savePath), Is.EqualTo(original));
            Assert.That(File.Exists(savePath + ".tmp"), Is.False);
        }

        [Test]
        public void OldSchema200DoesNotGuessMagazineFromLegacyAmmoCount()
        {
            Assert.That(Legacy200Payload, Does.Not.Contain("magRemaining"));
            WriteEnvelope(Legacy200Payload);
            var original = File.ReadAllBytes(savePath);
            var result = service.Load();
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(result.Data.ammoCount, Is.EqualTo(12));
            Assert.That(result.Data.magRemaining, Is.Zero);
            Assert.That(result.Data.fireCooldown, Is.Zero);
            Assert.That(result.Data.meleeCooldown, Is.Zero);
            Assert.That(result.Data.weaponSlot, Is.EqualTo(2));
            Assert.That(result.Data.reloadRemaining, Is.Zero, "Zero is a pending completion, not the -1 idle sentinel.");
            Assert.That(result.Data.weatherRemaining, Is.EqualTo(42f));
            Assert.That(result.Data.vitals.temperature, Is.EqualTo(84.5f));
            Assert.That(result.Data.inventory.Exists(x => x.itemId == "ammo"), Is.False);
            Assert.That(File.ReadAllBytes(savePath), Is.EqualTo(original));
        }

        [TestCase(-1f)]
        [TestCase(0f)]
        [TestCase(1.25f)]
        public void CurrentSchemaRoundTripsCompleteWeaponAndWorldState(float reloadRemaining)
        {
            var data = ValidData();
            data.weaponSlot = 2;
            data.magRemaining = 3;
            data.ammoCount = 12;
            data.reloadRemaining = reloadRemaining;
            data.fireCooldown = 0.25f;
            data.meleeCooldown = 0.4f;
            data.weatherPhase = "Warning";
            data.weatherRemaining = 17.5f;
            data.vitals.temperature = 68.5f;
            data.shallowsDiscovered = data.poiDiscovered = data.campfireBuilt = true;
            data.inventory.Add(new S1InventoryEntry("ammo", 12));
            Assert.That(service.Save(data).Succeeded, Is.True);
            var result = service.Load();
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(result.Data.weaponSlot, Is.EqualTo(2));
            Assert.That(result.Data.magRemaining, Is.EqualTo(3));
            Assert.That(result.Data.ammoCount, Is.EqualTo(12));
            Assert.That(result.Data.inventory[0].quantity, Is.EqualTo(12));
            Assert.That(result.Data.reloadRemaining, Is.EqualTo(reloadRemaining));
            Assert.That(result.Data.fireCooldown, Is.EqualTo(0.25f));
            Assert.That(result.Data.meleeCooldown, Is.EqualTo(0.4f));
            Assert.That(result.Data.weatherPhase, Is.EqualTo("Warning"));
            Assert.That(result.Data.weatherRemaining, Is.EqualTo(17.5f));
            Assert.That(result.Data.vitals.temperature, Is.EqualTo(68.5f));
            Assert.That(result.Data.shallowsDiscovered && result.Data.poiDiscovered && result.Data.campfireBuilt, Is.True);
        }

        private static IEnumerable<TestCaseData> InvalidS2Fields()
        {
            foreach (var field in new[] { "temperature", "weatherRemaining", "reloadRemaining", "fireCooldown", "meleeCooldown" })
            {
                foreach (var value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -2f })
                    yield return new TestCaseData(field, value).SetName("Reject_" + field + "_" + value);
            }
            yield return new TestCaseData("temperature", 100.1f);
            yield return new TestCaseData("reloadRemaining", -0.5f);
        }

        [TestCaseSource(nameof(InvalidS2Fields))]
        public void RejectsInvalidS2NumbersWithoutReplacingAValidSave(string field, float value)
        {
            Assert.That(service.Save(ValidData()).Succeeded, Is.True);
            var original = File.ReadAllBytes(savePath);
            var data = ValidData();
            if (field == "temperature") data.vitals.temperature = value;
            else typeof(S1SaveData).GetField(field).SetValue(data, value);
            var result = service.Save(data);
            Assert.That(result.Code, Is.EqualTo("S1_SAVE_REJECTED"));
            Assert.That(File.ReadAllBytes(savePath), Is.EqualTo(original));
            Assert.That(File.Exists(savePath + ".tmp"), Is.False);
        }

        [TestCase("weaponSlot", 0)]
        [TestCase("weaponSlot", 3)]
        [TestCase("ammoCount", -1)]
        [TestCase("magRemaining", -1)]
        public void RejectsInvalidWeaponIntegers(string field, int value)
        {
            var data = ValidData();
            typeof(S1SaveData).GetField(field).SetValue(data, value);
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.weapon"));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("Storm")]
        [TestCase("2")]
        [TestCase("rain")]
        public void RejectsInvalidWeatherPhase(string phase)
        {
            var data = ValidData();
            data.weatherPhase = phase;
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.weather"));
        }

        [TestCase("\"weatherPhase\":\"Rain\",")]
        [TestCase("\"weatherRemaining\":42,")]
        [TestCase("\"weaponSlot\":2,")]
        [TestCase("\"reloadRemaining\":0,")]
        [TestCase(",\"temperature\":84.5")]
        public void Schema200DoesNotApplySchema100DefaultsToMissingRequiredFields(string fragment)
        {
            Assert.That(Legacy200Payload, Does.Contain(fragment));
            WriteEnvelope(Legacy200Payload.Replace(fragment, ""));
            var original = File.ReadAllBytes(savePath);
            Assert.That(service.Load().Succeeded, Is.False);
            Assert.That(File.ReadAllBytes(savePath), Is.EqualTo(original));
        }

        [TestCase(1)]
        [TestCase(999)]
        public void DoesNotMigrateS0OrUnknownSchemas(int schema)
        {
            WriteEnvelope(Legacy100Payload.Replace("\"schemaVersion\":100", "\"schemaVersion\":" + schema));
            Assert.That(service.Load().Code, Is.EqualTo("S1_SAVE_VERSION_UNSUPPORTED"));
        }

        [Test]
        public void RejectsBrokenCommonStateWithoutThrowing()
        {
            var data = ValidData();
            data.facing = new Vector3(float.NaN, 0f, 1f);
            Assert.That(service.Validate(data).Succeeded, Is.False);
            data = ValidData();
            data.recoveryCrate.items = null;
            Assert.That(service.Validate(data).Succeeded, Is.False);
            data = ValidData();
            data.facilities.Add(new S1FacilityState { facilityId = "purifier_basic", position = new Vector3(0f, float.PositiveInfinity, 0f) });
            Assert.That(service.Validate(data).Succeeded, Is.False);
            data = ValidData();
            data.inventory.Add(new S1InventoryEntry("wood", 1));
            data.inventory.Add(new S1InventoryEntry("wood", 2));
            Assert.That(service.Validate(data).Succeeded, Is.False);
        }

        [Test]
        public void CommandLineIsolationHonorsExplicitPathPrecedence()
        {
            var isolated = Path.Combine(directory, "isolated.json");
            var perCall = Path.Combine(directory, "per-call.json");
            var args = new[] { "player.exe", "-aquaSavePath", isolated };
            var isolatedService = new S1SaveService(commandLineArgs: args);
            Assert.That(isolatedService.DefaultPath, Is.EqualTo(isolated));
            Assert.That(isolatedService.Save(ValidData()).Succeeded, Is.True);
            Assert.That(File.Exists(isolated), Is.True);
            Assert.That(isolatedService.Load().Succeeded, Is.True);
            var isolatedBytes = File.ReadAllBytes(isolated);
            var overrideService = new S1SaveService(savePath, args);
            Assert.That(overrideService.Save(ValidData()).Succeeded, Is.True);
            Assert.That(File.Exists(savePath), Is.True);
            Assert.That(overrideService.Save(ValidData(), perCall).Succeeded, Is.True);
            Assert.That(File.Exists(perCall), Is.True);
            Assert.That(File.ReadAllBytes(isolated), Is.EqualTo(isolatedBytes));
            Assert.That(new S1SaveService(commandLineArgs: Array.Empty<string>()).DefaultPath,
                Is.EqualTo(Path.Combine(Application.persistentDataPath, "s1_slot0.json")));
        }

        [TestCase(null)]
        [TestCase("relative.json")]
        [TestCase("C:\\isolated.txt")]
        public void InvalidExplicitIsolationPathNeverFallsBackToPlayerSave(string path)
        {
            var args = path == null ? new[] { "-aquaSavePath" } : new[] { "-aquaSavePath", path };
            var invalid = new S1SaveService(commandLineArgs: args);
            Assert.That(invalid.Save(ValidData()).Code, Is.EqualTo("S1_SAVE_REJECTED"));
            Assert.That(invalid.Load().Code, Is.EqualTo("S1_SAVE_REJECTED"));
            Assert.That(new S1SaveService(savePath, args).Save(ValidData()).Succeeded, Is.True,
                "A constructor override must still take precedence.");
        }

        private static S1SaveData ValidData() => new S1SaveData
        {
            buildId = "S2-REGRESSION", facing = Vector3.forward,
            vitals = new S1VitalsData { hp = 60f, hunger = 50f, thirst = 40f, stamina = 90f }
        };

        [Test]
        public void InvalidInventoryFacingAndWorldBoundsCannotOverwriteValidFile()
        {
            Assert.That(service.Save(ValidData()).Succeeded, Is.True);
            var original = File.ReadAllBytes(savePath);
            var invalid = ValidData(); invalid.inventory.Add(new S1InventoryEntry("unknown", 1));
            Assert.That(service.Save(invalid).Succeeded, Is.False);
            invalid = ValidData(); invalid.inventory.Add(new S1InventoryEntry("wood", 991));
            Assert.That(service.Save(invalid).Succeeded, Is.False);
            invalid = ValidData(); invalid.facing = Vector3.zero;
            Assert.That(service.Save(invalid).Succeeded, Is.False);
            invalid = ValidData(); invalid.position = new Vector3(999f, 0f, 0f);
            Assert.That(service.Save(invalid).Succeeded, Is.False);
            Assert.That(File.ReadAllBytes(savePath), Is.EqualTo(original));
        }

        private void WriteEnvelope(string payload)
        {
            using var sha = SHA256.Create();
            var checksum = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", "");
            File.WriteAllText(savePath, JsonUtility.ToJson(new Envelope { payload = payload, checksum = checksum }), Encoding.UTF8);
        }
    }
}
