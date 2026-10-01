using System;
using System.IO;
using System.Linq;
using Aqua.Data;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests
{
    public sealed class S0SampleDataTests
    {
        private S0SampleData sample;
        private string directory;
        private string path;

        [SetUp]
        public void SetUp()
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Samples.json");
            Assert.That(asset, Is.Not.Null);
            Assert.That(S0SampleDataStore.TryReadJson(asset.text, out sample, out var error), Is.True, error);
            directory = Path.Combine(Path.GetTempPath(), "aqua-s0-samples-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory, "sample.json");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var file in Directory.GetFiles(directory)) File.Delete(file);
            Directory.Delete(directory);
        }

        [Test]
        public void RuntimeReaderExposesWoodPollutedWaterAndBasicRecipeDefinitions()
        {
            Assert.That(sample.items.Select(x => x.id), Does.Contain("wood"));
            Assert.That(sample.items.Select(x => x.id), Does.Contain("polluted_water"));
            Assert.That(sample.recipes.Select(x => x.id), Does.Contain("basic_recipe"));
            Assert.That(sample.playerStats.Length, Is.EqualTo(4));
            Assert.That(sample.enemies.Length + sample.regions.Length + sample.drops.Length + sample.buildings.Length, Is.EqualTo(4));
        }

        [Test]
        public void NewStoreInstanceReadsIdenticalPropertiesPositionTimeAndTestItem()
        {
            var before = JsonUtility.ToJson(sample);
            var writer = new S0SampleDataStore();
            for (var i = 0; i < 10; i++) Assert.That(writer.Save(sample, path, out var error), Is.True, error);
            Assert.That(new S0SampleDataStore().Load(path, out var restored, out var readError), Is.True, readError);
            Assert.That(JsonUtility.ToJson(restored), Is.EqualTo(before));
            Assert.That(restored.snapshot.attributes.Single(x => x.statId == "hp").current, Is.EqualTo(80f));
            Assert.That(restored.snapshot.runtimeSeconds, Is.EqualTo(12.5d));
            Assert.That(restored.snapshot.testItemId, Is.EqualTo("wood"));
            Assert.That(restored.snapshot.testItemQuantity, Is.EqualTo(1));
            Assert.That(File.Exists(path + ".tmp"), Is.False);
        }

        [Test]
        public void MissingIdAndUnknownSnapshotReferencesHaveExplicitErrors()
        {
            sample.items[0].id = "";
            Assert.That(S0SampleDataValidator.Validate(sample), Does.Contain("sample.item.id.empty"));
            Assert.That(S0SampleDataValidator.Validate(sample), Does.Contain("sample.snapshot.item.invalid"));
            sample.snapshot.attributes[0].statId = "unknown";
            Assert.That(S0SampleDataValidator.Validate(sample), Does.Contain("sample.attribute.reference.invalid"));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(-1f)]
        [TestCase(101f)]
        public void InvalidBasicAttributesCannotOverwriteGoodSample(float value)
        {
            var store = new S0SampleDataStore();
            Assert.That(store.Save(sample, path, out _), Is.True);
            var original = File.ReadAllBytes(path);
            sample.snapshot.attributes[0].current = value;
            Assert.That(store.Save(sample, path, out _), Is.False);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
        }

        [TestCase("s0_slot0.json")]
        [TestCase("s1_slot0.json")]
        public void SampleStoreCannotWriteEitherPlayerSlot(string name)
        {
            var destination = Path.Combine(directory, name);
            Assert.That(new S0SampleDataStore().Save(sample, destination, out var error), Is.False);
            Assert.That(error, Is.EqualTo("sample.path.invalid"));
            Assert.That(File.Exists(destination), Is.False);
        }

        [Test]
        public void ChangedEnvelopeIsRejectedWithoutRewritingIt()
        {
            var store = new S0SampleDataStore();
            Assert.That(store.Save(sample, path, out _), Is.True);
            File.WriteAllText(path, File.ReadAllText(path).Replace("S0-SAMPLE-1", "S0-SAMPLE-X"));
            var original = File.ReadAllBytes(path);
            Assert.That(store.Load(path, out _, out var error), Is.False);
            Assert.That(error, Is.EqualTo("sample.envelope.invalid"));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
        }
    }
}
