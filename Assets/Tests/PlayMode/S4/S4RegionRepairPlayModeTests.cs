#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Aqua.S1;
using Aqua.S3;
using Aqua.S4;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S4
{
    public sealed partial class S4FormalRegionPlayModeTests
    {
        [UnityTest]
        public IEnumerator ReefInitiallyInsideHullAllowsEscapeAndRejectsDeeperPenetration()
        {
            PlaceAtPortal(new Vector3(7f, 0f, -3f));
            yield return null;
            var bounds = GetHullBounds(s3.RaftRoot);
            var reef = GameObject.CreatePrimitive(PrimitiveType.Cube);
            reef.name = "S4_EmbeddedReefRegression";
            reef.transform.localScale = Vector3.one * .2f;
            reef.transform.position = bounds.center + Vector3.right * .4f;
            try
            {
                Physics.SyncTransforms();
                Assert.That(s3.HullSpatialAdapter.TryValidateMove(s3.RaftRoot.position, Vector3.left * .05f,
                    s3.RaftRoot, manager.Player, out var reason), Is.True, "Escape from contained reef: " + reason);
                Assert.That(s3.HullSpatialAdapter.TryValidateMove(s3.RaftRoot.position, Vector3.right * .05f,
                    s3.RaftRoot, manager.Player, out reason), Is.False, "Do not drive deeper into a contained reef.");
            }
            finally { Object.Destroy(reef); }
        }
        [UnityTest]
        public IEnumerator ExpandedHullCanMoveInAllFourDirectionsFromActualEntry()
        {
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);
            yield return null;
            Physics.SyncTransforms();
            foreach (var direction in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
                Assert.That(s3.HullSpatialAdapter.TryValidateMove(s3.RaftRoot.position, direction * 0.05f,
                    s3.RaftRoot, manager.Player, out error), Is.True, direction + ": " + error);
            var bounds = GetHullBounds(s3.RaftRoot);
            Assert.That(bounds.min.z, Is.GreaterThan(-12f));
            Assert.That(bounds.max.z, Is.LessThan(12f));
        }

        [UnityTest]
        public IEnumerator OversizedHullIsRejectedBeforeEntryChangesSessionOrPosition()
        {
            Assert.That(manager.FillResourcesForTest(), Is.True);
            Assert.That(s3.TryBuildDeckForTest(new Vector2Int(0, 6), out var error), Is.True, error);
            manager.AdvanceGameTimeForTest(S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.DeckPanel).productionSeconds + 0.1f);
            yield return null;
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            var root = s3.RaftRoot.position;
            var actor = manager.Player.Position;
            // The stitched world accommodates ordinary expanded rafts; inject an
            // actually oversized collider to verify the admission guard atomically.
            var oversized = new GameObject("OversizedHullProbe"); oversized.transform.SetParent(s3.RaftRoot,false);
            oversized.AddComponent<BoxCollider>().size = new Vector3(40f,1f,30f);
            Physics.SyncTransforms();
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out error), Is.False);
            Assert.That(error, Is.EqualTo("S4_REGION_HULL_TOO_LARGE"));
            Assert.That(s4.Status, Does.Contain("船体过大"));
            Assert.That(s3.RaftRoot.position, Is.EqualTo(root));
            Assert.That(manager.Player.Position, Is.EqualTo(actor));
            Assert.That(s3.IsSteering, Is.False);
            Assert.That(s4.InExpedition, Is.False);
            Assert.That(s4.GetRegionState(S4RegionIds.Shallows), Is.EqualTo(S4RegionState.Unloaded));
            Assert.That(s4.Map.GetState(S4PoiIds.ShallowsSalvage).Discovered, Is.False);
            Object.Destroy(oversized);
        }

        [UnityTest]
        public IEnumerator BaseCollisionRejectsExternalSolidsButAllowsTriggersAndOpenWater()
        {
            PlaceAtPortal(new Vector3(7f, 0f, -3f));
            yield return null;
            var bounds = GetHullBounds(s3.RaftRoot);
            var obstacle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            obstacle.name = "S4_REPAIR_EXTERNAL_BASE_OBSTACLE";
            obstacle.transform.localScale = Vector3.one * 0.2f;
            obstacle.transform.position = bounds.center + Vector3.right * (bounds.extents.x + 0.2f);
            var collider = obstacle.GetComponent<Collider>();
            try
            {
                Physics.SyncTransforms();
                Assert.That(Physics.BoxCastAll(bounds.center, bounds.extents * 0.98f, Vector3.right,
                    Quaternion.identity, 0.5f, ~0, QueryTriggerInteraction.Ignore)
                    .Any(hit => hit.collider == collider), Is.True, "Fixture obstacle must intersect the hull sweep.");
                Assert.That(s3.HullSpatialAdapter.TryValidateMove(s3.RaftRoot.position, Vector3.right * 0.5f,
                    s3.RaftRoot, manager.Player, out var reason), Is.False);
                Assert.That(reason, Does.Contain("船体空间受阻"));
                collider.isTrigger = true;
                Physics.SyncTransforms();
                Assert.That(s3.HullSpatialAdapter.TryValidateMove(s3.RaftRoot.position, Vector3.right * 0.5f,
                    s3.RaftRoot, manager.Player, out reason), Is.True, reason);
                collider.enabled = false;
                Physics.SyncTransforms();
                Assert.That(s3.HullSpatialAdapter.TryValidateMove(s3.RaftRoot.position, Vector3.right * 0.05f,
                    s3.RaftRoot, manager.Player, out reason), Is.True, reason);
            }
            finally { Object.Destroy(obstacle); }
        }

        [UnityTest]
        public IEnumerator DestroyedHullSaveRestoresAsStoppedExpeditionAndCanSaveAgain()
        {
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);
            Assert.That(s3.Hull.TryApplyDamage(100f), Is.True);
            manager.SetGameSecondsForTest(91.25);
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True, saved.Code + ":" + saved.Message);
            s3.Hull.Restore(100f);
            manager.SetGameSecondsForTest(212.5);
            Assert.DoesNotThrow(() => RestorePlayer(saved.Data));
            Assert.That(s3.Hull.Health, Is.Zero);
            Assert.That(manager.GameSeconds, Is.EqualTo(91.25));
            Assert.That(s3.IsSteering, Is.False);
            Assert.That(s4.InExpedition, Is.True);
            Assert.That(s4.ActiveRegionId, Is.EqualTo(S4RegionIds.Shallows));
            Assert.That(s4.TideSession.Target.IsDead, Is.True);
            Assert.That(s4.Status, Does.Contain("停止驾驶"));
            Assert.That(manager.Save().Succeeded, Is.True);
            // A new scene must bind the same valid stopped session as well.
            S1Session.PrepareContinue(saved.Data);
            yield return SceneManager.LoadSceneAsync("S1Gameplay");
            manager = Object.FindFirstObjectByType<S1GameManager>();
            s3 = Object.FindFirstObjectByType<S3BuildController>();
            s4 = Object.FindFirstObjectByType<S4RegionExpeditionController>();
            yield return Until(() => s3.IsInitialized && s4.InExpedition, "destroyed hull scene restore");
            Assert.That(s3.IsSteering, Is.False);
            Assert.That(s3.Hull.Health, Is.Zero);
            Assert.That(s4.TideSession.Target.IsDead, Is.True);
            Assert.That(manager.Save().Succeeded, Is.True, manager.Status);
        }

        [UnityTest]
        public IEnumerator ConflictingEnvelopeCopiesRejectTheWholeRestoreBeforeLiveMutation()
        {
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);
            s3.Hull.TryApplyDamage(17f);
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True);
            var changes = new Action<S1SaveData>[] {
                data => data.baseWorld.hullHealth = 99f,
                data => data.baseWorld.hullPosition += Vector3.right * 0.1f,
                data => data.position += Vector3.right * 0.1f,
                data => data.facing = Vector3.left,
                data => data.gameSeconds += 0.1d
            };
            var codes = new[] { "S4_SAVE_HULL_HEALTH_CONFLICT", "S4_SAVE_HULL_POSITION_CONFLICT",
                "S4_SAVE_PLAYER_CONFLICT", "S4_SAVE_PLAYER_CONFLICT", "S4_SAVE_CLOCK_CONFLICT" };
            for (var i = 0; i < changes.Length; i++)
            {
                var candidate = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(saved.Data));
                changes[i](candidate);
                var failure = Assert.Throws<InvalidOperationException>(() => s4.PrepareRestore(candidate));
                Assert.That(failure.Message, Is.EqualTo(codes[i]));
            }
            var originalHull = s3.Hull;
            var originalTide = s4.TideSession;
            var originalPosition = manager.Player.Position;
            var originalTime = manager.GameSeconds;
            var originalInventory = InventorySnapshot();
            var originalCapacity = manager.InventorySlotCapacity;
            var slotBytes = File.ReadAllBytes(savePath);
            var corrupt = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(saved.Data));
            corrupt.baseWorld.hullHealth = 99f;
            corrupt.inventorySlotCapacity += 1;
            RestorePlayer(corrupt);
            Assert.That(manager.Status, Does.Contain("S4_SAVE_HULL_HEALTH_CONFLICT"));
            Assert.That(s3.Hull, Is.SameAs(originalHull));
            Assert.That(s4.TideSession, Is.SameAs(originalTide));
            Assert.That(s3.Hull.Health, Is.EqualTo(83f));
            Assert.That(manager.Player.Position, Is.EqualTo(originalPosition));
            Assert.That(manager.GameSeconds, Is.EqualTo(originalTime));
            Assert.That(manager.InventorySlotCapacity, Is.EqualTo(originalCapacity));
            CollectionAssert.AreEqual(originalInventory, InventorySnapshot());
            CollectionAssert.AreEqual(slotBytes, File.ReadAllBytes(savePath));
            Assert.That(manager.Save().Succeeded, Is.False, "Rejected restore must protect the existing slot.");
            CollectionAssert.AreEqual(slotBytes, File.ReadAllBytes(savePath));
            yield return null;
        }

        [UnityTest]
        public IEnumerator PreparedSessionCanBeCancelledWithoutChangingTheLiveHullOrTide()
        {
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True);
            var oldHull = s3.Hull;
            var oldSession = s4.TideSession;
            s3.PrepareRestore(saved.Data);
            var cancelledCommit = s4.PrepareRestore(saved.Data);
            Assert.That(s3.PreparedRestoreHull, Is.Not.SameAs(oldHull));
            Assert.That(s4.TideSession, Is.SameAs(oldSession));
            Assert.That(s3.Hull, Is.SameAs(oldHull));
            s4.CancelPreparedRestore(); s3.CancelRestore();
            Assert.DoesNotThrow(() => cancelledCommit());
            Assert.That(s4.TideSession, Is.SameAs(oldSession));
            Assert.That(s3.Hull, Is.SameAs(oldHull));
            Assert.That(s3.PreparedRestoreHull, Is.Null);
            Assert.DoesNotThrow(() => RestorePlayer(saved.Data));
            Assert.That(s3.Hull, Is.Not.SameAs(oldHull));
            Assert.That(s4.TideSession, Is.Not.SameAs(oldSession));
            Assert.That(manager.Save().Succeeded, Is.True);
            yield return null;
        }

        [UnityTest]
        public IEnumerator BaseAndNonShallowsDiskSavesAcceptUnitysEmptyInlineTideObject()
        {
            var baseSaved = manager.Save();
            Assert.That(baseSaved.Succeeded, Is.True, baseSaved.Message);
            var baseLoaded = saves.Load();
            Assert.That(baseLoaded.Succeeded, Is.True, baseLoaded.Message);
            Assert.DoesNotThrow(() => RestorePlayer(baseLoaded.Data));
            Assert.That(manager.CanAct, Is.True, manager.Status);
            Assert.That(s4.InExpedition, Is.False);
            PreparePersistentEquipment("raincoat");
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Mangrove));
            Assert.That(s4.EnterRegion(S4RegionIds.Mangrove, out var error), Is.True, error);
            Assert.That(manager.Save().Succeeded, Is.True);
            var regionalLoaded = saves.Load();
            Assert.That(regionalLoaded.Succeeded, Is.True, regionalLoaded.Message);
            Assert.DoesNotThrow(() => RestorePlayer(regionalLoaded.Data));
            Assert.That(manager.CanAct, Is.True, manager.Status);
            Assert.That(s4.ActiveRegionId, Is.EqualTo(S4RegionIds.Mangrove));
            Assert.That(s4.TideSession, Is.Null);
            Assert.That(s3.IsSteering, Is.True);
            Assert.That(manager.Save().Succeeded, Is.True);
            yield return null;
        }

        [UnityTest]
        public IEnumerator InvalidTideProfileRejectsBeforeReplacingTheLiveSession()
        {
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);
            var saved = manager.Save();
            Assert.That(saved.Succeeded, Is.True);
            var data = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(saved.Data));
            var payload = JsonUtility.FromJson<S4ExpeditionSavePayload>(data.s4ExpeditionPayload);
            payload.hullTide.tide.profileId = "unknown-hazard-profile";
            data.s4ExpeditionPayload = JsonUtility.ToJson(payload);
            var oldHull = s3.Hull;
            var oldSession = s4.TideSession;
            var oldPosition = manager.Player.Position;
            var bytes = File.ReadAllBytes(savePath);
            Assert.DoesNotThrow(() => RestorePlayer(data));
            Assert.That(manager.Status, Does.Contain("S4_HULL_TIDE_SNAPSHOT_INVALID"));
            Assert.That(s3.Hull, Is.SameAs(oldHull));
            Assert.That(s4.TideSession, Is.SameAs(oldSession));
            Assert.That(manager.Player.Position, Is.EqualTo(oldPosition));
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(savePath));
            Assert.That(s3.PreparedRestoreHull, Is.Null);
            yield return null;
        }

        [UnityTest]
        public IEnumerator MissingGateEquipmentShowsPreparationFeedbackAndConsumesTheInteraction()
        {
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            RemoveEquipment("hook");
            Assert.That(S1GameManager.InteractOverride.Invoke(), Is.True, "A denied portal interaction must not fall through to unrelated actions.");
            Assert.That(s4.InExpedition, Is.False);
            Assert.That(s4.Status, Does.Contain("缺少抓钩"));
            Assert.That(s4.Status, Does.Contain("携带"));
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Mangrove));
            Assert.That(s4.EnterRegion(S4RegionIds.Mangrove, out _), Is.False);
            Assert.That(s4.Status, Does.Contain("缺少雨衣"));
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.GarbageCurrent));
            Assert.That(s4.EnterRegion(S4RegionIds.GarbageCurrent, out _), Is.False);
            Assert.That(s4.Status, Does.Contain("缺少基础工具"));
            yield return null;
        }

        private void RestorePlayer(S1SaveData data) => typeof(S1GameManager)
            .GetMethod("Restore", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(manager, new object[] { data });

        private string[] InventorySnapshot() => manager.Inventory.ToEntries().OrderBy(entry => entry.itemId)
            .Select(entry => entry.itemId + ":" + entry.quantity).ToArray();
    }
}
#endif
