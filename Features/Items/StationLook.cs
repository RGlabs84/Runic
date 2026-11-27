using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Wub_Runic.Core;
using Wub_Runic.Core.Vfx;

namespace Wub_Runic.Features.Items
{
    /// <summary>
    /// The Runic station's and its seven extensions' OWN models (ASSET-003, owner-approved 2026-11-17) on the cloned vanilla
    /// pieces. <see cref="StationPieces"/> clones piece_magetable / the workbench and Galdr extensions for their WORKING parts
    /// (Piece, CraftingStation / StationExtension, WearNTear, ZNetView, area marker, roof/connection points, EffectArea);
    /// this file swaps their LOOK:
    ///
    ///   1. the model: <c>&lt;PrefabName&gt;_Model</c> from the embedded bundle (Core <see cref="RunicBundle"/>; built by
    ///      unity/build-bundle.sh from unity/Assets/Runic/Station/*.fbx): one mesh, submesh i = slot i of the model's slot
    ///      list (re-ordered by the UV1 SlotTag at bundle build), plus a convex collider hull;
    ///   2. the materials: unity/blender/station_materials.json, embedded as <see cref="JsonResource"/> (the ONE source of the
    ///      tints, tiling and glows, the same file the approved Blender renders were made from). Per slot: a clone of the
    ///      vanilla donor material (prefab + renderer path + material name, Custom/Piece only, never the 1.0 snow shell:
    ///      VANILLA-PIECE-INTEROP-FACTS §8/§11, LetItGrow FarmAssetBundle.PickDonorMaterial), _Color = tint,
    ///      _MainTex_ST = ST (Custom/Piece samples every map at uv0 x _MainTex_ST), glyph slots get the generated carved-glow
    ///      ramp as _EmissionMap and colour x intensity as _EmissionColor. Every sampled map is a BILINEAR GPU copy of the
    ///      vanilla texture (Graphics.CopyTexture into a new Texture2D); the shared vanilla texture and material are never
    ///      touched. Each material is built once per process and shared by every instance of that piece.
    ///   3. the donor's visuals are switched off, not destroyed: every MeshRenderer / SkinnedMeshRenderer disabled
    ///      (renderer.enabled survives WearNTear re-activating its new/worn/broken and snow objects, §11), LODGroups removed,
    ///      the donor's glow/fire/smoke/light/sound FX objects deactivated, its solid colliders replaced by our hull on the
    ///      donor's collider layer, and WearNTear.m_fragmentRoots cleared so a broken piece throws OUR mesh, not Galdr-table
    ///      shards. The area marker, the EffectArea trigger and every script stay.
    ///   4. the connection line runs rune to rune: CraftingStation.m_connectionPoint and StationExtension.m_connectionOffset
    ///      move onto the glyph centroid of our models; the roof check point moves just above the station's top, so our own
    ///      hull can never count as its roof.
    ///
    /// Fallback: if the bundle, the JSON, a model or any donor is missing, the piece keeps today's vanilla look, with one
    /// warning. Re-entrant: <see cref="Dress"/> runs on every registration pass and only builds once.
    /// Headless (dedicated server): the same structure (renderers off, our mesh + collider, moved points) so prefabs match
    /// the clients', but no materials or textures (shaders do not load there; RuneVisuals.Headless).
    /// </summary>
    internal static class StationLook
    {
        internal const string VisualChild = "Runic_StationVisual";
        internal const string JsonResource = "Runic.Data.station_materials.json";
        internal const string PieceShader = "Custom/Piece";
        private const string SnowShader = "Valheim/Snow Mesh";
        /// <summary>Our model is culled below this share of the screen height (vanilla stations: 0.05-0.08).</summary>
        private const float CullHeight = 0.03f;

        private static bool IsAlive(UnityEngine.Object o) => !ReferenceEquals(o, null) && o != null;
        private static bool Headless => RuneVisuals.Headless;

        // ---------------------------------------------------------------- the spec (station_materials.json)

        private sealed class DonorSpec
        {
            public string Key, Prefab, Renderer, Material;
            public string BaseKey;
            public DonorSpec Base;                       // texture_from donors ride on this donor's Custom/Piece clone
            public string FromPrefab, FromRenderer, FromMaterial, FromAlbedo, FromNormal;
            public bool HasTextureFrom;
            public float? Glossiness, Metallic, BumpScale, ValueNoise;
            public readonly Dictionary<string, float> Set = new Dictionary<string, float>();
        }

