using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Wub_Runic.Core.Vfx
{
    /// <summary>
    /// The rune atlas texture (24 Futhark glyphs + 1 blank, 5×5) and additive rune materials per colour.
    ///
    /// MATERIAL: PORTED from MistsofAvalor Atmosphere/AvalorRuneMaterial.cs (itself from Wings of the Valkyrie
    /// ValkyrieRuneVFX_Helper.cs) - shipped and seen working in game. Known stock particle shaders first, then a
    /// scoring scan of loaded materials that REQUIRES a _Color/_TintColor property. Rule 0 audit 2026-11-17: an
    /// earlier version cloned fire_pit "flames (1)", whose Custom/Gradient Mapped Particle shader has no colour
    /// property at all (colour comes only from Custom1/2 vertex streams), so runes would have drawn uncoloured or
    /// not at all. Never ship a custom shader: that is what turns modded materials pink.
    ///
    /// Everything is created once and cached (HideAndDontSave), never per item.
    /// </summary>
    public static class RuneMaterials
    {
        public const int CellPx = 64;

        private static Texture2D _atlas;
        private static Shader _fallbackShader;
        private static bool _fallbackFailed;
        private static readonly Dictionary<int, Material> Cache = new Dictionary<int, Material>();

        private static bool IsAlive(Object o) => !ReferenceEquals(o, null) && o != null;

        public static Texture2D Atlas
        {
            get
            {
                if (IsAlive(_atlas)) return _atlas;
                byte[] top = RuneRaster.RenderAtlas(CellPx, out int w, out int h);
                // Unity textures are bottom-up; the raster is top-down. Flip rows on upload so frame 0 of the
                // texture sheet (top-left) is Fehu.
                var px = new Color32[w * h];
                for (int y = 0; y < h; y++)
                {
                    int src = (h - 1 - y) * w * 4;
                    for (int x = 0; x < w; x++, src += 4)
                        px[y * w + x] = new Color32(top[src], top[src + 1], top[src + 2], top[src + 3]);
                }
                _atlas = new Texture2D(w, h, TextureFormat.RGBA32, true)
                {
                    name = "Runic_RuneAtlas",
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 4
                };
                _atlas.SetPixels32(px);
                _atlas.Apply(true, false);
                return _atlas;
            }
        }

        /// <summary>Additive rune material in this colour, or null if no usable shader exists (caller must cope).</summary>
        public static Material Get(Color color)
        {
            int key = ((Color32)color).GetHashCode();
            if (Cache.TryGetValue(key, out Material m) && IsAlive(m)) return m;

            Shader shader = FallbackShader();
            if (!IsAlive(shader)) return null;
            m = new Material(shader) { name = "Runic_RuneMat", hideFlags = HideFlags.HideAndDontSave };
            // Additive (One, One): the glowing "ink on water" look without dark squares round each rune (MoA).
            m.SetInt("_SrcBlend", (int)BlendMode.One);
            m.SetInt("_DstBlend", (int)BlendMode.One);
            m.SetInt("_ZWrite", 0);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_ALPHABLEND_ON");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.renderQueue = 3000;

            Texture2D tex = Atlas;
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            m.mainTexture = tex;
            m.mainTextureScale = Vector2.one;
            m.mainTextureOffset = Vector2.zero;
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", color);
            // 1.5x, not more: additive overlaps above 1.0 bloom to white (MoA's "blinding gateway" note).
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", color * 1.5f);

            Cache[key] = m;
            return m;
        }

        private static readonly string[] PreferredShaders =
        {
            "Particles/Standard Unlit", "Legacy Shaders/Particles/Alpha Blended",
            "Particles/Alpha Blended", "Particles/Additive"   // MoA's order
        };

        private static Shader FallbackShader()
        {
            if (IsAlive(_fallbackShader)) return _fallbackShader;
            if (_fallbackFailed) return null;
            foreach (string n in PreferredShaders)
            {
                Shader s = Shader.Find(n);
                if (IsAlive(s)) return _fallbackShader = s;
            }
            Shader best = null;
            float bestScore = float.MinValue;
            foreach (Material mat in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (!IsAlive(mat) || !IsAlive(mat.shader)) continue;
                if (!mat.HasProperty("_Color") && !mat.HasProperty("_TintColor")) continue;   // MoA: must be tintable
                string n = mat.shader.name.ToLowerInvariant();
                float score = (n.Contains("particle") ? 3f : 0f) + (n.Contains("add") ? 3f : 0f) + (n.Contains("unlit") ? 2f : 0f);
                if (score > bestScore) { bestScore = score; best = mat.shader; }
            }
            if (IsAlive(best) && bestScore > 0f) return _fallbackShader = best;
            _fallbackFailed = true;
            Plugin.Log.LogWarning("Runic: no usable particle shader found; rune visuals are disabled. Gameplay is unaffected.");
            return null;
        }
    }
}
