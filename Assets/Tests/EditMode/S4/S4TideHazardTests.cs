using System;
using Aqua.S4;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using System.Linq;

namespace Aqua.Tests.S4
{
    public sealed class S4TideHazardTests
    {
        private S4TideHazardDefinition definition;
        private S4RegionLifecycle regions;
        private S4DamageTarget hull;
        private S4TideHazardRuntime hazard;

        [SetUp]
        public void SetUp()
        {
            definition = JsonUtility.FromJson<S4TideHazardDefinition>(AssetDatabase.LoadAssetAtPath<TextAsset>(
                "Assets/Data/S4/S4ShallowsHazard.json").text);
            definition.normalSeconds = 2f; definition.warningSeconds = 3f; definition.lowTideSeconds = 12f;
            definition.contactGraceSeconds = 2f; definition.damageIntervalSeconds = 1f;
            regions = new S4RegionLifecycle();
            regions.BeginLoad(S4RegionIds.Shallows); regions.CompleteLoad(S4RegionIds.Shallows);
            regions.Activate(S4RegionIds.Shallows);
            hull = new S4DamageTarget("test.hull", 100f);
            hazard = new S4TideHazardRuntime(definition, regions, hull);
        }
        private void Advance(double seconds, bool exposed, double step = 0.25d)
        {
            while (seconds > 1e-9d)
            {
                var delta = Math.Min(seconds, step);
                Assert.That(hazard.TryAdvance(delta, exposed, out var error), Is.True, error);
                seconds -= delta;
            }
        }

