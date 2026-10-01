using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aqua.Data;
using Aqua.S1;
using Aqua.S2;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S2
{
    public sealed class S2ConfigRegressionTests
    {
        private S1ConfigData s1;
        private S0ConfigData world;

        private static T Read<T>(string stage) => JsonUtility.FromJson<T>(
            AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/" + stage + "/" + stage + "Config.json").text);

        [SetUp]
        public void SetUp()
        {
            s1 = Read<S1ConfigData>("S1");
            world = Read<S0ConfigData>("S0");
        }

        private List<string> Errors(S2ConfigData c) => S2ConfigValidator.Validate(c, s1, world);

        [Test]
        public void AssetHasValidRecipesAndApprovedCombatTuning()
        {
            var c = Read<S2ConfigData>("S2");
            Assert.That(Errors(c), Is.Empty);
            Assert.That(c.weapons.meleeRange, Is.EqualTo(2.3f));
            Assert.That(c.weapons.meleeInterval, Is.EqualTo(1f));
            Assert.That(c.weapons.fireInterval, Is.EqualTo(1.5f));
            Assert.That(c.ambusher.hp, Is.EqualTo(40f));
            Assert.That(c.ambusher.contactRange, Is.EqualTo(1.3f));
            Assert.That(c.ambusher.dropAmmo, Is.EqualTo(3));
            Assert.That(c.ambusher.dropScrap, Is.EqualTo(1));
            foreach (var hp in new[] { s1.enemyHealth, c.ambusher.hp })
            {
                var shots = Mathf.CeilToInt(hp / c.weapons.pistolDamage);
                Assert.That(shots, Is.EqualTo(3));
                Assert.That((shots - 1) * c.weapons.fireInterval, Is.EqualTo(3f));
            }
            var ammo = c.recipes.Single(x => x.id == "ammo_pack");
            Assert.That(ammo.requiredFacility, Is.EqualTo("workbench_basic"));
            Assert.That(ammo.inputs.Select(x => x.itemId + ":" + x.quantity), Is.EqualTo(new[] { "metal:1" }));
            Assert.That(ammo.outputs.Select(x => x.itemId + ":" + x.quantity), Is.EqualTo(new[] { "ammo:6" }));
            var coat = c.recipes.Single(x => x.id == "raincoat");
            Assert.That(coat.requiredFacility, Is.EqualTo("workbench_basic"));
            Assert.That(coat.inputs.Select(x => x.itemId + ":" + x.quantity), Is.EquivalentTo(new[] { "fiber:4", "plastic:2" }));
            Assert.That(coat.outputs.Select(x => x.itemId + ":" + x.quantity), Is.EqualTo(new[] { "raincoat:1" }));
        }

        [Test]
        public void Vector2JsonCoordinatesPreserveWorldXZ()
        {
            var c = Read<S2ConfigData>("S2");
            Assert.That(c.areas.shallowsCenter, Is.EqualTo(new Vector2(3f, 4f)));
            Assert.That(c.areas.poiCenter, Is.EqualTo(new Vector2(8f, 8f)));
            Assert.That(c.areas.shallowsRadius, Is.EqualTo(3f));
            Assert.That(c.areas.poiRadius, Is.EqualTo(3f));
            Assert.That(c.ambusher.alertRadius, Is.EqualTo(4f));
            var separation = Vector2.Distance(c.areas.shallowsCenter, c.areas.poiCenter);
            Assert.That(separation, Is.GreaterThan(c.areas.shallowsRadius + c.areas.poiRadius));
            Assert.That(separation, Is.GreaterThan(c.ambusher.alertRadius), "Safe collection center stays outside alert range");
        }

        [Test]
        public void EveryScalarFloatRejectsNaNInfinityAndNegativeValues()
        {
            // Reflection keeps the coverage exhaustive when new tuning fields are added.
            foreach (var section in typeof(S2ConfigData).GetFields().Where(f => f.FieldType.Namespace == "Aqua.S2"))
            foreach (var field in section.FieldType.GetFields().Where(f => f.FieldType == typeof(float)))
            foreach (var value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f })
            {
                var c = Read<S2ConfigData>("S2");
                field.SetValue(section.GetValue(c), value);
                Assert.That(Errors(c), Is.Not.Empty, section.Name + "." + field.Name + "=" + value);
            }
        }

        [Test]
        public void EveryVectorComponentRejectsNonFiniteValues()
        {
            foreach (var component in new[] { "x", "y", "z" })
            foreach (var value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                var c = Read<S2ConfigData>("S2");
                object anchor = c.campfire.localAnchor;
                typeof(Vector3).GetField(component).SetValue(anchor, value);
                c.campfire.localAnchor = (Vector3)anchor;
                Assert.That(Errors(c), Does.Contain("campfire.anchor"));
                if (component == "z") continue;
                foreach (var name in new[] { "shallowsCenter", "poiCenter" })
                {
                    c = Read<S2ConfigData>("S2");
                    var field = typeof(S2AreasConfig).GetField(name);
                    var center = field.GetValue(c.areas);
                    typeof(Vector2).GetField(component).SetValue(center, value);
                    field.SetValue(c.areas, center);
                    Assert.That(Errors(c), Does.Contain("areas.center"));
                }
            }
        }

        [Test]
        public void NullSectionsAndMissingDependenciesReturnDiagnostics()
        {
            Assert.That(Errors(null), Does.Contain("config.null"));
            foreach (var section in typeof(S2ConfigData).GetFields().Where(f => !f.FieldType.IsValueType))
            {
                var c = Read<S2ConfigData>("S2");
                section.SetValue(c, null);
                Assert.That(Errors(c), Is.Not.Empty, section.Name);
            }
            Assert.That(S2ConfigValidator.Validate(Read<S2ConfigData>("S2"), null, null),
                Does.Contain("dependencies.s1").And.Contain("dependencies.s0"));
        }

        public static IEnumerable<TestCaseData> InvalidDependencies()
        {
            yield return Invalid("version", c => c.schemaVersion = 2);
            yield return Invalid("build", c => c.buildId = " ");
            yield return Invalid("firstRain", c => c.weather.firstRainEarliest = 479f);
            yield return Invalid("warningOverlap", c => c.weather.warnSeconds = 481f);
            yield return Invalid("shortRain", c => c.weather.rainDurationMin = 119f);
            yield return Invalid("longRain", c => c.weather.rainDurationMax = 301f);
            yield return Invalid("reversedRain", c => c.weather.rainDurationMin = 301f);
            yield return Invalid("longClear", c => c.weather.clearDurationMax = 901f);
            yield return Invalid("reversedClear", c => c.weather.clearDurationMin = 901f);
            yield return Invalid("attractMismatch", c => c.weather.rainAttractFactor = 3f);
            yield return Invalid("thresholdOrder", c => c.cold.severeThreshold = c.cold.coldThreshold);
            yield return Invalid("thresholdMax", c => c.cold.coldThreshold = c.cold.tempMax);
            yield return Invalid("unreachableWarning", c => c.cold.coldThreshold = 89f);
            yield return Invalid("coatNoProtection", c => c.cold.coatDrainPerMin = c.cold.rainDrainPerMin);
            yield return Invalid("fireCannotRecover", c => c.cold.fireRecoverPerMin = c.cold.rainDrainPerMin);
            yield return Invalid("magazine", c => c.weapons.magSize = 0);
            yield return Invalid("ammo", c => c.weapons.startingAmmo = -1);
            yield return Invalid("ammoOverflow", c => c.weapons.startingAmmo = int.MaxValue);
            yield return Invalid("magazineOverflow", c => c.weapons.magSize = int.MaxValue);
            yield return Invalid("meleeRange", c => c.weapons.meleeRange = c.weapons.pistolRange);
            yield return Invalid("meleeInterval", c => c.weapons.meleeInterval = 0f);
            yield return Invalid("contactRange", c => c.ambusher.contactRange = c.ambusher.alertRadius);
            yield return Invalid("dropAmmo", c => c.ambusher.dropAmmo = -1);
            yield return Invalid("dropScrap", c => c.ambusher.dropScrap = -1);
            yield return Invalid("dropOverflow", c => c.ambusher.dropAmmo = int.MaxValue);
            yield return Invalid("pounceSpeed", c => c.ambusher.pounceSpeed = c.ambusher.chaseSpeed - 1f);
            yield return Invalid("pounceDuration", c => c.ambusher.pounceSeconds = c.ambusher.chaseSeconds + 1f);
            yield return Invalid("instantRespawn", c => c.ambusher.respawnSeconds = 0f);
            yield return Invalid("unaffordableDodge", c => c.dodge.staminaCost = 101f);
            yield return Invalid("overlappingDodge", c => c.dodge.cooldown = c.dodge.duration / 2f);
            yield return Invalid("invisibleWorld", c => c.vision.maxDarkness = 1f);
            yield return Invalid("nightBrighterThanDay", c => c.vision.nightRadius = c.vision.dayRadius + 1f);
            yield return Invalid("fractionalWood", c => c.campfire.costWood = 0.5f);
            yield return Invalid("woodOverflow", c => c.campfire.costWood = float.MaxValue);
            yield return Invalid("fireOutOfWorld", c => c.campfire.localAnchor = new Vector3(99f, 0f, 0f));
            yield return Invalid("poiOutOfWorld", c => c.areas.poiCenter = new Vector2(99f, 0f));
            yield return Invalid("overlappingAreas", c => c.areas.poiCenter = c.areas.shallowsCenter);
        }

        private static TestCaseData Invalid(string name, Action<S2ConfigData> mutate) =>
            new TestCaseData(mutate).SetName("Rejects_" + name);

        [TestCaseSource(nameof(InvalidDependencies))]
        public void InvalidRangeOrCrossDependencyIsRejected(Action<S2ConfigData> mutate)
        {
            var c = Read<S2ConfigData>("S2");
            mutate(c);
            Assert.That(Errors(c), Is.Not.Empty);
        }

        [Test]
        public void InvalidRecipeIdsAmountsFacilitiesAndTimesAreRejectedWithoutThrowing()
        {
            var mutations = new Action<S2ConfigData>[]
            {
                c => c.recipes = Array.Empty<S1RecipeDefinition>(),
                c => c.recipes[0] = null,
                c => c.recipes[0].id = " ",
                c => c.recipes[0].id = "raincoat",
                c => c.recipes[0].requiredFacility = "unknown",
                c => c.recipes[0].requiredFacility = "purifier_basic",
                c => c.recipes[0].productionSeconds = float.NaN,
                c => c.recipes[0].productionSeconds = float.PositiveInfinity,
                c => c.recipes[0].productionSeconds = float.NegativeInfinity,
                c => c.recipes[0].productionSeconds = -1f,
                c => c.recipes[0].inputs = null,
                c => c.recipes[0].outputs = Array.Empty<S1Amount>(),
                c => c.recipes[0].inputs[0] = null,
                c => c.recipes[0].outputs[0] = null,
                c => c.recipes[0].inputs[0].itemId = "unknown",
                c => c.recipes[0].outputs[0].itemId = "metal",
                c => c.recipes[0].inputs[0].quantity = 0,
                c => c.recipes[0].outputs[0].quantity = -1,
                c => c.recipes[0].outputs[0].quantity = int.MaxValue,
                c => c.recipes[0].inputs = new[] { c.recipes[0].inputs[0], c.recipes[0].inputs[0] }
            };
            foreach (var mutate in mutations)
            {
                var c = Read<S2ConfigData>("S2");
                mutate(c);
                Assert.That(Errors(c), Is.Not.Empty);
            }
            s1.items = s1.items.Where(x => x.id != "ammo").ToArray();
            Assert.That(Errors(Read<S2ConfigData>("S2")), Does.Contain("item.missing:ammo"));
        }

        [Test]
        public void ApprovedColdThresholdReachesInclusiveBoundaryAt120Seconds()
        {
            var c = Read<S2ConfigData>("S2");
            var atMin = c.cold.tempMax - c.cold.rainDrainPerMin * c.weather.rainDurationMin / 60f;
            var atMax = c.cold.tempMax - c.cold.rainDrainPerMin * c.weather.rainDurationMax / 60f;
            Assert.That(atMin, Is.EqualTo(c.cold.coldThreshold));
            Assert.That(atMax, Is.LessThan(c.cold.coldThreshold));
            Assert.That(atMax, Is.GreaterThan(c.cold.severeThreshold));
        }
    }
}
