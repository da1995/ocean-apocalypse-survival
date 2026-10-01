using Aqua.Data;
using Aqua.S1;
using Aqua.S2;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S2
{
    public sealed class S2ImmediateRecipeScopeTests
    {
        private static T Read<T>(string stage) => JsonUtility.FromJson<T>(
            AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/" + stage + "/" + stage + "Config.json").text);

        [TestCase(0f, true)]
        [TestCase(0.01f, false)]
        [TestCase(3f, false)]
        [TestCase(-1f, false)]
        public void S2AcceptsOnlyExplicitlyInstantRecipeDurations(float seconds, bool valid)
        {
            var config = Read<S2ConfigData>("S2");
            config.recipes[0].productionSeconds = seconds;
            var errors = S2ConfigValidator.Validate(config, Read<S1ConfigData>("S1"), Read<S0ConfigData>("S0"));
            if (valid) Assert.That(errors, Is.Empty);
            else Assert.That(errors, Does.Contain("recipe.productionSeconds"));
        }
    }
}