        private sealed class SlotSpec
        {
            public string Name;
            public DonorSpec Donor;
            public Vector4 Tint;
            public Vector2 ST;
            public bool Glyph;
            public Vector3 Emission;       // linear colour
            public float Intensity;
        }

        private sealed class RampSpec
        {
            public int W, H;
            public float Rim0, Rim1, Wall, Edge0, Edge1, Power;
        }

        private static bool _specTried;
        private static Dictionary<string, List<SlotSpec>> _models;
        private static RampSpec _ramp;

        // ---------------------------------------------------------------- caches (process lifetime, HideAndDontSave)

        private static readonly Dictionary<string, Material[]> Materials = new Dictionary<string, Material[]>();
        private static readonly Dictionary<Texture, Texture> Bilinears = new Dictionary<Texture, Texture>();
        private static Texture2D _rampTex;
        private static readonly HashSet<string> Failed = new HashSet<string>();
        private static readonly HashSet<string> Warned = new HashSet<string>();
        private static bool _probed;

        private static void WarnOnce(string key, string message)
        {
            if (Warned.Add(key)) Plugin.Log.LogWarning(message);
        }

        // ---------------------------------------------------------------- entry point

        /// <summary>
        /// Puts our model on a cloned station piece (the inactive template). True when the piece wears our model (now or
        /// from an earlier pass); false when it keeps the vanilla look. Safe to call on every registration pass.
        /// </summary>
        internal static bool Dress(GameObject clone)
        {
            if (!IsAlive(clone)) return false;
            string model = clone.name;
            Transform have = clone.transform.Find(VisualChild);
            if (have != null)
            {
                // Already dressed on an earlier pass: only make sure the shared materials are still alive.
                if (!Headless)
                {
                    MeshRenderer r = have.GetComponent<MeshRenderer>();
                    Material[] mats = MaterialsFor(model, out _);
                    if (r != null && mats != null && !r.sharedMaterials.SequenceEqual(mats)) r.sharedMaterials = mats;
                }
                return true;
            }
            if (Failed.Contains(model)) return false;

            string why = Prepare(model, out GameObject prefab, out Material[] materials);
            if (why != null)
            {
                Failed.Add(model);
                Plugin.Log.LogWarning($"Runic: '{model}' keeps the vanilla donor look: {why}.");
                return false;
            }

            Mesh mesh = prefab.GetComponent<MeshFilter>().sharedMesh;
            Mesh hull = prefab.GetComponent<MeshCollider>().sharedMesh;
            int layer = Strip(clone, out string stripped);
            Transform visual = AddVisual(clone, mesh, hull, materials, layer);
            string points = MovePoints(clone, mesh, _models[model]);
            Plugin.Log.LogInfo($"Runic: '{model}' wears its own model ({mesh.name}: {mesh.vertexCount} verts, {mesh.subMeshCount} slots" +
                               $"{(Headless ? ", headless: no materials" : "")}); donor {stripped}; {points}.");
            return visual != null;
        }

        /// <summary>Everything that can fail, checked BEFORE the clone is touched, so a failure leaves it vanilla.</summary>
        private static string Prepare(string model, out GameObject prefab, out Material[] materials)
        {
            prefab = null;
            materials = null;
            if (!LoadSpec()) return $"'{JsonResource}' is missing or unreadable";
            if (!_models.TryGetValue(model, out List<SlotSpec> slots)) return $"no '{model}' in {JsonResource}";
            if (RunicBundle.Bundle == null) return $"the bundle '{RunicBundle.ResourceName}' is not available";
            prefab = RunicBundle.Get<GameObject>(model + "_Model");
            if (prefab == null) return $"no '{model}_Model' in the bundle";
            MeshFilter mf = prefab.GetComponent<MeshFilter>();
            MeshCollider mc = prefab.GetComponent<MeshCollider>();
            if (mf == null || mf.sharedMesh == null) return "the bundled model has no mesh";
            if (!mf.sharedMesh.isReadable) return "the bundled mesh is not readable";
            if (mf.sharedMesh.subMeshCount != slots.Count) return $"the bundled mesh has {mf.sharedMesh.subMeshCount} submeshes, the JSON {slots.Count} slots";
            if (mc == null || mc.sharedMesh == null) return "the bundled model has no collider hull";

            if (Headless)
            {
                // No shaders here, so no materials; but the donors must exist, or a client would fall back to vanilla while
                // the server swapped the structure.
                foreach (SlotSpec s in slots)
                {
                    string w = DonorsPresent(s.Donor);
                    if (w != null) return $"slot {s.Name}: {w}";
                }
                materials = new Material[slots.Count];
                return null;
            }

            materials = MaterialsFor(model, out string why);
            return materials == null ? why : null;
        }

