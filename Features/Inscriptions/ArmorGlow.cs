using System;
using System.Collections.Generic;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Vfx;

namespace Wub_Runic.Features.Inscriptions
{
    /// <summary>
    /// 0.2.2: only while the local Item Glow setting is on (<see cref="InscriptionsFeature.ItemGlowOn"/>, off by default);
    /// InscriptionDressState.SyncArmor does not dress armor otherwise, so an inscribed piece keeps its own look (a class
    /// piece keeps the glyph lines it was crafted with).
    ///
    /// The glow on one worn armor instance (a helmet, or a chest/legs attach instance), on every peer (DESIGN.md §3c).
    /// ALWAYS in the wearer's chosen colour (<see cref="RunicGlowColor.For"/>), brightening with the armor charge and
    /// flaring on the burst. Two looks:
    ///
    ///   CLASS piece (Runic Mage / SpellSword / Paladin armor): the existing glyph lines light up. Our armor materials are
    ///   built ONCE and shared by every piece and wearer (Items/ArmorModels), so the glyph material is CLONED per instance
    ///   and only the clone's _EmissionColor changes (the glyph ramp map stays). Colours go in with SetVector in linear
    ///   (DESIGN §9 25: SetColor would sRGB-decode them), scaled to the approved glyph brightness (the original colour's
    ///   largest channel). The tier crystals and every other slot are left as they are.
    ///
    ///   Any OTHER armor (vanilla, other mods): a soft emissive glow on the piece's own material clones. A mask-less
    ///   material emits across the whole mesh (Custom/Creature: null _EmissionMap = white), so it stays dim; a masked one
    ///   (real emission texels) carries the colour. Never the shared material. A vanilla chest/legs with no attach mesh
    ///   (only a body-texture swap) has nothing of its own to light and is left alone.
    ///
    /// Purely cosmetic: never throws past its caller's try/catch, never runs headless.
    /// </summary>
    internal sealed class ArmorGlow : MonoBehaviour
    {
        /// <summary>The Items feature names our class armor mesh objects "RunicArmor_&lt;piece&gt;" (ArmorModels.PieceObjectPrefix).
        /// Matched by name at runtime: a feature never references another feature's types (FEATURES.md rule 1).</summary>
        private const string ClassPiecePrefix = "RunicArmor_";
        /// <summary>The shared glyph materials are "Runic_Armor_" + the armor_materials.json key "Glyph_&lt;Class&gt;".</summary>
        private const string GlyphMaterialPrefix = "Runic_Armor_Glyph_";
        private const float DefaultPeak = 2.4f;

        private readonly List<Renderer> _renderers = new List<Renderer>();
        private readonly List<Material[]> _originals = new List<Material[]>();
        private readonly List<Material> _clones = new List<Material>();
        private readonly List<float> _peak = new List<float>();     // class: the approved glyph brightness; soft: the gain
        private bool _class;
        private bool _undressed;
        private float _kLevel = -1f, _kFlare = -1f, _kGain = -1f;
        private int _kRgb = -1;

        internal bool IsClassPiece => _class;

        /// <summary>Dress one armor instance; null when it has nothing to light (or headless).</summary>
        internal static ArmorGlow Dress(GameObject instance, Color colour, float level, float flare)
        {
            if (instance == null || InscriptionGlow.Headless) return null;
            ArmorGlow old = instance.GetComponent<ArmorGlow>();
            if (old != null) old.Undress();

            ArmorGlow g = instance.AddComponent<ArmorGlow>();
            try
            {
                g.Build(instance);
                if (g._clones.Count == 0)
                {
                    g.Undress();
                    return null;
                }
                g.Apply(colour, level, flare, force: true);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Runic: armor glow on '{instance.name}' failed (visuals only): {ex.Message}");
                g.Undress();
                return null;
            }
            return g;
        }

        private static bool HasClassPiece(GameObject instance)
        {
            foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
                if (t != null && t.name.StartsWith(ClassPiecePrefix, StringComparison.Ordinal)) return true;
            return false;
        }

