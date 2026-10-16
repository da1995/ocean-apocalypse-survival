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
            // Ground candidates are authored as flat, repeatable textures. Keep the
            // procedural paint only as a deterministic fallback for missing content.
            var resourceKey = key switch
            {
                "sea" => "deep_ocean",
                "wood" => "raft_deck_api",
                "shallows" => "shallows",
                "mangrove" => "mangrove",
                "current" => "current",
                "skyline" => "skyline",
                _ => null
            };
            var tex = !string.IsNullOrEmpty(resourceKey)
                ? Resources.Load<Texture2D>("AquaSprites/Ground/" + resourceKey)
                : null;
            if (tex == null) tex = key == "wood" ? PaintWood() : PaintSea();
            TextureCache[key] = tex;
            return tex;
        }

        public static Sprite GetOptional(string key) => Resources.Load<Sprite>("AquaSprites/" + key);

        private static Sprite ToSprite(Texture2D tex, Vector2 pivot)
        {
            tex.name = "AquaProc";
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), pivot, PixelsPerUnit, 0,
                SpriteMeshType.FullRect);
        }

        private static Sprite BuildPlaceholder(string key)
        {
            if (key.StartsWith("region_")) return AquaS4SpriteFactory.Build(key);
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
                case "canned_food": return Crate(AquaArt.Raft, AquaArt.Hex(0xE0B23A), Icon.Stripe);
                case "clean_water": return Crate(AquaArt.Hex(0x4B8392), AquaArt.Hex(0x9BE1E4), Icon.Drop);
                case "medkit_basic": return Crate(AquaArt.Hex(0xE9ECE6), AquaArt.Hex(0xD4342B), Icon.Cross);
                case "campfire": return Campfire();
                case "deck": return ToSprite(GroundTexture("wood"), new Vector2(0.5f, 0.5f));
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
            // Engineering replacement for the old front-facing square. All faces share
            // one projected footprint; this remains a placeholder pending painted assets.
            var tex = AquaArt.Paint(192, 192, (u, v) =>
            {
                var point = new Vector2(u, v);
                Vector2 face;
                var top = BoxFace(point, new Vector2(.10f, .70f), new Vector2(.42f, -.23f), new Vector2(.38f, .20f), out face);
                var right = false;
                if (!top && !BoxFace(point, new Vector2(.10f, .33f), new Vector2(.42f, -.23f), new Vector2(0f, .37f), out face))
                {
                    right = true;
                    if (!BoxFace(point, new Vector2(.52f, .10f), new Vector2(.38f, .20f), new Vector2(0f, .37f), out face))
                        return Color.clear;
                }
                var grain = AquaArt.ValueNoise(face.x * 22f, face.y * 3f);
                var shade = top ? 1.19f : right ? .67f : .93f;
                var color = AquaArt.Shade(body, shade + (grain - .5f) * .12f);
                var rim = face.x < .035f || face.x > .965f || face.y < .035f || face.y > .965f;
                if (rim) return AquaArt.Shade(body, top ? .77f : .48f);
                // Reinforcing bands and lid seams follow the face projection, not screen axes.
                var band = Mathf.Abs(face.x - .16f) < .032f || Mathf.Abs(face.x - .84f) < .032f;
                if (band) color = AquaArt.Shade(AquaArt.Industrial, top ? 1.05f : right ? .60f : .81f);
                if (top && Mathf.Abs(face.y - .50f) < .012f) color = AquaArt.Shade(body, .63f);
                if (!top && face.y < .12f) color = AquaArt.Shade(color, .80f);
                if (!top && !right && DrawIcon(icon, face.x, face.y)) color = Color.Lerp(accent, body, .25f);
                if (band && (Mathf.Abs(face.y - .17f) < .017f || Mathf.Abs(face.y - .83f) < .017f))
                    color = AquaArt.Hex(0xA2A59B);
                return color;
            });
            return ToSprite(tex, new Vector2(0.52f, 0.10f));
        }

        private static bool BoxFace(Vector2 p, Vector2 origin, Vector2 across, Vector2 up, out Vector2 uv)
        {
            var delta = p - origin;
            var determinant = across.x * up.y - across.y * up.x;
            uv = new Vector2((delta.x * up.y - delta.y * up.x) / determinant,
                (across.x * delta.y - across.y * delta.x) / determinant);
            return uv.x >= 0f && uv.x <= 1f && uv.y >= 0f && uv.y <= 1f;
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
            // A periodic field is essential here: Repeat on ordinary ValueNoise leaves
            // visible square seams. Broad washes establish depth; broken, soft crests
            // suggest moving water without covering the play area in white noise.
            var tex = AquaArt.Paint(512, 512, (u, v) =>
            {
                var depth = SeaNoise(u, v, 4, 4, 11) * 0.72f +
                            SeaNoise(u, v, 9, 7, 29) * 0.28f;
                var baseColor = Color.Lerp(AquaArt.SeaDeep, AquaArt.Sea, 0.32f + depth * 0.68f);
                var shallow = Mathf.SmoothStep(0f, 1f,
                    Mathf.InverseLerp(0.48f, 0.86f, SeaNoise(u, v, 3, 3, 67)));
                baseColor = Color.Lerp(baseColor, AquaArt.SeaShallow, shallow * 0.52f);

                var bend = SeaNoise(u, v, 7, 5, 43);
                var phase = (v * 15f + u * 2f + bend * 1.3f) * Mathf.PI * 2f;
                var swell = Mathf.Sin(phase);
                baseColor = AquaArt.Shade(baseColor, 0.99f + swell * 0.015f);

                var brokenCrest = Mathf.SmoothStep(0f, 1f,
                    Mathf.InverseLerp(0.66f, 0.90f, SeaNoise(u, v, 17, 13, 97)));
                var crest = Mathf.Pow(Mathf.Clamp01(swell), 10f) * brokenCrest;
                return Color.Lerp(baseColor, AquaArt.SeaFoam, crest * 0.09f);
            }, tileable: true);
            tex.name = "AquaSea_PeriodicWashes";
            tex.anisoLevel = 4;
            return tex;
        }

        private static float SeaNoise(float u, float v, int columns, int rows, int seed)
        {
            var x = u * columns;
            var y = v * rows;
            var ix = Mathf.FloorToInt(x);
            var iy = Mathf.FloorToInt(y);
            var fx = x - ix;
            var fy = y - iy;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            var left = ((ix % columns) + columns) % columns;
            var bottom = ((iy % rows) + rows) % rows;
            var right = (left + 1) % columns;
            var top = (bottom + 1) % rows;
            return Mathf.Lerp(
                Mathf.Lerp(AquaArt.Hash(left + seed, bottom), AquaArt.Hash(right + seed, bottom), fx),
                Mathf.Lerp(AquaArt.Hash(left + seed, top), AquaArt.Hash(right + seed, top), fx), fy);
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
