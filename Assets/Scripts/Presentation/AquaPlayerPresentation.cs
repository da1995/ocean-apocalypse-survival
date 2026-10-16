using System.Collections;
using Aqua.S1;
using UnityEngine;

namespace Aqua.Presentation
{
    /// <summary>Maps gameplay-owned presentation events to player action sprites and short VFX.</summary>
    [DisallowMultipleComponent]
    public sealed class AquaPlayerPresentation : MonoBehaviour
    {
        private S1GameManager manager;
        private AquaEntitySkin skin;
        private Coroutine actionSequence;

        public void Configure(S1GameManager owner, AquaEntitySkin ownerSkin)
        {
            if (owner == null || ownerSkin == null) return;
            if (manager == owner && skin == ownerSkin) return;
            Unsubscribe();
            manager = owner;
            skin = ownerSkin;
            manager.PresentationActionTriggered += OnAction;
            manager.PresentationEffectTriggered += OnEffect;
        }

        private void OnAction(S1PresentationAction action)
        {
            if (skin == null) return;
            if (actionSequence != null)
            {
                StopCoroutine(actionSequence);
                actionSequence = null;
            }
            switch (action)
            {
                case S1PresentationAction.Salvage:
                    skin.PlayTransient("player_salvage", 0.58f);
                    break;
                case S1PresentationAction.Attack:
                    actionSequence = StartCoroutine(PlayAttack());
                    break;
                case S1PresentationAction.Firearm:
                    skin.PlayTransient("player_attack_swing", 0.18f);
                    break;
                case S1PresentationAction.Hurt:
                    skin.PlayTransient("player_hurt", 0.28f);
                    break;
                case S1PresentationAction.Defeated:
                    skin.PlayTransient("player_defeated", 0.7f);
                    break;
                case S1PresentationAction.Repair:
                    skin.PlayTransient("player_salvage", 0.48f);
                    break;
            }
        }

        private IEnumerator PlayAttack()
        {
            skin.PlayTransient("player_attack_windup", 0.1f);
            yield return new WaitForSeconds(0.1f);
            if (skin != null) skin.PlayTransient("player_attack_swing", 0.2f);
            actionSequence = null;
        }

        private void OnEffect(S1PresentationEffectEvent effect)
        {
            var prefix = effect.Effect switch
            {
                S1PresentationEffect.ToolSwing => "fx_tool_swing",
                S1PresentationEffect.FirearmMuzzle => "fx_firearm_muzzle",
                S1PresentationEffect.SharkBiteSplash => "fx_shark_bite_splash",
                S1PresentationEffect.HitFlash => "fx_hit_flash",
                S1PresentationEffect.SalvageRepair => "fx_salvage_repair",
                S1PresentationEffect.RepairSparks => "fx_salvage_repair",
                _ => null
            };
            if (string.IsNullOrEmpty(prefix)) return;
            var height = effect.Effect == S1PresentationEffect.SharkBiteSplash ? 0.9f : 0.65f;
            AquaTransientEffect.Spawn(prefix, effect.Position + Vector3.up * 0.45f, 4, 0.24f, height);
        }

        private void OnDestroy() => Unsubscribe();

        private void Unsubscribe()
        {
            if (manager == null) return;
            manager.PresentationActionTriggered -= OnAction;
            manager.PresentationEffectTriggered -= OnEffect;
            manager = null;
            skin = null;
        }
    }
}