        private void Build(GameObject instance)
        {
            _class = HasClassPiece(instance);
            foreach (Renderer r in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
                Material[] shared = r.sharedMaterials;
                if (shared == null || shared.Length == 0) continue;

                var made = new Material[shared.Length];
                bool any = false;
                for (int i = 0; i < shared.Length; i++)
                {
                    Material m = shared[i];
                    made[i] = m;
                    if (m == null || m.shader == null || m.shader.name == "Hidden/InternalErrorShader") continue;
                    if (!m.HasProperty(InscriptionGlow.EmissionColorId)) continue;

                    if (_class)
                    {
                        if (!m.name.StartsWith(GlyphMaterialPrefix, StringComparison.Ordinal)) continue;
                        Vector4 e = m.GetVector(InscriptionGlow.EmissionColorId);
                        float peak = Mathf.Max(e.x, e.y, e.z);
                        var c = new Material(m) { name = m.name + "_Worn" };
                        made[i] = c;
                        _clones.Add(c);
                        _peak.Add(peak > 0.01f ? peak : DefaultPeak);
                        any = true;
                    }
                    else
                    {
                        var c = new Material(m) { name = m.name + "_RunicArmor" };
                        bool masked = c.HasProperty(InscriptionGlow.EmissionMapId) && c.GetTexture(InscriptionGlow.EmissionMapId) != null;
                        string shader = c.shader.name ?? "";
                        if (!shader.StartsWith("Custom/Creature", StringComparison.Ordinal))
                        {
                            c.EnableKeyword("_EMISSION");
                            c.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                        }
                        made[i] = c;
                        _clones.Add(c);
                        _peak.Add(masked ? 1.4f : 0.22f);
                        any = true;
                    }
                }
                if (!any) continue;
                _renderers.Add(r);
                _originals.Add(shared);
                r.sharedMaterials = made;
            }
        }

        /// <summary>level 0..1 (the armor charge), flare 0..1 (a burst, decaying). Only re-applied when something moved.</summary>
        internal void Apply(Color colour, float level, float flare, bool force = false)
        {
            if (_undressed) return;
            float gain = Mathf.Max(0f, InscriptionsFeature.GlowIntensity != null ? InscriptionsFeature.GlowIntensity.Value : 1f);
            level = Mathf.Round(Mathf.Clamp01(level) * 20f) / 20f;
            flare = Mathf.Round(Mathf.Clamp01(flare) * 10f) / 10f;
            Color32 c32 = colour;
            int rgb = c32.r | (c32.g << 8) | (c32.b << 16);
            if (!force && Mathf.Approximately(level, _kLevel) && Mathf.Approximately(flare, _kFlare)
                && Mathf.Approximately(gain, _kGain) && rgb == _kRgb) return;
            _kLevel = level; _kFlare = flare; _kGain = gain; _kRgb = rgb;

            Color lin = colour.linear;
            float k = _class
                ? (Mathf.Lerp(0.4f, 1f, level) + 1.3f * flare) * gain
                : (0.12f + 0.88f * level) * gain * (1f + 1.2f * flare);
            for (int i = 0; i < _clones.Count; i++)
            {
                Material m = _clones[i];
                if (m == null) continue;
                float f = _peak[i] * k;
                m.SetVector(InscriptionGlow.EmissionColorId, new Vector4(lin.r * f, lin.g * f, lin.b * f, 1f));
            }
        }

        internal void Undress()
        {
            if (_undressed) return;
            _undressed = true;
            try
            {
                for (int i = 0; i < _renderers.Count; i++)
                    if (_renderers[i] != null) _renderers[i].sharedMaterials = _originals[i];
                foreach (Material m in _clones) if (m != null) Destroy(m);
                _renderers.Clear(); _originals.Clear(); _clones.Clear(); _peak.Clear();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Runic: armor glow undo on '{name}' failed (visuals only): {ex.Message}");
            }
            Destroy(this);
        }

        private void OnDestroy()
        {
            if (_undressed) return;
            _undressed = true;
            foreach (Material m in _clones) if (m != null) Destroy(m);
            _clones.Clear();
        }
    }

