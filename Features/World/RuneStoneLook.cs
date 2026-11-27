using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Wub_Runic.Core;
using Wub_Runic.Core.Vfx;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// Dresses the bundled rune stone (<see cref="RuneStoneBundle"/>) and shows each stone's rune on its panel.
    /// Never runs on a headless peer (<see cref="RuneVisuals.Headless"/>): a dedicated server keeps the bare mesh
    /// and collider.
    ///
    /// Materials (all shared and cached, never per stone, so nothing leaks per load):
    ///   slot 0 Stone  - a CLONE of a vanilla rock material, found by shader on a ZNetScene donor (never the 1.0
    ///                   snow shell), its texture ST reset to identity (VANILLA-PIECE-INTEROP-FACTS §8/§11);
    ///   slot 1 Groove - the same rock, emissive in the aett colour (one material per aett) once the rune is known;
    ///   slot 2 Panel  - the same rock, a shade darker, so the glyph reads.
    /// The glyph is a quad over the panel cut from <see cref="RuneMaterials.Atlas"/> at
    /// <see cref="RuneGlyphs.IndexOf"/>'s cell, with Core's additive rune material in
    /// <see cref="RuneVisuals.Primary(Aett)"/>. The rune comes from the ZDO (RunicIds.ZdoStoneRune), so a remote
    /// peer draws the same glyph as the peer that placed it.
    /// </summary>
    internal static class RuneStoneLook
    {
        internal const string GlyphChild = "Runic_Glyph";

        /// <summary>Rock donors tried in order; the first renderer whose shader looks like rock wins.</summary>
        private static readonly string[] RockDonors =
        {
            "Rock_3", "Rock_4", "Rock_7", "rock4_forest", "rock1_mountain", "rock2_heath", "rock3_mountain",
            "rock4_coast", "RockFinger", "Rock_destructible", "BossStone_TheElder", "BossStone_Eikthyr"
        };

        private static Material _donorSource;        // the vanilla material the cache below was cloned from
        private static Material _stone, _panel, _grooveIdle;
        private static readonly Dictionary<Aett, Material> Groove = new Dictionary<Aett, Material>();
        private static readonly Dictionary<Aett, Material> GlyphMats = new Dictionary<Aett, Material>();
        private static readonly Dictionary<int, Mesh> GlyphMeshes = new Dictionary<int, Mesh>();

        private static Mesh _frameMesh;              // the panel frame below was measured on this mesh
        private static Vector3 _panelCentre, _panelNormal, _panelUp, _panelRight;
        private static Vector2 _panelSize;

        private static bool IsAlive(Object o) => !ReferenceEquals(o, null) && o != null;

        // ---------------------------------------------------------------- prefab

        /// <summary>Puts the shared rock materials on the prefab's renderer. False when no donor material exists
        /// (the caller then falls back to the cloned vanilla stone). Safe to call on every registration pass:
        /// the materials are rebuilt only when the donor material itself changed.</summary>
        internal static bool DressPrefab(GameObject prefab)
        {
            if (RuneVisuals.Headless) return true;
            MeshRenderer mr = prefab != null ? prefab.GetComponent<MeshRenderer>() : null;
            if (mr == null) return false;
            if (!EnsureMaterials()) return false;
            mr.sharedMaterials = new[] { _stone, _grooveIdle, _panel };
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
            return true;
        }

        private static bool EnsureMaterials()
        {
            Material donor = FindRockMaterial(out string from);
            if (donor == null)
            {
                if (IsAlive(_stone)) return true;   // keep what we built last time
                Plugin.Log.LogWarning("Runic: no vanilla rock material found for the rune stone - using the cloned vanilla stone instead.");
                return false;
            }
            if (donor == _donorSource && IsAlive(_stone) && IsAlive(_panel) && IsAlive(_grooveIdle)) return true;

            Release();
            _donorSource = donor;
            _stone = CloneRock(donor, "Runic_RuneStone_Stone", from, log: true);
            _panel = CloneRock(donor, "Runic_RuneStone_Panel", from, log: false);
            if (_panel.HasProperty("_Color")) _panel.SetColor("_Color", _panel.GetColor("_Color") * 0.72f);
            _grooveIdle = CloneRock(donor, "Runic_RuneStone_Groove", from, log: false);
            if (_grooveIdle.HasProperty("_Color")) _grooveIdle.SetColor("_Color", _grooveIdle.GetColor("_Color") * 0.6f);
            return true;
        }

        private static void Release()
        {
            foreach (Material m in new[] { _stone, _panel, _grooveIdle })
                if (IsAlive(m)) Object.Destroy(m);
            foreach (Material m in Groove.Values)
                if (IsAlive(m)) Object.Destroy(m);
            Groove.Clear();
            _stone = _panel = _grooveIdle = null;
        }

        private static Material FindRockMaterial(out string from)
        {
            from = null;
            ZNetScene zs = ZNetScene.instance;
            if (zs == null) return null;
            Material fallback = null;
            string fallbackFrom = null;
            foreach (string name in RockDonors)
            {
                GameObject prefab = zs.GetPrefab(name);
                if (prefab == null) continue;
                foreach (MeshRenderer r in prefab.GetComponentsInChildren<MeshRenderer>(true))
                {
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (!IsAlive(m) || !IsAlive(m.shader)) continue;
                        string sh = m.shader.name;
                        if (sh.IndexOf("Snow", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;   // 1.0 snow shell (§11)
                        if (m.mainTexture == null) continue;
                        if (sh.IndexOf("Rock", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            from = name + "/" + r.name;
                            return m;
                        }
                        if (fallback == null && (sh.StartsWith("Custom/") || sh == "Standard"))
                        {
                            fallback = m;
                            fallbackFrom = name + "/" + r.name;
                        }
                    }
                }
            }
            from = fallbackFrom;
            return fallback;
        }

        private static Material CloneRock(Material donor, string name, string from, bool log)
        {
            var m = new Material(donor) { name = name, hideFlags = HideFlags.HideAndDontSave };
            var st = new List<string>();
            // §8: the clone carries the donor's per-slot tiling, which no property dump shows. Log, then reset.
            foreach (string slot in new[] { "_MainTex", "_BumpMap", "_EmissionMap", "_MetallicGlossMap", "_MetallicTex" })
            {
                if (!m.HasProperty(slot)) continue;
                Vector2 s = m.GetTextureScale(slot), o = m.GetTextureOffset(slot);
                if (s != Vector2.one || o != Vector2.zero) st.Add($"{slot} scale {s} offset {o}");
                m.SetTextureScale(slot, Vector2.one);
                m.SetTextureOffset(slot, Vector2.zero);
            }
            // Whatever glow the donor had is not ours (SKINNED-CHARACTER-BUNDLE-FACTS §5).
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", Color.black);
            m.DisableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            if (log)
                RunicConfig.LogDebug($"World: rune stone material from '{from}': '{donor.name}', shader '{donor.shader.name}', " +
                                     $"_MainTex '{(donor.mainTexture != null ? donor.mainTexture.name : "none")}', " +
                                     $"emission {(m.HasProperty("_EmissionColor") ? "yes" : "NO")}, donor ST [{(st.Count == 0 ? "identity" : string.Join("; ", st.ToArray()))}] reset.");
            return m;
        }

        private static Material GrooveFor(Aett aett)
        {
            if (Groove.TryGetValue(aett, out Material have) && IsAlive(have)) return have;
            if (!IsAlive(_grooveIdle)) return null;
            Color c = RuneVisuals.Primary(aett);
            var m = new Material(_grooveIdle) { name = "Runic_RuneStone_Groove_" + aett, hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty("_EmissionColor"))
            {
                if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", Texture2D.whiteTexture);   // uniform, not the donor's mask
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", c * 1.6f);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            // No emission on this shader: at least colour the channel.
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.Lerp(m.GetColor("_Color"), c, 0.6f));
            Groove[aett] = m;
            return m;
        }

        // ---------------------------------------------------------------- per stone

        /// <summary>True when <paramref name="stone"/> is the bundled model (then the groove glow and glyph are
        /// applied here and the caller does nothing else); false for the cloned vanilla fallback.</summary>
        internal static bool Apply(Component stone, RuneDef rune)
        {
            if (stone == null || rune == null) return false;
            MeshFilter mf = stone.GetComponent<MeshFilter>();
            MeshRenderer mr = stone.GetComponent<MeshRenderer>();
            GameObject model = RuneStoneBundle.Model;
            Mesh modelMesh = model != null ? model.GetComponent<MeshFilter>().sharedMesh : null;
            if (mf == null || mr == null || modelMesh == null || mf.sharedMesh != modelMesh) return false;
            if (RuneVisuals.Headless) return true;

            Material groove = GrooveFor(rune.Aett);
            Material[] mats = mr.sharedMaterials;
            if (groove != null && mats.Length == 3 && mats[1] != groove)
            {
                mats[1] = groove;
                mr.sharedMaterials = mats;   // shared per aett: no per-stone copies
            }

            Transform old = stone.transform.Find(GlyphChild);
            if (old != null) Object.Destroy(old.gameObject);
            Mesh quad = GlyphMesh(modelMesh, RuneGlyphs.IndexOf(rune.Id));
            Material glyph = GlyphMaterialFor(rune.Aett);
            if (quad == null || glyph == null) return true;

            var go = new GameObject(GlyphChild) { layer = stone.gameObject.layer };
            go.transform.SetParent(stone.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = quad;
            MeshRenderer gr = go.AddComponent<MeshRenderer>();
            gr.sharedMaterial = glyph;
            gr.shadowCastingMode = ShadowCastingMode.Off;
            gr.receiveShadows = false;
            return true;
        }

        /// <summary>
        /// The panel glyph's material, one per aett. NOT the shared particle material: the legacy particle shaders do
        /// soft-particle depth fading, so a quad millimetres off the panel faded to nothing (in-game test 2026-11-17: a
        /// solid Sprites/Default quad filled the panel exactly while the particle-material glyph stayed invisible).
        /// Sprites/Default is always included in builds, alpha-blended, unlit and tinted by its colour; the atlas cell's
        /// white ink becomes the aett colour.
        /// </summary>
        private static Material GlyphMaterialFor(Aett aett)
        {
            if (GlyphMats.TryGetValue(aett, out Material m) && IsAlive(m)) return m;
            Shader s = Shader.Find("Sprites/Default");
            if (!IsAlive(s)) return RuneMaterials.Get(RuneVisuals.Primary(aett));   // fallback: the particle material
            Color c = RuneVisuals.Primary(aett);
            // Brighter than the additive particle colour: this one is drawn once, not stacked.
            Color lit = new Color(Mathf.Min(1f, c.r * 1.35f + 0.08f), Mathf.Min(1f, c.g * 1.35f + 0.08f), Mathf.Min(1f, c.b * 1.35f + 0.08f), 1f);
            m = new Material(s)
            {
                name = "Runic_StoneGlyph_" + aett,
                hideFlags = HideFlags.HideAndDontSave,
                mainTexture = RuneMaterials.Atlas,
                color = lit,
                renderQueue = 3000
            };
            GlyphMats[aett] = m;
            return m;
        }

        /// <summary>A quad over the panel, in the stone's local space, with the atlas cell for this rune. Cached per
        /// rune (every stone shares the geometry).</summary>
        private static Mesh GlyphMesh(Mesh model, int cell)
        {
            if (cell < 0 || cell >= RuneGlyphs.Count) return null;
            if (!MeasurePanel(model)) return null;
            if (GlyphMeshes.TryGetValue(cell, out Mesh have) && IsAlive(have)) return have;

            // The atlas cell keeps its glyph inside a 20% margin, so the quad may be wider than the panel's inner
            // face and still keep the ink on it.
            float side = Mathf.Min(_panelSize.x * 1.25f, _panelSize.y * 0.9f);
            float h = side * 0.5f;
            Vector3 c = _panelCentre + _panelNormal * 0.008f;   // inside the 10 mm recess, clearly off the surface
            Vector3 r = _panelRight * h, u = _panelUp * h;

            // RuneMaterials.Atlas: 5x5, cell i at column i%5, row i/5 counted from the TOP (rows were flipped on upload).
            const float cw = 1f / RuneRaster.Columns, ch = 1f / RuneRaster.Rows;
            float u0 = (cell % RuneRaster.Columns) * cw;
            float v0 = 1f - (cell / RuneRaster.Columns + 1) * ch;

            var mesh = new Mesh { name = "Runic_StoneGlyph_" + RuneGlyphs.Order[cell], hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = new[] { c - r - u, c - r + u, c + r + u, c + r - u };
            mesh.uv = new[] { new Vector2(u0, v0), new Vector2(u0, v0 + ch), new Vector2(u0 + cw, v0 + ch), new Vector2(u0 + cw, v0) };
            mesh.normals = new[] { _panelNormal, _panelNormal, _panelNormal, _panelNormal };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };   // particle shaders multiply vertex colour
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };   // clockwise seen from the front
            mesh.RecalculateBounds();
            GlyphMeshes[cell] = mesh;
            return mesh;
        }

        /// <summary>Centre, facing and size of the panel (submesh 2), measured from the readable bundled mesh so it
        /// does not depend on how Blender/Unity chose their axes.</summary>
        private static bool MeasurePanel(Mesh model)
        {
            if (_frameMesh == model) return true;
            if (model == null || !model.isReadable || model.subMeshCount < 3) return false;
            Vector3[] v = model.vertices, n = model.normals;
            int[] tri = model.GetTriangles(2);
            if (tri.Length == 0 || n == null || n.Length != v.Length) return false;
            var used = new HashSet<int>(tri);
            Vector3 centre = Vector3.zero, normal = Vector3.zero;
            foreach (int i in used) { centre += v[i]; normal += n[i]; }
            centre /= used.Count;
            normal = normal.sqrMagnitude > 1e-8f ? normal.normalized : Vector3.forward;
            // The exported normals can point INTO the stone (first in-game test, 2026-11-17: the glyph quad was built
            // but sat just behind the panel surface and never drew). Outward = away from the model's centre.
            if (Vector3.Dot(normal, centre - model.bounds.center) < 0f) normal = -normal;
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, normal).normalized;
            if (up.sqrMagnitude < 1e-6f) up = Vector3.up;
            Vector3 right = Vector3.Cross(up, -normal).normalized;   // the viewer's right, looking at the panel
            float minR = float.MaxValue, maxR = float.MinValue, minU = float.MaxValue, maxU = float.MinValue;
            float maxN = float.MinValue;
            foreach (int i in used)
            {
                Vector3 d = v[i] - centre;
                float pr = Vector3.Dot(d, right), pu = Vector3.Dot(d, up);
                minR = Mathf.Min(minR, pr); maxR = Mathf.Max(maxR, pr);
                minU = Mathf.Min(minU, pu); maxU = Mathf.Max(maxU, pu);
                maxN = Mathf.Max(maxN, Vector3.Dot(d, normal));
            }
            // centre the frame on the panel's box, not on the vertex average
            centre += right * (minR + maxR) * 0.5f + up * (minU + maxU) * 0.5f;
            // The panel wraps round the stone's elliptical front (make_runestone.py: +-4 of 32 ring points), so the vertex
            // average sits centimetres BEHIND the curved surface at its middle, and a flat quad there is hidden inside
            // the rock exactly where most glyphs draw (in-game test 2026-11-17). Put the plane at the panel's most
            // forward point instead; the quad's edges then float a little proud of the curve, which reads as glow.
            if (maxN > float.MinValue) centre += normal * maxN;
            _panelCentre = centre;
            _panelNormal = normal;
            _panelUp = up;
            _panelRight = right;
            _panelSize = new Vector2(maxR - minR, maxU - minU);
            _frameMesh = model;
            RunicConfig.LogDebug($"World: rune stone panel centre {centre:F3}, normal {normal:F2}, size {_panelSize.x:F2} x {_panelSize.y:F2} m.");
            return true;
        }
    }
}
