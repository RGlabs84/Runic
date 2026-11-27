namespace Wub_Runic.Core.Vfx
{
    /// <summary>
    /// The 24 Elder Futhark runes as straight strokes in a unit box (x 0..1 left→right, y 0..1 TOP→bottom).
    /// Runes were cut with straight strokes, so they need no font. Pure data, no UnityEngine dependency, so the
    /// offline preview harness can compile it too.
    ///
    /// Base shapes from BarrkUI/HallOfArms/UI/RuneStrokes.cs (17 runes); Thurisaz, Gebo, Isa, Ehwaz, Ingwaz,
    /// Dagaz and Othala added here. Order is the traditional Futhark order, which is also the atlas order.
    /// </summary>
    public static class RuneGlyphs
    {
        /// <summary>The 24 base runes in Futhark order (atlas cells 0..23).</summary>
        public const int BaseCount = 24;

        /// <summary>0.2.0 bind-runes (atlas cells 24..35): id, first parent, second parent, optional drop (0..1) for the
        /// second rune's branches. Ids must match RuneCatalog (the parents here are the DRAWING order; RuneCatalog.BindOf is
        /// the name). Plain data so the offline preview harness needs no Runes.cs.</summary>
        public static readonly string[][] Binds =
        {
            new[] { "BrambleBlight", "Thurisaz", "Fehu" },
            new[] { "ChainLightning", "Thurisaz", "Raidho" },
            new[] { "OasisBloom", "Fehu", "Gebo" },
            new[] { "MendingLight", "Gebo", "Wunjo" },
            new[] { "GjallarCall", "Algiz", "Nauthiz" },
            new[] { "FrostLance", "Isa", "Hagalaz" },
            new[] { "WardensAegis", "Algiz", "Eihwaz" },
            new[] { "Sirocco", "Hagalaz", "Perthro" },
            new[] { "StormSurge", "Tiwaz", "Laguz", "0.42" },   // Laguz's hook lowered: at the top it lies on Tiwaz's arm
            new[] { "TyrsOath", "Tiwaz", "Mannaz" },
            new[] { "SunforgeBrand", "Ingwaz", "Dagaz" },
            new[] { "RallyingLight", "Berkano", "Dagaz" },
        };

        public const int Count = 36;

        /// <summary>Each base glyph: a list of polylines, each polyline x0,y0,x1,y1,...</summary>
        private static readonly float[][][] BaseStrokes =
        {
            /* Fehu ᚠ */     new[] { new[] { .3f, 0f, .3f, 1f }, new[] { .3f, .36f, .78f, .04f }, new[] { .3f, .62f, .78f, .3f } },
            /* Uruz ᚢ */     new[] { new[] { .3f, 1f, .3f, 0f, .72f, .34f, .72f, 1f } },
            /* Thurisaz ᚦ */ new[] { new[] { .3f, 0f, .3f, 1f }, new[] { .3f, .26f, .74f, .5f, .3f, .74f } },
            /* Ansuz ᚨ */    new[] { new[] { .3f, 0f, .3f, 1f }, new[] { .3f, .04f, .74f, .34f }, new[] { .3f, .3f, .74f, .6f } },
            /* Raidho ᚱ */   new[] { new[] { .3f, 0f, .3f, 1f }, new[] { .3f, 0f, .72f, .24f, .3f, .48f, .74f, 1f } },
            /* Kenaz ᚲ */    new[] { new[] { .72f, .12f, .3f, .5f, .72f, .88f } },
            /* Gebo ᚷ */     new[] { new[] { .2f, .04f, .8f, .96f }, new[] { .8f, .04f, .2f, .96f } },
            /* Wunjo ᚹ */    new[] { new[] { .3f, 0f, .3f, 1f }, new[] { .3f, 0f, .72f, .26f, .3f, .52f } },
            /* Hagalaz ᚺ */  new[] { new[] { .25f, 0f, .25f, 1f }, new[] { .75f, 0f, .75f, 1f }, new[] { .25f, .32f, .75f, .62f } },
            /* Nauthiz ᚾ */  new[] { new[] { .5f, 0f, .5f, 1f }, new[] { .28f, .34f, .72f, .62f } },
            /* Isa ᛁ */      new[] { new[] { .5f, 0f, .5f, 1f } },
            /* Jera ᛃ */     new[] { new[] { .46f, .14f, .2f, .42f, .46f, .7f }, new[] { .54f, .3f, .8f, .58f, .54f, .86f } },
            /* Eihwaz ᛇ */   new[] { new[] { .5f, 0f, .5f, 1f }, new[] { .5f, 0f, .78f, .22f }, new[] { .5f, 1f, .22f, .78f } },
            /* Perthro ᛈ */  new[] { new[] { .3f, 0f, .3f, 1f }, new[] { .3f, 0f, .72f, .26f, .72f, .02f }, new[] { .3f, 1f, .72f, .74f, .72f, .98f } },
            /* Algiz ᛉ */    new[] { new[] { .5f, 0f, .5f, 1f }, new[] { .5f, .46f, .18f, .06f }, new[] { .5f, .46f, .82f, .06f } },
            /* Sowilo ᛊ */   new[] { new[] { .66f, 0f, .3f, .42f, .7f, .58f, .34f, 1f } },
            /* Tiwaz ᛏ */    new[] { new[] { .5f, 0f, .5f, 1f }, new[] { .18f, .32f, .5f, 0f, .82f, .32f } },
            /* Berkano ᛒ */  new[] { new[] { .3f, 0f, .3f, 1f }, new[] { .3f, 0f, .72f, .25f, .3f, .5f, .72f, .75f, .3f, 1f } },
            /* Ehwaz ᛖ */    new[] { new[] { .22f, 0f, .22f, 1f }, new[] { .78f, 0f, .78f, 1f }, new[] { .22f, 0f, .5f, .36f, .78f, 0f } },
            /* Mannaz ᛗ */   new[] { new[] { .22f, 0f, .22f, 1f }, new[] { .78f, 0f, .78f, 1f }, new[] { .22f, 0f, .78f, .42f }, new[] { .78f, 0f, .22f, .42f } },
            /* Laguz ᛚ */    new[] { new[] { .35f, 0f, .35f, 1f }, new[] { .35f, 0f, .72f, .32f } },
            /* Ingwaz ᛜ */   new[] { new[] { .5f, .14f, .82f, .5f, .5f, .86f, .18f, .5f, .5f, .14f } },
            /* Dagaz ᛞ */    new[] { new[] { .2f, 0f, .2f, 1f, .8f, 0f, .8f, 1f, .2f, 0f } },
            /* Othala ᛟ */   new[] { new[] { .5f, 0f, .82f, .36f, .2f, 1f }, new[] { .5f, 0f, .18f, .36f, .8f, 1f } },
        };

        private static readonly string[] BaseOrder =
        {
            "Fehu", "Uruz", "Thurisaz", "Ansuz", "Raidho", "Kenaz", "Gebo", "Wunjo",
            "Hagalaz", "Nauthiz", "Isa", "Jera", "Eihwaz", "Perthro", "Algiz", "Sowilo",
            "Tiwaz", "Berkano", "Ehwaz", "Mannaz", "Laguz", "Ingwaz", "Dagaz", "Othala"
        };

        // Static initialisers run in TEXT order: these two must stay below BaseStrokes, BaseOrder and Binds.

        /// <summary>Rune ids: the 24 base runes in Futhark order, then the 12 bind-runes. Index = atlas cell.</summary>
        public static readonly string[] Order = BuildOrder();

        /// <summary>All glyphs in <see cref="Order"/>: the base runes, then each bind-rune built from its parents.</summary>
        public static readonly float[][][] Strokes = BuildStrokes();

        private static string[] BuildOrder()
        {
            var o = new string[Count];
            for (int i = 0; i < BaseCount; i++) o[i] = BaseOrder[i];
            for (int i = 0; i < Binds.Length; i++) o[BaseCount + i] = Binds[i][0];
            return o;
        }

        private static float[][][] BuildStrokes()
        {
            var all = new float[Count][][];
            for (int i = 0; i < BaseCount; i++) all[i] = BaseStrokes[i];
            for (int i = 0; i < Binds.Length; i++)
            {
                float drop = Binds[i].Length > 3 ? float.Parse(Binds[i][3], System.Globalization.CultureInfo.InvariantCulture) : 0f;
                all[BaseCount + i] = BindStrokes(BaseStrokes[BaseIndex(Binds[i][1])], BaseStrokes[BaseIndex(Binds[i][2])], drop);
            }
            return all;
        }

        private static int BaseIndex(string id)
        {
            for (int i = 0; i < BaseCount; i++) if (BaseOrder[i] == id) return i;
            return 0;
        }

        /// <summary>
        /// A bind-rune the way they were cut: both runes on ONE shared stave. The second rune is mirrored
        /// (x -> 1 - x) so its branches face the other way; when each parent has exactly one full-height stave, the
        /// mirrored rune slides so the staves coincide. The union is then centred and scaled to fit x 0.12..0.88.
        /// Parents without a single stave (Gebo, Ingwaz, Dagaz...) are simply overlaid, mirrored, on the same centre.
        /// </summary>
        private static float[][] BindStrokes(float[][] a, float[][] b, float drop)
        {
            float sa = StaveX(a), sb = StaveX(b);
            float shift = 0f;
            if (!float.IsNaN(sa) && !float.IsNaN(sb)) shift = sa - (1f - sb);

            var lines = new System.Collections.Generic.List<float[]>();
            foreach (float[] l in a) lines.Add((float[])l.Clone());
            foreach (float[] l in b)
            {
                var m = new float[l.Length];
                for (int k = 0; k + 1 < l.Length; k += 2) { m[k] = 1f - l[k] + shift; m[k + 1] = l[k + 1]; }
                // Drop the mirrored rune's own stave when it now lies on the first rune's stave (one stave, not two).
                if (!float.IsNaN(sa) && !float.IsNaN(sb) && IsStave(m, sa)) continue;
                if (drop > 0f)
                    for (int k = 1; k < m.Length; k += 2) m[k] = System.Math.Min(1f, m[k] + drop);
                lines.Add(m);
            }

            float minX = float.MaxValue, maxX = float.MinValue;
            foreach (float[] l in lines)
                for (int k = 0; k + 1 < l.Length; k += 2) { if (l[k] < minX) minX = l[k]; if (l[k] > maxX) maxX = l[k]; }
            float width = System.Math.Max(0.0001f, maxX - minX);
            float scale = System.Math.Min(1f, 0.76f / width);
            float centre = (minX + maxX) * 0.5f;
            foreach (float[] l in lines)
                for (int k = 0; k + 1 < l.Length; k += 2) l[k] = 0.5f + (l[k] - centre) * scale;
            return lines.ToArray();
        }

        /// <summary>x of the rune's single full-height vertical stroke, or NaN if it has none or more than one.</summary>
        private static float StaveX(float[][] strokes)
        {
            float found = float.NaN;
            int n = 0;
            foreach (float[] l in strokes)
                for (int k = 0; k + 3 < l.Length; k += 2)
                    if (System.Math.Abs(l[k] - l[k + 2]) < 0.001f && System.Math.Abs(l[k + 1] - l[k + 3]) > 0.95f) { found = l[k]; n++; }
            return n == 1 ? found : float.NaN;
        }

        private static bool IsStave(float[] l, float x)
            => l.Length == 4 && System.Math.Abs(l[0] - x) < 0.001f && System.Math.Abs(l[2] - x) < 0.001f && System.Math.Abs(l[1] - l[3]) > 0.95f;

        /// <summary>Atlas cell of a rune id, or -1.</summary>
        public static int IndexOf(string runeId)
        {
            if (runeId == null) return -1;
            for (int i = 0; i < Order.Length; i++)
                if (Order[i] == runeId) return i;
            return -1;
        }
    }

    /// <summary>
    /// Engine-free rasteriser: renders the glyphs into an RGBA byte buffer (white, alpha = ink + soft glow),
    /// TOP-DOWN row order. No UnityEngine types, so a net8 console can render the same bytes to a PNG for
    /// checking glyph shapes offline (libs-Tools/CSharp/TexturePreview trick).
    /// </summary>
    public static class RuneRaster
    {
        public const int Columns = 6, Rows = 6;   // 36 cells: 24 runes + 12 bind-runes (0.2.0)

        /// <summary>Renders the full atlas. Returns width*height*4 bytes, top row first.</summary>
        public static byte[] RenderAtlas(int cellPx, out int width, out int height)
        {
            width = Columns * cellPx;
            height = Rows * cellPx;
            var buf = new byte[width * height * 4];
            for (int i = 0; i < RuneGlyphs.Count; i++)
                RenderCell(buf, width, (i % Columns) * cellPx, (i / Columns) * cellPx, cellPx, RuneGlyphs.Strokes[i]);
            return buf;
        }

        private static void RenderCell(byte[] buf, int stride, int ox, int oy, int cell, float[][] strokes)
        {
            // Glyph box inset so the glow halo fits inside the cell (no bleeding into neighbours in the sheet).
            float inset = cell * 0.2f;
            float box = cell - 2f * inset;
            float half = Math.Max(1.2f, cell * 0.045f);   // ink half-width
            float glow = cell * 0.10f;                    // halo reach

            for (int py = 0; py < cell; py++)
            {
                for (int px = 0; px < cell; px++)
                {
                    float x = px + 0.5f, y = py + 0.5f;
                    float d = float.MaxValue;
                    foreach (float[] line in strokes)
                    {
                        for (int k = 0; k + 3 < line.Length; k += 2)
                        {
                            float ax = inset + line[k] * box, ay = inset + line[k + 1] * box;
                            float bx = inset + line[k + 2] * box, by = inset + line[k + 3] * box;
                            float sd = SegDist(x, y, ax, ay, bx, by);
                            if (sd < d) d = sd;
                        }
                    }

                    // Ink: solid core with a one-pixel anti-aliased edge. Halo: soft quadratic falloff.
                    float ink = Clamp01(half + 0.5f - d);
                    float t = Clamp01(1f - (d - half) / glow);
                    float a = Math.Max(ink, t * t * 0.45f);
                    if (a <= 0f) continue;

                    int idx = ((oy + py) * stride + (ox + px)) * 4;
                    buf[idx] = buf[idx + 1] = buf[idx + 2] = 255;
                    buf[idx + 3] = (byte)(a * 255f + 0.5f);
                }
            }
        }

        private static float SegDist(float px, float py, float ax, float ay, float bx, float by)
        {
            float vx = bx - ax, vy = by - ay;
            float wx = px - ax, wy = py - ay;
            float len2 = vx * vx + vy * vy;
            float t = len2 > 1e-6f ? Clamp01((wx * vx + wy * vy) / len2) : 0f;
            float dx = wx - t * vx, dy = wy - t * vy;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        private static class Math
        {
            public static float Max(float a, float b) => a > b ? a : b;
            public static double Sqrt(double v) => System.Math.Sqrt(v);
        }
    }
}
