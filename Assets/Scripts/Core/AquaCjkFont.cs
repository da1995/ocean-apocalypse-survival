using UnityEngine;

namespace Aqua.Presentation
{
    /// <summary>Ship CJK glyphs with the player instead of depending on the target PC's fonts.</summary>
    public static class AquaCjkFont
    {
        private static Font bundled;
        private static Font world;
        public static Font Create(int size)
        {
            bundled ??= Resources.Load<Font>("Fonts/AquaCjkSC-Regular");
            if (bundled != null) return bundled;
            return Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "Arial Unicode MS" }, size);
        }
        // Separate imported font assets own separate native atlases. Instantiating a dynamic Font
        // copies its native atlas binding and produces stale UVs when another copy repacks it.
        public static Font World => world != null ? world : world = Resources.Load<Font>("Fonts/AquaCjkSC-World") ?? Create(64);
        public static void Release(Font font)
        {
            if (font != null && font != bundled && font != world)
            {
                Object.Destroy(font);
            }
        }
    }
}
