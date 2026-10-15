using System.Collections.Generic;
using UnityEngine;

namespace Aqua.Presentation
{
    // Code-native HUD symbols. World sprites retain their separate art acceptance gate.
    public static class AquaCommandIcons
    {
        private static readonly Dictionary<string, Sprite> Icons = new();
        public static Sprite Get(string key)
        {
            if (Icons.TryGetValue(key, out var icon)) return icon;
            var texture = AquaArt.Paint(128, 128, (x, y) => Paint(key, x, y));
            texture.name = "HUD_" + key;
            var sprite = Sprite.Create(texture, new Rect(0, 0, 128, 128), new Vector2(.5f, .5f), 64);
            sprite.name = texture.name;
            Icons[key] = sprite;
            return sprite;
        }
        private static bool Box(float x, float y, float left, float bottom, float width, float height) =>
            x >= left && x <= left + width && y >= bottom && y <= bottom + height;
        private static bool Disk(float x, float y, float cx, float cy, float radius) =>
            (x-cx)*(x-cx)+(y-cy)*(y-cy) <= radius*radius;
        private static bool Line(float x, float y, float ax, float ay, float bx, float by, float radius)
        {
            var p = new Vector2(x-ax, y-ay); var v = new Vector2(bx-ax, by-ay);
            return (p - v * Mathf.Clamp01(Vector2.Dot(p,v)/v.sqrMagnitude)).sqrMagnitude <= radius*radius;
        }
        private static Color Paint(string key, float x, float y)
        {
            var metal = AquaArt.Hex(0xABB8B5); var wood = AquaArt.Hex(0xBA9258);
            var blue = AquaArt.Hex(0x79ACBC); var white = AquaArt.Hex(0xDDDCD0);
            var ink = AquaArt.Hex(0x18252A); var color = Color.clear;
            switch (key)
            {
                case "helm":
                    if (Mathf.Abs(Vector2.Distance(new Vector2(x,y), new Vector2(.5f,.5f))-.25f)<.033f) color=wood;
                    for(var i=0;i<8;i++) { var angle=i*Mathf.PI/4; if(Line(x,y,.5f,.5f,.5f+Mathf.Cos(angle)*.36f,.5f+Mathf.Sin(angle)*.36f,.022f)) color=metal; }
                    if(Disk(x,y,.5f,.5f,.075f)) color=wood;
                    break;
                case "repair":
                    if(Line(x,y,.28f,.22f,.67f,.68f,.065f)) color=metal;
                    if(Disk(x,y,.69f,.71f,.145f) && !Box(x,y,.67f,.72f,.22f,.22f)) color=metal;
                    if(Disk(x,y,.28f,.22f,.027f)) color=ink;
                    break;
                case "build":
                    if(Line(x,y,.37f,.18f,.61f,.73f,.055f)) color=wood;
                    if(Box(x,y,.39f,.69f,.39f,.15f)) color=metal;
                    if(Box(x,y,.32f,.70f,.10f,.16f)) color=metal;
                    break;
                case "workbench":
                    if(Box(x,y,.20f,.49f,.62f,.13f) || Box(x,y,.25f,.18f,.07f,.31f) || Box(x,y,.70f,.18f,.07f,.31f)) color=wood;
                    if(Box(x,y,.58f,.59f,.12f,.19f) || Box(x,y,.51f,.65f,.26f,.07f)) color=metal;
                    if(Line(x,y,.27f,.66f,.45f,.78f,.035f)) color=metal;
                    break;
                case "purifier":
                    if(Box(x,y,.20f,.22f,.25f,.46f)) color=metal;
                    if(Box(x,y,.23f,.66f,.19f,.10f) || Box(x,y,.55f,.19f,.25f,.30f)) color=blue;
                    if(Line(x,y,.44f,.51f,.68f,.51f,.027f) || Line(x,y,.68f,.51f,.68f,.42f,.027f)) color=white;
                    if(Box(x,y,.25f,.30f,.15f,.25f)) color=AquaArt.Hex(0x526D75);
                    break;
                case "backpack":
                    if(Box(x,y,.23f,.19f,.54f,.57f)) color=wood;
                    if(Box(x,y,.31f,.27f,.38f,.21f)) color=AquaArt.Hex(0x766346);
                    if(Box(x,y,.27f,.54f,.46f,.08f)) color=metal;
                    if(Box(x,y,.37f,.75f,.26f,.05f) || Box(x,y,.35f,.73f,.05f,.13f) || Box(x,y,.61f,.73f,.05f,.13f)) color=metal;
                    break;
                case "food":
                    if(Box(x,y,.28f,.23f,.44f,.51f)) color=metal;
                    if(Box(x,y,.29f,.39f,.42f,.20f)) color=wood;
                    if(Box(x,y,.28f,.24f,.44f,.045f) || Box(x,y,.28f,.71f,.44f,.05f)) color=white;
                    if(Disk(x,y,.5f,.49f,.07f)) color=AquaArt.Hex(0x71815A);
                    break;
                case "water":
                    if(Box(x,y,.34f,.20f,.32f,.49f) || Box(x,y,.42f,.67f,.16f,.11f)) color=blue;
                    if(Box(x,y,.40f,.78f,.20f,.08f)) color=metal;
                    if(Box(x,y,.38f,.27f,.04f,.33f)) color=white;
                    break;
                case "medicine":
                    if(Box(x,y,.22f,.24f,.56f,.42f)) color=white;
                    if(Box(x,y,.37f,.66f,.05f,.10f) || Box(x,y,.58f,.66f,.05f,.10f) || Box(x,y,.40f,.73f,.20f,.04f)) color=metal;
                    if(Box(x,y,.46f,.32f,.08f,.25f) || Box(x,y,.37f,.40f,.26f,.08f)) color=AquaArt.Hex(0xAA4A3D);
                    break;
            }
            if(color.a>0) color=AquaArt.Shade(color,.86f+y*.22f);
            return color;
        }
    }
}