    /// <summary>
    /// Local rune particles in the wearer's colour for the gear flare (a one-shot spray on a burst) and the class set's
    /// sparks. Built here from Core's public rune material (<see cref="RuneMaterials.Get"/>) and atlas grid: Core's own
    /// builder (RunePs) is internal and colours by aett. Nothing is networked: every peer builds its own from the ZDO
    /// values it reads (DESIGN.md §3c). Never headless.
    /// </summary>
    internal static class GearFx
    {
        // Same setup as Core RunePs.Create: the material carries the tint, the particle start colour stays white (a
        // particle shader multiplies texture x tint x vertex colour, so passing the colour twice would square it).
        private static ParticleSystem Create(Transform parent, string name, Color colour)
        {
            if (InscriptionGlow.Headless) return null;
            Material mat = RuneMaterials.Get(colour);
            if (mat == null) return null;

            var go = new GameObject(name);
            if (parent != null)
            {
                go.layer = parent.gameObject.layer;
                go.transform.SetParent(parent, false);
            }
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.startColor = Color.white;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true;
            sheet.numTilesX = RuneRaster.Columns;
            sheet.numTilesY = RuneRaster.Rows;
            sheet.animation = ParticleSystemAnimationType.WholeSheet;
            sheet.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, RuneGlyphs.Count);   // a random rune per particle

            ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.55f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(g);
            return ps;
        }

        /// <summary>A short spray of runes outward from a point, then gone (the gear's burst flare).</summary>
        internal static void Spray(Vector3 position, Color colour, float scale = 0.8f)
        {
            try
            {
                if (InscriptionsFeature.GlowIntensity != null && InscriptionsFeature.GlowIntensity.Value <= 0f) return;   // 0 = gear glow off
                if (Player.m_localPlayer != null && (Player.m_localPlayer.transform.position - position).sqrMagnitude > 120f * 120f) return;
                ParticleSystem ps = Create(null, "Runic_GearSpray", colour);
                if (ps == null) return;
                ps.transform.position = position;
                var main = ps.main;
                main.loop = false;
                main.duration = 0.1f;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.stopAction = ParticleSystemStopAction.Destroy;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.1f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f * scale, 3f * scale);
                main.startSize = new ParticleSystem.MinMaxCurve(0.15f * scale, 0.32f * scale);
                main.gravityModifier = -0.1f;
                var em = ps.emission;
                em.rateOverTime = 0f;
                em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)(14 * scale), (short)(22 * scale)) });
                var sh = ps.shape;
                sh.enabled = true;
                sh.shapeType = ParticleSystemShapeType.Sphere;
                sh.radius = 0.2f * scale;
                var drag = ps.limitVelocityOverLifetime;
                drag.enabled = true;
                drag.drag = new ParticleSystem.MinMaxCurve(3f);
                UnityEngine.Object.Destroy(ps.gameObject, 3f);   // belt and braces if stopAction never fires
                ps.Play();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Runic: gear flare failed (cosmetic only): " + ex.Message);
            }
        }

        /// <summary>Slow runes rising round a wearer while the class set's charge is full. Build once, then toggle
        /// emission and swap the material for a colour change.</summary>
        internal static ParticleSystem Sparks(Transform wearer, Color colour)
        {
            ParticleSystem ps = Create(wearer, "Runic_ArmorSparks", colour);
            if (ps == null) return null;
            ps.transform.localPosition = new Vector3(0f, 0.95f, 0f);
            ps.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);   // the circle lies flat, emitting up
            var main = ps.main;
            main.loop = true;
            main.duration = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;     // they trail as the wearer moves
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.2f);
            main.gravityModifier = -0.12f;
            main.maxParticles = 40;
            var em = ps.emission;
            em.rateOverTime = 4f;
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Circle;
            sh.radius = 0.5f;
            sh.radiusThickness = 0.3f;
            ps.Play();
            return ps;
        }

        internal static void SetSparkColour(ParticleSystem ps, Color colour)
        {
            if (ps == null) return;
            Material mat = RuneMaterials.Get(colour);
            if (mat == null) return;
            ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
            if (r != null && r.sharedMaterial != mat) r.sharedMaterial = mat;
        }
    }
}