        // ---------------------------------------------------------------- the donor's look off

        /// <summary>Switches the donor's visuals off. Returns the layer its solid colliders were on (ours goes there).</summary>
        private static int Strip(GameObject clone, out string summary)
        {
            CraftingStation cs = clone.GetComponent<CraftingStation>();
            Transform marker = cs != null && cs.m_areaMarker != null ? cs.m_areaMarker.transform : null;
            bool Kept(Transform t) => marker != null && (t == marker || t.IsChildOf(marker));

            int renderers = 0;
            foreach (Renderer r in clone.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || Kept(r.transform)) continue;
                if (r.enabled) renderers++;
                r.enabled = false;   // not SetActive: WearNTear re-activates new/worn/broken and the snow shell (§11)
            }

            int lods = 0;
            foreach (LODGroup g in clone.GetComponentsInChildren<LODGroup>(true))
            {
                UnityEngine.Object.DestroyImmediate(g);   // its renderers are off; ours gets its own
                lods++;
            }

            // The donor's own glow, fire, smoke, light and hum (the Galdr table's purple black hole) do not belong to our
            // models. Deactivate those objects; one that carries anything else is left on with its parts disabled.
            var fxObjects = new HashSet<GameObject>();
            foreach (Component c in clone.GetComponentsInChildren<ParticleSystem>(true).Cast<Component>()
                         .Concat(clone.GetComponentsInChildren<Light>(true))
                         .Concat(clone.GetComponentsInChildren<AudioSource>(true)))
            {
                if (c == null || Kept(c.transform)) continue;
                fxObjects.Add(c.gameObject);
            }
            int fx = 0;
            foreach (GameObject go in fxObjects)
            {
                bool pureFx = go != clone && go.GetComponents<Component>().All(c =>
                    c is Transform || c is ParticleSystem || c is ParticleSystemRenderer || c is Light || c is AudioSource ||
                    c is LightLod || c is LightFlicker || c is ZSFX);
                if (pureFx)
                {
                    if (go.activeSelf) fx++;
                    go.SetActive(false);
                    continue;
                }
                foreach (Light l in go.GetComponents<Light>()) l.enabled = false;
                foreach (AudioSource a in go.GetComponents<AudioSource>()) a.enabled = false;
                foreach (ParticleSystem ps in go.GetComponents<ParticleSystem>())
                {
                    ParticleSystem.EmissionModule em = ps.emission;
                    em.enabled = false;
                }
                fx++;
            }

            // Solid colliders: ours replaces them (WearNTear reads every collider for support, so they must go, not just
            // be disabled: a disabled collider's bounds sit at the world origin). Triggers (the EffectArea) stay.
            int layer = -1, colliders = 0;
            foreach (Collider c in clone.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger || Kept(c.transform)) continue;
                if (cs != null && c == cs.m_effectAreaCollider) continue;
                if (c.GetComponent<EffectArea>() != null) continue;
                if (layer < 0) layer = c.gameObject.layer;
                UnityEngine.Object.DestroyImmediate(c);
                colliders++;
            }
            if (layer < 0) layer = LayerMask.NameToLayer("piece");
            if (layer < 0) layer = clone.layer;

            WearNTear wnt = clone.GetComponent<WearNTear>();
            int fragments = wnt != null && wnt.m_fragmentRoots != null ? wnt.m_fragmentRoots.Length : 0;
            if (wnt != null) wnt.m_fragmentRoots = null;   // RPC_CreateFragments then breaks OUR visible mesh

