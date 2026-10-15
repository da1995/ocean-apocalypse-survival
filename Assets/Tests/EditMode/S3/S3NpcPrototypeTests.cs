using System.Linq;
using Aqua.Data;
using Aqua.S1;
using Aqua.S3;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S3
{
    /// <summary>
    /// S5-005 scout/guard crew prototypes: recruit whitelist, guard collision mitigation
    /// (clamped so it only reduces wear), and the 2->4 crew save cap round-trip.
    /// </summary>
    public sealed class S3NpcPrototypeTests
    {
        private S3RuntimeConfig config;

        [SetUp]
        public void SetUp()
        {
            var s0Asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json");
            Assert.That(S0RuntimeConfig.Initialize(s0Asset, out var s0Error), Is.True, s0Error);
            var s1Asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            Assert.That(S1ConfigRuntime.Initialize(s1Asset, out var s1Error), Is.True, s1Error);
            S3SaveCodec.RegisterValidator();
            config = S3RuntimeConfig.Load();
        }

        private S3PlacedModuleRecord NewModule() => new S3PlacedModuleRecord("m", S3ModuleKind.Storage, new Vector2Int(0, 0), 0,
            S3WallEdge.North, S3BuildCostCatalog.DefaultCosts(S3ModuleKind.Storage), false, false, true);

        [Test]
        public void GuardMultiplierOnlyReducesCollisionDamageAndNeverAmplifies()
        {
            var full = new S3HullRuntime(config);
            var module = NewModule();
            Assert.That(full.Collide(module), Is.True);
            var baseline = 100f - full.Health; // config.collisionDamage
            Assert.That(baseline, Is.GreaterThan(0f));

            var guarded = new S3HullRuntime(config);
            Assert.That(guarded.Collide(module, 0.5f), Is.True);
            Assert.That(100f - guarded.Health, Is.EqualTo(baseline * 0.5f).Within(0.0001f));

            // Multiplier above 1 is clamped to 1 (cannot be used to amplify damage).
            var clampedHigh = new S3HullRuntime(config);
            Assert.That(clampedHigh.Collide(NewModule(), 4f), Is.True);
            Assert.That(100f - clampedHigh.Health, Is.EqualTo(baseline).Within(0.0001f));

            // Negative multiplier is clamped to 0: a hit still lands and arms the cooldown,
            // but no durability is lost.
            var clampedLow = new S3HullRuntime(config);
            Assert.That(clampedLow.Collide(NewModule(), -2f), Is.True);
            Assert.That(clampedLow.Health, Is.EqualTo(100f));
        }

        [Test]
        public void ScoutAndGuardAreRecruitableWhitelistedPrototypes()
        {
            var npcs = new S3NpcRuntime();
            Assert.That(S3NpcRuntime.IsKnownPrototype("scout"), Is.True);
            Assert.That(S3NpcRuntime.IsKnownPrototype("guard"), Is.True);
            Assert.That(S3NpcRuntime.IsKnownPrototype("stowaway"), Is.False);

            Assert.That(npcs.Recruit("scout", S3NpcRuntime.RescuePosition("scout")), Is.True);
            Assert.That(npcs.Recruit("scout", S3NpcRuntime.RescuePosition("scout")), Is.False, "duplicate rescue rejected");
            Assert.That(npcs.Recruit("guard", S3NpcRuntime.RescuePosition("guard")), Is.True);
            Assert.That(npcs.Recruit("stowaway", S3NpcRuntime.RescuePosition("stowaway")), Is.False, "unknown id rejected");
            Assert.That(npcs.Recruit("guard", S3NpcRuntime.RescuePosition("guard") + new Vector3(10f, 0f, 0f)), Is.False, "out of range rejected");

            Assert.That(npcs.IsStationed("scout"), Is.True);
            npcs.ToggleStation("scout");
            Assert.That(npcs.IsStationed("scout"), Is.False);
        }

        [Test]
        public void CrewSaveRoundTripAcceptsFourPrototypesAndRejectsUnknownOrDuplicate()
        {
            var npcs = new S3NpcRuntime();
            foreach (var id in new[] { "repair_expert", "cook", "scout", "guard" })
                Assert.That(npcs.Recruit(id, S3NpcRuntime.RescuePosition(id)), Is.True, id);

            var world = S3SaveCodec.Capture(new S3ConstructionRuntime(), new S3ProductionQueue(config),
                npcs, new Vector3(-4f, 0f, 2f), 100f);
            var data = new S1SaveData { baseWorld = world };
            Assert.That(world.npcs.Count, Is.EqualTo(4));
            Assert.That(S3SaveCodec.Validate(data), Is.Null, "four whitelisted crew pass the 2->4 cap");

            // Replace one crew member in place (count stays at 4) to isolate the id checks
            // from the count cap, which is evaluated first.
            world.npcs[3] = new S1BaseNpcData { id = "stowaway", stationed = true };
            Assert.That(S3SaveCodec.Validate(data), Is.EqualTo("save.base.npcs"), "unknown crew id rejected");

            world.npcs[3] = new S1BaseNpcData { id = "scout", stationed = true };
            Assert.That(S3SaveCodec.Validate(data), Is.EqualTo("save.base.npcs"), "duplicate crew id rejected");

            // A fifth crew member trips the 2->4 capacity cap before the id checks.
            world.npcs[3] = new S1BaseNpcData { id = "guard", stationed = true };
            world.npcs.Add(new S1BaseNpcData { id = "cook", stationed = true });
            Assert.That(S3SaveCodec.Validate(data), Is.EqualTo("save.base.fields"), "crew count above four rejected");
        }
    }
}
