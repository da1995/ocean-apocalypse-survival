using System.Text.RegularExpressions;
using Aqua.Data;
using Aqua.SceneFlow;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests
{
    public sealed class S0RuntimeConfigTests
    {
        private const string ConfigPath = "Assets/Data/S0/S0Config.json";
        private TextAsset configAsset;

        [SetUp]
        public void SetUp()
        {
            configAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(ConfigPath);
            Assert.That(configAsset, Is.Not.Null, "The S0 config asset must be present in the project.");
        }

        [TearDown]
        public void TearDown()
        {
            S0RuntimeConfig.Initialize((TextAsset)null, out _);
        }

        [Test]
        public void ProjectConfigLoadsAndExposesValidatedValues()
        {
            Assert.That(S0RuntimeConfig.Initialize(configAsset, out var error), Is.True, error);
            Assert.That(S0RuntimeConfig.Status, Is.EqualTo(S0RuntimeConfigStatus.Ready));
            Assert.That(S0RuntimeConfig.Current, Is.Not.Null);
            Assert.That(S0RuntimeConfig.Current.playerMoveSpeed, Is.EqualTo(4f));
            Assert.That(S0RuntimeConfig.Current.cameraDistance, Is.EqualTo(12f));
        }

        [Test]
        public void MissingAssetFailsAndClearsPreviouslyLoadedConfig()
        {
            Assert.That(S0RuntimeConfig.Initialize(configAsset, out _), Is.True);
            Assert.That(S0RuntimeConfig.Initialize((TextAsset)null, out var error), Is.False);
            Assert.That(error, Is.EqualTo("config.asset.missing"));
            Assert.That(S0RuntimeConfig.Current, Is.Null);
            Assert.That(S0RuntimeConfig.Status, Is.EqualTo(S0RuntimeConfigStatus.Failed));
        }

        [Test]
        public void MissingFieldIsNotFilledFromDataDefaults()
        {
            var incomplete = Regex.Replace(configAsset.text, "\\\"stickDeadZone\\\"\\s*:\\s*[^,]+,?", string.Empty);
            Assert.That(S0RuntimeConfig.Initialize(incomplete, out var error), Is.False);
            Assert.That(error, Does.Contain("config.json.fields.invalid:stickDeadZone"));
            Assert.That(S0RuntimeConfig.Current, Is.Null);
        }

        [Test]
        public void InvalidNumericValuesAreRejected()
        {
            var invalid = configAsset.text.Replace("\"playerMoveSpeed\": 4.0", "\"playerMoveSpeed\": 40.0");
            Assert.That(S0RuntimeConfig.Initialize(invalid, out var error), Is.False);
            Assert.That(error, Does.Contain("config.movement.outOfRange"));
            Assert.That(S0RuntimeConfig.Current, Is.Null);
        }

        [Test]
        public void BootstrapAcceptsExplicitConfigAssetInjection()
        {
            var bootstrapObject = new GameObject("S0RuntimeConfigTestBootstrap");
            try
            {
                var bootstrap = bootstrapObject.AddComponent<S0Bootstrap>();
                bootstrap.ConfigureConfigAsset(configAsset);
                Assert.That(bootstrap.ConfigurationAsset, Is.SameAs(configAsset));
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }
    }
}
