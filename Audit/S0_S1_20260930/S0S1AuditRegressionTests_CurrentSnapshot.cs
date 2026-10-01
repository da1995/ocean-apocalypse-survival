using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aqua.Core;
using Aqua.Data;
using Aqua.Player;
using Aqua.S1;
using Aqua.Save;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.Audit
{
    // Audit-only contract tests. No production source is modified.
    public sealed class S0S1AuditRegressionTests
    {
        private GameObject root;
        private S1GameManager manager;
        private S0PlayerController player;
        private Transform raft;
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        [SetUp]
        public void Setup()
        {
            Assert.That(S0RuntimeConfig.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json"), out var e0), Is.True, e0);
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            Assert.That(S1ConfigRuntime.Initialize(asset, out var e1), Is.True, e1);
            S0WorldState.Current = GameStateId.Gameplay;
            Time.timeScale = 1f;
            root = new GameObject("AuditFixture");
            var pg = Child("Player");
            pg.AddComponent<CharacterController>();
            player = pg.AddComponent<S0PlayerController>();
            Call(player, "Awake");
            raft = Child("Raft").transform;
            raft.position = new Vector3(-4f, 0f, 2f);
            manager = Child("Manager").AddComponent<S1GameManager>();
            manager.Configure(asset, player, null, raft, Child("Facilities").transform, Child("Enemies").transform,
                new S1SaveService(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aqua-s0-s1-audit-only.json")));
            Call(manager, "Awake");
        }

        [TearDown]
        public void Cleanup()
        {
            Object.DestroyImmediate(root);
            Time.timeScale = 1f;
            S0WorldState.Current = GameStateId.Gameplay;
        }

        private GameObject Child(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform);
            return go;
        }

        private static object Call(object value, string method, params object[] args) =>
            value.GetType().GetMethod(method, Private).Invoke(value, args);
        private static void Set(object value, string field, object data) =>
            value.GetType().GetField(field, Private).SetValue(value, data);
        private List<S1InventoryEntry> Recovery => (List<S1InventoryEntry>)typeof(S1GameManager).GetField("recoveryItems", Private).GetValue(manager);
        private void Facility(string id)
        {
            var list = (List<S1FacilityState>)typeof(S1GameManager).GetField("facilities", Private).GetValue(manager);
            list.Add(new S1FacilityState { facilityId = id, active = true, position = raft.position });
        }
        private S1SalvageTarget Target(string id, Vector3 position, bool water)
        {
            var t = Child(id).AddComponent<S1SalvageTarget>();
            t.transform.position = position;
            t.Configure(id, new[] { new S1Amount { itemId = "wood", quantity = 1 } }, water);
            return t;
        }

        [Test]
        public void A01_WaterGuaranteeMustSurviveDifferentFirstTarget()
        {
            Set(manager, "salvageCount", 1);
            var t = Target("water-source", Vector3.forward, true);
            Assert.That(t.TryBeginClaim(manager), Is.True);
            Assert.That(t.CompleteClaim(manager), Is.True);
            Assert.That(manager.Inventory.Count("polluted_water"), Is.GreaterThan(0), "A non-water first salvage permanently disables the only water source.");
        }

        [Test]
        public void A02_RefreshedWaterSourceMustRemainRenewable()
        {
            var t = Target("water-source", Vector3.forward, true);
            Assert.That(manager.TrySalvageNearest(), Is.True);
            manager.AdvanceGameTimeForTest(3f);
            Assert.That(manager.Inventory.Count("polluted_water"), Is.EqualTo(1));
            manager.Inventory.Clear();
            t.TickRefresh(16f);
            Assert.That(manager.TrySalvageNearest(), Is.True);
            manager.AdvanceGameTimeForTest(3f);
            Assert.That(manager.Inventory.Count("polluted_water"), Is.GreaterThan(0), "Refreshing the source must not remove water from all future harvests.");
        }

        [Test]
        public void A03_NewDeathMustMergeUnclaimedRecovery()
        {
            Recovery.Add(new S1InventoryEntry("metal", 2));
            manager.Inventory.TryAdd("wood", 4, out _);
            manager.ApplyEnemyDamage(1000f);
            Assert.That(Recovery.Where(x => x.itemId == "metal").Sum(x => x.quantity), Is.EqualTo(2), "Previous unclaimed recovery must not be erased.");
        }

        [Test]
        public void A04_DeathMustRespawnAtRaft()
        {
            Assert.That(player.SetSpawnState(new Vector3(7f, 0.15f, 5f), Vector3.forward), Is.True);
            manager.ApplyEnemyDamage(1000f);
            Assert.That(Vector3.Distance(player.Position, raft.position), Is.LessThanOrEqualTo(S1ConfigRuntime.Current.baseRadius), "Death should respawn the player at the raft per ProductRules section 5.");
        }

        [Test]
        public void A05_AliveWithRemainingRecoveryMustStayAliveAfterRestore()
        {
            Recovery.Add(new S1InventoryEntry("metal", 2));
            Assert.That(manager.IsDead, Is.False);
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Message);
            Call(manager, "Restore", saved.Data);
            Assert.That(manager.IsDead, Is.False, "Unclaimed cargo is not the player's death state.");
        }

        [Test]
        public void A06_SaveMustRejectUnknownInventoryId()
        {
            var data = new S1SaveData { buildId = "AUDIT", facing = Vector3.forward };
            data.inventory.Add(new S1InventoryEntry("not_in_config", 1));
            Assert.That(new S1SaveService().Validate(data).Succeeded, Is.False, "Accepted save later fails inventory.Restore and can be overwritten by autosave.");
        }

        [Test]
        public void A07_PurificationMustUseConfiguredDuration()
        {
            Facility("purifier_basic");
            S1ConfigRuntime.Current.recipes.First(x => x.id == "clean_water_batch").productionSeconds = 3f;
            manager.Inventory.TryAdd("polluted_water", 1, out _);
            manager.Inventory.TryAdd("wood", 1, out _);
            Assert.That(manager.TryStartPurification(), Is.True);
            manager.AdvanceGameTimeForTest(3f);
            Assert.That(manager.Inventory.Count("clean_water"), Is.EqualTo(1), "The production recipe duration must control runtime production.");
        }

        [Test]
        public void A08_PurifierInteractionMustRequireFacilityRange()
        {
            Facility("purifier_basic");
            player.SetSpawnState(new Vector3(10f, 0.15f, 10f), Vector3.forward);
            manager.Inventory.TryAdd("polluted_water", 1, out _);
            manager.Inventory.TryAdd("wood", 1, out _);
            Assert.That(manager.TryStartPurification(), Is.False, "E must not operate a raft facility from the far corner of the map.");
        }

        [Test]
        public void A09_HookMustRespectFacingDirection()
        {
            Target("behind", Vector3.back * 2f, false);
            Target("ahead", Vector3.forward * 3f, false);
            player.SetSpawnState(Vector3.zero, Vector3.forward);
            Assert.That(manager.TrySalvageNearest(), Is.True);
            Assert.That(manager.ChannelTargetId, Is.EqualTo("ahead"), "Aiming forward must not collect a closer object behind the player.");
        }

        [Test]
        public void A10_PauseMustCancelSalvageAsReported()
        {
            Target("source", Vector3.forward, false);
            Assert.That(manager.TrySalvageNearest(), Is.True);
            manager.SetPausedForTest(true);
            Assert.That(manager.SalvageChannelRemaining, Is.LessThan(0f), "R023 says pause cancels the channel and releases the target.");
        }

        [Test]
        public void A11_S0SaveMustRejectUnknownScene()
        {
            var data = new S0SaveData { buildId = "AUDIT", sceneId = "MissingScene", position = new S0Vector3Data(Vector3.zero), facing = new S0Vector2Data(Vector3.forward) };
            Assert.That(new S0SaveService().Validate(data).Succeeded, Is.False, "The S0 contract accepts only legal scenes.");
        }

        [Test]
        public void A12_S0SaveMustRejectNonFiniteFacing()
        {
            var data = new S0SaveData { buildId = "AUDIT", sceneId = "TestScene", position = new S0Vector3Data(Vector3.zero), facing = new S0Vector2Data(Vector3.forward) };
            data.facing.x = float.NaN;
            Assert.That(new S0SaveService().Validate(data).Succeeded, Is.False, "NaN bypasses the facing length comparison.");
        }

        [Test]
        public void A13_ConfigMustValidateActualEnemyDefinition()
        {
            S1ConfigRuntime.Current.enemies[0].attackWindup = 0.1f;
            Assert.That(S1ConfigValidator.Validate(S1ConfigRuntime.Current), Is.Not.Empty, "Runtime reads enemies[].attackWindup, not the validated top-level duplicate.");
        }

        [Test]
        public void A14_ClaimingRecoveryMustRestoreGameplayActions()
        {
            player.SetSpawnState(raft.position, Vector3.forward);
            manager.Inventory.TryAdd("wood", 4, out _);
            manager.ApplyEnemyDamage(1000f);
            Assert.That(manager.TryClaimRecoveryForTest(), Is.True);
            Assert.That(manager.IsDead, Is.False, "Recovery must clear the dead flag before normal actions resume.");
        }

        [Test]
        public void A15_FullInventoryMustNotDeleteRecoveryCargo()
        {
            player.SetSpawnState(raft.position, Vector3.forward);
            manager.Inventory.TryAdd("metal", 4, out _);
            manager.ApplyEnemyDamage(1000f);
            manager.Inventory.Clear();
            manager.Inventory.TryAdd("wood", 20, out _);
            Assert.That(manager.TryClaimRecoveryForTest(), Is.True);
            Assert.That(Recovery.Sum(x => x.quantity), Is.EqualTo(2), "Failed inventory additions must remain recoverable.");
        }

        [Test]
        public void A16_SalvageMultiItemGrantMustBeAtomic()
        {
            manager.Inventory.TryAdd("wood", 15, out _);
            var accepted = manager.TryGrantSalvage(new[] {
                new S1Amount { itemId = "plastic", quantity = 6 },
                new S1Amount { itemId = "metal", quantity = 2 }
            });
            Assert.That(accepted, Is.False, "Each item fits independently but their combined weight exceeds capacity.");
            Assert.That(manager.Inventory.Count("plastic"), Is.EqualTo(0));
        }

        [Test]
        public void A17_FullInventoryMustNotLoseCompletedPurification()
        {
            Facility("purifier_basic");
            manager.Inventory.TryAdd("polluted_water", 1, out _);
            manager.Inventory.TryAdd("wood", 1, out _);
            Assert.That(manager.TryStartPurification(), Is.True);
            manager.Inventory.TryAdd("wood", 20, out _);
            manager.AdvanceGameTimeForTest(31f);
            Assert.That(manager.Save().Data.production.active, Is.True, "A blocked output must remain queued until capacity is available.");
        }

        [Test]
        public void A18_EscapingWindupMustAvoidOutOfRangeDamage()
        {
            // No renderer: this checks combat range independently of EditMode material cloning.
            var enemy = Child("AuditEnemy").AddComponent<S1Enemy>();
            enemy.Configure(manager);
            Set(enemy, "attacking", true);
            Set(enemy, "windup", 0f);
            player.SetSpawnState(new Vector3(-10f, 0.15f, -5f), Vector3.forward);
            var hp = manager.Vitals.hp;
            Call(enemy, "Update");
            Assert.That(manager.Vitals.hp, Is.EqualTo(hp), "An attack must recheck range when the windup completes.");
        }
    }
}
