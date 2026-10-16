using System.Linq;
using System.Reflection;
using Aqua.Presentation;
using Aqua.S3;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.Presentation
{
    public sealed class AquaS3ArtIntegrationTests
    {
        [TestCase(S3ModuleKind.Lighting, "Lighting_1x1", "lighting_lamp_world")]
        [TestCase(S3ModuleKind.RepairPoint, "RepairPoint_1x1", "repair_station")]
        public void RuntimeModuleAndPrefabUseDedicatedArt(S3ModuleKind kind, string suffix, string spriteKey)
        {
            var path = "Assets/Prefabs/S3/S3_" + suffix + ".prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(prefab, Is.Not.Null, "Missing S3 module prefab " + kind);

            var marker = prefab.GetComponent<S3ModuleMarker>();
            Assert.That(marker, Is.Not.Null);
            Assert.That(marker.Kind, Is.EqualTo(kind));
            Assert.That(marker.IsTechnicalGraybox, Is.False, "Prefab must carry its own non-graybox art");
            Assert.That(marker.InteractionPoint, Is.Not.Null);
            Assert.That(prefab.GetComponent<BoxCollider>(), Is.Not.Null);
            Assert.That(prefab.GetComponentsInChildren<MeshRenderer>(true)
                .SelectMany(renderer => renderer.sharedMaterials)
                .Any(material => material != null && material.name.IndexOf("GRAYBOX", System.StringComparison.OrdinalIgnoreCase) >= 0), Is.False);

            var expectedSprite = Resources.Load<Sprite>("AquaSprites/" + spriteKey);
            Assert.That(expectedSprite, Is.Not.Null, "Missing dedicated sprite " + spriteKey);
            var prefabSprites = prefab.GetComponentsInChildren<SpriteRenderer>(true);
            Assert.That(prefabSprites.Any(renderer => renderer.sprite == expectedSprite), Is.True,
                "Prefab itself must reference the art");
            Assert.That(prefabSprites.Any(renderer => renderer.GetComponent<AquaBillboardSprite>() != null), Is.True,
                "World art must follow the gameplay camera");

            var instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            var presenterObject = new GameObject("S3ArtPresenterTest");
            try
            {
                var presenter = presenterObject.AddComponent<AquaScenePresenter>();
                typeof(AquaScenePresenter).GetMethod("SkinModules", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(presenter, null);

                var liveSprite = instance.GetComponentsInChildren<SpriteRenderer>(true)
                    .Select(renderer => renderer.sprite)
                    .FirstOrDefault(sprite => sprite != null);
                Assert.That(liveSprite, Is.SameAs(expectedSprite), "Runtime mapping must keep the dedicated module art");
                Assert.That(instance.GetComponent<AquaEntitySkin>(), Is.Null,
                    "The presenter must not add a second procedural sprite over dedicated prefab art");
            }
            finally
            {
                Object.DestroyImmediate(presenterObject);
                if (instance != null) Object.DestroyImmediate(instance);
            }
        }

        [TestCase("storage_basic", true, "facility_storage_basic_active")]
        [TestCase("purifier_basic", false, "facility_purifier_basic_inactive")]
        public void S1FacilityStateMapsToDedicatedSprite(string facilityId, bool active, string expectedKey)
        {
            Assert.That(AquaFacilitySpriteKeyMap.ForS1(facilityId, active), Is.EqualTo(expectedKey));
        }

        [TestCase(S3ModuleKind.Storage, true, 100f, true, "facility_storage_basic_active")]
        [TestCase(S3ModuleKind.Purifier, false, 100f, true, "facility_purifier_basic_idle")]
        [TestCase(S3ModuleKind.Workbench, true, 100f, false, "facility_workbench_basic_inactive")]
        [TestCase(S3ModuleKind.Storage, true, 80f, true, "facility_storage_basic_damaged")]
        public void S3FacilityStateMapsToDedicatedSprite(S3ModuleKind kind, bool complete, float health,
            bool powered, string expectedKey)
        {
            Assert.That(AquaFacilitySpriteKeyMap.TryForS3(kind, complete, health, powered, out var key), Is.True);
            Assert.That(key, Is.EqualTo(expectedKey));
        }

        [Test]
        public void PistolSpriteResourceOverridesTheProceduralPlaceholder()
        {
            var sprite = Resources.Load<Sprite>("AquaSprites/pistol");
            Assert.That(sprite, Is.Not.Null);
            Assert.That(AquaSpriteFactory.Get("pistol"), Is.SameAs(sprite));
        }

        [TestCase("region_wreck")]
        [TestCase("region_mangrove")]
        [TestCase("region_container")]
        [TestCase("region_bridge")]
        [TestCase("region_reef")]
        [TestCase("region_debris")]
        [TestCase("region_ruin")]
        public void S4WorldSceneryResourcesOverrideTheProceduralFallback(string spriteKey)
        {
            var sprite = Resources.Load<Sprite>("AquaSprites/" + spriteKey);
            Assert.That(sprite, Is.Not.Null);
            Assert.That(AquaSpriteFactory.GetOptional(spriteKey), Is.SameAs(sprite));
            Assert.That(AquaSpriteFactory.Get(spriteKey), Is.SameAs(sprite));
        }

        [TestCase("lighting_lamp_world")]
        [TestCase("repair_station")]
        [TestCase("region_wreck")]
        [TestCase("pistol")]
        [TestCase("region_mangrove")]
        [TestCase("region_container")]
        [TestCase("region_bridge")]
        [TestCase("region_reef")]
        [TestCase("region_debris")]
        [TestCase("region_ruin")]
        public void CandidateSpriteUsesProjectImportContract(string spriteKey)
        {
            var path = "Assets/Resources/AquaSprites/" + spriteKey + ".png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.That(importer, Is.Not.Null, "Missing texture importer for " + spriteKey);
            Assert.That(importer.textureType, Is.EqualTo(TextureImporterType.Sprite));
            Assert.That(importer.spriteImportMode, Is.EqualTo(SpriteImportMode.Single));
            Assert.That(importer.spritePixelsPerUnit, Is.EqualTo(AquaSpriteFactory.PixelsPerUnit));
            Assert.That(importer.alphaIsTransparency, Is.True);
            Assert.That(importer.mipmapEnabled, Is.False);
            Assert.That(importer.filterMode, Is.EqualTo(FilterMode.Bilinear));
            Assert.That(importer.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));

            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            Assert.That(settings.spriteMeshType, Is.EqualTo(SpriteMeshType.FullRect));
            Assert.That(settings.spriteAlignment, Is.EqualTo((int)SpriteAlignment.Custom));
            var expectedPivot = spriteKey == "pistol" ? new Vector2(0.5f, 0.5f) : new Vector2(0.5f, 0.08f);
            Assert.That(settings.spritePivot, Is.EqualTo(expectedPivot));
            Assert.That(settings.spriteGenerateFallbackPhysicsShape, Is.False);
        }

        [TestCase("player_idle")]
        [TestCase("player_walk_a")]
        [TestCase("player_walk_b")]
        [TestCase("player_salvage")]
        [TestCase("player_attack_windup")]
        [TestCase("player_attack_swing")]
        [TestCase("player_hurt")]
        [TestCase("player_defeated")]
        public void PlayerActionSpriteUsesStableFootPivotAndImportContract(string spriteKey)
        {
            AssertSpriteImportContract(spriteKey, new Vector2(0.5f, 0.08f));
        }

        [TestCase("fx_firearm_muzzle")]
        [TestCase("fx_hit_flash")]
        [TestCase("fx_salvage_repair")]
        [TestCase("fx_shark_bite_splash")]
        [TestCase("fx_tool_swing")]
        public void InteractionEffectFramesUseStableCenterPivotAndImportContract(string prefix)
        {
            for (var frame = 1; frame <= 4; frame++)
                AssertSpriteImportContract(prefix + "_" + frame.ToString("00"), new Vector2(0.5f, 0.5f));
        }

        private static void AssertSpriteImportContract(string spriteKey, Vector2 expectedPivot)
        {
            var path = "Assets/Resources/AquaSprites/" + spriteKey + ".png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.That(importer, Is.Not.Null, "Missing texture importer for " + spriteKey);
            Assert.That(importer.textureType, Is.EqualTo(TextureImporterType.Sprite));
            Assert.That(importer.spriteImportMode, Is.EqualTo(SpriteImportMode.Single));
            Assert.That(importer.spritePixelsPerUnit, Is.EqualTo(AquaSpriteFactory.PixelsPerUnit));
            Assert.That(importer.alphaIsTransparency, Is.True);
            Assert.That(importer.mipmapEnabled, Is.False);
            Assert.That(importer.filterMode, Is.EqualTo(FilterMode.Bilinear));
            Assert.That(importer.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));

            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            Assert.That(settings.spriteMeshType, Is.EqualTo(SpriteMeshType.FullRect));
            Assert.That(settings.spriteAlignment, Is.EqualTo((int)SpriteAlignment.Custom));
            Assert.That(settings.spritePivot, Is.EqualTo(expectedPivot));
            Assert.That(settings.spriteGenerateFallbackPhysicsShape, Is.False);
        }
    }
}
