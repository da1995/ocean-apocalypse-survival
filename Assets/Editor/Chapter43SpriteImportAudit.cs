#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Aqua.EditorTools
{
    /// <summary>Reimports and audits all chapter-candidate sprites without changing gameplay assets.</summary>
    public static class Chapter43SpriteImportAudit
    {
        private const string Root = "Assets/Resources/AquaSprites";
        private const string CsvPath = "output/imagegen/第43章正式候选_20261014/unity_sprite_import_audit_continuation_20261015.csv";

        public static void Run()
        {
            var paths = Directory.Exists(Root)
                ? Directory.GetFiles(Root, "*.png", SearchOption.AllDirectories)
                    .Select(path => path.Replace('\\', '/'))
                    .Where(path => !path.Contains("/Ground/"))
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray()
                : Array.Empty<string>();
            if (paths.Length == 0)
                throw new InvalidOperationException("No AquaSprites PNGs found for the Chapter 43 import audit.");

            foreach (var path in paths)
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

            var rows = new List<AuditRow>(paths.Length);
            foreach (var path in paths)
                rows.Add(Audit(path));

            var absoluteCsv = Path.GetFullPath(CsvPath);
            Directory.CreateDirectory(Path.GetDirectoryName(absoluteCsv));
            var csv = new StringBuilder("path,width,height,textureType,spriteMode,ppu,pivotX,pivotY,alphaTransparency,mipMaps,fallbackPhysicsShape,hasAlpha,transparentPixels,result\n");
            foreach (var row in rows)
                csv.AppendLine(string.Join(",", new[]
                {
                    Csv(row.Path), row.Width.ToString(CultureInfo.InvariantCulture),
                    row.Height.ToString(CultureInfo.InvariantCulture), Csv(row.TextureType), Csv(row.SpriteMode),
                    row.Ppu.ToString("0.###", CultureInfo.InvariantCulture),
                    row.PivotX.ToString("0.###", CultureInfo.InvariantCulture),
                    row.PivotY.ToString("0.###", CultureInfo.InvariantCulture),
                    row.AlphaTransparency.ToString(), row.MipMaps.ToString(),
                    row.FallbackPhysicsShape.ToString(), row.HasAlpha.ToString(),
                    row.TransparentPixels.ToString(CultureInfo.InvariantCulture), Csv(row.Result)
                }));
            File.WriteAllText(absoluteCsv, csv.ToString(), new UTF8Encoding(false));

            var failures = rows.Where(row => row.Result != "PASS").ToArray();
            Debug.Log("CHAPTER43_IMPORT_AUDIT " + rows.Count + " sprites audited; failures=" + failures.Length + "; csv=" + absoluteCsv);
            foreach (var failure in failures)
                Debug.LogError("CHAPTER43_IMPORT_AUDIT_FAIL " + failure.Path + " " + failure.Result);
            EditorApplication.Exit(failures.Length == 0 ? 0 : 1);
        }

        private static AuditRow Audit(string path)
        {
            var row = new AuditRow { Path = path, Result = "PASS" };
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                row.Result = "missing_texture_importer";
                return row;
            }

            row.TextureType = importer.textureType.ToString();
            row.SpriteMode = importer.spriteImportMode.ToString();
            row.Ppu = importer.spritePixelsPerUnit;
            row.AlphaTransparency = importer.alphaIsTransparency;
            row.MipMaps = importer.mipmapEnabled;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            row.PivotX = settings.spritePivot.x;
            row.PivotY = settings.spritePivot.y;
            row.FallbackPhysicsShape = settings.spriteGenerateFallbackPhysicsShape;

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
                row.Result = Append(row.Result, "missing_texture_or_sprite");
            if (importer.textureType != TextureImporterType.Sprite)
                row.Result = Append(row.Result, "texture_type_not_sprite");
            if (importer.spriteImportMode != SpriteImportMode.Single)
                row.Result = Append(row.Result, "sprite_mode_not_single");
            if (Math.Abs(importer.spritePixelsPerUnit - 64f) > 0.001f)
                row.Result = Append(row.Result, "ppu_not_64");
            var expectedPivot = ExpectedPivot(path);
            if (Vector2.Distance(settings.spritePivot, expectedPivot) > 0.001f)
                row.Result = Append(row.Result, "pivot_mismatch_expected_" + expectedPivot.x.ToString("0.##", CultureInfo.InvariantCulture) + "_" + expectedPivot.y.ToString("0.##", CultureInfo.InvariantCulture));
            if (!importer.alphaIsTransparency)
                row.Result = Append(row.Result, "alpha_transparency_disabled");
            if (importer.mipmapEnabled)
                row.Result = Append(row.Result, "mipmaps_enabled");
            if (settings.spriteGenerateFallbackPhysicsShape)
                row.Result = Append(row.Result, "fallback_physics_shape_enabled");

            // Read the source PNG bytes into a temporary CPU texture so the audit
            // can verify alpha without enabling Read/Write on shipped assets.
            Texture2D sourceTexture = null;
            try
            {
                sourceTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                if (!sourceTexture.LoadImage(File.ReadAllBytes(path), false))
                    row.Result = Append(row.Result, "source_png_decode_failed");
                row.Width = sourceTexture.width;
                row.Height = sourceTexture.height;
                var pixels = sourceTexture.GetPixels32();
                row.TransparentPixels = pixels.Count(pixel => pixel.a < 255);
                row.HasAlpha = row.TransparentPixels > 0;
                if (!row.HasAlpha) row.Result = Append(row.Result, "no_transparent_alpha_pixels");
            }
            catch (Exception exception)
            {
                row.Result = Append(row.Result, "alpha_read_failed_" + exception.GetType().Name);
            }
            finally
            {
                if (sourceTexture != null) UnityEngine.Object.DestroyImmediate(sourceTexture);
            }
            return row;
        }

        private static Vector2 ExpectedPivot(string path)
        {
            if (path.Contains("/fx_") || path.Contains("/poi_") || path.Contains("/status_") ||
                path.Contains("/hazard_") || path.Contains("/build_deck_") || path.Contains("/seed_") ||
                path.Contains("/food_") || path.EndsWith("/wood.png", StringComparison.Ordinal) ||
                path.EndsWith("/metal.png", StringComparison.Ordinal) ||
                path.EndsWith("/plastic.png", StringComparison.Ordinal) ||
                path.EndsWith("/fiber.png", StringComparison.Ordinal) ||
                path.EndsWith("/ammo.png", StringComparison.Ordinal) ||
                path.EndsWith("/battery_cell.png", StringComparison.Ordinal) ||
                path.EndsWith("/copper_wire.png", StringComparison.Ordinal) ||
                path.EndsWith("/alloy_plate.png", StringComparison.Ordinal) ||
                path.EndsWith("/blueprint_fragment.png", StringComparison.Ordinal) ||
                path.EndsWith("/hook.png", StringComparison.Ordinal) ||
                path.EndsWith("/basic_tool.png", StringComparison.Ordinal) ||
                path.EndsWith("/raincoat.png", StringComparison.Ordinal) ||
                path.EndsWith("/polluted_water.png", StringComparison.Ordinal) ||
                path.EndsWith("/clean_water.png", StringComparison.Ordinal) ||
                path.EndsWith("/canned_food.png", StringComparison.Ordinal) ||
                path.EndsWith("/medkit_basic.png", StringComparison.Ordinal) ||
                path.EndsWith("/pistol.png", StringComparison.Ordinal))
                return new Vector2(0.5f, 0.5f);
            return new Vector2(0.5f, 0.08f);
        }

        private static string Append(string current, string failure) =>
            current == "PASS" ? failure : current + ";" + failure;

        private static string Csv(string value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";

        private sealed class AuditRow
        {
            public string Path;
            public int Width;
            public int Height;
            public string TextureType = string.Empty;
            public string SpriteMode = string.Empty;
            public float Ppu;
            public float PivotX;
            public float PivotY;
            public bool AlphaTransparency;
            public bool MipMaps;
            public bool FallbackPhysicsShape;
            public bool HasAlpha;
            public int TransparentPixels;
            public string Result;
        }
    }
}
#endif
