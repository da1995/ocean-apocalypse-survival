using System.Collections.Generic;
using UnityEngine;

namespace Aqua.Presentation
{
    /// <summary>
    /// Supplies 2D sprites for the presentation layer. A real PNG under
    /// Resources/AquaSprites/&lt;key&gt; wins; otherwise a readable placeholder is painted
    /// procedurally so the system renders with zero art dependencies.
    /// </summary>
    public static class AquaSpriteFactory
    {
        public const float PixelsPerUnit = 64f;
        private static readonly Dictionary<string, Sprite> SpriteCache = new();
        private static readonly Dictionary<string, Texture2D> TextureCache = new();

        public static Sprite Get(string key)
        {
            if (SpriteCache.TryGetValue(key, out var cached)) return cached;
            var overridden = Resources.Load<Sprite>("AquaSprites/" + key);
            var sprite = overridden != null ? overridden : BuildPlaceholder(key);
            SpriteCache[key] = sprite;
            return sprite;
        }

        public static Texture2D GroundTexture(string key)
        {
            if (TextureCache.TryGetValue(key, out var cached)) return cached;
            var tex = key == "wood" ? PaintWood() : PaintSea();
            TextureCache[key] = tex;
            return tex;
        }

        private static Sprite ToSprite(Texture2D tex, Vector2 pivot)
        {
            tex.name = "AquaProc";
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), pivot, PixelsPerUnit, 0,
                SpriteMeshType.FullRect);
        }

        private static Sprite BuildPlaceholder(string key)
        {
            switch (key)
            {
                case "player": return Actor(AquaArt.Player, AquaArt.Hex(0x8C6844));
                case "enemy_shark": return Shark(AquaArt.Danger);
                case "enemy_ambusher": return Ambusher(AquaArt.Hex(0x8C4FA6));
                case "salvage": return Barrel(AquaArt.Industrial, AquaArt.Interact);
                case "salvage_ammo": return Crate(AquaArt.IndustrialDark, AquaArt.Hex(0xE0B23A), Icon.Stripe);
                case "salvage_medkit": return Crate(AquaArt.Hex(0xE9ECE6), AquaArt.Hex(0xD4342B), Icon.Cross);
                case "facility_purifier_basic": return Crate(AquaArt.Industrial, AquaArt.Hex(0x4FA8D1), Icon.Drop);
                case "facility_workbench_basic": return Crate(AquaArt.Raft, AquaArt.Industrial, Icon.Tool);
                case "facility_storage_basic": return Crate(AquaArt.IndustrialDark, AquaArt.Interact, Icon.Lid);
                case "campfire": return Campfire();
                case "recovery_crate": return Crate(AquaArt.Hex(0x3A6E5F), AquaArt.Interact, Icon.Arrow);
                case "danger_boat": return Boat(AquaArt.Shade(AquaArt.Industrial, 0.8f), AquaArt.Danger);
                case "pistol": return Pistol(AquaArt.Hex(0x383E46));
                case "blocker": return Crate(AquaArt.Industrial, AquaArt.IndustrialDark, Icon.None);
                case "interaction": return Pillar(AquaArt.Interact, AquaArt.Shade(AquaArt.Interact, 1.25f));
                case "buoy": return Barrel(AquaArt.Danger, AquaArt.Text);
                default: return Barrel(AquaArt.Industrial, AquaArt.Interact);
            }
        }

        private enum Icon { None, Cross, Stripe, Drop, Tool, Lid, Arrow }

        private static bool InEllipse(float u, float v, float cx, float cy, float rx, float ry)
        {
            var dx = (u - cx) / rx;
            var dy = (v - cy) / ry;
            return dx * dx + dy * dy <= 1f;
        }

        // Half-plane helper for triangular fins/spikes/arrows.
        private static bool Below(float u, float v, float ax, float ay, float bx, float by) =>
            (bx - ax) * (v - ay) - (by - ay) * (u - ax) > 0f;

        private static Sprite Actor(Color body, Color vest)
        {
            var tex = AquaArt.Paint(96, 128, (u, v) =>
            {
                var head = InEllipse(u, v, 0.5f, 0.84f, 0.15f, 0.13f);
                var torso = InEllipse(u, v, 0.5f, 0.40f, 0.24f, 0.34f);
                if (head) return AquaArt.Shade(body, 1.08f);
                if (torso) return v < 0.42f ? vest : (v > 0.6f ? AquaArt.Shade(body, 1.12f) : body);
                return Color.clear;
            });
            AquaArt.Stroke(tex, AquaArt.Shade(body, 0.4f), 2);
            return ToSprite(tex, new Vector2(0.5f, 0.02f));
        }

        private static Sprite Shark(Color body)
        {
            var belly = AquaArt.Shade(body, 1.2f);
            var tex = AquaArt.Paint(168, 92, (u, v) =>
            {
                var hull = InEllipse(u, v, 0.54f, 0.46f, 0.36f, 0.19f);
                var tail = u < 0.22f && Below(u, v, 0.22f, 0.5f, 0.02f, 0.86f) && !Below(u, v, 0.22f, 0.5f, 0.02f, 0.14f);
                var fin = v > 0.6f && Below(u, v, 0.42f, 0.6f, 0.56f, 0.98f) && !Below(u, v, 0.62f, 0.6f, 0.56f, 0.98f);
                if (u > 0.78f && u < 0.84f && v > 0.5f && v < 0.58f && hull) return AquaArt.Night; // eye
                if (hull) return v < 0.42f ? belly : body;
                if (tail || fin) return AquaArt.Shade(body, 0.85f);
                return Color.clear;
            });
            AquaArt.Stroke(tex, AquaArt.Shade(body, 0.45f), 2);
            return ToSprite(tex, new Vector2(0.5f, 0.12f));
        }

        private static Sprite Ambusher(Color body)
        {
            var tex = AquaArt.Paint(120, 120, (u, v) =>
            {
                var hull = InEllipse(u, v, 0.5f, 0.4f, 0.3f, 0.27f);
                var spike = v > 0.55f && (Spike(u, v, 0.32f) || Spike(u, v, 0.5f) || Spike(u, v, 0.68f));
                if (hull) return v < 0.4f ? AquaArt.Shade(body, 0.85f) : body;
                if (spike) return AquaArt.Shade(body, 0.9f);
                return Color.clear;
            });
            AquaArt.Stroke(tex, AquaArt.Shade(body, 0.45f), 2);
            return ToSprite(tex, new Vector2(0.5f, 0.05f));
        }

        private static bool Spike(float u, float v, float cx) =>
            Mathf.Abs(u - cx) < (0.9f - v) * 0.14f && v < 0.9f;

        private static Sprite Barrel(Color body, Color rim)
        {
            var tex = AquaArt.Paint(96, 112, (u, v) =>
            {
                if (!InEllipse(u, v, 0.5f, 0.5f, 0.33f, 0.44f)) return Color.clear;
                var band = (v > 0.28f && v < 0.34f) || (v > 0.66f && v < 0.72f);
                if (band) return rim;
                var lit = u + (1f - v) * 0.3f;
                return AquaArt.Shade(body, Mathf.Lerp(0.85f, 1.15f, Mathf.Clamp01(lit - 0.3f)));
            });
            AquaArt.Stroke(tex, AquaArt.Shade(body, 0.4f), 2);
            return ToSprite(tex, new Vector2(0.5f, 0.04f));
        }

        private static Sprite Crate(Color body, Color accent, Icon icon)
        {
            var tex = AquaArt.Paint(112, 112, (u, v) =>
            {
                var box = u > 0.12f && u < 0.88f && v > 0.06f && v < 0.9f;
                if (!box) return Color.clear;
                if (DrawIcon(icon, u, v)) return accent;
                var seam = Mathf.Abs(v - 0.48f) < 0.02f || Mathf.Abs(u - 0.5f) < 0.02f;
                if (seam) return AquaArt.Shade(body, 0.75f);
                return AquaArt.Shade(body, Mathf.Lerp(0.82f, 1.12f, v));
            });
            AquaArt.Stroke(tex, AquaArt.Shade(body, 0.42f), 2);
            return ToSprite(tex, new Vector2(0.5f, 0.03f));
        }

        private static bool DrawIcon(Icon icon, float u, float v)
        {
            switch (icon)
            {
                case Icon.Cross:
                    return (Mathf.Abs(u - 0.5f) < 0.08f && v > 0.3f && v < 0.68f) ||
                           (Mathf.Abs(v - 0.49f) < 0.08f && u > 0.31f && u < 0.69f);
                case Icon.Stripe:
                    return Mathf.Abs((u - v) ) < 0.08f && u > 0.2f && u < 0.8f;
                case Icon.Drop:
                    return InEllipse(u, v, 0.5f, 0.42f, 0.12f, 0.16f);
                case Icon.Tool:
                    return (Mathf.Abs(u - 0.5f) < 0.06f && v > 0.28f && v < 0.6f) || InEllipse(u, v, 0.5f, 0.62f, 0.14f, 0.08f);
                case Icon.Lid:
                    return Mathf.Abs(v - 0.74f) < 0.05f && u > 0.18f && u < 0.82f;
                case Icon.Arrow:
                    return v < 0.62f && v > 0.3f && Mathf.Abs(u - 0.5f) < (0.62f - v) * 1.1f && v > 0.44f ||
                           (Mathf.Abs(u - 0.5f) < 0.07f && v > 0.3f && v < 0.5f);
                default: return false;
            }
        }

        private static Sprite Campfire()
        {
            var log = AquaArt.Raft;
            var tex = AquaArt.Paint(112, 100, (u, v) =>
            {
                var logs = v < 0.34f && (Mathf.Abs((u - 0.5f) + (v - 0.2f) * 0.8f) < 0.08f ||
                                          Mathf.Abs((u - 0.5f) - (v - 0.2f) * 0.8f) < 0.08f);
                var flameWidth = (0.95f - v) * 0.34f;
                var flame = v > 0.26f && v < 0.95f && Mathf.Abs(u - 0.5f) < flameWidth;
                if (logs) return AquaArt.Shade(log, 0.8f);
                if (flame) return v > 0.6f ? AquaArt.Hex(0xFFD24A) : AquaArt.Hex(0xFF7A1A);
                return Color.clear;
            });
            AquaArt.Stroke(tex, AquaArt.Hex(0x7A2E05), 1);
            return ToSprite(tex, new Vector2(0.5f, 0.04f));
        }
        private static Sprite Boat(Color hull, Color accent)
        {
            var tex = AquaArt.Paint(192, 96, (u, v) =>
            {
                // Tilted, half-sunk hull: a trapezoid dipping to the right.
                var deck = 0.62f - u * 0.18f;
                var keel = 0.14f + u * 0.06f;
                var body = v < deck && v > keel && u > 0.06f && u < 0.94f;
                if (!body) return Color.clear;
                if (Mathf.Abs(v - (deck - 0.05f)) < 0.04f) return accent; // gunwale stripe
                var waterline = v < 0.3f;
                return waterline ? AquaArt.Shade(hull, 0.7f) : AquaArt.Shade(hull, Mathf.Lerp(0.9f, 1.1f, v));
            });
            AquaArt.Stroke(tex, AquaArt.Shade(hull, 0.5f), 2);
            return ToSprite(tex, new Vector2(0.5f, 0.12f));
        }

        private static Sprite Pillar(Color body, Color cap)
        {
            var tex = AquaArt.Paint(72, 128, (u, v) =>
            {
                var column = u > 0.33f && u < 0.67f && v > 0.04f && v < 0.9f;
                var top = v >= 0.86f && v < 0.98f && u > 0.28f && u < 0.72f;
                if (top) return cap;
                if (!column) return Color.clear;
                return AquaArt.Shade(body, Mathf.Lerp(1.12f, 0.85f, u));
            });
            AquaArt.Stroke(tex, AquaArt.Shade(body, 0.45f), 2);
            return ToSprite(tex, new Vector2(0.5f, 0.03f));
        }

        private static Sprite Pistol(Color metal)
        {
            var tex = AquaArt.Paint(72, 48, (u, v) =>
            {
                var barrel = v > 0.55f && v < 0.8f && u > 0.2f && u < 0.92f;
                var grip = u > 0.28f && u < 0.5f && v > 0.12f && v < 0.6f;
                if (barrel || grip) return AquaArt.Shade(metal, Mathf.Lerp(0.9f, 1.2f, v));
                return Color.clear;
            });
            AquaArt.Stroke(tex, AquaArt.Shade(metal, 0.5f), 1);
            return ToSprite(tex, new Vector2(0.5f, 0.5f));
        }

        private static Texture2D PaintSea()
        {
            return AquaArt.Paint(128, 128, (u, v) =>
            {
                var wave = AquaArt.ValueNoise(u * 6f, v * 6f) * 0.6f + AquaArt.ValueNoise(u * 14f + 3f, v * 14f) * 0.4f;
                var baseColor = Color.Lerp(AquaArt.SeaDeep, AquaArt.Sea, wave);
                var crest = AquaArt.ValueNoise(u * 10f, v * 10f + 5f);
                if (crest > 0.82f) baseColor = Color.Lerp(baseColor, AquaArt.SeaFoam, (crest - 0.82f) * 4f);
                return baseColor;
            }, tileable: true);
        }

        private static Texture2D PaintWood()
        {
            return AquaArt.Paint(128, 128, (u, v) =>
            {
                var plank = Mathf.FloorToInt(u * 5f);
                var seam = Mathf.Abs(u * 5f - plank) < 0.06f || Mathf.Abs(u * 5f - plank - 1f) < 0.06f;
                var grain = AquaArt.ValueNoise(u * 24f + plank * 7f, v * 4f);
                var baseColor = Color.Lerp(AquaArt.RaftDark, AquaArt.Raft, grain * 0.6f + 0.3f);
                return seam ? AquaArt.Shade(baseColor, 0.6f) : baseColor;
            }, tileable: true);
        }
    }
}
