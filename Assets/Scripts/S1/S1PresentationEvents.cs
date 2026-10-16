using System;
using UnityEngine;

namespace Aqua.S1
{
    /// <summary>Gameplay-owned presentation intent. Presentation may animate it, but never owns the rule.</summary>
    public enum S1PresentationAction
    {
        Salvage,
        Attack,
        Firearm,
        Hurt,
        Defeated,
        Repair
    }

    public enum S1PresentationEffect
    {
        ToolSwing,
        FirearmMuzzle,
        SharkBiteSplash,
        HitFlash,
        SalvageRepair,
        RepairSparks
    }

    public readonly struct S1PresentationEffectEvent
    {
        public readonly S1PresentationEffect Effect;
        public readonly Vector3 Position;
        public readonly Vector3 Direction;

        public S1PresentationEffectEvent(S1PresentationEffect effect, Vector3 position, Vector3 direction)
        {
            Effect = effect;
            Position = position;
            Direction = direction;
        }
    }
}
