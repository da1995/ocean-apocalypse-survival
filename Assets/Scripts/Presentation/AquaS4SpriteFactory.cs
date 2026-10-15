using System;
using UnityEngine;

namespace Aqua.Presentation
{
    // Painted, code-native environment sprites. Deterministic source remains editable;
    // visual sign-off against the project master is recorded separately from function tests.
    public static class AquaS4SpriteFactory
    {
        private sealed class Painter
        {
            public const int Size = 512;
            public readonly Color[] pixels = new Color[Size * Size];
            private Color Timber = AquaArt.Hex(0x94724D), Steel = AquaArt.Hex(0x71858B), Rust = AquaArt.Hex(0x9D603E);
            private void Put(int x, int y, Color color, float shade = 1f)
            {
                if (x < 0 || x >= Size || y < 0 || y >= Size) return;
                var noise = (Mathf.PerlinNoise(x * 0.045f, y * 0.06f) - 0.5f) * 0.15f;
                color = AquaArt.Shade(color, shade + noise);
                var index = y * Size + x;
                var old = pixels[index];
                var alpha = color.a + old.a * (1f - color.a);
                if (alpha <= 0) return;
                pixels[index] = new Color((color.r * color.a + old.r * old.a * (1f - color.a)) / alpha,
                    (color.g * color.a + old.g * old.a * (1f - color.a)) / alpha,
                    (color.b * color.a + old.b * old.a * (1f - color.a)) / alpha, alpha);
            }
            public void Oval(float cx, float cy, float rx, float ry, Color color)
            {
                for (var y = Mathf.Max(0, (int)(cy - ry)); y <= Mathf.Min(Size - 1, cy + ry); y++)
                    for (var x = Mathf.Max(0, (int)(cx - rx)); x <= Mathf.Min(Size - 1, cx + rx); x++)
                    {
                        var dx = (x - cx) / rx; var dy = (y - cy) / ry; var distance = dx * dx + dy * dy;
                        if (distance < 1f) Put(x, y, color, 0.86f + dy * 0.09f + (1f - distance) * 0.2f);
                    }
            }
            public void Poly(Color color, params Vector2[] points)
            {
                var minX = Size; var minY = Size; var maxX = 0; var maxY = 0;
                foreach (var point in points) { minX = Math.Min(minX, (int)point.x); minY = Math.Min(minY, (int)point.y); maxX = Math.Max(maxX, (int)point.x); maxY = Math.Max(maxY, (int)point.y); }
                for (var y = Math.Max(0, minY); y <= Math.Min(Size - 1, maxY); y++)
                    for (var x = Math.Max(0, minX); x <= Math.Min(Size - 1, maxX); x++)
                    {
                        var inside = false;
                        for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
                            if ((points[i].y > y) != (points[j].y > y) && x < (points[j].x - points[i].x) * (y - points[i].y) / (points[j].y - points[i].y) + points[i].x) inside = !inside;
                        if (inside) Put(x, y, color);
                    }
            }
            public void Line(float ax, float ay, float bx, float by, Color color, float thickness = 2)
            {
                var distance = Vector2.Distance(new Vector2(ax, ay), new Vector2(bx, by));
                var steps = Math.Max(1, Mathf.CeilToInt(distance));
                for (var i = 0; i <= steps; i++) Oval(Mathf.Lerp(ax, bx, i / (float)steps), Mathf.Lerp(ay, by, i / (float)steps), thickness, thickness, color);
            }
            public void Box(float x, float y, float w, float d, float height, Color color)
            {
                Poly(AquaArt.Shade(color, 0.55f), new Vector2(x-w,y+height),new Vector2(x,y-d+height),new Vector2(x,y-d),new Vector2(x-w,y));
                Poly(AquaArt.Shade(color, 0.76f), new Vector2(x,y-d+height),new Vector2(x+w,y+height),new Vector2(x+w,y),new Vector2(x,y-d));
                Poly(AquaArt.Shade(color, 1.15f), new Vector2(x-w,y+height),new Vector2(x,y+d+height),new Vector2(x+w,y+height),new Vector2(x,y-d+height));
                Line(x-w,y+height,x,y+d+height,AquaArt.Shade(color,1.3f),1);
                Line(x,y+d+height,x+w,y+height,AquaArt.Shade(color,1.2f),1);
                Line(x,y-d+height,x,y-d,AquaArt.Shade(color,0.45f),1);
            }
            public void Contact()
            {
                Oval(255,80,218,45,new Color(0.05f,0.15f,0.19f,0.17f));
                Line(85,85,170,64,new Color(0.6f,0.8f,0.79f,0.7f),2);
                Line(337,73,420,92,new Color(0.6f,0.8f,0.79f,0.6f),2);
            }
            public void Rock(float x, float y, float size)
            {
                var stone = AquaArt.Hex(0x656F66);
                Poly(AquaArt.Shade(stone,0.6f),new Vector2(x-size,y),new Vector2(x-size*.75f,y+size*.7f),new Vector2(x-size*.1f,y+size),new Vector2(x+size*.8f,y+size*.6f),new Vector2(x+size,y),new Vector2(x,y-size*.3f));
                Poly(stone,new Vector2(x-size*.75f,y+size*.7f),new Vector2(x-size*.1f,y+size),new Vector2(x+size*.8f,y+size*.6f),new Vector2(x+size*.3f,y+size*.2f),new Vector2(x-size*.25f,y+size*.3f));
                Line(x-size*.7f,y+size*.7f,x-size*.15f,y+size*.85f,AquaArt.Hex(0x9EA798),2);
                Line(x,y+size*.6f,x+size*.3f,y+size*.2f,AquaArt.Hex(0x424D48),1);
            }
            public void Paint(string key)
            {
                Contact();
                if (key == "region_mangrove")
                {
                    for (var i=0;i<8;i++) { var x=100+i*42; Line(250,180,x,65,Timber,7); Line(x,65,x-12,90,AquaArt.Hex(0x464239),3); }
                    Line(245,95,230,295,AquaArt.Hex(0x5D513A),16); Line(248,165,330,308,Timber,11); Line(235,210,163,318,Timber,10);
                    for(var i=0;i<32;i++)
                    {
                        var a=i*2.4f; var radius=45+(i%7)*13;
                        var x=255+Mathf.Cos(a)*radius; var y=340+Mathf.Sin(a)*radius*.53f;
                        Oval(x,y,43+(i%3)*7,30,AquaArt.Hex(i%3==0?0x536E43: i%3==1?0x34523C:0x28483A));
                        for(var j=0;j<4;j++) Line(x-10+j*8,y+10,x-4+j*8,y+16,AquaArt.Hex(0x7D8C57),1);
                    }
                }
                else if (key == "region_ruin")
                {
                    Box(248,125,148,62,232,Steel);
                    for(var floor=0;floor<5;floor++) for(var column=0;column<6;column++)
                    {
                        var x=260+column*21; var y=130+floor*38+column*8.8f;
                        Poly(AquaArt.Hex(0x304B52),new Vector2(x,y),new Vector2(x+12,y+5),new Vector2(x+12,y+22),new Vector2(x,y+17));
                        Line(x,y+22,x+12,y+27,AquaArt.Hex(0x8B9999),1);
                    }
                    Box(225,364,74,28,21,AquaArt.Hex(0x687875));
                    Box(290,386,22,14,38,AquaArt.Hex(0x99A7A2));
                    Line(163,388,149,438,Steel,3); Line(149,438,215,448,Steel,2);
                    for(var i=0;i<8;i++) Line(103+i*35,140+i*14,118+i*35,161+i*14,Rust,2);
                    Poly(AquaArt.Hex(0x32494E),new Vector2(112,350),new Vector2(143,370),new Vector2(163,352),new Vector2(144,330));
                    Line(122,355,141,343,AquaArt.Hex(0xADB6AE),2);
                }
                else if (key == "region_wreck")
                {
                    Poly(AquaArt.Hex(0x3C5059),new Vector2(48,167),new Vector2(175,263),new Vector2(453,140),new Vector2(413,87),new Vector2(247,45),new Vector2(103,100));
                    Poly(Steel,new Vector2(48,180),new Vector2(175,283),new Vector2(453,156),new Vector2(374,115),new Vector2(237,74),new Vector2(103,124));
                    for(var i=0;i<12;i++) Line(104+i*17,133+i*7,211+i*17,109+i*7,AquaArt.Hex(0x46575C),2);
                    Box(233,180,72,28,66,AquaArt.Hex(0xACB6A8)); Box(192,262,28,18,43,Steel);
                    for(var i=0;i<4;i++) Box(280+i*22,157+i*7,9,6,13,Rust);
                    Line(196,320,196,451,Steel,4); Line(112,428,260,382,Steel,3);
                    Line(196,451,399,141,AquaArt.Hex(0xB4AF97),1); Line(196,451,69,178,AquaArt.Hex(0xB4AF97),1);
                    for(var i=0;i<9;i++) Line(97+i*29,120+i*5,105+i*29,130+i*5,Rust,3);
                }
                else if (key == "region_container")
                {
                    Box(250,114,181,58,110,Rust);
                    for(var i=0;i<13;i++) { var x=254+i*13; Line(x,91+i*4.2f,x,176+i*4.2f,AquaArt.Shade(Rust,0.55f),2); }
                    for(var i=0;i<6;i++) Line(92+i*23,162-i*8,233+i*23,214-i*8,AquaArt.Shade(Rust,1.35f),1);
                    Line(352,148,352,231,Steel,3); Line(370,157,370,238,Steel,3);
                    Box(254,233,45,23,27,Steel); Line(254,236,288,250,AquaArt.Hex(0xDDD0A0),3);
                }
                else if (key == "region_reef" || key == "region_coral")
                {
                    Oval(252,123,213,73,new Color(0.4f,0.68f,0.62f,0.45f));
                    Rock(214,140,96); Rock(327,96,64); Rock(116,92,47);
                    for(var i=0;i<16;i++)
                    {
                        var x=112+i*18; var y=73+Mathf.Sin(i*1.8f)*24; var c=AquaArt.Hex(i%2==0?0xAB7E6B:0x699B92);
                        Line(x,y,x+3,y+28,c,4); Line(x+2,y+15,x-8,y+24,c,2); Line(x+2,y+20,x+13,y+36,c,2);
                    }
                }
                else if (key == "region_debris")
                {
                    for(var i=0;i<9;i++) Box(101+i*33,100+Mathf.Sin(i*2.2f)*45,36,11,6,Timber);
                    Box(280,154,58,29,45,Steel); Box(158,209,34,15,29,Rust);
                    for(var i=0;i<5;i++) { Oval(160+i*31,146+i*14,16,8,Steel); Line(146+i*31,146+i*14,146+i*31,182+i*14,Steel,3); Oval(160+i*31,182+i*14,16,8,AquaArt.Shade(Steel,1.2f)); }
                    for(var i=0;i<6;i++) Line(264+i*12,102+i*8,302+i*12,118+i*8,AquaArt.Hex(0x323D39),3);
                }
                else if (key == "region_chest")
                {
                    Box(250,107,135,53,93,Timber);
                    for(var i=0;i<5;i++) Line(125,149+i*13,247,99+i*13,AquaArt.Shade(Timber,0.55f),1);
                    Line(185,196,185,112,Steel,5); Line(302,187,302,104,Steel,5);
                    Line(182,199,309,248,Steel,5); Line(306,187,364,210,Steel,5);
                    Box(260,135,14,5,14,AquaArt.Hex(0xCEB275));
                    for(var i=0;i<8;i++) Oval(129+i*32,154+i%3*7,2,2,Steel);
                }
                else if (key == "region_buoy")
                {
                    Oval(256,99,90,28,Rust); Box(256,103,32,15,130,Steel);
                    Line(224,204,288,229,AquaArt.Hex(0xD7C19B),3);
                    Box(256,245,22,11,30,AquaArt.Hex(0xCAB276));
                    Oval(256,285,10,9,AquaArt.Hex(0xE1C074));
                }
                else if (key == "region_bridge")
                {
                    for(var i=0;i<9;i++) Box(102+i*35,124+i*9,41,15,8,i%3==0?Rust:Steel);
                    Line(82,144,403,230,Steel,3); Line(109,186,398,266,Steel,3);
                    for(var i=0;i<9;i++) Line(102+i*35,146+i*9,102+i*35,180+i*9,Steel,2);
                    Line(283,170,317,85,AquaArt.Hex(0x484B45),6);
                }
            }
        }

        public static Sprite Build(string key)
        {
            var imported = AquaSpriteFactory.GetOptional(key) ?? (key == "region_chest" ? AquaSpriteFactory.GetOptional("chest_iron_closed") : null);
            if (imported != null) return imported;
            var painter = new Painter(); painter.Paint(key);
            var texture = new Texture2D(Painter.Size, Painter.Size, TextureFormat.RGBA32, false)
            { name = key + "_painted", filterMode = FilterMode.Bilinear };
            texture.SetPixels(painter.pixels); texture.Apply(false);
            return Sprite.Create(texture, new Rect(0,0,Painter.Size,Painter.Size), new Vector2(0.5f,0.08f), AquaSpriteFactory.PixelsPerUnit, 0, SpriteMeshType.FullRect);
        }
    }
}
