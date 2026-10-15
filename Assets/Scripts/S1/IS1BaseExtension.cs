using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aqua.S1
{
    /// <summary>
    /// Optional stage participant for the root player-save transaction. A participant
    /// prepares a candidate before the root restore commits, then rebinds to the
    /// restored runtime objects in the same commit frame.
    /// </summary>
    public interface IS1SaveParticipant
    {
        bool IsReadyToSave { get; }
        void ExtendSave(S1SaveData data);
        Action PrepareRestore(S1SaveData data);
        void CancelPreparedRestore();
        void ReceiveSession(S1SaveData data);
    }

    public readonly struct S1BaseVisionLight
    {
        public Vector3 Position { get; }
        public float Radius { get; }
        public S1BaseVisionLight(Vector3 position, float radius) { Position = position; Radius = radius; }
    }

    public interface IS1BaseExtension
    {
        bool BlocksWorldActions { get; }
        /// <summary>True when steering is the only reason world actions are blocked.</summary>
        bool IsSteeringOnlyBlock { get; }
        bool OwnsBuildInput { get; }
        bool IsReadyToSave { get; }
        float FoodRecoveryMultiplier { get; }
        Vector3 RespawnPosition { get; }
        S1ProductionState ProductionState { get; }
        bool TryInteract();
        bool TryCloseTopmostPanel();
        bool TryBuildLegacyFacility(string facilityId, out string error);
        bool TryBuildLegacyCampfire(out string error);
        bool TryProduce(string recipeId, out string error);
        void TickProduction(float seconds);
        void CollectVisionLights(List<S1BaseVisionLight> lights);
        void ExtendSave(S1SaveData data);
        Action PrepareRestore(S1SaveData data);
        void CancelRestore();
        void ReceiveSession(S1SaveData data);
    }
}
