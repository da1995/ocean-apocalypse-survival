using System.Collections.Generic;
using UnityEngine;

namespace Aqua.Presentation
{
    /// <summary>Technical growth-stage sprites; formal hand-painted art acceptance remains separate.</summary>
    public static class AquaS5PlanterSprites
    {
        private static readonly Dictionary<string, Sprite> cache = new();
        private static bool Polygon(float x, float y, params Vector2[] points)
        {
            var inside = false;
            for (var i = 0; i < points.Length; i++)
            {
                var a = points[i]; var b = points[(i + 1) % points.Length];
                if ((a.y > y) != (b.y > y) && x < (b.x - a.x) * (y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }
        private static bool Ellipse(float x, float y, float cx, float cy, float rx, float ry) =>
            (x-cx)*(x-cx)/(rx*rx)+(y-cy)*(y-cy)/(ry*ry)<=1;
        public static Sprite Get(string cropId, int stage, int level)
        {
            var key = (cropId ?? "empty") + "_" + stage + "_" + level;
            if (cache.TryGetValue(key, out var found)) return found;
            var rim = new[] { new Vector2(.50f,.67f),new Vector2(.93f,.43f),new Vector2(.50f,.19f),new Vector2(.07f,.43f) };
            var soil = new[] { new Vector2(.50f,.60f),new Vector2(.83f,.43f),new Vector2(.50f,.26f),new Vector2(.17f,.43f) };
            var front = new[] {new Vector2(.07f,.43f),new Vector2(.50f,.19f),new Vector2(.50f,.055f),new Vector2(.07f,.29f)};
            var right = new[] {new Vector2(.50f,.19f),new Vector2(.93f,.43f),new Vector2(.93f,.29f),new Vector2(.50f,.055f)};
            var texture = AquaArt.Paint(192,160,(x,y)=> {
                var noise = AquaArt.Hash(x*192,y*160); var color=Color.clear;
                if (Ellipse(x,y,.5f,.10f,.43f,.065f)) color=new Color(.04f,.055f,.05f,.28f);
                if (Polygon(x,y,front)) color=AquaArt.Shade(AquaArt.Hex(0x74543A),.90f+noise*.12f);
                if (Polygon(x,y,right)) color=AquaArt.Shade(AquaArt.Hex(0x55473A),.92f+noise*.12f);
                if (Polygon(x,y,rim)) color=AquaArt.Shade(AquaArt.Hex(0xA68355),.95f+noise*.15f);
                if (Polygon(x,y,soil)) color=AquaArt.Shade(AquaArt.Hex(0x3E3D30),.84f+noise*.26f);
                if (color.a>.5f && !Polygon(x,y,soil) && (Mathf.Abs(x-.22f)<.012f||Mathf.Abs(x-.78f)<.012f))
                    color=AquaArt.Hex(level==2?0x91A29B:0x53594D);
                if (stage>0) for(var i=0;i<3;i++) {
                    var cx=.32f+i*.18f; var root=.39f+(i==1?.085f:0); var height=.08f+stage*.065f;
                    if (Mathf.Abs(x-cx)<.009f&&y>root&&y<root+height) color=AquaArt.Hex(0x5E7049);
                    for(var leaf=0;leaf<stage+1;leaf++) {
                        var cy=root+.045f+leaf*.05f; var shift=leaf%2==0?-.028f:.028f;
                        if(Ellipse(x,y,cx+shift,cy,.037f+stage*.006f,.018f)) color=AquaArt.Shade(AquaArt.Hex(cropId=="bean"?0x55765A:0x617748),.84f+noise*.28f);
                    }
                    if(stage==3&&Ellipse(x,y,cx,root+height,.020f,.020f)) color=AquaArt.Hex(cropId=="carrot"?0xBE8850:cropId=="salt_herb"?0xC7B899:0xAEAD6A);
                }
                return color;
            });
            AquaArt.Stroke(texture,AquaArt.Hex(0x30382F),1); texture.name="S5_Technical_Planter_"+key;
            var sprite=Sprite.Create(texture,new Rect(0,0,192,160),new Vector2(.5f,.045f),192,0,SpriteMeshType.FullRect);
            cache[key]=sprite; return sprite;
        }
    }
}
