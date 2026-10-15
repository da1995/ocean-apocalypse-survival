#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace Aqua.EditorTools
{
    /// <summary>Applies the project's fixed import contract to Resources/AquaSprites art.</summary>
    public sealed class AquaSpriteImportSettings : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (!assetPath.Contains("/Resources/AquaSprites/")) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = assetPath.Contains("/Ground/")
                ? TextureImporterType.Default : TextureImporterType.Sprite;
            importer.spriteImportMode = assetPath.Contains("/Ground/")
                ? SpriteImportMode.None : SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 64f;
            importer.mipmapEnabled = assetPath.Contains("/Ground/");
            importer.alphaIsTransparency = !assetPath.Contains("/Ground/");
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = assetPath.Contains("/Ground/") ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Compressed;
            if (importer.spriteImportMode == SpriteImportMode.Single)
            {
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteAlignment = (int)SpriteAlignment.Custom;
                settings.spritePivot = ResolvePivot(assetPath);
                // Visual alpha must never become gameplay collision geometry. World
                // interaction continues to use the authored independent colliders.
                settings.spriteGenerateFallbackPhysicsShape = false;
                importer.SetTextureSettings(settings);
            }
        }

        private static Vector2 ResolvePivot(string path)
        {
            // Effects, UI/map symbols, and held weapons use their visual center.
            // Actor/building/terrain sprites below keep the established foot pivot.
            if (path.Contains("/fx_") || path.Contains("/poi_") || path.Contains("/status_"))
                return new Vector2(0.5f, 0.5f);
            if (path.Contains("/Ground/") || path.Contains("/hazard_") || path.Contains("/build_deck_") ||
                path.Contains("/seed_") || path.Contains("/food_") ||
                path.EndsWith("/wood.png") || path.EndsWith("/metal.png") ||
                path.EndsWith("/plastic.png") || path.EndsWith("/fiber.png") ||
                path.EndsWith("/ammo.png") || path.EndsWith("/battery_cell.png") ||
                path.EndsWith("/copper_wire.png") || path.EndsWith("/alloy_plate.png") ||
                path.EndsWith("/blueprint_fragment.png") || path.EndsWith("/hook.png") ||
                path.EndsWith("/basic_tool.png") || path.EndsWith("/raincoat.png") ||
                path.EndsWith("/polluted_water.png") || path.EndsWith("/clean_water.png") ||
                path.EndsWith("/pistol.png") ||
                path.EndsWith("/canned_food.png") || path.EndsWith("/medkit_basic.png"))
                return new Vector2(0.5f, 0.5f);
            if (path.Contains("/crop_world_") || path.Contains("/planter_level") || path.Contains("/build_wall_") || path.Contains("/build_gate_") ||
                path.Contains("/build_stair_") || path.Contains("/planter_level")) return new Vector2(0.5f, 0.08f);
            return new Vector2(0.5f, 0.08f);
        }
    }
}
#endif
