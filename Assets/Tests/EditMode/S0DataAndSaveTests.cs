using System.IO;
using Aqua.Data;
using Aqua.Save;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests
{
    public sealed class S0DataAndSaveTests
    {
        private string testPath;

        [SetUp]
        public void SetUp()
        {
            var configAsset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json");
            Assert.That(configAsset, Is.Not.Null);
            Assert.That(S0RuntimeConfig.Initialize(configAsset, out var configError), Is.True, configError);
            testPath = Path.Combine(Application.temporaryCachePath, "aqua-s0-save-test.json");
            if (File.Exists(testPath)) File.Delete(testPath);
        }

        [TearDown]
        public void TearDown()
        {
            if (File.Exists(testPath)) File.Delete(testPath);
            if (File.Exists(testPath + ".tmp")) File.Delete(testPath + ".tmp");
            S0RuntimeConfig.Initialize((TextAsset)null, out _);
        }

        [Test]
        public void ConfigDefaultsAreValid()
        {
            var errors = S0DataValidator.ValidateConfig(new S0ConfigData());
            Assert.That(errors, Is.Empty);
        }

        [Test]
        public void SaveRoundTripPreservesApprovedFields()
        {
            var service = new S0SaveService();
            var data = new S0SaveData
            {
                buildId = "test-build",
                sceneId = "TestScene",
                position = new S0Vector3Data(new Vector3(1f, 0.15f, 2f)),
                facing = new S0Vector2Data(Vector3.forward),
                runtimeSeconds = 12.5
            };
            Assert.That(service.Save(data, testPath).Code, Is.EqualTo(Aqua.Core.ErrorCode.OK));
            var loaded = service.Load(testPath);
            Assert.That(loaded.Code, Is.EqualTo(Aqua.Core.ErrorCode.OK));
            Assert.That(loaded.Data.sceneId, Is.EqualTo(data.sceneId));
            Assert.That(loaded.Data.position.x, Is.EqualTo(data.position.x).Within(0.01f));
            Assert.That(loaded.Data.runtimeSeconds, Is.EqualTo(data.runtimeSeconds).Within(0.1));
        }

        [Test]
        public void OutOfBoundsPositionIsRejected()
        {
            var service = new S0SaveService();
            var data = new S0SaveData
            {
                buildId = "test-build",
                sceneId = "TestScene",
                position = new S0Vector3Data(new Vector3(100f, 0f, 0f)),
                facing = new S0Vector2Data(Vector3.forward),
                runtimeSeconds = 0d
            };
            Assert.That(service.Save(data, testPath).Code, Is.EqualTo(Aqua.Core.ErrorCode.SAVE_REJECTED));
            Assert.That(File.Exists(testPath), Is.False);
        }

        [Test]
        public void PositionOutsideConfiguredCharacterSafetyMarginIsRejected()
        {
            var service = new S0SaveService();
            var data = new S0SaveData
            {
                buildId = "test-build",
                sceneId = "TestScene",
                position = new S0Vector3Data(new Vector3(11.8f, 0.15f, 0f)),
                facing = new S0Vector2Data(Vector3.forward),
                runtimeSeconds = 0d
            };

            Assert.That(service.Validate(data).Message, Is.EqualTo("save.position.outOfBounds"));
        }
    }
}
