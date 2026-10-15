#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.Reflection;
using Aqua.Core;
using Aqua.S1;
using Aqua.S3;
using Aqua.S4;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Aqua.Tests.S4
{
    public sealed partial class S4FormalRegionPlayModeTests
    {
        [UnityTest]
        public IEnumerator SaveClockRoundTripAcceptsPrecisionNoiseButRejectsChangedTime()
        {
            manager.SetGameSecondsForTest(123.123456789d);
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Message);
            RestorePlayer(saved.Data); yield return null;
            Assert.That(manager.CanAct, Is.True, manager.Status);
            var hullBefore = s3.RaftRoot.position;
            var playerBefore = manager.Player.Position;
            var bytes = System.IO.File.ReadAllBytes(savePath);
            var payload = JsonUtility.FromJson<S4ExpeditionSavePayload>(saved.Data.s4ExpeditionPayload);
            payload.sessionSeconds += .001d;
            saved.Data.s4ExpeditionPayload = JsonUtility.ToJson(payload);
            RestorePlayer(saved.Data); yield return null;
            StringAssert.Contains("S4_SAVE_CLOCK_CONFLICT", manager.Status);
            Assert.That(s3.RaftRoot.position, Is.EqualTo(hullBefore));
            Assert.That(manager.Player.Position, Is.EqualTo(playerBefore));
            CollectionAssert.AreEqual(bytes, System.IO.File.ReadAllBytes(savePath));
        }
        [UnityTest]
        public IEnumerator EscapingOneReefAllowsNeutralContactWithAnotherReef()
        {
            PlaceAtPortal(new Vector3(7f, 0f, -3f)); yield return null;
            var bounds = GetHullBounds(s3.RaftRoot);
            var edge = GameObject.CreatePrimitive(PrimitiveType.Cube);
            edge.transform.localScale = new Vector3(.4f, .6f, .5f);
            edge.transform.position = bounds.center + Vector3.right * (bounds.extents.x - .08f);
            var inset = GameObject.CreatePrimitive(PrimitiveType.Cube);
            inset.transform.localScale = new Vector3(.3f, .6f, .3f);
            inset.transform.position = bounds.center + Vector3.forward * (bounds.extents.z - .8f);
            Physics.SyncTransforms();
            Assert.That(s3.HullSpatialAdapter.TryValidateMove(s3.RaftRoot.position, Vector3.left * .15f, s3.RaftRoot,
                manager.Player, out var reason), Is.True, "Reducing the edge overlap can escape while the contained reef's overlap remains neutral: " + reason);
            Assert.That(s3.HullSpatialAdapter.TryValidateMove(s3.RaftRoot.position, Vector3.right * .1f, s3.RaftRoot,
                manager.Player, out _), Is.False, "Still reject driving deeper into the edge reef.");
            Object.Destroy(edge); Object.Destroy(inset); yield return null;
        }
        [UnityTest]
        public IEnumerator ShallowsReefContactCanReverseAfterTwoCompletedRepairs()
        {
            Assert.That(manager.FillResourcesForTest(), Is.True);
            s3.EnterBuildMode();
            for (var i = 0; i < 10 && s3.CurrentModuleKind != S3ModuleKind.RepairPoint; i++) s3.SelectNextModule();
            for (var frame = 0; frame < 12; frame++)
            {
                Set(mouse.position, (Vector2)Camera.main.WorldToScreenPoint(s3.RaftRoot.TransformPoint(S3GridCoordinates.CellCenterLocal(new Vector2Int(0, 2)))));
                yield return null;
            }
            Assert.That(s3.IsPreviewLegal, Is.True, manager.Status);
            Press(keyboard.eKey); yield return null; Release(keyboard.eKey); yield return null;
            s3.ExitBuildMode();
            manager.AdvanceGameTimeForTest(S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.RepairPoint).productionSeconds + .1f);
            Assert.That(s3.Construction.Modules.Any(x => x.Kind == S3ModuleKind.RepairPoint && x.IsComplete), Is.True);
            PreparePersistentEquipment("hook");
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);
            var reef = GameObject.Find("S4_FORMAL_REGION_" + s4.ActiveRegionId).transform.Find("S4_REGION_COLLISION_REEF").GetComponent<Collider>();
            var raft = s3.RaftRoot;
            var playerOffset = S3GridCoordinates.CellCenterLocal(new Vector2Int(0, 0));
            for (var attempt = 0; attempt < 2; attempt++)
            {
                s3.SetSteering(false);
                var bounds = GetHullBounds(raft);
                var centerOffset = bounds.center - raft.position;
                raft.position = new Vector3(reef.bounds.center.x - centerOffset.x, raft.position.y,
                    reef.bounds.max.z + bounds.extents.z * .98f - .01f - centerOffset.z);
                manager.Player.SetSpawnState(raft.position + playerOffset, Vector3.forward);
                Physics.SyncTransforms();
                Assert.That(s3.HullSpatialAdapter.TryValidateMove(raft.position, Vector3.back * .15f, raft, manager.Player, out _), Is.False);
                Assert.That(s3.Hull.Collide(s3.Construction.Modules.First(x => x.IsCore)), Is.True);
                Assert.That(s3.RequestRepair(), Is.True, manager.Status);
                var job = s3.ConstructionJob;
                Assert.That(job, Is.Not.Null);
                manager.AdvanceGameTimeForTest(job.duration + .1f);
                Assert.That(s3.ConstructionJob, Is.Null, manager.Status);
                Assert.That(s3.SetSteering(true), Is.True, manager.Status);
                var before = raft.position;
                Press(keyboard.wKey);
                yield return Until(() => Vector3.Distance(before, raft.position) > .08f, "Repaired raft reverses out of the real shallows reef");
                Release(keyboard.wKey); yield return null;
                Assert.That(s3.Hull.Health, Is.GreaterThan(0));
                Assert.That(Vector3.Distance(before, raft.position), Is.LessThan(1.5f), "Escape uses normal driving, without a large relocation.");
            }
        }

        [UnityTest]
        public IEnumerator RepairRecoveryIsSmallAndDoesNotRelocateNavigableOrDeeplyTrappedHull()
        {
            var recovery = s3.HullSpatialAdapter as IS3HullRecoverySpatialAdapter;
            Assert.That(recovery, Is.Not.Null);
            Assert.That(recovery.TryFindRepairRecovery(s3.RaftRoot, manager.Player, out var offset), Is.False);
            Assert.That(offset, Is.EqualTo(Vector3.zero));
            var obstacle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            obstacle.name = "RegressionEnclosingReef";
            obstacle.transform.position = GetHullBounds(s3.RaftRoot).center;
            obstacle.transform.localScale = GetHullBounds(s3.RaftRoot).size + Vector3.one * 10f;
            Physics.SyncTransforms();
            Assert.That(recovery.TryFindRepairRecovery(s3.RaftRoot, manager.Player, out offset), Is.False,
                "No safe point within 1.5 m means no teleport, even if every steering direction is blocked.");
            Assert.That(offset, Is.EqualTo(Vector3.zero));
            Object.Destroy(obstacle); yield return null;
        }

        [UnityTest]
        public IEnumerator FullyBlockedShallowOverlapRecoversHullAndPlayerTogetherWithinOneAndHalfMeters()
        {
            PlaceAtPortal(new Vector3(7f, 0f, -3f)); yield return null;
            var bounds = GetHullBounds(s3.RaftRoot);
            var reefs = new System.Collections.Generic.List<GameObject>();
            foreach (var side in new[] { -1f, 1f })
            {
                var reef = GameObject.CreatePrimitive(PrimitiveType.Cube);
                reef.name = "RegressionShallowEdgeReef";
                reef.transform.localScale = new Vector3(.1f, .6f, .12f);
                reef.transform.position = bounds.center + new Vector3(side * (bounds.extents.x * .98f - .03f),
                    0f, bounds.extents.z * .98f - .6f);
                reefs.Add(reef);
            }
            Physics.SyncTransforms();
            for (var direction = 0; direction < 8; direction++)
            {
                var angle = direction * Mathf.PI / 4f;
                var delta = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * .12f;
                Assert.That(s3.HullSpatialAdapter.TryValidateMove(s3.RaftRoot.position, delta,
                    s3.RaftRoot, manager.Player, out _), Is.False, "Fixture must block every initial steering direction.");
            }
            var recovery = (IS3HullRecoverySpatialAdapter)s3.HullSpatialAdapter;
            Assert.That(recovery.TryFindRepairRecovery(s3.RaftRoot, manager.Player, out var offset), Is.True);
            Assert.That(offset.magnitude, Is.GreaterThan(0f).And.LessThanOrEqualTo(1.5f));
            var playerBefore = manager.Player.Position;
            var hullBefore = s3.RaftRoot.position;
            s3.Hull.Restore(50f);
            typeof(S3BuildController).GetMethod("CompleteJob", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(s3, new object[] { new S1BaseJobData { type = "Repair", moduleId = s3.Construction.Modules.First(x => x.IsCore).Id } });
            yield return null;
            Assert.That(Vector3.Distance(s3.RaftRoot.position, hullBefore + offset), Is.LessThan(.001f));
            Assert.That(Vector3.Distance(manager.Player.Position, playerBefore + offset), Is.LessThan(.001f));
            StringAssert.Contains("已脱离障碍", manager.Status);
            Assert.That(s3.HullSpatialAdapter.TryValidateMove(s3.RaftRoot.position, Vector3.back * .12f,
                s3.RaftRoot, manager.Player, out var reason), Is.True, reason);
            foreach (var reef in reefs) Object.Destroy(reef);
            yield return null;
        }
    }
}
#endif
