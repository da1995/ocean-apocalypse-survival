using UnityEngine;

namespace Aqua.Presentation
{
    /// <summary>
    /// Semantic palette and low-level procedural texture painting for the 2D presentation
    /// layer. Pure visuals: nothing here reads or writes gameplay state.
    /// </summary>
    public static class AquaArt
    {
        // Ocean surface colors follow art direction v2: blue water, restrained teal
        // transitions and pale reflected sky. These are material colors, not UI state colors.
        public static readonly Color Sea = Hex(0x286F8A);
        public static readonly Color SeaDeep = Hex(0x194C70);
        public static readonly Color SeaShallow = Hex(0x388B93);
        public static readonly Color SeaFoam = Hex(0xAACCD2);
        public static readonly Color Raft = Hex(0x8C6844);
        public static readonly Color RaftDark = Hex(0x6B4E31);
        public static readonly Color Player = Hex(0xF6A623);
        public static readonly Color Interact = Hex(0x4DE1C1);
        public static readonly Color Industrial = Hex(0x70777A);
        public static readonly Color IndustrialDark = Hex(0x4C5255);
        public static readonly Color Danger = Hex(0xFF7668);
        public static readonly Color Night = Hex(0x071A28);
        public static readonly Color Text = Hex(0xF0F4F1);

        public static Color Hex(int rgb) => new Color(
            ((rgb >> 16) & 0xFF) / 255f,
            ((rgb >> 8) & 0xFF) / 255f,
            (rgb & 0xFF) / 255f,
            1f);

        public static Color Shade(Color c, float factor) =>
            new Color(Mathf.Clamp01(c.r * factor), Mathf.Clamp01(c.g * factor), Mathf.Clamp01(c.b * factor), c.a);

        /// <summary>Paints a texture by evaluating <paramref name="f"/> over normalized coords.</summary>
        public static Texture2D Paint(int w, int h, System.Func<float, float, Color> f, bool tileable = false)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = tileable ? TextureWrapMode.Repeat : TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[w * h];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                    px[y * w + x] = f((x + 0.5f) / w, (y + 0.5f) / h);
            tex.SetPixels(px);
            tex.Apply(false);
            return tex;
        }

        /// <summary>Darkens the silhouette edge of a painted sprite to give it a readable outline.</summary>
        public static void Stroke(Texture2D tex, Color outline, int thickness)
        {
            var w = tex.width;
            var h = tex.height;
            var src = tex.GetPixels();
            var dst = (Color[])src.Clone();
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    if (src[y * w + x].a < 0.5f) continue;
                    var edge = false;
                    for (var dy = -thickness; dy <= thickness && !edge; dy++)
                        for (var dx = -thickness; dx <= thickness; dx++)
                        {
                            var nx = x + dx;
                            var ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h || src[ny * w + nx].a < 0.5f) { edge = true; break; }
                        }
                    if (edge) dst[y * w + x] = outline;
                }
            tex.SetPixels(dst);
            tex.Apply(false);
        }

        public static float Hash(float x, float y)
        {
            var n = Mathf.Sin(x * 127.1f + y * 311.7f) * 43758.5453f;
            return n - Mathf.Floor(n);
        }

        public static float ValueNoise(float x, float y)
        {
            var xi = Mathf.Floor(x);
            var yi = Mathf.Floor(y);
            var xf = x - xi;
            var yf = y - yi;
            var tl = Hash(xi, yi);
            var tr = Hash(xi + 1f, yi);
            var bl = Hash(xi, yi + 1f);
            var br = Hash(xi + 1f, yi + 1f);
            var u = xf * xf * (3f - 2f * xf);
            var v = yf * yf * (3f - 2f * yf);
            return Mathf.Lerp(Mathf.Lerp(tl, tr, u), Mathf.Lerp(bl, br, u), v);
        }
    }
}