        [Test]
        public void BaselineConfigMatchesFrozenContentAndHasRealTimeWarnings()
        {
            var config = JsonUtility.FromJson<S4TideHazardDefinition>(AssetDatabase.LoadAssetAtPath<TextAsset>(
                "Assets/Data/S4/S4ShallowsHazard.json").text);
            var content = JsonUtility.FromJson<S4RegionContentDatabase>(AssetDatabase.LoadAssetAtPath<TextAsset>(
                "Assets/Data/S4/S4RegionContent.json").text);
            Assert.That(config.Validate(content), Is.Empty);
            Assert.That(config.normalSeconds, Is.EqualTo(40f));
            Assert.That(config.warningSeconds, Is.EqualTo(20f));
            Assert.That(config.contactGraceSeconds, Is.EqualTo(6f));
            config.escapeRouteId = "wrong.route";
            Assert.That(config.Validate(content), Is.Not.Empty);
        }
        [Test]
        public void NormalAndWarningPhasesCannotCauseDamage()
        {
            Advance(2d, true);
            Assert.That(hazard.Phase, Is.EqualTo(S4TidePhase.Warning));
            Assert.That(hazard.SecondsUntilPhaseChange, Is.EqualTo(3d));
            Advance(3d, true);
            Assert.That(hazard.Phase, Is.EqualTo(S4TidePhase.LowTide));
            Assert.That(hull.Health, Is.EqualTo(100f));
            Assert.That(hazard.MovementMultiplier, Is.EqualTo(1f));
        }
        [Test]
        public void ContactGraceThenIntervalMustElapseBeforeFirstDamage()
        {
            Advance(5d, true); Advance(2d, true);
            Assert.That(hull.Health, Is.EqualTo(100f));
            Assert.That(hazard.MovementMultiplier, Is.EqualTo(0.45f));
            Advance(0.75d, true);
            Assert.That(hull.Health, Is.EqualTo(100f));
            Advance(0.25d, true);
            Assert.That(hull.Health, Is.EqualTo(96f));
        }
        [Test]
        public void LateArrivalReceivesAFullContactWarning()
        {
            Advance(8d, false); Advance(0.25d, true);
            Assert.That(hazard.ContactWarningSeconds, Is.EqualTo(1.75d));
            Advance(2.5d, true);
            Assert.That(hull.Health, Is.EqualTo(100f));
            Advance(0.25d, true);
            Assert.That(hull.Health, Is.EqualTo(96f));
        }
        [Test]
        public void SafeRouteClearsSlowdownAndPendingDamageImmediately()
        {
            Advance(7.75d, true);
            Assert.That(hazard.TryAdvance(0d, false, out _), Is.True);
            Assert.That(hazard.MovementMultiplier, Is.EqualTo(1f));
            Advance(2d, false);
            Assert.That(hull.Health, Is.EqualTo(100f));
            Advance(2.75d, true);
            Assert.That(hull.Health, Is.EqualTo(100f), "Re-entry requires another warning and interval.");
        }
        [Test]
        public void LowTideEndRestoresNormalMovementAndClearsExposure()
        {
            Advance(17d, true);
            Assert.That(hazard.Phase, Is.EqualTo(S4TidePhase.Normal));
            Assert.That(hazard.ExposureSeconds, Is.Zero);
            Assert.That(hazard.MovementMultiplier, Is.EqualTo(1f));
        }
        [Test]
        public void HibernateAndOtherActiveRegionFreezeTimeAndHealth()
        {
            Advance(8d, true);
            regions.Hibernate(S4RegionIds.Shallows);
            var saved = JsonUtility.ToJson(hazard.Capture());
            Advance(3d, true);
            Assert.That(hazard.Phase, Is.EqualTo(S4TidePhase.Dormant));
            Assert.That(JsonUtility.ToJson(hazard.Capture()), Is.EqualTo(saved));
            Assert.That(hull.Health, Is.EqualTo(96f));
            regions.BeginLoad(S4RegionIds.Mangrove); regions.CompleteLoad(S4RegionIds.Mangrove);
            regions.Activate(S4RegionIds.Mangrove); Advance(3d, true);
            Assert.That(hull.Health, Is.EqualTo(96f));
            regions.Hibernate(S4RegionIds.Mangrove); regions.Activate(S4RegionIds.Shallows);
            Advance(1d, true);
            Assert.That(hull.Health, Is.EqualTo(92f));
        }
        [Test]
        public void EnvironmentDamageAndDeathGoThroughTheFrozenContractOnce()
        {
            hull = new S4DamageTarget("test.hull", 8f);
            hazard = new S4TideHazardRuntime(definition, regions, hull);
            var deaths = 0; S4DeathEvent death = default;
            hull.Died += value => { deaths++; death = value; };
            Advance(10d, true);
            Assert.That(hull.IsDead, Is.True); Assert.That(deaths, Is.EqualTo(1));
            Assert.That(death.DamageType, Is.EqualTo(S4DamageType.Environment));
            Assert.That(death.SourceId, Is.EqualTo("hazard:shallows:tidal_grounding"));
            var saved = JsonUtility.ToJson(hazard.Capture());
            Advance(30d, true);
            Assert.That(deaths, Is.EqualTo(1)); Assert.That(JsonUtility.ToJson(hazard.Capture()), Is.EqualTo(saved));
            Assert.That(hazard.TryRestore(hazard.Capture(), out _), Is.True);
        }
        [TestCase(-1d)]
        [TestCase(1.01d)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void InvalidOrOversizedStepIsRejectedWithoutMutation(double delta)
        {
            var before = JsonUtility.ToJson(hazard.Capture());
            Assert.That(hazard.TryAdvance(delta, true, out var error), Is.False);
            Assert.That(error, Is.EqualTo(S4TideHazardRuntime.InvalidStep));
            Assert.That(JsonUtility.ToJson(hazard.Capture()), Is.EqualTo(before));
            Assert.That(hull.Health, Is.EqualTo(100f));
        }
        [Test]
        public void StepPartitionDoesNotChangeDamageAndExposure()
        {
            Advance(10d, true, 0.25d);
            var exposure = hazard.ExposureSeconds; var health = hull.Health;
            hull = new S4DamageTarget("test.hull", 100f);
            hazard = new S4TideHazardRuntime(definition, regions, hull);
            Advance(10d, true, 0.1d);
            Assert.That(hull.Health, Is.EqualTo(health));
            Assert.That(hazard.ExposureSeconds, Is.EqualTo(exposure).Within(1e-7d));
        }
        [Test]
        public void JsonSnapshotPreservesTheNextTickAndDoesNotRestoreHullHealth()
        {
            Advance(7.5d, true);
            var snapshot = JsonUtility.FromJson<S4TideHazardSnapshot>(JsonUtility.ToJson(hazard.Capture()));
            hazard = new S4TideHazardRuntime(definition, regions, hull);
            Assert.That(hazard.TryRestore(snapshot, out var error), Is.True, error);
            Advance(0.5d, true);
            Assert.That(hull.Health, Is.EqualTo(96f));
            Assert.That(hazard.TryRestore(snapshot, out error), Is.True, error);
            Assert.That(hull.Health, Is.EqualTo(96f), "The hazard never heals or overwrites the target.");
        }
        [TestCase("version")]
        [TestCase("region")]
        [TestCase("hazard")]
        [TestCase("profile")]
        [TestCase("target")]
        [TestCase("elapsed")]
        [TestCase("exposure")]
        [TestCase("remainder")]
        [TestCase("safe")]
        public void InvalidSnapshotRollsBackAtomically(string corruption)
        {
            Advance(7.5d, true);
            var before = JsonUtility.ToJson(hazard.Capture());
            var snapshot = hazard.Capture();
            switch (corruption)
            {
                case "version": snapshot.version = 2; break;
                case "region": snapshot.regionId = S4RegionIds.Mangrove; break;
                case "hazard": snapshot.hazardId = "other"; break;
                case "profile": snapshot.profileId += ".preview"; break;
                case "target": snapshot.targetId = "other.hull"; break;
                case "elapsed": snapshot.elapsedSeconds = double.NaN; break;
                case "exposure": snapshot.exposureSeconds = 100d; break;
                case "remainder": snapshot.damageRemainderSeconds = -1d; break;
                case "safe": snapshot.inDanger = false; break;
            }
            Assert.That(hazard.TryRestore(snapshot, out var error), Is.False);
            Assert.That(error, Is.EqualTo(S4TideHazardRuntime.InvalidSnapshot));
            Assert.That(JsonUtility.ToJson(hazard.Capture()), Is.EqualTo(before));
        }
        [Test]
        public void ConstructorCopiesConfigAndRejectsUnsafeTimings()
        {
            definition.damagePerTick = 50f; Advance(8d, true);
            Assert.That(hull.Health, Is.EqualTo(96f));
            definition.warningSeconds = 0.25f;
            Assert.Throws<ArgumentException>(() => new S4TideHazardRuntime(definition, regions, hull));
        }
        [Test]
        public void NewTechnicalSceneHasResolvedReferencesAndNoProductionSceneDependencies()
        {
            const string path = "Assets/Scenes/S4/S4ShallowsHazardGraybox.unity";
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var roots = scene.GetRootGameObjects();
                var controllers = roots.SelectMany(root => root.GetComponentsInChildren<S4ShallowsHazardGrayboxController>(true)).ToArray();
                Assert.That(controllers, Has.Length.EqualTo(1));
                Assert.That(controllers[0].Status, Is.EqualTo("Technical Graybox - not final art"));
                var serialized = new SerializedObject(controllers[0]);
                foreach (var reference in new[] { "hazardData", "regionData", "controls", "region", "actor", "viewCamera" })
                    Assert.That(serialized.FindProperty(reference).objectReferenceValue, Is.Not.Null, reference);
                Assert.That(roots.SelectMany(root => root.GetComponentsInChildren<Component>(true)).Any(component => component == null), Is.False);
                var dependencies = AssetDatabase.GetDependencies(path, true);
                Assert.That(dependencies.Any(dependency => dependency.StartsWith("Assets/Scenes/S1/") ||
                    dependency.StartsWith("Assets/Prefabs/S3/") || dependency.StartsWith("Assets/Art/S3/")), Is.False);
                Assert.That(roots.SelectMany(root => root.GetComponentsInChildren<S4GrayboxRegion>(true)).Select(region => region.RegionId),
                    Is.EquivalentTo(new[] { S4RegionIds.Shallows }));
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }
    }
}