            summary = $"{renderers} renderers off, {lods} LODGroups and {colliders} solid colliders removed, {fx} FX objects off, " +
                      $"{fragments} fragment roots cleared, collider layer {LayerMask.LayerToName(layer)}";
            return layer;
        }

        // ---------------------------------------------------------------- our look on

        private static Transform AddVisual(GameObject clone, Mesh mesh, Mesh hull, Material[] materials, int layer)
        {
            var go = new GameObject(VisualChild) { layer = layer };
            go.transform.SetParent(clone.transform, false);   // into the inactive template before any component is added
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = materials;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
            MeshCollider mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = hull;
            mc.convex = true;
            LODGroup lod = go.AddComponent<LODGroup>();
            Bounds b = mesh.bounds;
            lod.localReferencePoint = b.center;
            lod.size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            lod.SetLODs(new[] { new LOD(CullHeight, new Renderer[] { mr }) });
            return go.transform;
        }

        /// <summary>Connection line rune to rune, roof check above our top. Reads OUR mesh, so a pass never compounds.</summary>
        private static string MovePoints(GameObject clone, Mesh mesh, List<SlotSpec> slots)
        {
            Transform root = clone.transform;
            Bounds b = mesh.bounds;
            Vector3 glyph = GlyphCentre(mesh, slots, out Vector3 normal);
            var said = new List<string>();

            CraftingStation cs = clone.GetComponent<CraftingStation>();
            if (cs != null)
            {
                if (cs.m_connectionPoint != null)
                {
                    Vector3 was = root.InverseTransformPoint(cs.m_connectionPoint.position);
                    cs.m_connectionPoint.position = root.TransformPoint(glyph + normal * 0.08f);
                    said.Add($"connection point {F(was)} -> {F(glyph + normal * 0.08f)}");
                }
                if (cs.m_roofCheckPoint != null)
                {
                    Vector3 was = root.InverseTransformPoint(cs.m_roofCheckPoint.position);
                    var to = new Vector3(b.center.x, b.max.y + 0.1f, b.center.z);
                    cs.m_roofCheckPoint.position = root.TransformPoint(to);
                    said.Add($"roof check {F(was)} -> {F(to)}");
                }
            }
            StationExtension ext = clone.GetComponent<StationExtension>();
            if (ext != null)
            {
                Vector3 was = ext.m_connectionOffset;
                ext.m_connectionOffset = glyph + normal * 0.05f;
                said.Add($"connection offset {F(was)} -> {F(ext.m_connectionOffset)}");
            }
            return string.Join(", ", said.ToArray());
        }

        private static string F(Vector3 v) => v.ToString("F2");

        private static Vector3 GlyphCentre(Mesh mesh, List<SlotSpec> slots, out Vector3 normal)
        {
            Vector3[] v = mesh.vertices, n = mesh.normals;
            Vector3 sum = Vector3.zero, nsum = Vector3.zero;
            int count = 0;
            for (int s = 0; s < slots.Count && s < mesh.subMeshCount; s++)
            {
                if (!slots[s].Glyph) continue;
                foreach (int i in new HashSet<int>(mesh.GetTriangles(s)))
                {
                    sum += v[i];
                    if (n != null && n.Length == v.Length) nsum += n[i];
                    count++;
                }
            }
            if (count == 0)
            {
                normal = Vector3.forward;
                return new Vector3(mesh.bounds.center.x, mesh.bounds.max.y * 0.75f, mesh.bounds.center.z);
            }
            nsum.y = 0f;   // out of the carved face, level
            normal = nsum.sqrMagnitude > 1e-6f ? nsum.normalized : Vector3.forward;
            return sum / count;
        }

        // ---------------------------------------------------------------- materials

        /// <summary>The model's shared materials in slot order, built once; null (with the reason) when a donor is missing.</summary>
        private static Material[] MaterialsFor(string model, out string why)
        {
            why = null;
            if (Materials.TryGetValue(model, out Material[] have) && have.All(IsAlive)) return have;
            if (!LoadSpec() || !_models.TryGetValue(model, out List<SlotSpec> slots)) { why = "no material spec"; return null; }
            ProbeColourSpace();
            var built = new Material[slots.Count];
            for (int i = 0; i < slots.Count; i++)
            {
                built[i] = BuildSlot(model, slots[i], out why);
                if (built[i] == null)
                {
                    foreach (Material m in built)
                        if (IsAlive(m)) UnityEngine.Object.Destroy(m);
                    why = $"slot {slots[i].Name}: {why}";
                    return null;
                }
            }
            Materials[model] = built;
            return built;
        }

        private static Material BuildSlot(string model, SlotSpec s, out string why)
        {
            DonorSpec d = s.Donor;
            DonorSpec surface = d.HasTextureFrom ? d.Base : d;
            Material donor = FindMaterial(surface.Prefab, surface.Renderer, surface.Material, true, out why);
            if (donor == null) { why = $"donor '{surface.Key}' {why}"; return null; }

            var m = new Material(donor) { name = $"Runic_{model}_{s.Name}", hideFlags = HideFlags.HideAndDontSave };
            string donorSt = $"{m.GetTextureScale("_MainTex")}/{m.GetTextureOffset("_MainTex")}";   // §8: log what the donor had

            if (d.HasTextureFrom)
            {
                // Cloth, hide and bone: their own materials are not Custom/Piece, so their texture goes onto the wood clone.
                Material src = FindMaterial(d.FromPrefab, d.FromRenderer, d.FromMaterial, false, out string srcWhy);
                Texture albedo = src != null ? FindTexture(src, d.FromAlbedo) ?? src.mainTexture : null;
                Texture normal = src != null && d.FromNormal != null ? FindTexture(src, d.FromNormal) : null;
                if (albedo == null)
                {
                    // The texture is the choice, the locator only finds it. linen's locator (VikingShip /
                    // drakkar_sail/Drakkar_Sail / sail_mat) names a bundle root that is NOT a ZNetScene prefab in 1.0.21;
                    // the same sail_white texture is on other ZNetScene prefabs (the Karve's sail). Find it by name.
                    albedo = ScanForTexture(d.FromAlbedo, out string where);
                    if (albedo == null) { UnityEngine.Object.Destroy(m); why = $"texture donor '{d.Key}': {srcWhy ?? "no albedo"}, and no ZNetScene prefab carries '{d.FromAlbedo}'"; return null; }
                    if (d.FromNormal != null) normal = ScanForTexture(d.FromNormal, out _);
                    Plugin.Log.LogInfo($"Runic: station texture '{d.Key}': {srcWhy ?? "no albedo there"}; using '{d.FromAlbedo}' from {where} (the same texture).");
                }
                if (d.FromNormal != null && normal == null)
                    WarnOnce("nrm:" + d.Key, $"Runic: station texture donor '{d.Key}': normal map '{d.FromNormal}' not found, using a flat normal.");
                m.SetTexture("_MainTex", albedo);
                m.SetTexture("_BumpMap", normal);   // null = the shader's default "bump" = flat
                SetFloat(m, "_Glossiness", d.Glossiness);
                SetFloat(m, "_Metallic", d.Metallic);
                SetFloat(m, "_BumpScale", d.BumpScale);
                SetFloat(m, "_ValueNoise", d.ValueNoise);
            }
            foreach (KeyValuePair<string, float> kv in d.Set)
                if (m.HasProperty(kv.Key)) m.SetFloat(kv.Key, kv.Value);

            // Custom/Piece samples every map at uv0 x _MainTex_ST (one ST for all maps).
            m.SetTextureScale("_MainTex", s.ST);
            m.SetTextureOffset("_MainTex", Vector2.zero);
            foreach (string slot in new[] { "_BumpMap", "_EmissionMap", "_MetallicTex" })
            {
                if (!m.HasProperty(slot)) continue;
                m.SetTextureScale(slot, Vector2.one);
                m.SetTextureOffset(slot, Vector2.zero);
            }

            // The JSON's colours are the linear multipliers the approved Blender renders used. Valheim renders in linear
            // space, where SetColor would sRGB-decode them (0.66 -> 0.39); SetVector writes them as they are.
            m.SetVector("_Color", s.Tint);
            if (s.Glyph)
            {
                m.SetTexture("_EmissionMap", RampTexture());
                Vector3 e = s.Emission * s.Intensity;
                m.SetVector("_EmissionColor", new Vector4(e.x, e.y, e.z, 1f));
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else if (m.HasProperty("_EmissionColor"))
            {
                m.SetVector("_EmissionColor", new Vector4(0f, 0f, 0f, 1f));   // no donor glow on wood, stone, iron or cloth
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }

            // Vanilla samples these POINT (m_FilterMode 0); the approved look is smooth: bilinear copies, never the original.
            foreach (string slot in new[] { "_MainTex", "_BumpMap", "_MetallicTex" })
            {
                if (!m.HasProperty(slot)) continue;
                Texture t = m.GetTexture(slot);
                if (t != null) m.SetTexture(slot, Bilinear(t));
            }

            RunicConfig.LogDebug($"Items: {m.name} from '{surface.Prefab}/{surface.Renderer}/{donor.name}' ({donor.shader.name}), donor ST {donorSt} -> {s.ST}; " +
                                 $"_MainTex {TexName(m, "_MainTex")}, _BumpMap {TexName(m, "_BumpMap")}, _MetallicTex {TexName(m, "_MetallicTex")}, " +
                                 $"_EmissionMap {TexName(m, "_EmissionMap")}, _Color {m.GetVector("_Color")}, _EmissionColor {m.GetVector("_EmissionColor")}, " +
                                 $"gloss {Get(m, "_Glossiness")}, metallic {Get(m, "_Metallic")}, bump {Get(m, "_BumpScale")}, noise {Get(m, "_ValueNoise")}" +
                                 (d.Set.Count > 0 ? ", set " + string.Join(" ", d.Set.Select(kv => kv.Key + "=" + kv.Value).ToArray()) : ""));
            why = null;
            return m;
        }

        private static void SetFloat(Material m, string prop, float? value)
        {
            if (value.HasValue && m.HasProperty(prop)) m.SetFloat(prop, value.Value);
        }

        private static string Get(Material m, string prop) => m.HasProperty(prop) ? m.GetFloat(prop).ToString("0.###") : "-";

        private static string TexName(Material m, string prop)
        {
            if (!m.HasProperty(prop)) return "-";
            Texture t = m.GetTexture(prop);
            return t != null ? $"{t.name}({t.width}x{t.height} {t.filterMode})" : "null";
        }

        /// <summary>Logs, once, whether Material.SetColor sRGB-decodes in this player (it should, in linear space). For the record:
        /// the station writes its colours with SetVector either way.</summary>
        private static void ProbeColourSpace()
        {
            if (_probed) return;
            _probed = true;
            try
            {
                Shader sh = Shader.Find(PieceShader);
                if (sh == null) return;
                var m = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                m.SetColor("_Color", new Color(0.5f, 0.5f, 0.5f, 1f));
                float raw = m.GetVector("_Color").x;
                UnityEngine.Object.Destroy(m);
                RunicConfig.LogDebug($"Items: colour space {QualitySettings.activeColorSpace}; SetColor(0.5) is stored as {raw:0.###} " +
                                     "(station tints and glows go in raw with SetVector).");
            }
            catch { }
        }

        // ---------------------------------------------------------------- donors

        private static readonly Regex RendererSuffix = new Regex(@"\s*\((Skinned)?MeshRenderer\)\s*$");

        /// <summary>The named material on the named renderer of a ZNetScene prefab. Never the 1.0 snow shell; with
        /// <paramref name="pieceShader"/>, only Custom/Piece (not checked headless, where every shader is the error shader).</summary>
        private static Material FindMaterial(string prefabName, string path, string materialName, bool pieceShader, out string why)
        {
            why = null;
            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(prefabName) : null;
            if (!IsAlive(prefab)) { why = $"prefab '{prefabName}' not in ZNetScene"; return null; }
            string p = RendererSuffix.Replace(path ?? "", "");
            Transform t = string.IsNullOrEmpty(p) ? prefab.transform : prefab.transform.Find(p);
            var candidates = new List<Renderer>();
            if (t != null && t.GetComponent<Renderer>() != null) candidates.Add(t.GetComponent<Renderer>());
            candidates.AddRange(prefab.GetComponentsInChildren<Renderer>(true));   // fallback: the material by name anywhere
            foreach (Renderer r in candidates)
            {
                foreach (Material m in r.sharedMaterials)
                {
                    if (!IsAlive(m) || m.name != materialName) continue;
                    string sh = IsAlive(m.shader) ? m.shader.name : "";
                    if (sh == SnowShader) continue;
                    if (pieceShader && !Headless && sh != PieceShader) { why = $"material '{materialName}' has shader '{sh}', not {PieceShader}"; continue; }
                    if (t == null || r.transform != t)
                        WarnOnce("path:" + prefabName + p, $"Runic: station donor '{prefabName}': no renderer at '{p}', using '{materialName}' from '{r.name}'.");
                    return m;
                }
            }
            why = why ?? $"material '{materialName}' not found on '{prefabName}/{p}'";
            return null;
        }

        /// <summary>Headless: the Custom/Piece donor each slot clones exists (the texture donors are only looked up on a
        /// client, with a fallback scan, so they cannot decide the structure here).</summary>
        private static string DonorsPresent(DonorSpec d)
        {
            DonorSpec surface = d.HasTextureFrom ? d.Base : d;
            return FindMaterial(surface.Prefab, surface.Renderer, surface.Material, false, out string why) == null ? why : null;
        }

        private static readonly Dictionary<string, KeyValuePair<Texture, string>> Scanned = new Dictionary<string, KeyValuePair<Texture, string>>();

        /// <summary>The first ZNetScene prefab material that carries a texture of this name (cached, one scan per name).</summary>
        private static Texture ScanForTexture(string name, out string where)
        {
            where = null;
            if (string.IsNullOrEmpty(name) || ZNetScene.instance == null) return null;
            if (Scanned.TryGetValue(name, out KeyValuePair<Texture, string> hit) && IsAlive(hit.Key)) { where = hit.Value; return hit.Key; }
            foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
            {
                if (!IsAlive(prefab)) continue;
                foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (!IsAlive(m)) continue;
                        Texture t = FindTexture(m, name);
                        if (t == null) continue;
                        where = $"'{prefab.name}/{r.name}' material '{m.name}'";
                        Scanned[name] = new KeyValuePair<Texture, string>(t, where);
                        return t;
                    }
            }
            return null;
        }

        private static Texture FindTexture(Material m, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (string prop in m.GetTexturePropertyNames())
            {
                Texture t = m.GetTexture(prop);
                if (t != null && t.name == name) return t;
            }
            return null;
        }

        // ---------------------------------------------------------------- textures

        /// <summary>A bilinear GPU copy of a vanilla texture, cached per source. The vanilla texture itself is never changed
        /// (every grausten wall in the world would turn smooth). Falls back to the original when the GPU cannot copy.</summary>
        private static Texture Bilinear(Texture src)
        {
            if (src == null) return null;
            if (Bilinears.TryGetValue(src, out Texture have) && IsAlive(have)) return have;
            Texture result = src;
            try
            {
                if (src is Texture2D s && SystemInfo.copyTextureSupport != CopyTextureSupport.None)
                {
                    int mips = s.mipmapCount;
                    var copy = new Texture2D(s.width, s.height, s.graphicsFormat, mips,
                        mips > 1 ? TextureCreationFlags.MipChain : TextureCreationFlags.None)
                    {
                        name = s.name + "_RunicBilinear",
                        hideFlags = HideFlags.HideAndDontSave,
                        wrapMode = s.wrapMode,
                        anisoLevel = s.anisoLevel
                    };
                    if (copy.mipmapCount != mips)
                    {
                        UnityEngine.Object.Destroy(copy);
                        WarnOnce("mips:" + s.name, $"Runic: cannot copy '{s.name}' ({mips} mips): the station uses it point-filtered.");
                    }
                    else
                    {
                        Graphics.CopyTexture(s, copy);   // GPU to GPU: the vanilla textures are not CPU-readable
                        copy.filterMode = FilterMode.Bilinear;
                        result = copy;
                    }
                }
                else if (!(src is Texture2D))
                    WarnOnce("type:" + src.name, $"Runic: '{src.name}' is not a Texture2D: the station uses it as it is.");
                else
                    WarnOnce("nocopy", "Runic: this GPU cannot copy textures: the station's textures stay point-filtered.");
            }
            catch (Exception e)
            {
                WarnOnce("copy:" + src.name, $"Runic: copying '{src.name}' failed, the station uses it point-filtered. {e.Message}");
                result = src;
            }
            Bilinears[src] = result;
            return result;
        }

        /// <summary>The carved-glow emission ramp, exactly as station_materials.json "glyph_ramp" (and make_station.py's
        /// glyph_ramp) builds it: u across the width at texel centres, sst = smoothstep,
        /// value = sst(rim0, rim1, u) * (wall + (1 - wall) * sst(edge0, edge1, u)^power); RGB = value, A = 1; sRGB 8-bit
        /// like the Blender image; clamp, bilinear, no mips.</summary>
        private static Texture2D RampTexture()
        {
            if (IsAlive(_rampTex)) return _rampTex;
            RampSpec r = _ramp;
            float Sst(float a, float b, float x)
            {
                float t = Mathf.Clamp01((x - a) / (b - a));
                return t * t * (3f - 2f * t);
            }
            var px = new Color32[r.W * r.H];
            for (int y = 0; y < r.H; y++)
                for (int x = 0; x < r.W; x++)
                {
                    float u = (x + 0.5f) / r.W;
                    float v = Sst(r.Rim0, r.Rim1, u) * (r.Wall + (1f - r.Wall) * Mathf.Pow(Sst(r.Edge0, r.Edge1, u), r.Power));
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
                    px[y * r.W + x] = new Color32(b, b, b, 255);
                }
            _rampTex = new Texture2D(r.W, r.H, TextureFormat.RGBA32, false, false)
            {
                name = "Runic_GlyphRamp",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            _rampTex.SetPixels32(px);
            _rampTex.Apply(false, true);
            return _rampTex;
        }

        // ---------------------------------------------------------------- the JSON

        private static bool LoadSpec()
        {
            if (_specTried) return _models != null;
            _specTried = true;
            try
            {
                string text;
                using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream(JsonResource))
                {
                    if (st == null) { Plugin.Log.LogWarning($"Runic: no embedded '{JsonResource}': the Runic station keeps the vanilla look."); return false; }
                    using (var reader = new StreamReader(st)) text = reader.ReadToEnd();
                }
                JObject root = JObject.Parse(text);

                var donors = new Dictionary<string, DonorSpec>();
                foreach (JProperty p in ((JObject)root["donors"]).Properties())
                {
                    var o = (JObject)p.Value;
                    var d = new DonorSpec
                    {
                        Key = p.Name,
                        Prefab = (string)o["prefab"], Renderer = (string)o["renderer"], Material = (string)o["material"],
                        BaseKey = (string)o["base"],
                        Glossiness = (float?)o["glossiness"], Metallic = (float?)o["metallic"],
                        BumpScale = (float?)o["bump_scale"], ValueNoise = (float?)o["value_noise"]
                    };
                    if (o["texture_from"] is JObject tf)
                    {
                        d.HasTextureFrom = true;
                        d.FromPrefab = (string)tf["prefab"];
                        d.FromRenderer = (string)tf["renderer"];
                        d.FromMaterial = (string)tf["material"];
                        d.FromAlbedo = (string)tf["albedo"];
                        d.FromNormal = tf["normal"]?.Type == JTokenType.String ? (string)tf["normal"] : null;
                    }
                    if (o["set"] is JObject set)
                        foreach (JProperty sp in set.Properties()) d.Set[sp.Name] = (float)sp.Value;
                    donors[p.Name] = d;
                }
                foreach (DonorSpec d in donors.Values)
                {
                    if (d.HasTextureFrom && (d.BaseKey == null || !donors.TryGetValue(d.BaseKey, out d.Base) || d.Base.HasTextureFrom))
                        throw new InvalidDataException($"donor '{d.Key}' needs a Custom/Piece 'base' donor");
                    if (!d.HasTextureFrom && (d.Prefab == null || d.Material == null))
                        throw new InvalidDataException($"donor '{d.Key}' has no prefab/material");
                }

                var models = new Dictionary<string, List<SlotSpec>>();
                foreach (JProperty mp in ((JObject)root["models"]).Properties())
                {
                    var slots = new List<SlotSpec>();
                    foreach (JProperty sp in ((JObject)mp.Value).Properties())   // JSON order = slot order = SlotTag
                    {
                        var o = (JObject)sp.Value;
                        string key = (string)o["donor"];
                        if (key == null || !donors.TryGetValue(key, out DonorSpec donor))
                            throw new InvalidDataException($"{mp.Name}.{sp.Name}: unknown donor '{key}'");
                        var tint = (JArray)o["tint"];
                        var st = (JArray)o["ST"];
                        var s = new SlotSpec
                        {
                            Name = sp.Name,
                            Donor = donor,
                            Tint = new Vector4((float)tint[0], (float)tint[1], (float)tint[2], tint.Count > 3 ? (float)tint[3] : 1f),
                            ST = new Vector2((float)st[0], (float)st[1])
                        };
                        if (o["emission"] is JObject em)
                        {
                            var c = (JArray)em["colour"];
                            s.Glyph = true;
                            s.Emission = new Vector3((float)c[0], (float)c[1], (float)c[2]);
                            s.Intensity = (float)em["intensity"];
                        }
                        slots.Add(s);
                    }
                    models[mp.Name] = slots;
                }

                var r = (JObject)root["glyph_ramp"];
                var size = (JArray)r["size"];
                _ramp = new RampSpec
                {
                    W = (int)size[0], H = (int)size[1],
                    Rim0 = (float)r["rim0"], Rim1 = (float)r["rim1"], Wall = (float)r["wall"],
                    Edge0 = (float)r["edge0"], Edge1 = (float)r["edge1"], Power = (float)r["power"]
                };
                if (_ramp.W < 2 || _ramp.H < 1) throw new InvalidDataException("glyph_ramp size");
                _models = models;
                RunicConfig.LogDebug($"Items: {JsonResource} v{(int?)root["version"]}: {donors.Count} donors, {models.Count} models " +
                                     $"({string.Join(", ", models.Select(kv => kv.Key + ":" + kv.Value.Count).ToArray())}).");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Runic: '{JsonResource}' could not be read - the Runic station keeps the vanilla look. {e.Message}");
                _models = null;
                return false;
            }
        }
    }
}
