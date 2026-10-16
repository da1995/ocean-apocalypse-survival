using System.Linq;
using Aqua.Presentation;
using Aqua.S1;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.Presentation
{
    public sealed class AquaPlayerPresentationTests
    {
        [Test]
        public void GameplayEventsDrivePlayerActionSpriteAndTransientEffect()
        {
            var config = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            Assert.That(S1ConfigRuntime.Initialize(config, out var error), Is.True, error);
            var managerObject = new GameObject("PresentationEventManager");
            var playerObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            try
            {
                var manager = managerObject.AddComponent<S1GameManager>();
                var skin = playerObject.AddComponent<AquaEntitySkin>();
                skin.Configure("player_idle", 1.7f, 0f, false);
                var presentation = playerObject.AddComponent<AquaPlayerPresentation>();
                presentation.Configure(manager, skin);

                manager.TriggerPresentationAction(S1PresentationAction.Salvage);
                var playerSprite = playerObject.GetComponentInChildren<SpriteRenderer>();
                Assert.That(playerSprite.sprite, Is.SameAs(Resources.Load<Sprite>("AquaSprites/player_salvage")));

                manager.TriggerPresentationEffect(S1PresentationEffect.HitFlash, Vector3.zero, Vector3.forward);
                var effects = Object.FindObjectsByType<AquaTransientEffect>(FindObjectsSortMode.None);
                Assert.That(effects.Length, Is.EqualTo(1));
                Assert.That(effects[0].name, Is.EqualTo("AquaFX_fx_hit_flash"));
            }
            finally
            {
                foreach (var effect in Object.FindObjectsByType<AquaTransientEffect>(FindObjectsSortMode.None))
                    Object.DestroyImmediate(effect.gameObject);
                Object.DestroyImmediate(playerObject);
                Object.DestroyImmediate(managerObject);
            }
        }

        [TestCase(S1PresentationEffect.ToolSwing, "fx_tool_swing_01")]
        [TestCase(S1PresentationEffect.FirearmMuzzle, "fx_firearm_muzzle_01")]
        [TestCase(S1PresentationEffect.SharkBiteSplash, "fx_shark_bite_splash_01")]
        [TestCase(S1PresentationEffect.SalvageRepair, "fx_salvage_repair_01")]
        [TestCase(S1PresentationEffect.RepairSparks, "fx_salvage_repair_01")]
        public void EveryGameplayEffectHasARealSpriteKey(S1PresentationEffect effect, string key)
        {
            Assert.That(Resources.Load<Sprite>("AquaSprites/" + key), Is.Not.Null);
            Assert.That(AquaSpriteFactory.GetOptional(key), Is.SameAs(Resources.Load<Sprite>("AquaSprites/" + key)));
        }
    }
}
