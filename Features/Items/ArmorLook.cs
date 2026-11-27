using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Sprites;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Items
{
    /// <summary>
    /// The class look of the vanilla BASE LAYER the class armour is worn over, and the tinted icons (cosmetic, client-only).
    ///
    /// REPAINT (ASSET-002 step 3, final look approved 2026-11-18). The body texture (_ChestTex/_LegsTex) and the vanilla extra
    /// meshes' _MainTex are repainted per class and tier by <see cref="ArmorRepaint"/> from our masks (the recipe in
    /// armor_materials.json "body_repaint"); one texture per class/tier/part, cached. Where a mask or the expected base texture
    /// is missing, the piece falls back to today's class TINT (below) with one warning.
    ///
    /// WORN BODY (chest/legs). VisEquipment.SetChestEquipped / SetLegEquipped (1.0.21 VisEquipment.cs:1004-1130)
    /// look the item up with ObjectDB.GetItemPrefab(hash) and copy ONLY three TEXTURES from
    /// SharedData.m_armorMaterial onto the body: _ChestTex/_ChestBumpMap/_ChestMetal or _LegsTex/_LegsBumpMap/
    /// _LegsMetal. The material's _Color is never read, so tinting the colour of a cloned m_armorMaterial (BWH
    /// TintItemPrefab) changes nothing on the body: the albedo texture itself has to be tinted. That runs on every
    /// machine from its own ObjectDB template, and remote players only replicate the item hash, so every client
    /// with Runic draws the tint on every wearer (local, remote, armor stands, character preview).
    ///
    /// ICONS. Vanilla icon sprites live in non-readable (atlas) textures, so pixels come back through a
    /// RenderTexture (Graphics.Blit + ReadPixels; FireFront CharredTextures.ReadableCopy pattern, sRGB target).
    /// The region is DataUtility.GetOuterUV + GetPadding, i.e. exactly what a UI Image draws for the donor sprite.
    ///
    /// CACHING. Registration re-runs (every ObjectDB/ZNetScene Awake and every config change), so everything is
    /// built once per armor prefab from the DONOR's material/sprites, cached HideAndDontSave, and merely re-assigned
    /// on later passes: no compounding tint, no leak. A failure is remembered and the donor look stays. Nothing here
    /// runs on a headless server (no GPU; ReadPixels returns zeros there, HEADLESS-AND-EMPTY-SERVER-FACTS.md §1).
    /// </summary>
    internal static class ArmorLook
    {
        private static readonly int ChestTex = Shader.PropertyToID("_ChestTex");
        private static readonly int LegsTex = Shader.PropertyToID("_LegsTex");

        private static readonly Dictionary<string, Material> BodyMaterials = new Dictionary<string, Material>();
        private static readonly Dictionary<string, Texture2D> BodyTextures = new Dictionary<string, Texture2D>();   // src texture id + class
        private static readonly HashSet<string> BodySkipped = new HashSet<string>();
        private static readonly HashSet<string> BodyRepainted = new HashSet<string>();
        private static readonly Dictionary<string, Material> ExtraMaterials = new Dictionary<string, Material>();   // class/tier/material
        internal static readonly Dictionary<string, string> ExtrasReport = new Dictionary<string, string>();       // prefab -> summary

        /// <summary>The worn body texture an armour prefab puts on the player (ours once built), or null. For the autotest.</summary>
        internal static Texture BodyTextureFor(string prefab, bool chest)
            => BodyMaterials.TryGetValue(prefab, out Material m) && ItemKit.IsAlive(m) ? m.GetTexture(chest ? ChestTex : LegsTex) : null;

        /// <summary>True when the prefab's body texture is the class repaint (not the tint fallback).</summary>
        internal static bool IsRepainted(string prefab) => BodyRepainted.Contains(prefab);

        private static readonly Dictionary<string, Sprite[]> IconSets = new Dictionary<string, Sprite[]>();
        private static readonly HashSet<string> IconSkipped = new HashSet<string>();

        internal static bool Headless => SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;

        /// <summary>Every pass: assign the cached tinted body material and icons, building them once on first use.</summary>
        internal static void Apply(ArmorSets.ArmorDef d, GameObject clone, Color tint)
        {
            if (Headless || clone == null) return;
            ItemDrop.ItemData.SharedData s = clone.GetComponent<ItemDrop>()?.m_itemData?.m_shared;
            ItemDrop.ItemData.SharedData donor = ItemKit.DonorShared(d.Donor);
            if (s == null || donor == null) return;

            ApplyBody(d, s, donor, tint);
            ApplyIcons(d, s, donor, tint);
        }

        /// <summary>The tinted first icon of an armor piece, or null while it isn't built (or couldn't be).</summary>
        internal static Sprite IconFor(string armorPrefab)
            => IconSets.TryGetValue(armorPrefab, out Sprite[] set) && set.Length > 0 && ItemKit.IsAlive(set[0]) ? set[0] : null;

        // ---- worn body -----------------------------------------------------------------------------------

        private static void ApplyBody(ArmorSets.ArmorDef d, ItemDrop.ItemData.SharedData s, ItemDrop.ItemData.SharedData donor, Color tint)
        {
            // Helmets draw only through their attach meshes (already tinted in ArmorSets.Tint).
            if (d.Slot == ArmorSets.Slot.Helmet) return;

            if (BodyMaterials.TryGetValue(d.Prefab, out Material mat) && ItemKit.IsAlive(mat))
            {
                if (s.m_armorMaterial != mat) s.m_armorMaterial = mat;
                return;
            }
            if (BodySkipped.Contains(d.Prefab)) return;

            Material src = donor.m_armorMaterial;
            int prop = d.Slot == ArmorSets.Slot.Chest ? ChestTex : LegsTex;
            Texture srcTex = ItemKit.IsAlive(src) && src.HasProperty(prop) ? src.GetTexture(prop) : null;
            if (!ItemKit.IsAlive(srcTex))
            {
                // No body texture: the donor is drawn by attach meshes only, which ArmorSets.Tint covers.
                BodySkipped.Add(d.Prefab);
                return;
            }

            try
            {
                Texture2D tinted = ArmorRepaint.Body(d.Class, d.Tier, d.Slot == ArmorSets.Slot.Chest, srcTex, out string why);
                if (tinted != null) BodyRepainted.Add(d.Prefab);
                else
                {
                    Plugin.Log.LogWarning($"Runic: class repaint of '{d.Prefab}' unavailable ({why}): its worn base layer keeps the tinted vanilla look.");
                    tinted = TintedBodyTexture(srcTex, d.Class, tint);
                }
                if (tinted == null)
                {
                    BodySkipped.Add(d.Prefab);
                    return;
                }
                mat = new Material(src)
                {
                    name = src.name + "_runic_" + d.Class,
                    hideFlags = HideFlags.HideAndDontSave
                };
                mat.SetTexture(prop, tinted);
                BodyMaterials[d.Prefab] = mat;
                s.m_armorMaterial = mat;
            }
            catch (System.Exception ex)
            {
                BodySkipped.Add(d.Prefab);
                Plugin.Log.LogWarning($"Runic: worn tint for '{d.Prefab}' failed (cosmetic; the body keeps the donor look). Reason: {ex.Message}");
            }
        }

        /// <summary>One tinted copy per (source texture, class): chest and legs of a donor set often share one.</summary>
        private static Texture2D TintedBodyTexture(Texture src, RunicClass c, Color tint)
        {
            string key = src.GetInstanceID() + ":" + c;
            if (BodyTextures.TryGetValue(key, out Texture2D cached))
            {
                if (ReferenceEquals(cached, null)) return null;   // failed before
                if (cached != null) return cached;
            }

            Texture2D tex = null;
            try
            {
                int w = src.width, h = src.height;
                Color32[] px = ReadBack(src, Vector2.one, Vector2.zero, w, h);
                Multiply(px, tint);

                tex = new Texture2D(w, h, TextureFormat.RGBA32, src.mipmapCount > 1, false)
                {
                    name = src.name + "_runic_" + c,
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = src.wrapMode,
                    filterMode = src.filterMode,
                    anisoLevel = src.anisoLevel
                };
                tex.SetPixels32(px);
                tex.Apply(true, false);
                // Body albedos are 1-2k: RGBA32 + mips is 5-22 MB each, so compress like the vanilla source (DXT/BC).
                // Compress needs a readable texture and block-aligned sizes; it is a no-op where unsupported.
                if (w % 4 == 0 && h % 4 == 0) tex.Compress(false);
                tex.Apply(false, true);   // GPU only from here on
            }
            catch (System.Exception ex)
            {
                if (tex != null) Object.Destroy(tex);
                tex = null;
                Plugin.Log.LogWarning($"Runic: could not copy armor texture '{src.name}' (cosmetic). Reason: {ex.Message}");
            }
            BodyTextures[key] = tex;
            return tex;
        }

        // ---- the base layer's extra meshes (creation pass) -------------------------------------------------

        /// <summary>
        /// The vanilla extra meshes of a chest/legs clone (its attach_skin / attach_* children and the dropped model): every
        /// material whose _MainTex has a class mask gets the repainted copy (cached per class/tier/material), everything else
        /// today's class tint. Our own pieces are added after this and are never touched. Emission: the approved look shows no
        /// vanilla glow on the extras, only SpellSword T4's recoloured rune lines (accent mask x linear(glow) x 2).
        /// </summary>
        internal static void DressExtras(ArmorSets.ArmorDef d, GameObject clone, Color tint)
        {
            if (Headless || clone == null) return;
            int repainted = 0, tinted = 0;
            var names = new List<string>();
            foreach (Renderer r in clone.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material src = mats[i];
                    if (src == null) continue;
                    Material made = ExtraMaterial(d, src, out bool ok) ?? BodyTexturedExtra(d, src, out ok);
                    if (made == null)
                    {
                        if (!src.HasProperty("_Color")) continue;
                        made = TintMaterial(src, tint);
                        tinted++;
                        Plugin.Log.LogInfo($"Runic: {d.Prefab}: '{r.name}' material '{src.name}' ({src.shader?.name}) has no class repaint " +
                                           $"(_MainTex {TexName(src, "_MainTex")}, _ChestTex {TexName(src, "_ChestTex")}, _LegsTex {TexName(src, "_LegsTex")}): tinted.");
                    }
                    else if (ok) { repainted++; names.Add(r.name + ":" + made.GetTexture("_MainTex")?.name); }
                    mats[i] = made;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
            ExtrasReport[d.Prefab] = $"{repainted} repainted [{string.Join(", ", names)}], {tinted} tinted";
            RunicConfig.LogDebug($"Items: {d.Prefab} extras: {ExtrasReport[d.Prefab]}");
        }

        private static Material ExtraMaterial(ArmorSets.ArmorDef d, Material src, out bool ok)
        {
            ok = false;
            Texture main = src.HasProperty("_MainTex") ? src.GetTexture("_MainTex") : null;
            if (!ItemKit.IsAlive(main) || !ArmorRepaint.HasExtraMask(d.Class, main.name)) return null;
            string key = $"{d.Class}_T{d.Tier}:{src.name}:{main.name}";
            if (ExtraMaterials.TryGetValue(key, out Material have) && ItemKit.IsAlive(have)) { ok = true; return have; }
            Texture2D tex = ArmorRepaint.Extra(d.Class, d.Tier, main, out string why);
            if (tex == null)
            {
                Plugin.Log.LogWarning($"Runic: class repaint of '{main.name}' ({d.Prefab}) unavailable ({why}): that mesh keeps the tinted vanilla look.");
                return null;
            }
            var m = new Material(src) { name = src.name + "_runic_" + d.Class + "_T" + d.Tier, hideFlags = HideFlags.HideAndDontSave };
            m.SetTexture("_MainTex", tex);
            // Dyeable vanilla robes (Mistlands / Ashlands mage) pick an atlas region by ItemStyle's _Style; the masks and the
            // approved render use the plain UVs, so styles are off on our copy.
            if (m.HasProperty("_UseStyles")) m.SetFloat("_UseStyles", 0f);
            m.DisableKeyword("_USESTYLES_ON");
            if (m.HasProperty("_EmissionColor"))
            {
                Texture2D glow = ArmorRepaint.ExtraEmission(d.Class, d.Tier, main);
                Vector4? col = ArmorRepaint.AccentEmissionColor(d.Class, d.Tier);
                if (glow != null && col.HasValue)
                {
                    m.SetTexture("_EmissionMap", glow);
                    m.SetVector("_EmissionColor", col.Value);
                    m.EnableKeyword("_EMISSION");
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                }
                else
                {
                    m.SetVector("_EmissionColor", new Vector4(0f, 0f, 0f, 1f));
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                }
            }
            ExtraMaterials[key] = m;
            ok = true;
            return m;
        }

        /// <summary>
        /// An extra mesh drawn with the BODY textures (ArmorTrollLeatherChest's "shorts": its material carries the chest/legs
        /// atlas, not a _MainTex of its own). The approved render drew it with the repainted body composite, so it gets the
        /// same repainted textures as the body: _ChestTex / _LegsTex, or a _MainTex that IS one of the kit's body textures.
        /// </summary>
        private static Material BodyTexturedExtra(ArmorSets.ArmorDef d, Material src, out bool ok)
        {
            ok = false;
            string key = $"{d.Class}_T{d.Tier}:body:{src.name}";
            if (ExtraMaterials.TryGetValue(key, out Material have) && ItemKit.IsAlive(have)) { ok = true; return have; }
            var swaps = new List<KeyValuePair<string, Texture2D>>();
            foreach (string prop in new[] { "_ChestTex", "_LegsTex", "_MainTex" })
            {
                Texture t = src.HasProperty(prop) ? src.GetTexture(prop) : null;
                if (!ItemKit.IsAlive(t)) continue;
                bool? chest = prop == "_ChestTex" ? true : prop == "_LegsTex" ? false : (bool?)null;
                Texture2D made = null;
                foreach (bool c in chest.HasValue ? new[] { chest.Value } : new[] { true, false })
                {
                    ArmorSpec.RepaintConstants k = ArmorSpec.Repaint;
                    if (k == null || !k.BodyBaseTexture.TryGetValue(ArmorRepaint.BodyKey(d.Class, d.Tier, c), out string want) || want != t.name) continue;
                    made = ArmorRepaint.Body(d.Class, d.Tier, c, t, out _);
                    if (made != null) break;
                }
                if (made != null) swaps.Add(new KeyValuePair<string, Texture2D>(prop, made));
            }
            if (swaps.Count == 0) return null;
            var m = new Material(src) { name = src.name + "_runic_" + d.Class + "_T" + d.Tier, hideFlags = HideFlags.HideAndDontSave };
            foreach (var kv in swaps) m.SetTexture(kv.Key, kv.Value);
            ExtraMaterials[key] = m;
            ok = true;
            return m;
        }

        private static string TexName(Material m, string prop)
        {
            if (m == null || !m.HasProperty(prop)) return "-";
            Texture t = m.GetTexture(prop);
            return t != null ? t.name : "null";
        }

        /// <summary>Today's look (ArmorSets.Tint, BWH TintMaterial): _Color x class tint, an existing glow follows it.</summary>
        private static Material TintMaterial(Material src, Color tint)
        {
            var copy = new Material(src) { name = src.name + "_runic" };
            copy.SetColor("_Color", src.GetColor("_Color") * tint);
            if (copy.HasProperty("_EmissionColor") && copy.IsKeywordEnabled("_EMISSION"))
                copy.SetColor("_EmissionColor", copy.GetColor("_EmissionColor") * tint);
            return copy;
        }

        // ---- icons ---------------------------------------------------------------------------------------

        private static void ApplyIcons(ArmorSets.ArmorDef d, ItemDrop.ItemData.SharedData s, ItemDrop.ItemData.SharedData donor, Color tint)
        {
            if (IconSets.TryGetValue(d.Prefab, out Sprite[] set) && AllAlive(set))
            {
                if (!SameIcons(s.m_icons, set)) s.m_icons = (Sprite[])set.Clone();
                return;
            }
            if (IconSkipped.Contains(d.Prefab)) return;

            Sprite[] src = donor.m_icons;
            if (src == null || src.Length == 0)
            {
                IconSkipped.Add(d.Prefab);
                return;
            }

            // Icons are read gently: hue toward the class colour, overall brightness kept (no darker, still readable).
            Color iconTint = Brightness(tint);
            var made = new Sprite[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                made[i] = TintedSprite(src[i], iconTint, d.Prefab + "_icon" + i);
                if (made[i] != null) continue;

                // All or nothing: a half-tinted variant set would be odd, and the donor icons are always valid.
                for (int j = 0; j < i; j++) DestroySprite(made[j]);
                IconSkipped.Add(d.Prefab);
                return;
            }
            IconSets[d.Prefab] = made;
            s.m_icons = (Sprite[])made.Clone();
        }

        private static Sprite TintedSprite(Sprite src, Color tint, string name)
        {
            if (!ItemKit.IsAlive(src) || !ItemKit.IsAlive(src.texture)) return null;
            Texture2D tex = null;
            try
            {
                // A rotated atlas entry would come back sideways; a UI Image can't draw those either, so vanilla
                // icons shouldn't be packed that way. Keep the donor icon if one ever is.
                if (src.packed && src.packingRotation != SpritePackingRotation.None)
                {
                    RunicConfig.LogDebug($"Items: icon '{src.name}' is rotation-packed; keeping the donor icon.");
                    return null;
                }

                Texture atlas = src.texture;
                Vector4 uv = DataUtility.GetOuterUV(src);       // xMin, yMin, xMax, yMax
                Vector4 pad = DataUtility.GetPadding(src);      // left, bottom, right, top (trimmed transparent border)
                int rw = Mathf.RoundToInt((uv.z - uv.x) * atlas.width);
                int rh = Mathf.RoundToInt((uv.w - uv.y) * atlas.height);
                int left = Mathf.Max(0, Mathf.RoundToInt(pad.x)), bottom = Mathf.Max(0, Mathf.RoundToInt(pad.y));
                int w = rw + left + Mathf.Max(0, Mathf.RoundToInt(pad.z));
                int h = rh + bottom + Mathf.Max(0, Mathf.RoundToInt(pad.w));
                if (rw <= 0 || rh <= 0 || w > 1024 || h > 1024) return null;

                Color32[] region = ReadBack(atlas, new Vector2(uv.z - uv.x, uv.w - uv.y), new Vector2(uv.x, uv.y), rw, rh);
                Multiply(region, tint);

                // Re-insert the trimmed border so the new sprite has the donor's full rect (same size in the slot).
                var px = new Color32[w * h];
                for (int y = 0; y < rh; y++)
                    System.Array.Copy(region, y * rw, px, (y + bottom) * w + left, rw);

                tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false)
                {
                    name = "Runic_" + name,
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                tex.SetPixels32(px);
                tex.Apply(false, true);

                Vector2 pivot = src.rect.width > 0f && src.rect.height > 0f
                    ? new Vector2(src.pivot.x / src.rect.width, src.pivot.y / src.rect.height)
                    : new Vector2(0.5f, 0.5f);
                // FullRect: a Tight mesh would be traced from the pixels, which this GPU-only texture no longer has.
                Sprite sprite = Sprite.Create(tex, new Rect(0, 0, w, h), pivot, src.pixelsPerUnit, 0, SpriteMeshType.FullRect);
                sprite.name = tex.name;
                sprite.hideFlags = HideFlags.HideAndDontSave;
                return sprite;
            }
            catch (System.Exception ex)
            {
                if (tex != null) Object.Destroy(tex);
                Plugin.Log.LogWarning($"Runic: could not tint icon '{src.name}' (keeping the donor icon). Reason: {ex.Message}");
                return null;
            }
        }

        // ---- pixels --------------------------------------------------------------------------------------

        /// <summary>
        /// CPU copy of (a region of) any GPU texture: Blit through an sRGB RenderTexture so the bytes are the authored
        /// sRGB values (albedos and icons are sRGB), then ReadPixels. scale/offset pick the UV region. Throws on an
        /// all-zero result, which is what a device that silently renders nothing hands back.
        /// </summary>
        internal static Color32[] ReadBack(Texture src, Vector2 scale, Vector2 offset, int w, int h)
        {
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            Texture2D tmp = null;
            try
            {
                Graphics.Blit(src, rt, scale, offset);
                RenderTexture.active = rt;
                tmp = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
                tmp.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                tmp.Apply(false, false);
                Color32[] px = tmp.GetPixels32();
                bool any = false;
                for (int i = 0; i < px.Length; i += 31)
                    if (px[i].r != 0 || px[i].g != 0 || px[i].b != 0 || px[i].a != 0) { any = true; break; }
                if (!any) throw new System.InvalidOperationException("read-back returned only zeros");
                return px;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                if (tmp != null) Object.Destroy(tmp);
            }
        }

        /// <summary>RGB × tint (components may exceed 1; clamped). Alpha untouched: body textures use it as a mask.</summary>
        private static void Multiply(Color32[] px, Color tint)
        {
            for (int i = 0; i < px.Length; i++)
            {
                Color32 c = px[i];
                c.r = (byte)Mathf.Min(255f, c.r * tint.r + 0.5f);
                c.g = (byte)Mathf.Min(255f, c.g * tint.g + 0.5f);
                c.b = (byte)Mathf.Min(255f, c.b * tint.b + 0.5f);
                px[i] = c;
            }
        }

        /// <summary>The tint rescaled to luminance 1: a hue shift that never darkens the icon.</summary>
        private static Color Brightness(Color tint)
        {
            float lum = 0.299f * tint.r + 0.587f * tint.g + 0.114f * tint.b;
            return lum > 0.01f ? new Color(tint.r / lum, tint.g / lum, tint.b / lum, 1f) : Color.white;
        }

        private static bool AllAlive(Sprite[] set)
        {
            if (set == null || set.Length == 0) return false;
            foreach (Sprite sp in set) if (!ItemKit.IsAlive(sp)) return false;
            return true;
        }

        private static bool SameIcons(Sprite[] a, Sprite[] b)
        {
            if (a == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static void DestroySprite(Sprite sp)
        {
            if (!ItemKit.IsAlive(sp)) return;
            Texture2D t = sp.texture;
            Object.Destroy(sp);
            if (t != null) Object.Destroy(t);
        }
    }
}
