using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Items
{
    /// <summary>
    /// Our own class armour models (ASSET-001 helmets, ASSET-002 rigid plates; final look approved 2026-11-18) on the cloned
    /// armour items, drawn by VisEquipment's OWN attach paths, so every machine with Runic draws them on every wearer from the
    /// equipment hashes the game already syncs (local and remote players, the ragdoll, armor stands, the character preview):
    ///
    ///   HELMET. VisEquipment.SetHelmetEquipped -> AttachItem(hash, 0, m_helmet) instantiates the item prefab's first child
    ///   named "attach" (or "attach_skin"), parents it to m_helmet (= Helmet_attach) and zeroes its local position/rotation
    ///   (1.0.21 VisEquipment.cs:1170, 1348). The donor's own "attach"/"attach_skin"/"equipoffset" children are renamed (so
    ///   AttachItem never finds them) and their renderers switched off; our "attach" holds the helmet mesh at identity
    ///   (armor_attach.json: modelled in Helmet_attach space). m_helmetHideHair = Hidden on all 12.
    ///
    ///   PLATES. VisEquipment.SetChestEquipped / SetLegEquipped -> AttachArmor(hash) instantiates EVERY child named
    ///   "attach_&lt;Joint&gt;" under the rig bone of that name (Utils.FindChild in m_visual) with zero local position/rotation,
    ///   adds it to m_chestItemInstances / m_legItemInstances, and destroys it on unequip (VisEquipment.cs:1004, 1089 and
    ///   AttachArmor). So the chest and legs clones get one inactive "attach_&lt;bone&gt;" child per plate (worn_with in
    ///   armor_attach.json: pauldrons, mantles, gorget, bracers with the chest; belt and tassets with the legs), holding an
    ///   anchor with the manifest's localPosition / localRotation / localScale (0.01) and the mesh under it at identity.
    ///   Equip, unequip, death, ragdoll, teleport, ship, sitting and the preview are all vanilla's own code.
    ///
    ///   SCALE. Both attach paths keep the WORLD scale of the template (Instantiate(child, bone, worldPositionStays: true);
    ///   AttachItem's SetParent keeps world scale too), and the rig's bones sit at world scale ~95 (FACTS §8), so the
    ///   instance would carry 1/95 or 1/0.95 of a local scale. <see cref="RunicArmorMount"/> on our attach roots resets
    ///   localScale to 1 when it wakes and whenever its parent changes, so the manifest transform applies under the bone as
    ///   modelled.
    ///
    ///   MATERIALS. One material per key of armor_materials.json "materials" (25), built once per process and shared by
    ///   every piece and instance: a clone of the vanilla helmet material (helmet_bronze_mat, Custom/Creature, from
    ///   HelmetBronze/attach: SKINNED-CHARACTER-BUNDLE-FACTS §4) with our embedded textures (point filtered, tiling, mips),
    ///   _MainTex_ST, _Color, metal / gloss, and _EmissionMap + _EmissionColor (a black map where the slot must not glow:
    ///   the shader always adds emission). Colours go in raw with SetVector (DESIGN §9 25). The donor's _MetalColor, HSV,
    ///   noise glow and styles are cleared (FACTS §5).
    ///
    /// Fallback: no bundle, no data, a missing piece, texture or donor material -> false, one warning; ArmorSets then gives
    /// that item today's tinted vanilla look. Never on a dedicated server (no GPU): there only the item data is set.
    /// </summary>
    internal static class ArmorModels
    {
        internal const string AttachName = "attach";
        internal const string PieceObjectPrefix = "RunicArmor_";
        internal const string AnchorSuffix = "_anchor";
        private const string DonorRename = "runic_donor_";
        internal const string Shader = "Custom/Creature";

        private static readonly Dictionary<string, Material> Mats = new Dictionary<string, Material>();
        private static readonly Dictionary<string, Texture2D> Texs = new Dictionary<string, Texture2D>();
        private static readonly HashSet<string> Warned = new HashSet<string>();
        private static Texture2D _black;

        private static bool IsAlive(UnityEngine.Object o) => !ReferenceEquals(o, null) && o != null;
        private static bool Headless => ArmorLook.Headless;

        private static void WarnOnce(string key, string message)
        {
            if (Warned.Add(key)) Plugin.Log.LogWarning(message);
        }

        // ---------------------------------------------------------------- entry point

        /// <summary>
        /// Puts our pieces on one armour item clone (creation pass). True when the item now wears our model (helmet replaced,
        /// or plates added); false when it keeps the vanilla look (the caller tints it). Re-entrant: a dressed clone only has
        /// its shared materials re-checked.
        /// </summary>
        internal static bool Dress(ArmorSets.ArmorDef d, GameObject clone)
        {
            if (Headless || !IsAlive(clone)) return false;
            string worn = d.Slot == ArmorSets.Slot.Helmet ? "helmet" : d.Slot == ArmorSets.Slot.Chest ? "chest" : "legs";
            if (!ArmorSpec.Ready) return false;
            List<ArmorSpec.Piece> pieces = ArmorSpec.PiecesFor(d.Class, d.Tier, worn);
            if (pieces.Count == 0)
            {
                WarnOnce("none:" + d.Prefab, $"Runic: no armour pieces for '{d.Prefab}' in armor_attach.json: it keeps the tinted vanilla look.");
                return false;
            }
            // Build everything first; only touch the clone once nothing is missing.
            var built = new List<(ArmorSpec.Piece Piece, GameObject Prefab, Material[] Mats)>();
            foreach (ArmorSpec.Piece p in pieces)
            {
                GameObject prefab = RunicBundle.Get<GameObject>(p.Prefab);
                if (prefab == null)
                {
                    WarnOnce("bundle", $"Runic: the class armour models are not in '{RunicBundle.ResourceName}' ({p.Prefab} missing): the armour keeps the tinted vanilla look.");
                    return false;
                }
                Material[] mats = MaterialsFor(p, out string why);
                if (mats == null)
                {
                    WarnOnce("mats:" + p.Name, $"Runic: armour piece '{p.Name}': {why}. '{d.Prefab}' keeps the tinted vanilla look.");
                    return false;
                }
                built.Add((p, prefab, mats));
            }

            try
            {
                if (d.Slot == ArmorSets.Slot.Helmet) DressHelmet(clone, built[0].Piece, built[0].Prefab, built[0].Mats);
                else foreach (var b in built) AddPlate(clone, b.Piece, b.Prefab, b.Mats);
                RunicConfig.LogDebug($"Items: {d.Prefab} wears {string.Join(", ", built.Select(b => b.Piece.Name + "@" + b.Piece.Bone))}.");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Runic: dressing '{d.Prefab}' failed: {e.Message}. It keeps the tinted vanilla look.");
                return false;
            }
        }

        /// <summary>True when the clone already carries our pieces (an earlier pass dressed it).</summary>
        internal static bool IsDressed(GameObject clone)
            => IsAlive(clone) && clone.GetComponentsInChildren<RunicArmorMount>(true).Length > 0;

        private static void DressHelmet(GameObject clone, ArmorSpec.Piece p, GameObject prefab, Material[] mats)
        {
            // The donor's attach children: renamed out of AttachItem's reach, their renderers off (the dropped item's
            // colliders under them stay, so a dropped helmet still lands).
            for (int i = 0; i < clone.transform.childCount; i++)
            {
                Transform c = clone.transform.GetChild(i);
                if (c.name == "attach" || c.name == "attach_skin" || c.name == "equipoffset")
                {
                    c.name = DonorRename + c.name;
                    foreach (Renderer r in c.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                }
            }
            var attach = new GameObject(AttachName);
            attach.transform.SetParent(clone.transform, false);
            attach.transform.SetSiblingIndex(0);
            attach.AddComponent<RunicArmorMount>();
            Spawn(attach.transform, p, prefab, mats);
        }

        private static void AddPlate(GameObject clone, ArmorSpec.Piece p, GameObject prefab, Material[] mats)
        {
            // Inactive in the template: the dropped chest/legs item never shows it; AttachArmor activates its instance.
            var attach = new GameObject("attach_" + p.Bone);
            attach.SetActive(false);
            attach.transform.SetParent(clone.transform, false);
            attach.AddComponent<RunicArmorMount>();
            var anchor = new GameObject(PieceObjectPrefix + p.Name + AnchorSuffix);
            anchor.transform.SetParent(attach.transform, false);
            anchor.transform.localPosition = p.Position;
            anchor.transform.localRotation = p.Rotation;
            anchor.transform.localScale = p.Scale;
            Spawn(anchor.transform, p, prefab, mats);
        }

        private static void Spawn(Transform parent, ArmorSpec.Piece p, GameObject prefab, Material[] mats)
        {
            GameObject go = UnityEngine.Object.Instantiate(prefab, parent, false);
            go.name = PieceObjectPrefix + p.Name;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);
        }

        // ---------------------------------------------------------------- materials

        /// <summary>The shared materials of a piece, in its submesh (slot) order, or null.</summary>
        internal static Material[] MaterialsFor(ArmorSpec.Piece p, out string why)
        {
            why = null;
            var mats = new Material[p.MaterialKeys.Length];
            for (int i = 0; i < mats.Length; i++)
            {
                mats[i] = MaterialFor(p.MaterialKeys[i], out why);
                if (mats[i] == null) { why = $"slot {p.Slots[i]} ({p.MaterialKeys[i]}): {why}"; return null; }
            }
            return mats;
        }

        /// <summary>The material built for an armor_materials.json key (null while not built), for the autotest.</summary>
        internal static Material BuiltMaterial(string key) => Mats.TryGetValue(key, out Material m) && IsAlive(m) ? m : null;

        private static Material MaterialFor(string key, out string why)
        {
            why = null;
            if (Mats.TryGetValue(key, out Material have) && IsAlive(have)) return have;
            if (!ArmorSpec.Materials.TryGetValue(key, out ArmorSpec.MaterialDef def)) { why = "no such material"; return null; }
            Material donor = DonorMaterial(out why);
            if (donor == null) return null;

            Texture2D albedo = Tex(def.Albedo, out why);
            if (albedo == null) return null;
            Texture2D normal = null, metal = null, emission = null;
            if (def.Normal != null && (normal = Tex(def.Normal, out why)) == null) return null;
            if (def.MetalMask != null && (metal = Tex(def.MetalMask, out why)) == null) return null;
            if (def.EmissionMap != null && (emission = Tex(def.EmissionMap, out why)) == null) return null;

            var m = new Material(donor) { name = "Runic_Armor_" + key, hideFlags = HideFlags.HideAndDontSave };
            m.SetTexture("_MainTex", albedo);
            // Custom/Creature samples every map at uv0 * _MainTex_ST (armor_materials.json facts): one ST per material.
            m.SetTextureScale("_MainTex", def.ST);
            m.SetTextureOffset("_MainTex", Vector2.zero);
            m.SetTexture("_BumpMap", normal);              // null = the shader's flat "bump" default
            m.SetTexture("_MetallicGlossMap", metal);      // null = white: metallic = _Metallic everywhere
            m.SetVector("_Color", new Vector4(def.Color.x, def.Color.y, def.Color.z, 1f));
            SetF(m, "_Metallic", def.Metallic);
            SetF(m, "_Glossiness", def.Glossiness);
            SetF(m, "_MetalGloss", def.MetalGloss);
            if (m.HasProperty("_MetalColor")) m.SetVector("_MetalColor", Vector4.one);   // the donor's metal tint is not ours
            bool gloss = metal != null;                    // _m textures: R = metal, A = gloss
            SetF(m, "_UseGlossmap", gloss ? 1f : 0f);
            if (gloss) m.EnableKeyword("_USEGLOSSMAP_ON"); else m.DisableKeyword("_USEGLOSSMAP_ON");
            SetF(m, "_Hue", 0f);
            SetF(m, "_Saturation", 0f);
            SetF(m, "_Value", 0f);
            SetF(m, "_NoiseGlowEnabled", 0f);
            m.DisableKeyword("NOISEGLOW");
            SetF(m, "_UseStyles", 0f);
            m.SetTexture("_EmissionMap", emission != null ? (Texture)emission : Black());
            Vector3 e = def.Emission;
            m.SetVector("_EmissionColor", new Vector4(e.x, e.y, e.z, 1f));
            m.globalIlluminationFlags = e.sqrMagnitude > 0f ? MaterialGlobalIlluminationFlags.RealtimeEmissive : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            Mats[key] = m;
            RunicConfig.LogDebug($"Items: armour material {m.name} ({m.shader.name}) from {donor.name}: albedo {def.Albedo} ST {def.ST}, normal {def.Normal ?? "-"}, " +
                                 $"metal {def.MetalMask ?? "-"}, emission {def.EmissionMap ?? "black"} x {e}, colour {def.Color}, metallic {def.Metallic} gloss {def.Glossiness}/{def.MetalGloss}");
            return m;
        }

        private static void SetF(Material m, string prop, float v)
        {
            if (m.HasProperty(prop)) m.SetFloat(prop, v);
        }

        private static Material _donor;

        /// <summary>helmet_bronze_mat (HelmetBronze/attach, Custom/Creature), or any vanilla armour attach material on that shader.</summary>
        private static Material DonorMaterial(out string why)
        {
            why = null;
            if (IsAlive(_donor)) return _donor;
            ObjectDB db = ObjectDB.instance;
            if (db == null) { why = "ObjectDB not ready"; return null; }
            foreach (string item in new[] { "HelmetBronze", "HelmetIron", "ArmorBronzeChest", "HelmetPadded" })
            {
                GameObject go = db.GetItemPrefab(item);
                Transform at = go != null ? go.transform.Find("attach") ?? go.transform.Find("attach_skin") : null;
                if (at == null) continue;
                foreach (Renderer r in at.GetComponentsInChildren<Renderer>(true))
                    foreach (Material m in r.sharedMaterials)
                        if (IsAlive(m) && m.shader != null && m.shader.name == Shader)
                        {
                            _donor = m;
                            RunicConfig.LogDebug($"Items: armour donor material '{m.name}' from {item}/{at.name}/{r.name}.");
                            return m;
                        }
            }
            why = $"no vanilla {Shader} armour material found";
            return null;
        }

        // ---------------------------------------------------------------- textures (embedded PNG)

        private static Texture2D Black()
        {
            if (IsAlive(_black)) return _black;
            _black = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { name = "Runic_ArmorBlack", hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[16];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(0, 0, 0, 255);
            _black.SetPixels32(px);
            _black.Apply(false, true);
            return _black;
        }

        /// <summary>One of our textures from Runic.ArmorTex.&lt;name&gt;.png: sRGB or linear per armor_materials.json, mips,
        /// repeat (clamp for the glyph ramp), the table's filter (point). A normal map keeps its tangent RGB with alpha 1, which
        /// decodes right in both of Unity's unpack paths (AG: x = r * a = r; RGB: x = r).</summary>
        internal static Texture2D Tex(string name, out string why)
        {
            why = null;
            if (Texs.TryGetValue(name, out Texture2D have) && IsAlive(have)) return have;
            if (!ArmorSpec.Textures.TryGetValue(name, out ArmorSpec.TextureDef def)) { why = $"texture '{name}' not in the table"; return null; }
            Color32[] px = ArmorRepaint.DecodePng(ArmorSpec.TexPrefix + name + ".png", out int w, out int h);
            if (px == null) { why = $"texture '{name}' is not embedded"; return null; }
            if (def.Normal)
                for (int i = 0; i < px.Length; i++) px[i].a = 255;
            bool ramp = name.EndsWith("_ramp", StringComparison.Ordinal);
            var t = new Texture2D(w, h, TextureFormat.RGBA32, !ramp, !def.Srgb)
            {
                name = "Runic_Armor_" + name,
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = def.Filter,
                wrapMode = ramp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat,
                anisoLevel = 1
            };
            t.SetPixels32(px);
            t.Apply(!ramp, true);
            Texs[name] = t;
            return t;
        }
    }

    /// <summary>
    /// Sits on our armour attach roots (the helmet's "attach", each plate's "attach_&lt;bone&gt;"). VisEquipment instantiates
    /// them keeping the template's WORLD scale under a bone chain at world scale ~95, so it resets the local scale to 1 when
    /// it wakes and whenever it is re-parented; position and rotation are zeroed by VisEquipment itself.
    /// </summary>
    public sealed class RunicArmorMount : MonoBehaviour
    {
        private void Awake() => Reset1();
        private void OnEnable() => Reset1();
        private void Start() => Reset1();
        private void OnTransformParentChanged() => Reset1();

        private void Reset1()
        {
            if (transform.localScale != Vector3.one) transform.localScale = Vector3.one;
        }
    }
}
