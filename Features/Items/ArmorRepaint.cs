using System;
using System.Collections.Generic;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Items
{
    /// <summary>
    /// The owner-approved class repaint of the vanilla base layer (ASSET-002 step 3, final look approved 2026-11-18): the body
    /// textures (_ChestTex / _LegsTex) and the vanilla extra meshes' _MainTex, recoloured per class and tier.
    ///
    /// A line-by-line port of unity/blender/apply_armor_repaint.py, which rebuilds the approved previews from the shipped masks
    /// within 1/255 (and the lineups re-rendered from it match unity/previews/armor/final/: 24 of 24 cells, no pixel off by
    /// more than 8/255). The masks (format v2, make_armor_repaint.py) record every decision of the recipe per texel: label
    /// (keep / cloth / leather / fur / accent / pastel metal), body overlay (trim, trim edge, accent band), the "base" texels
    /// for ref, and the sleeve grain. At runtime only the luminance terms come from the vanilla pixels, read back through a
    /// RenderTexture (ArmorLook.ReadBack, so no vanilla pixels are shipped):
    ///   L = luma(rgb); low = blur(L, 14); fine = L - blur(L, 2); ref = max(median(low over base), 0.05)
    ///   shade = clamp(1 + 0.30 (low/ref - 1) + 0.40 clamp(fine/ref, ±0.3), 0.55, 1.3)
    ///   cloth / leather / fur = class colour × shade; accent = glow × clamp(shade, 0.85, 1.15);
    ///   pastel metal = (blur(L, 6) + 0.10 fine) × steel; then sleeves (colour × grain, alpha 1), trim, trim × 0.55, band.
    /// blur(·, n) is n passes of the 5-tap cross average with wrap-around (numpy.roll). Work happens at the MASK's size: a
    /// vanilla texture of another size is resampled first exactly as the masks' maker did (PIL BILINEAR on premultiplied
    /// RGBA); in 1.0.21 only BronzeArmorLegs_d (128 px, mask 256 px) needs it.
    ///
    /// Everything is built once per class/tier/texture and cached for the process (HideAndDontSave). Client only.
    /// </summary>
    internal static class ArmorRepaint
    {
        private static readonly Dictionary<string, Texture2D> Built = new Dictionary<string, Texture2D>();
        private static readonly Dictionary<string, Texture2D> Emissions = new Dictionary<string, Texture2D>();
        private static readonly HashSet<string> Failed = new HashSet<string>();

        /// <summary>Statistics of the last build per key, for the log and the autotest.</summary>
        internal static readonly Dictionary<string, string> Report = new Dictionary<string, string>();

        private static bool IsAlive(UnityEngine.Object o) => !ReferenceEquals(o, null) && o != null;

        internal static string BodyKey(RunicClass c, int tier, bool chest) => $"{c}_T{tier}_{(chest ? "chest" : "legs")}";

        /// <summary>True when there is a v2 mask for this class's extra texture.</summary>
        internal static bool HasExtraMask(RunicClass c, string textureName)
        {
            ArmorSpec.RepaintConstants k = ArmorSpec.Repaint;
            return k != null && textureName != null && k.ExtraMasks.Contains(c + "|" + textureName);
        }

        /// <summary>The repainted body texture of one class/tier/part, or null (why says so). <paramref name="src"/> is the
        /// base donor's _ChestTex / _LegsTex; it must be the texture the mask was made for.</summary>
        internal static Texture2D Body(RunicClass c, int tier, bool chest, Texture src, out string why)
        {
            why = null;
            string key = "body:" + BodyKey(c, tier, chest);
            if (Built.TryGetValue(key, out Texture2D have) && IsAlive(have)) return have;
            if (Failed.Contains(key)) { why = "failed before"; return null; }
            ArmorSpec.RepaintConstants k = ArmorSpec.Repaint;
            if (k == null) { why = "no repaint data"; return null; }
            if (!k.BodyBaseTexture.TryGetValue(BodyKey(c, tier, chest), out string want)) { why = "no body mask entry"; Failed.Add(key); return null; }
            if (!ItemKit.IsAlive(src) || src.name != want)
            {
                why = $"the base texture is '{(src != null ? src.name : "none")}', the mask was made for '{want}'";
                Failed.Add(key);
                return null;
            }
            Texture2D tex = Build(key, ArmorSpec.MaskPrefix + BodyKey(c, tier, chest) + "_mask.png", src, c, tier, true, out why);
            if (tex == null) Failed.Add(key);
            return tex;
        }

        /// <summary>The repainted copy of an extra mesh's _MainTex for this class/tier, or null.</summary>
        internal static Texture2D Extra(RunicClass c, int tier, Texture src, out string why)
        {
            why = null;
            string key = $"extra:{c}_T{tier}:{(src != null ? src.name : "")}";
            if (Built.TryGetValue(key, out Texture2D have) && IsAlive(have)) return have;
            if (Failed.Contains(key)) { why = "failed before"; return null; }
            if (!ItemKit.IsAlive(src) || !HasExtraMask(c, src.name)) { why = "no mask"; Failed.Add(key); return null; }
            Texture2D tex = Build(key, ArmorSpec.MaskPrefix + "extra_" + c + "_" + src.name + "_mask.png", src, c, tier, false, out why);
            if (tex == null) Failed.Add(key);
            return tex;
        }

        /// <summary>The accent-glow emission map built alongside <see cref="Extra"/> (white on the accent texels), or null.</summary>
        internal static Texture2D ExtraEmission(RunicClass c, int tier, Texture src)
            => src != null && Emissions.TryGetValue($"extra:{c}_T{tier}:{src.name}", out Texture2D t) && IsAlive(t) ? t : null;

        /// <summary>linear(accent glow) × strength for _EmissionColor (render_armor_final.py draws the sRGB mask image × glow at
        /// strength 2), or null when the class/tier has no accent glow.</summary>
        internal static Vector4? AccentEmissionColor(RunicClass c, int tier)
        {
            ArmorSpec.RepaintConstants k = ArmorSpec.Repaint;
            if (k == null || !k.AccentGlow.TryGetValue(ArmorSpec.Key(c, tier), out Vector3 g)) return null;
            float s = k.AccentEmissionStrength;
            return new Vector4(Mathf.GammaToLinearSpace(g.x) * s, Mathf.GammaToLinearSpace(g.y) * s, Mathf.GammaToLinearSpace(g.z) * s, 1f);
        }

        // ---------------------------------------------------------------- the recipe

        private static Texture2D Build(string key, string maskResource, Texture src, RunicClass c, int tier, bool body, out string why)
        {
            why = null;
            ArmorSpec.RepaintConstants k = ArmorSpec.Repaint;
            Color32[] mask = DecodePng(maskResource, out int size, out int mh);
            if (mask == null) { why = $"mask '{maskResource}' not embedded"; return null; }
            if (mh != size) { why = "mask not square"; return null; }

            Color32[] srcPx;
            int sw = src.width, sh = src.height;
            try
            {
                srcPx = ArmorLook.ReadBack(src, Vector2.one, Vector2.zero, sw, sh);
            }
            catch (Exception e) { why = "read-back failed: " + e.Message; return null; }
            if (sw != size || sh != size) srcPx = PilBilinear(srcPx, sw, sh, size, size);

            int n = size * size;
            var label = new byte[n];
            var overlay = new byte[n];
            var isBase = new bool[n];
            var sleeve = new float[n];
            for (int i = 0; i < n; i++)
            {
                Color32 m = mask[i];
                label[i] = (byte)(m.r / 32);
                overlay[i] = (byte)(m.g / 64);
                isBase[i] = m.b > 127;
                sleeve[i] = m.a / 200f;
            }

            // luminance terms (float32, numpy order of operations)
            var L = new float[n];
            var rgb = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Color32 p = srcPx[i];
                var v = new Vector3(p.r / 255f, p.g / 255f, p.b / 255f);
                rgb[i] = v;
                L[i] = v.x * 0.299f + v.y * 0.587f + v.z * 0.114f;
            }
            float[] low = Blur(L, size, k.BlurLow);
            float[] b2 = Blur(L, size, k.BlurFine);
            float[] steel = Blur(L, size, k.BlurSteel);
            var fine = new float[n];
            for (int i = 0; i < n; i++) fine[i] = L[i] - b2[i];

            var baseLow = new List<float>();
            for (int i = 0; i < n; i++) if (isBase[i]) baseLow.Add(low[i]);
            float rf = baseLow.Count > 0 ? Median(baseLow) : k.RefDefault;
            rf = Mathf.Max(rf, k.RefFloor);

            string cls = c.ToString();
            Dictionary<string, Vector3> cc = k.ClassColours[cls];
            Vector3 fur = k.FurTone[cls];
            bool hasGlow = k.AccentGlow.TryGetValue(ArmorSpec.Key(c, tier), out Vector3 glow);
            float gc = k.GrainClamp / k.Fine;
            Vector3 trim = cc["trim"];
            bool hasAccent = cc.TryGetValue("accent", out Vector3 accentBand);
            Vector3 sleeveCol = cc[k.SleeveColour.TryGetValue(cls, out string sc) ? sc : "cloth"];

            var outPx = new Color32[n];
            var counts = new int[6];
            int sleeves = 0, trims = 0, accentTexels = 0;
            for (int i = 0; i < n; i++)
            {
                Vector3 o = rgb[i];
                int lab = label[i];
                if (lab > 0 && lab < 6)
                {
                    float grain = Mathf.Clamp(fine[i] / rf, -gc, gc);
                    float shade = Mathf.Clamp(1f + k.Soft * (low[i] / rf - 1f) + k.Fine * grain, k.ShadeMin, k.ShadeMax);
                    switch (lab)
                    {
                        case 1: o = cc["cloth"] * shade; break;
                        case 2: o = cc["leather"] * shade; break;
                        case 3: o = fur * shade; break;
                        case 4:
                            if (hasGlow) { o = glow * Mathf.Clamp(shade, k.AccentShadeMin, k.AccentShadeMax); accentTexels++; }
                            break;
                        case 5: o = (steel[i] + k.SteelGrain * fine[i]) * k.Steel; break;
                    }
                    counts[lab]++;
                }
                o = Clamp01(o);
                float a = srcPx[i].a / 255f;
                if (body)
                {
                    if (sleeve[i] > 0f) { o = sleeveCol * sleeve[i]; a = 1f; sleeves++; }
                    switch (overlay[i])
                    {
                        case 1: o = trim; trims++; break;
                        case 2: o = trim * k.EdgeFactor; trims++; break;
                        case 3: if (hasAccent) { o = accentBand; trims++; } break;
                    }
                    o = Clamp01(o);
                }
                outPx[i] = new Color32(B(o.x), B(o.y), B(o.z), B(a));
            }

            Texture2D tex = null;
            try
            {
                bool mips = src.mipmapCount > 1;
                tex = new Texture2D(size, size, TextureFormat.RGBA32, mips, false)
                {
                    name = src.name + "_runic_" + c + "_T" + tier,
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = src.wrapMode,
                    filterMode = src.filterMode,
                    anisoLevel = src.anisoLevel
                };
                tex.SetPixels32(outPx);
                tex.Apply(mips, true);   // GPU only from here on; 256 px RGBA32 is small enough to keep uncompressed (exact look)
                Built[key] = tex;

                if (!body && hasGlow && accentTexels > 0)
                {
                    var em = new Color32[n];
                    for (int i = 0; i < n; i++) em[i] = label[i] == 4 ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
                    var et = new Texture2D(size, size, TextureFormat.RGBA32, mips, false)
                    {
                        name = src.name + "_runic_glow_" + c + "_T" + tier,
                        hideFlags = HideFlags.HideAndDontSave,
                        wrapMode = src.wrapMode,
                        filterMode = src.filterMode
                    };
                    et.SetPixels32(em);
                    et.Apply(mips, true);
                    Emissions[key] = et;
                }
            }
            catch (Exception e)
            {
                if (tex != null) UnityEngine.Object.Destroy(tex);
                why = "texture build failed: " + e.Message;
                return null;
            }
            string line = $"{(body ? "body" : "extra")} {c} T{tier} '{src.name}' {sw}x{sh} -> {size}x{size}: ref {rf:0.####}, cloth {counts[1]} leather {counts[2]} " +
                          $"fur {counts[3]} accent {counts[4]} steel {counts[5]}, sleeves {sleeves}, trim {trims}";
            Report[key] = line;
            RunicConfig.LogDebug("Items: repaint " + line);
            return tex;
        }

        private static byte B(float v) => (byte)Mathf.Clamp((int)(v * 255f + 0.5f), 0, 255);

        private static Vector3 Clamp01(Vector3 v) => new Vector3(Mathf.Clamp01(v.x), Mathf.Clamp01(v.y), Mathf.Clamp01(v.z));

        /// <summary>n passes of (a + up + down + left + right) / 5 with wrap-around, as numpy.roll does.</summary>
        private static float[] Blur(float[] a, int size, int n)
        {
            float[] cur = (float[])a.Clone();
            var next = new float[cur.Length];
            for (int it = 0; it < n; it++)
            {
                for (int y = 0; y < size; y++)
                {
                    int yu = (y + size - 1) % size, yd = (y + 1) % size;
                    for (int x = 0; x < size; x++)
                    {
                        int xl = (x + size - 1) % size, xr = (x + 1) % size;
                        next[y * size + x] = ((((cur[y * size + x] + cur[yu * size + x]) + cur[yd * size + x]) + cur[y * size + xl]) + cur[y * size + xr]) / 5f;
                    }
                }
                float[] t = cur; cur = next; next = t;
            }
            return cur;
        }

        private static float Median(List<float> v)
        {
            v.Sort();
            int m = v.Count / 2;
            return v.Count % 2 == 1 ? v[m] : (v[m - 1] + v[m]) * 0.5f;
        }

        /// <summary>PNG bytes from the DLL as raw RGBA (LoadImage keeps the stored bytes; row 0 = bottom, like a read-back).</summary>
        internal static Color32[] DecodePng(string resource, out int w, out int h)
        {
            w = h = 0;
            byte[] bytes = ArmorSpec.Bytes(resource);
            if (bytes == null) return null;
            var tmp = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                if (!ItemIcons.LoadImage(tmp, bytes)) return null;   // reflection: the Span overloads break net48 (CS0518)
                w = tmp.width;
                h = tmp.height;
                return tmp.GetPixels32();
            }
            finally
            {
                UnityEngine.Object.Destroy(tmp);
            }
        }

        // ---------------------------------------------------------------- PIL's BILINEAR resize, RGBA (premultiplied)

        /// <summary>Pillow's Image.resize(BILINEAR) for RGBA: premultiply (RGBa), separable triangle filter with 22-bit fixed
        /// point and 8-bit rounding after the horizontal then the vertical pass, un-premultiply.</summary>
        internal static Color32[] PilBilinear(Color32[] src, int sw, int sh, int dw, int dh)
        {
            var pre = new byte[sw * sh * 4];
            for (int i = 0; i < src.Length; i++)
            {
                int a = src[i].a;
                pre[i * 4 + 0] = MulDiv255(src[i].r, a);
                pre[i * 4 + 1] = MulDiv255(src[i].g, a);
                pre[i * 4 + 2] = MulDiv255(src[i].b, a);
                pre[i * 4 + 3] = (byte)a;
            }
            byte[] horiz = sw == dw ? pre : Pass(pre, sw, sh, dw, true);
            byte[] both = sh == dh ? horiz : Pass(horiz, dw, sh, dh, false);
            var outPx = new Color32[dw * dh];
            for (int i = 0; i < outPx.Length; i++)
            {
                int a = both[i * 4 + 3];
                byte r = both[i * 4], g = both[i * 4 + 1], b = both[i * 4 + 2];
                if (a != 0 && a != 255)
                {
                    r = (byte)Mathf.Min(255, r * 255 / a);
                    g = (byte)Mathf.Min(255, g * 255 / a);
                    b = (byte)Mathf.Min(255, b * 255 / a);
                }
                outPx[i] = new Color32(r, g, b, (byte)a);
            }
            return outPx;
        }

        private static byte MulDiv255(int a, int b)
        {
            int t = a * b + 128;
            return (byte)(((t >> 8) + t) >> 8);
        }

        /// <summary>One separable pass along x (horizontal) or y, RGBA bytes.</summary>
        private static byte[] Pass(byte[] src, int w, int h, int outLen, bool horizontal)
        {
            const int precision = 22;
            int inLen = horizontal ? w : h;
            double scale = (double)inLen / outLen;
            double filterscale = Math.Max(scale, 1.0);
            double support = 1.0 * filterscale;
            var bounds = new int[outLen * 2];
            var kk = new List<int[]>();
            for (int xx = 0; xx < outLen; xx++)
            {
                double center = (xx + 0.5) * scale;
                double ss = 1.0 / filterscale;
                int xmin = Math.Max((int)(center - support + 0.5), 0);
                int xmax = Math.Min((int)(center + support + 0.5), inLen) - xmin;
                var w0 = new double[xmax];
                double ww = 0;
                for (int x = 0; x < xmax; x++)
                {
                    double t = (x + xmin - center + 0.5) * ss;
                    double wv = t < 0 ? -t : t;
                    wv = wv < 1.0 ? 1.0 - wv : 0.0;
                    w0[x] = wv;
                    ww += wv;
                }
                var k = new int[xmax];
                for (int x = 0; x < xmax; x++)
                {
                    double v = ww != 0 ? w0[x] / ww : 0;
                    k[x] = (int)(v < 0 ? v * (1 << precision) - 0.5 : v * (1 << precision) + 0.5);
                }
                bounds[xx * 2] = xmin;
                bounds[xx * 2 + 1] = xmax;
                kk.Add(k);
            }
            int ow = horizontal ? outLen : w, oh = horizontal ? h : outLen;
            var dst = new byte[ow * oh * 4];
            for (int y = 0; y < oh; y++)
                for (int x = 0; x < ow; x++)
                {
                    int o = horizontal ? x : y;
                    int xmin = bounds[o * 2], cnt = bounds[o * 2 + 1];
                    int[] k = kk[o];
                    for (int ch = 0; ch < 4; ch++)
                    {
                        long ss = 1L << (precision - 1);
                        for (int j = 0; j < cnt; j++)
                        {
                            int sx = horizontal ? xmin + j : x, sy = horizontal ? y : xmin + j;
                            ss += src[(sy * w + sx) * 4 + ch] * (long)k[j];
                        }
                        long v = ss >> precision;
                        dst[(y * ow + x) * 4 + ch] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
                    }
                }
            return dst;
        }
    }
}
