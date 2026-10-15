using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Aqua.S3;
using Aqua.S4;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S4
{
    public sealed class S4HullTideIntegrationTests
    {
        [Serializable] private sealed class TestEnvelope
        { public int version; public string kind; public string payload; public string checksum; }
        private S3HullRuntime hull;
        private S4TideHazardDefinition definition;
        private S4HullTideSession session;
        private S4HullTideSaveService saves;
        private string slot;
        [SetUp]
        public void SetUp()
        {
            definition = JsonUtility.FromJson<S4TideHazardDefinition>(AssetDatabase.LoadAssetAtPath<TextAsset>(
                "Assets/Data/S4/S4ShallowsHazard.json").text);
            definition.profileId += ".hull_integration_test";
            definition.normalSeconds = 2; definition.warningSeconds = 3; definition.lowTideSeconds = 12;
            definition.contactGraceSeconds = 2; definition.damageIntervalSeconds = 1;
            hull = new S3HullRuntime(new S3RuntimeConfig { moveSpeed = 2, collisionDamage = 8,
                collisionCooldown = 3, repairAmount = 12 });
            session = new S4HullTideSession(hull, definition);
            var directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../Evidence/S4_003_HullIntegration_20261006/TestSlots",
                TestContext.CurrentContext.Test.Name.Replace('(', '_').Replace(')', '_').Replace('"', '_') + "_" + Guid.NewGuid().ToString("N")));
            slot = Path.Combine(directory, "session.s4-expedition.json"); saves = new S4HullTideSaveService(slot);
        }
        [TearDown] public void TearDown() => session.Dispose(); // Evidence slots are intentionally retained, never player slots.
        private void Enter() => Assert.That(session.TryEnter(out var error), Is.True, error);
        private void Advance(double seconds, bool exposed = true)
        {
            while (seconds > 1e-9)
            {
                var step = Math.Min(seconds, 0.25);
                Assert.That(session.TryAdvance(step, exposed, false, out var error), Is.True, error); seconds -= step;
            }
        }
        private string State() => JsonUtility.ToJson(session.Capture());
        private S4DamagePacket Damage(float amount, string target = "s3.player.hull") =>
            new S4DamagePacket("hazard:shallows:tidal_grounding", target, S4DamageType.Environment, amount);
        private void Save() => Assert.That(saves.Save(session).Succeeded, Is.True);
        private void TwoSaves() { Enter(); Advance(8); Save(); Advance(1); Save(); }
        private TestEnvelope ReadEnvelope() => JsonUtility.FromJson<TestEnvelope>(File.ReadAllText(slot));
        private void WriteEnvelope(TestEnvelope envelope)
        {
            using (var sha = SHA256.Create())
                envelope.checksum = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(envelope.payload))).Replace("-", "");
            File.WriteAllText(slot, JsonUtility.ToJson(envelope, true));
        }

        [Test] public void S3WithoutActiveSessionKeepsOriginalMovementAndCollision()
        {
            Assert.That(hull.Movement(Vector2.right, 1).x, Is.EqualTo(2));
            Assert.That(hull.Collide(null), Is.True); Assert.That(hull.Health, Is.EqualTo(92));
            Assert.That(hull.Collide(null), Is.False); hull.Tick(3); Assert.That(hull.Collide(null), Is.True);
        }
        [Test] public void EnvironmentalDamageUsesRealHullAndDoesNotResetCollisionCooldown()
        {
            hull.Collide(null); var result = session.Target.ApplyDamage(Damage(4));
            Assert.That(result.Succeeded, Is.True); Assert.That(hull.Health, Is.EqualTo(88));
            Assert.That(session.Target.Health, Is.EqualTo(hull.Health)); Assert.That(hull.Collide(null), Is.False);
            Assert.That(hull.CaptureState().collisionCooldown, Is.EqualTo(3));
        }
        [TestCase(0f)] [TestCase(-1f)] [TestCase(float.NaN)] [TestCase(float.PositiveInfinity)]
        public void InvalidDamageCannotMutateHull(float amount)
        {
            Assert.That(session.Target.ApplyDamage(Damage(amount)).Code, Is.EqualTo(S4ErrorCodes.DamageInvalid));
            Assert.That(hull.Health, Is.EqualTo(100));
        }
        [Test] public void MismatchedTargetCannotDamageRealHull()
        {
            Assert.That(session.Target.ApplyDamage(Damage(4, "another.hull")).Code, Is.EqualTo(S4ErrorCodes.DamageTargetUnknown));
            Assert.That(hull.Health, Is.EqualTo(100));
        }
        [Test] public void HullDeathSettlesOnceAndUsesEnvironmentSource()
        {
            var deaths = 0; S4DeathEvent death = default;
            session.Target.Died += value => { deaths++; death = value; };
            Assert.That(session.Target.ApplyDamage(Damage(200)).Killed, Is.True);
            Assert.That(session.Target.ApplyDamage(Damage(4)).Code, Is.EqualTo(S4ErrorCodes.DamageAlreadySettled));
            Assert.That(deaths, Is.EqualTo(1)); Assert.That(death.SourceId, Is.EqualTo("hazard:shallows:tidal_grounding"));
            Assert.That(death.DamageType, Is.EqualTo(S4DamageType.Environment)); Assert.That(hull.Health, Is.Zero);
        }
        [Test] public void ExternalS3CollisionDeathIsObservedWithoutSecondDamageOrDeath()
        {
            var deaths = 0; session.Target.Died += value => { deaths++; Assert.That(value.DamageType, Is.EqualTo(S4DamageType.Collision)); };
            hull.Restore(5); hull.Collide(null); session.Target.SynchronizeExternalDamage(); session.Target.SynchronizeExternalDamage();
            Assert.That(deaths, Is.EqualTo(1)); Assert.That(session.Target.ApplyDamage(Damage(4)).Succeeded, Is.False);
            Assert.That(hull.Health, Is.Zero);
        }
        [Test] public void TideGroundingSlowsActualS3MovementThenSafeWaterRestoresIt()
        {
            Enter(); Advance(7.5); Assert.That(hull.Movement(Vector2.right, 1).x, Is.EqualTo(0.9f).Within(0.001));
            Assert.That(hull.Health, Is.EqualTo(100)); Advance(0.5); Assert.That(hull.Health, Is.EqualTo(96));
            Advance(0.25, false); Assert.That(hull.Movement(Vector2.right, 1).x, Is.EqualTo(2));
            var health = hull.Health; Advance(3, false); Assert.That(hull.Health, Is.EqualTo(health));
        }
        [Test] public void HibernateFreezesTideAndDamageAndReenterNeverRepairsHull()
        {
            Enter(); Advance(8); var elapsed = session.Tide.ElapsedSeconds; var health = hull.Health;
            Assert.That(session.TryHibernate(out var error), Is.True, error); Advance(2);
            Assert.That(session.Tide.ElapsedSeconds, Is.EqualTo(elapsed)); Assert.That(hull.Health, Is.EqualTo(health));
            Assert.That(hull.EnvironmentMovementMultiplier, Is.EqualTo(1)); Enter(); Enter();
            Assert.That(hull.Health, Is.EqualTo(health)); Assert.That(session.Tide.ElapsedSeconds, Is.EqualTo(elapsed));
            Assert.That(session.Regions.ActiveRegionId, Is.EqualTo(S4RegionIds.Shallows));
        }
        [Test] public void PausedStepChangesNeitherShipNorTide()
        {
            Enter(); Advance(7.5); var before = State();
            Assert.That(session.TryAdvance(1, true, true, out _), Is.True); Assert.That(State(), Is.EqualTo(before));
            Assert.That(hull.EnvironmentMovementMultiplier, Is.EqualTo(0.45f));
        }
        [TestCase(-1d)] [TestCase(1.1d)] [TestCase(double.NaN)] [TestCase(double.PositiveInfinity)]
        public void InvalidStepIsAtomic(double seconds)
        {
            Enter(); var before = State(); Assert.That(session.TryAdvance(seconds, true, false, out _), Is.False);
            Assert.That(State(), Is.EqualTo(before));
        }
        [Test] public void PairedRestoreRetainsHealthPendingDamageAndCollisionCooldown()
        {
            Enter(); Advance(7.5); hull.Collide(null); var snapshot = session.Capture();
            Advance(0.5); Assert.That(hull.Health, Is.EqualTo(88)); hull.Tick(3);
            Assert.That(session.TryRestore(snapshot, out var error), Is.True, error);
            Assert.That(hull.Health, Is.EqualTo(92)); Assert.That(hull.Collide(null), Is.False);
            Assert.That(hull.EnvironmentMovementMultiplier, Is.EqualTo(0.45f));
            Advance(0.5); Assert.That(hull.Health, Is.EqualTo(88));
        }
        [TestCase("version")] [TestCase("health")] [TestCase("cooldown")] [TestCase("target")]
        [TestCase("profile")] [TestCase("elapsed")] [TestCase("settled")] [TestCase("region")]
        public void InvalidPairedRestoreCannotPartiallyRestoreHull(string corruption)
        {
            Enter(); Advance(8); var snapshot = session.Capture(); var before = State();
            switch (corruption)
            {
                case "version": snapshot.version = 2; break;
                case "health": snapshot.ship.hull.health = float.NaN; break;
                case "cooldown": snapshot.ship.hull.collisionCooldown = 4; break;
                case "target": snapshot.ship.targetId = "another.hull"; break;
                case "profile": snapshot.tide.profileId += ".preview"; break;
                case "elapsed": snapshot.tide.elapsedSeconds = double.PositiveInfinity; break;
                case "settled": snapshot.ship.deathSettled = true; break;
                case "region": snapshot.regionState = (int)S4RegionState.Loading; break;
            }
            Assert.That(session.TryRestore(snapshot, out _), Is.False); Assert.That(State(), Is.EqualTo(before));
            Assert.That(hull.EnvironmentMovementMultiplier, Is.EqualTo(0.45f));
        }
        [Test] public void DeadSnapshotRestoresWithoutReemittingDeathOrAllowingReentry()
        {
            Enter(); var deaths = 0; session.Target.Died += _ => deaths++;
            session.Target.ApplyDamage(Damage(100)); var dead = session.Capture();
            Assert.That(session.TryRestore(dead, out _), Is.True); Assert.That(session.TryEnter(out _), Is.False);
            Advance(1); Assert.That(deaths, Is.EqualTo(1)); Assert.That(hull.Movement(Vector2.right, 1), Is.EqualTo(Vector3.zero));
        }
        [Test] public void CallerSnapshotMutationCannotAffectRestoredSession()
        {
            Enter(); Advance(8); var snapshot = session.Capture(); Assert.That(session.TryRestore(snapshot, out _), Is.True);
            var before = State(); snapshot.ship.hull.health = 1; snapshot.tide.elapsedSeconds = 0;
            Assert.That(State(), Is.EqualTo(before));
        }
        [Test] public void DormantSnapshotRestoresDormancyWithoutSimulatingOfflineDamage()
        {
            Enter(); Advance(8); session.TryHibernate(out _); var snapshot = session.Capture(); Enter(); Advance(1);
            Assert.That(session.TryRestore(snapshot, out _), Is.True); var before = State(); Advance(2);
            Assert.That(State(), Is.EqualTo(before)); Assert.That(hull.EnvironmentMovementMultiplier, Is.EqualTo(1));
        }
        [Test] public void DisposeClearsOnlyS4MovementEffectAndRejectsFurtherUpdates()
        {
            Enter(); Advance(8); var health = hull.Health; session.Dispose();
            Assert.That(hull.EnvironmentMovementMultiplier, Is.EqualTo(1)); Assert.That(hull.Health, Is.EqualTo(health));
            Assert.That(session.TryEnter(out _), Is.False); Assert.That(session.TryAdvance(1, true, false, out _), Is.False);
        }
        [Test] public void SaveAndRestoreRoundtripIsPairedAndDoesNotLeaveTempFiles()
        {
            Enter(); Advance(7.5); hull.Collide(null); Save(); var before = State(); Advance(0.5); hull.Tick(3);
            var result = saves.LoadAndRestore(session); Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(State(), Is.EqualTo(before)); Assert.That(Directory.GetFiles(Path.GetDirectoryName(slot), "*.tmp"), Is.Empty);
        }
        [Test] public void NeverEnteredSessionHasAValidIsolatedSnapshot()
        { Save(); Assert.That(saves.Load(session).Succeeded, Is.True); Assert.That(session.Regions.ActiveRegionId, Is.Null); }
        [Test] public void MissingSlotDoesNotCreateFilesOrChangeState()
        {
            var before = State(); Assert.That(saves.LoadAndRestore(session).Code, Is.EqualTo(S4HullTideSaveService.Missing));
            Assert.That(State(), Is.EqualTo(before)); Assert.That(File.Exists(slot), Is.False);
        }
        [Test] public void CorruptPrimaryRecoversWholeBackupWithoutRewritingEitherFile()
        {
            TwoSaves(); var backup = File.ReadAllText(slot + ".bak"); File.WriteAllText(slot, "corrupt.primary");
            var loaded = saves.LoadAndRestore(session); Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            Assert.That(loaded.Message, Is.EqualTo("load.recovered.backup")); Assert.That(hull.Health, Is.EqualTo(96));
            Assert.That(session.Tide.ElapsedSeconds, Is.EqualTo(8)); Assert.That(File.ReadAllText(slot), Is.EqualTo("corrupt.primary"));
            Assert.That(File.ReadAllText(slot + ".bak"), Is.EqualTo(backup));
        }
        [Test] public void SavingCannotOverwriteCorruptPrimaryOrValidBackup()
        {
            TwoSaves(); var backup = File.ReadAllText(slot + ".bak"); File.WriteAllText(slot, "corrupt.primary");
            Assert.That(saves.Save(session).Succeeded, Is.False); Assert.That(File.ReadAllText(slot), Is.EqualTo("corrupt.primary"));
            Assert.That(File.ReadAllText(slot + ".bak"), Is.EqualTo(backup));
        }
        [Test] public void IncompatibleProfileNeverSilentlyLoadsOlderBackup()
        {
            TwoSaves(); var envelope = ReadEnvelope(); var snapshot = JsonUtility.FromJson<S4HullTideSnapshot>(envelope.payload);
            snapshot.tide.profileId += ".preview"; envelope.payload = JsonUtility.ToJson(snapshot); WriteEnvelope(envelope);
            var before = State(); Assert.That(saves.LoadAndRestore(session).Code, Is.EqualTo(S4HullTideSaveService.Incompatible));
            Assert.That(State(), Is.EqualTo(before)); Assert.That(saves.Save(session).Succeeded, Is.False);
        }
        [TestCase(true)] [TestCase(false)] public void FutureVersionIsProtectedEvenWhenOlderBackupExists(bool outer)
        {
            TwoSaves(); var envelope = ReadEnvelope();
            if (outer) envelope.version = 2;
            else { var snapshot = JsonUtility.FromJson<S4HullTideSnapshot>(envelope.payload); snapshot.version = 2; envelope.payload = JsonUtility.ToJson(snapshot); }
            WriteEnvelope(envelope); var before = State(); var file = File.ReadAllText(slot);
            Assert.That(saves.LoadAndRestore(session).Code, Is.EqualTo(S4HullTideSaveService.VersionUnsupported));
            Assert.That(State(), Is.EqualTo(before)); Assert.That(saves.Save(session).Succeeded, Is.False);
            Assert.That(File.ReadAllText(slot), Is.EqualTo(file));
        }
        [Test] public void MissingDefaultValuedPayloadFieldIsDetectedEvenWithRecomputedChecksum()
        {
            Enter(); Advance(8); Save(); var envelope = ReadEnvelope();
            envelope.payload = envelope.payload.Replace(",\"deathSettled\":false", ""); WriteEnvelope(envelope);
            var before = State(); Assert.That(saves.LoadAndRestore(session).Code, Is.EqualTo(S4HullTideSaveService.Corrupt));
            Assert.That(State(), Is.EqualTo(before));
        }
        [Test] public void PlayerSlotPathAndForeignContentAreNeverOverwritten()
        {
            Assert.Throws<ArgumentException>(() => new S4HullTideSaveService(Path.Combine(Path.GetDirectoryName(slot), "s1_slot0.json")));
            Directory.CreateDirectory(Path.GetDirectoryName(slot)); File.WriteAllText(slot, "foreign.player.data");
            Assert.That(saves.Save(session).Succeeded, Is.False); Assert.That(File.ReadAllText(slot), Is.EqualTo("foreign.player.data"));
        }
        [Test] public void ExternalCollisionDeathDuringPendingTideDamageHasAValidPairedSave()
        {
            Enter(); hull.Restore(5); Advance(7.5);
            Assert.That(session.Tide.Capture().damageRemainderSeconds, Is.EqualTo(0.5).Within(0.001));
            hull.Collide(null); var dead = session.Capture(); Assert.That(dead.ship.deathSettled, Is.True);
            Assert.That(session.TryValidate(dead, out var error), Is.True, error); Save();
            Assert.That(saves.LoadAndRestore(session).Succeeded, Is.True); var before = State(); Advance(1);
            Assert.That(State(), Is.EqualTo(before)); Assert.That(hull.Health, Is.Zero);
        }
        [Test] public void DuplicateS4OwnerOnOneHullIsRejectedWithoutChangingMovement()
        {
            Enter(); Advance(7.5);
            Assert.Throws<InvalidOperationException>(() => new S4HullTideSession(hull, definition));
            Assert.That(hull.EnvironmentMovementMultiplier, Is.EqualTo(0.45f));
        }
        [Test] public void DisposedOwnerCanBeReboundAndOldDisposeCannotClearNewEffect()
        {
            var snapshot = session.Capture(); session.Dispose();
            using (var replacement = new S4HullTideSession(hull, definition))
            {
                Assert.That(replacement.TryRestore(snapshot, out _), Is.True);
                Assert.That(replacement.TryEnter(out _), Is.True);
                for (var i = 0; i < 30; i++) Assert.That(replacement.TryAdvance(0.25, true, false, out _), Is.True);
                Assert.That(hull.EnvironmentMovementMultiplier, Is.EqualTo(0.45f)); session.Dispose();
                Assert.That(hull.EnvironmentMovementMultiplier, Is.EqualTo(0.45f));
            }
        }
        [Test] public void InvalidS3StateRestoreDoesNotMutateCooldownOrHealth()
        {
            hull.Collide(null); var before = JsonUtility.ToJson(hull.CaptureState()); var state = hull.CaptureState(); state.health = -1;
            Assert.That(hull.TryRestoreState(state), Is.False); Assert.That(JsonUtility.ToJson(hull.CaptureState()), Is.EqualTo(before));
        }
    }
}
