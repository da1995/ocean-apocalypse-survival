using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Aqua.Core;
using Aqua.Data;
using Aqua.Save;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests
{
    public sealed class S0SaveIntegrityTests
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
        private S0SaveService service;

        [SetUp]
        public void SetUp()
        {
            Assert.That(S0RuntimeConfig.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json"), out var error), Is.True, error);
            directory = Path.Combine(Path.GetTempPath(), "aqua-s0-integrity-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory, "slot.json");
            service = new S0SaveService(path);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var file in Directory.GetFiles(directory)) File.Delete(file);
            if (Directory.Exists(path + ".tmp")) Directory.Delete(path + ".tmp");
            Directory.Delete(directory);
            S0RuntimeConfig.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json"), out _);
        }

        [TestCase("Title")]
        [TestCase("Boot")]
        [TestCase("Error")]
        [TestCase("S1Gameplay")]
        [TestCase("not_a_scene")]
        public void OnlyRestorableS0SceneCanBeSaved(string scene)
        {
            var data = ValidData();
            data.sceneId = scene;
            Assert.That(service.Validate(data).Message, Is.EqualTo("save.scene.invalid"));
            Assert.That(File.Exists(path), Is.False);
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        [TestCase(0f)]
        [TestCase(2f)]
        public void InvalidFacingNeverReplacesLastValidSave(float value)
        {
            Assert.That(service.Save(ValidData()).Succeeded, Is.True);
            var original = File.ReadAllBytes(path);
            var invalid = ValidData();
            invalid.facing = new S0Vector2Data { x = value, z = 0f };
            Assert.That(service.Save(invalid).Message, Is.EqualTo("save.facing.invalid"));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
        }

        [Test]
        public void InvalidRuntimeBoundsCannotBypassPositionChecks()
        {
            S0RuntimeConfig.Current.minX = float.NaN;
            Assert.That(service.Validate(ValidData()).Message, Is.EqualTo("save.config.invalid"));
        }

        [Test]
        public void MissingRuntimeDoesNotDefaultToZeroAndLoadNeverRewritesFile()
        {
            var payload = JsonUtility.ToJson(ValidData()).Replace(",\"runtimeSeconds\":12.5", "");
            Assert.That(payload, Does.Not.Contain("runtimeSeconds"));
            WriteEnvelope(payload);
            var original = File.ReadAllBytes(path);
            Assert.That(service.Load().Succeeded, Is.False);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
        }

        [Test]
        public void UnknownEnvelopeVersionIsRejected()
        {
            WriteEnvelope(JsonUtility.ToJson(ValidData()), 2);
            Assert.That(service.Load().Code, Is.EqualTo(ErrorCode.SAVE_CORRUPT));
        }

        [Test]
        public void WriteFailurePreservesPreviousFile()
        {
            Assert.That(service.Save(ValidData()).Succeeded, Is.True);
            var original = File.ReadAllBytes(path);
            Directory.CreateDirectory(path + ".tmp");
            var changed = ValidData();
            changed.runtimeSeconds = 500d;
            Assert.That(service.Save(changed).Code, Is.EqualTo(ErrorCode.SAVE_REJECTED));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
        }

        [Test]
        public void ValidateAndLoadDoNotMutateWorldOrCallerData()
        {
            var data = ValidData();
            var before = JsonUtility.ToJson(data);
            var worldState = S0WorldState.Current;
            Assert.That(service.Validate(data).Succeeded, Is.True);
            Assert.That(JsonUtility.ToJson(data), Is.EqualTo(before));
            Assert.That(service.Save(data).Succeeded, Is.True);
            var bytes = File.ReadAllBytes(path);
            Assert.That(service.Load().Succeeded, Is.True);
            Assert.That(S0WorldState.Current, Is.EqualTo(worldState));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        }

        [Test]
        public void CorruptPrimaryFallsBackToPreviousValidSaveAndTwoCorruptFilesAreRejected()
        {
            Assert.That(service.Save(ValidData()).Succeeded, Is.True);
            var latest = ValidData(); latest.runtimeSeconds = 40d;
            Assert.That(service.Save(latest).Succeeded, Is.True);
            Assert.That(File.Exists(path + ".bak"), Is.True);
            File.WriteAllText(path, "corrupt-primary");
            var damaged = File.ReadAllBytes(path);
            var loaded = service.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            Assert.That(loaded.Message, Does.Contain("recovered.backup"));
            Assert.That(loaded.Data.runtimeSeconds, Is.EqualTo(12.5d));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(damaged), "Recovery is read-only.");
            File.WriteAllText(path + ".bak", "corrupt-backup");
            Assert.That(service.Load().Succeeded, Is.False);
        }

        [Test]
        public void SavingAfterPrimaryDamagePreservesTheOnlyValidBackup()
        {
            Assert.That(service.Save(ValidData()).Succeeded, Is.True);
            var second = ValidData(); second.runtimeSeconds = 40d;
            Assert.That(service.Save(second).Succeeded, Is.True);
            var backupBytes = File.ReadAllBytes(path + ".bak");
            File.WriteAllText(path, "corrupt-primary");
            second.runtimeSeconds = 70d;
            Assert.That(service.Save(second).Succeeded, Is.True);
            Assert.That(File.ReadAllBytes(path + ".bak"), Is.EqualTo(backupBytes));
            File.Delete(path);
            Assert.That(service.Load().Data.runtimeSeconds, Is.EqualTo(12.5d));
        }

        private static S0SaveData ValidData() => new S0SaveData
        {
            buildId = "S0-INTEGRITY", sceneId = "TestScene", runtimeSeconds = 12.5d,
            position = new S0Vector3Data(new Vector3(1f, 0.15f, 2f)), facing = new S0Vector2Data(Vector3.forward)
        };

        private void WriteEnvelope(string payload, int version = 1)
        {
            using var sha = SHA256.Create();
            File.WriteAllText(path, JsonUtility.ToJson(new Envelope
            {
                envelopeVersion = version, payload = payload,
                checksum = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", "")
            }), Encoding.UTF8);
        }
    }
}
