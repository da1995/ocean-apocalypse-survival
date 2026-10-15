using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Aqua.S1;
using Aqua.S4;

namespace Aqua.Tests.S4
{
    public sealed class S4ExpeditionSaveContractTests
    {
        [Test]
        public void ExpeditionPayloadRoundTripsInsideS1SaveData()
        {
            var payload = new S4ExpeditionSavePayload
            {
                inExpedition = true,
                activeRegionId = S4RegionIds.Shallows,
                hullPosition = new Vector3(6f, 0f, 0f),
                playerPosition = new Vector3(6f, .35f, 0f),
                playerFacing = Vector3.forward,
                sessionSeconds = 123.5d,
                poiStates = new[] { new S4ExpeditionPoiSave { poiId = S4PoiIds.ShallowsSalvage, discovered = true, known = true } }
            };
            var data = new S1SaveData { s4ExpeditionPayload = JsonUtility.ToJson(payload) };
            var copy = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(data));
            var restored = JsonUtility.FromJson<S4ExpeditionSavePayload>(copy.s4ExpeditionPayload);
            Assert.That(restored.version, Is.EqualTo(1));
            Assert.That(restored.contractVersion, Is.EqualTo(S4ContractVersion.InterfaceVersion));
            Assert.That(restored.inExpedition, Is.True);
            Assert.That(restored.activeRegionId, Is.EqualTo(S4RegionIds.Shallows));
            Assert.That(restored.poiStates[0].discovered, Is.True);
        }

        [Test]
        public void LegacyS1FieldsRemainValidWhenS4PayloadIsMissing()
        {
            var legacy = new S1SaveData { shallowsDiscovered = true, poiDiscovered = true };
            var copy = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(legacy));
            Assert.That(copy.s4ExpeditionPayload, Is.Null.Or.Empty);
            Assert.That(copy.shallowsDiscovered, Is.True);
            Assert.That(copy.poiDiscovered, Is.True);
        }

        [Test]
        public void RegionSchedulerAllowsOnlyOneActiveRegionAndFullyUnloadsOnExit()
        {
            var lifecycle = new S4RegionLifecycle();
            Assert.That(lifecycle.BeginLoad(S4RegionIds.Shallows).Succeeded, Is.True);
            Assert.That(lifecycle.CompleteLoad(S4RegionIds.Shallows).Succeeded, Is.True);
            Assert.That(lifecycle.Activate(S4RegionIds.Shallows).Succeeded, Is.True);
            Assert.That(lifecycle.Activate(S4RegionIds.Mangrove).Code, Is.EqualTo(S4ErrorCodes.RegionTransitionRejected));
            Assert.That(lifecycle.Hibernate(S4RegionIds.Shallows).Succeeded, Is.True);
            Assert.That(lifecycle.BeginUnload(S4RegionIds.Shallows).Succeeded, Is.True);
            Assert.That(lifecycle.CompleteUnload(S4RegionIds.Shallows).Succeeded, Is.True);
            Assert.That(lifecycle.ActiveRegionId, Is.Null);
        }

        [Test]
        public void NonShallowsRestoreDoesNotRequireTideSnapshotAndStaysInsideRegion()
        {
            var payload = new S4ExpeditionSavePayload
            {
                inExpedition = true,
                activeRegionId = S4RegionIds.Mangrove,
                hullPosition = new Vector3(-6f, 0f, 0f),
                playerPosition = new Vector3(-6f, .35f, 0f),
                playerFacing = Vector3.forward,
                sessionSeconds = 10d
            };
            var method = typeof(S4RegionExpeditionController).GetMethod("ValidatePayload",
                BindingFlags.Static | BindingFlags.NonPublic);
            var args = new object[] { payload, null };
            Assert.That((bool)method.Invoke(null, args), Is.True, args[1]?.ToString());

            payload.hullPosition = new Vector3(-20f, 0f, 0f);
            args = new object[] { payload, null };
            Assert.That((bool)method.Invoke(null, args), Is.False);
            Assert.That(args[1], Is.EqualTo("S4_SAVE_REGION_POSITION_INVALID"));
        }
    }
}
