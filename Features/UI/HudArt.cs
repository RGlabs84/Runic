using System;
using System.Collections.Generic;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Vfx;

namespace Wub_Runic.Features.UI
{
    /// <summary>
    /// Code-drawn sprites for the HUD spell bar. PORTED from BarrkUI (VikingOS) HallOfArms/UI/NorseArt.cs: the palette,
    /// <see cref="Socket"/> and <see cref="White"/> verbatim, and its Raster (top-left origin, flipped into Unity's
    /// bottom-up rows on output). <see cref="Rim"/> is new, drawn the same way: a white nine-sliced ring to tint by aett.
    /// The rune glyphs are cut from Core's rune atlas (<see cref="RuneMaterials.Atlas"/>, cell = RuneGlyphs.IndexOf),
    /// so the HUD shows the same strokes as the inscriptions and spells.
    ///
    /// Every sprite is real (Image.fillAmount does nothing on a sprite-less Image - MistsofAvalor Mobs/AvalorBossBar.cs:177)
    /// and cached; textures are HideAndDontSave so a scene change's UnloadUnusedAssets can't take them, and the cache is
    /// still null-checked like NorseArt's.
    /// </summary>
    internal static class HudArt
    {
        // NorseArt palette (the tones the spell bar uses).
        public static readonly Color Iron = new Color32(0x7d, 0x81, 0x89, 0xff);
        public static readonly Color IronDark = new Color32(0x3b, 0x3e, 0x44, 0xff);
        public static readonly Color IronLight = new Color32(0xb4, 0xb8, 0xbf, 0xff);
        public static readonly Color Gold = new Color32(0xd9, 0xa4, 0x41, 0xff);
        public static readonly Color GoldDeep = new Color32(0x7c, 0x5a, 0x22, 0xff);
        public static readonly Color Bone = new Color32(0xeb, 0xe3, 0xd1, 0xff);

        private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();
        private static readonly Sprite[] Glyphs = new Sprite[RuneGlyphs.Count];

        /// <summary>A socket well: dark iron hollow with a bevelled iron rim (NorseArt.Socket, verbatim).</summary>
        public static Sprite Socket() => Cached("socket", () =>
        {
            const int s = 64, rim = 4;
            var c = new Raster(s, s);
            c.Fill((x, y) =>
            {
                float dx = (x - s / 2f) / (s / 2f), dy = (y - s * 0.4f) / (s / 2f);
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                return Color.Lerp(new Color(0.17f, 0.18f, 0.19f, 1f), new Color(0.06f, 0.06f, 0.07f, 1f), Mathf.Clamp01(r * 0.8f));
            });
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    int d = Math.Min(Math.Min(x, y), Math.Min(s - 1 - x, s - 1 - y));
                    if (d < rim)
                    {
                        bool topLeft = x < y ? x < s - 1 - y : y < s - 1 - x;
                        c.Set(x, y, d == 0 ? IronDark : topLeft ? Shade(IronLight, 0.85f) : Shade(Iron, 0.8f));
                    }
                }
            return c.ToSprite("Runic hud socket", new Vector4(rim + 2, rim + 2, rim + 2, rim + 2));
        });

        /// <summary>A plain white square, for tinted fills and the radial cooldown wipe (NorseArt.White, verbatim).</summary>
        public static Sprite White() => Cached("white", () =>
        {
            var c = new Raster(4, 4);
            c.Fill((x, y) => Color.white);
            return c.ToSprite("Runic hud white", new Vector4(1, 1, 1, 1));
        });

        /// <summary>A thin white ring just inside the socket's iron rim, nine-sliced, tinted by the slot's aett.</summary>
        public static Sprite Rim() => Cached("rim", () =>
        {
            const int s = 64, inset = 4, band = 2;
            var c = new Raster(s, s);
            c.Fill((x, y) =>
            {
                int d = Math.Min(Math.Min(x, y), Math.Min(s - 1 - x, s - 1 - y));
                if (d < inset || d >= inset + band) return Color.clear;
                return new Color(1f, 1f, 1f, 1f);
            });
            return c.ToSprite("Runic hud rim", new Vector4(inset + band + 1, inset + band + 1, inset + band + 1, inset + band + 1));
        });

        /// <summary>The rune's glyph cut from the shared atlas (white ink + halo; tint with Image.color), or null.</summary>
        public static Sprite Glyph(string runeId)
        {
            int i = RuneGlyphs.IndexOf(runeId);
            if (i < 0) return null;
            if (Glyphs[i] != null) return Glyphs[i];

            Texture2D atlas = RuneMaterials.Atlas;
            int cell = RuneMaterials.CellPx;
            // RuneRaster lays cells out top-down; RuneMaterials flips rows on upload, so the cell's bottom-up y is
            // height - (row + 1) * cell.
            int col = i % RuneRaster.Columns, row = i / RuneRaster.Columns;
            var rect = new Rect(col * cell, atlas.height - (row + 1) * cell, cell, cell);
            Sprite s = Sprite.Create(atlas, rect, new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            s.name = "Runic hud glyph " + runeId;
            s.hideFlags = HideFlags.HideAndDontSave;
            Glyphs[i] = s;
            return s;
        }

        private static Color Shade(Color c, float k) => new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), c.a);

        private static Sprite Cached(string key, Func<Sprite> make)
        {
            if (Cache.TryGetValue(key, out Sprite s) && s != null) return s;
            s = make();
            Cache[key] = s;
            return s;
        }

        /// <summary>NorseArt's rasteriser, trimmed to what the bar draws. Top-left origin; flipped on output.</summary>
        private sealed class Raster
        {
            private readonly int _w, _h;
            private readonly Color[] _px;

            public Raster(int w, int h)
            {
                _w = w;
                _h = h;
                _px = new Color[w * h];
            }

            public void Fill(Func<int, int, Color> shader)
            {
                for (int y = 0; y < _h; y++)
                    for (int x = 0; x < _w; x++) _px[y * _w + x] = shader(x, y);
            }

            public void Set(int x, int y, Color c)
            {
                if (x < 0 || y < 0 || x >= _w || y >= _h) return;
                _px[y * _w + x] = c;
            }

            public Sprite ToSprite(string name, Vector4 border)
            {
                var tex = new Texture2D(_w, _h, TextureFormat.RGBA32, false)
                {
                    name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
                };
                var flipped = new Color[_px.Length];
                for (int y = 0; y < _h; y++) Array.Copy(_px, y * _w, flipped, (_h - 1 - y) * _w, _w);
                tex.SetPixels(flipped);
                tex.Apply(false, true);
                Sprite sprite = Sprite.Create(tex, new Rect(0, 0, _w, _h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
                sprite.name = name;
                sprite.hideFlags = HideFlags.HideAndDontSave;
                return sprite;
            }
        }
    }
}
