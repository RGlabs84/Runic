using System;
using System.Collections.Generic;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Inscriptions
{
    /// <summary>
    /// 0.2.2: the surface layers below (material clones, sheath, light) are built only while the local Item Glow setting is
    /// on (<see cref="InscriptionsFeature.ItemGlowOn"/>, off by default: they lit the whole model). The swing-trail colour is
    /// always applied on a hand item. With the setting off a sheathed item gets nothing at all.
    ///
    /// The glow on one held or sheathed item instance, on every peer, in the WEARER's chosen colour (0.2.0, DESIGN.md §3c:
    /// <see cref="RunicGlowColor.For"/>, never the aett's colour) (port of the parts of
    /// YR WeaponDress.cs that matter here: own material clones with emission, vanilla's UpgraderGlow
    /// sheath recoloured, a point light and the swing-trail colour). Brightness follows Runic Charge.
    /// Purely cosmetic: never throws past its own try/catch, never touches a shared material, never runs
    /// headless.
    /// </summary>
    internal static class InscriptionGlow
    {
        internal const string ChildName = "Runic_InscriptionGlow";
        internal const string SheathNode = "UpgraderGlow";

        internal static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        internal static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
        internal static readonly int MetalColorId = Shader.PropertyToID("_MetalColor");
        internal static readonly int ColorId = Shader.PropertyToID("_Color");

        internal static bool Headless =>
            SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null ||
            (ZNet.instance != null && ZNet.instance.IsDedicated());

        internal static RuneGlow Dress(GameObject instance, RuneDef rune, bool hand, int quality, float fraction, Color colour)
        {
            if (instance == null || rune == null || Headless) return null;

            RuneGlow existing = instance.GetComponent<RuneGlow>();
            if (existing != null) existing.Undress();
            if (!hand && !InscriptionsFeature.ItemGlowOn) return null;   // nothing to dress: a sheathed item has no trail

            RuneGlow g = instance.AddComponent<RuneGlow>();
            g.Tint = colour;
            g.Hand = hand;
            g.Quality = quality;
            try
            {
                g.Build();
                g.SetCharge(fraction, colour, 0f, force: true);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Runic: inscription glow on '{instance.name}' failed (visuals only): {ex.Message}");
                g.Undress();
                return null;
            }
            return g;
        }

        internal const string ProxyName = "Runic_RuneBladeMesh";

        /// <summary>RuneBlade measures the item from its largest MeshFilter. Bows and crossbows draw with a
        /// SkinnedMeshRenderer (the limbs bend), so they may have no MeshFilter at all, or only a small one
        /// (bolt, sight). When the largest skinned mesh is bigger, give it a renderer-less MeshFilter twin on
        /// the skinned renderer's own transform: in bind pose the mesh's space IS that transform's space, so
        /// the measured grip/tip are right. No Renderer, so the glow, LOD group and culling never see it; it
        /// dies with the instance.</summary>
        internal static void EnsureMeshProxy(GameObject instance)
        {
            if (instance == null) return;
            SkinnedMeshRenderer bestSkin = null;
            float skin = 0f, filter = 0f;
            foreach (SkinnedMeshRenderer smr in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.sharedMesh == null) continue;
                float s = smr.sharedMesh.bounds.size.magnitude;
                if (s > skin) { skin = s; bestSkin = smr; }
            }
            if (bestSkin == null) return;
            foreach (MeshFilter mf in instance.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.sharedMesh == null || mf.GetComponentInParent<ParticleSystem>() != null) continue;
                if (mf.name == ProxyName) return;   // already done
                filter = Mathf.Max(filter, mf.sharedMesh.bounds.size.magnitude);
            }
            if (filter >= skin) return;

            var go = new GameObject(ProxyName);
            go.layer = bestSkin.gameObject.layer;
            go.transform.SetParent(bestSkin.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = bestSkin.sharedMesh;
        }

        internal static bool IsOurs(Transform t, Transform stopAt)
        {
            for (Transform p = t; p != null && p != stopAt; p = p.parent)
                if (p.name == ChildName) return true;
            return false;
        }
    }

    /// <summary>Lives on the item instance; remembers everything it changed so it can be undone. Vanilla
    /// destroys the instance on every equip change; our material clones are not collected with it, so
    /// OnDestroy sweeps them.</summary>
    internal sealed class RuneGlow : MonoBehaviour
    {
        internal Color Tint;
        internal bool Hand;
        internal int Quality;
        /// <summary>True when this dress lit the item's own surface (built with Item Glow on).</summary>
        internal bool Surface;

        private readonly List<Renderer> _renderers = new List<Renderer>();
        private readonly List<Material[]> _originals = new List<Material[]>();
        private readonly List<Material> _clones = new List<Material>();
        private readonly List<float> _cloneGain = new List<float>();
        // Clones with no _EmissionColor are tinted through _Color instead (YR WeaponDress.ApplyTint, :259): the
        // original colour, so the lerp re-applies from it on every charge step, and whether that path is used.
        private readonly List<Color> _cloneBase = new List<Color>();
        private readonly List<bool> _cloneByColor = new List<bool>();
        private readonly List<MeleeWeaponTrail> _trails = new List<MeleeWeaponTrail>();
        private readonly List<Color[]> _trailColours = new List<Color[]>();

        private GameObject _root;
        private Light _light;
        private ParticleIntensityScaler _scaler;
        private Gradient _scalerGradient;
        private float _kLevel = -1f, _kGain = -1f, _kShare = -1f, _kFlare = -1f;
        private int _kRgb = -1;
        private bool _undressed;

        internal void Build()
        {
            _root = new GameObject(InscriptionGlow.ChildName);
            _root.transform.SetParent(transform, false);

            Color tint = Tint;
            // The item's own surface is touched only with Item Glow on (0.2.2). Off, the lists below stay empty and
            // SetCharge has nothing to drive.
            Surface = InscriptionsFeature.ItemGlowOn;
            if (Surface)
            {
                CloneMaterials(tint);
                Sheath(tint);
                if (Hand) AddLight(tint);
            }
            if (Hand) TintTrails(tint);
        }

        /// <summary>0..1 Runic Charge. Base glow is always on; it brightens (and washes a little toward white) as the charge
        /// fills, and flashes on a burst (<paramref name="flare"/> 0..1, decaying, driven by the dress state). The colour is
        /// the wearer's. Only re-applied when the level, colour or flare actually moves.</summary>
        internal void SetCharge(float fraction, Color colour, float flare, bool force = false)
        {
            float gain = Mathf.Max(0f, InscriptionsFeature.GlowIntensity != null ? InscriptionsFeature.GlowIntensity.Value : 1f);
            float level = Mathf.Round(Mathf.Clamp01(fraction) * 20f) / 20f;   // 5% steps: no per-frame churn
            flare = Mathf.Round(Mathf.Clamp01(flare) * 10f) / 10f;
            // With rune particles on a hand item, the glow steps back to a supporting role.
            float share = Hand && InscriptionsFeature.RuneParticlesOn ? 0.55f : 1f;
            Color32 c32 = colour;
            int rgb = c32.r | (c32.g << 8) | (c32.b << 16);
            if (!force && Mathf.Approximately(level, _kLevel) && Mathf.Approximately(gain, _kGain) && Mathf.Approximately(share, _kShare)
                && Mathf.Approximately(flare, _kFlare) && rgb == _kRgb) return;
            _kLevel = level; _kGain = gain; _kShare = share; _kFlare = flare; _kRgb = rgb;
            if (!ColourEquals(colour, Tint)) { Tint = colour; Recolour(colour); }

            float eff = Mathf.Max(level, flare);
            Color tint = Color.Lerp(colour, Color.white, 0.35f * eff);
            float bright = (0.25f + 0.75f * eff) * gain * (Hand ? share : 0.5f) * (1f + 1.2f * flare);

            for (int i = 0; i < _clones.Count; i++)
            {
                Material m = _clones[i];
                if (m == null) continue;
                if (_cloneByColor[i])
                {
                    // YR's 0.35 lerp toward the tint at full charge, less while it fills; alpha kept (the cutout
                    // discard reads _Color.a unconditionally).
                    Color c = _cloneBase[i];
                    float t = 0.35f * Mathf.Clamp01(gain) * Mathf.Lerp(0.5f, 1f, level);
                    Color mixed = Color.Lerp(c, tint, t);
                    m.SetColor(InscriptionGlow.ColorId, new Color(mixed.r, mixed.g, mixed.b, c.a));
                }
                else if (m.HasProperty(InscriptionGlow.EmissionColorId))
                    m.SetColor(InscriptionGlow.EmissionColorId, tint * (_cloneGain[i] * bright));
            }

            if (_scaler != null)
            {
                var g = new Gradient();
                g.SetKeys(
                    new[] { new GradientColorKey(tint, 0f), new GradientColorKey(tint, 1f) },
                    new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
                _scaler.intensityColorGradient = g;
                _scaler.intensity = Mathf.Lerp(0.15f, 1.3f, eff) * gain * (Hand ? share : 0.5f);
                _scaler.ApplyIntensity();
            }

            if (_light != null)
            {
                _light.color = tint;
                _light.intensity = Mathf.Lerp(0.2f, 1.4f, eff) * gain * share * (1f + flare);
            }
        }

        private static bool ColourEquals(Color a, Color b)
        {
            Color32 x = a, y = b;
            return x.r == y.r && x.g == y.g && x.b == y.b;
        }

        /// <summary>The wearer picked another colour: the parts set once at Build follow (metal tint, swing trail).</summary>
        private void Recolour(Color tint)
        {
            for (int i = 0; i < _clones.Count; i++)
            {
                Material m = _clones[i];
                if (m == null || _cloneByColor[i] || !m.HasProperty(InscriptionGlow.MetalColorId)) continue;
                string shader = m.shader != null ? m.shader.name ?? "" : "";
                if (shader.StartsWith("Custom/Creature", StringComparison.Ordinal))
                    m.SetColor(InscriptionGlow.MetalColorId, Color.Lerp(Color.white, tint, 0.45f));
            }
            for (int i = 0; i < _trails.Count; i++)
                if (_trails[i] != null)
                    _trails[i]._colors = new[] { tint, new Color(tint.r, tint.g, tint.b, 0.5f), new Color(tint.r, tint.g, tint.b, 0f) };
        }

        // ---- layer 1: own material clones (YR WeaponDress.Tint / ApplyTint) ----------------------------

        // Custom/Creature (vanilla weapons): emission is unconditional (no _EMISSION keyword), _MetalColor
        // tints only metal-masked texels, and a null _EmissionMap means white - so an unmasked emission must
        // stay dim. Standard: our own clone may enable the keyword. A material with no _EmissionColor at all
        // falls back to a _Color lerp toward the tint (YR WeaponDress.ApplyTint, WeaponDress.cs:259), keeping
        // _Color.a. Never _Cutoff/_SnowCover, never a MaterialPropertyBlock (MaterialMan's snow pass overwrites it).
        private void CloneMaterials(Color tint)
        {
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
                if (InscriptionGlow.IsOurs(r.transform, transform)) continue;
                Material[] shared = r.sharedMaterials;
                if (shared == null || shared.Length == 0) continue;

                var clones = new Material[shared.Length];
                bool any = false;
                for (int i = 0; i < shared.Length; i++)
                {
                    Material m = shared[i];
                    bool emissive = m != null && m.HasProperty(InscriptionGlow.EmissionColorId);
                    if (m == null || m.shader == null || m.shader.name == "Hidden/InternalErrorShader"
                        || (!emissive && !m.HasProperty(InscriptionGlow.ColorId)))
                    {
                        clones[i] = m;
                        continue;
                    }
                    var c = new Material(m) { name = m.name + "_RunicInscr" };
                    if (!emissive)
                    {
                        clones[i] = c;
                        _clones.Add(c);
                        _cloneGain.Add(0f);
                        _cloneBase.Add(c.GetColor(InscriptionGlow.ColorId));
                        _cloneByColor.Add(true);
                        any = true;
                        continue;
                    }
                    bool masked = c.HasProperty(InscriptionGlow.EmissionMapId) && c.GetTexture(InscriptionGlow.EmissionMapId) != null;
                    string shader = c.shader.name ?? "";
                    if (shader.StartsWith("Custom/Creature", StringComparison.Ordinal))
                    {
                        if (c.HasProperty(InscriptionGlow.MetalColorId))
                            c.SetColor(InscriptionGlow.MetalColorId, Color.Lerp(Color.white, tint, 0.45f));
                    }
                    else
                    {
                        c.EnableKeyword("_EMISSION");
                        c.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    }
                    clones[i] = c;
                    _clones.Add(c);
                    _cloneGain.Add(masked ? 1.8f : 0.3f);
                    _cloneBase.Add(Color.white);
                    _cloneByColor.Add(false);
                    any = true;
                }
                if (!any) continue;
                _renderers.Add(r);
                _originals.Add(shared);
                r.sharedMaterials = clones;
            }
        }

        // ---- layer 2: vanilla's mesh-conforming UpgraderGlow, recoloured (YR WeaponDress.Sheath) --------

        private void Sheath(Color tint)
        {
            Transform node = transform.Find(InscriptionGlow.SheathNode);
            ParticleIntensityScaler scaler = node != null ? node.GetComponent<ParticleIntensityScaler>() : null;
            if (scaler == null) return;
            _scaler = scaler;
            _scalerGradient = scaler.intensityColorGradient;
            foreach (ParticleSystem ps in node.GetComponentsInChildren<ParticleSystem>(true))
                if (ps != null && !ps.isPlaying) ps.Play();
        }

        // ---- layer 3: a point light at the item's centre (hand only) ------------------------------------

        private void AddLight(Color tint)
        {
            // The sheath brings its own light on most vanilla weapons.
            if (_scaler != null && _scaler.GetComponentInChildren<Light>(true) != null) return;

            var go = new GameObject("Runic_InscrLight");
            go.transform.SetParent(_root.transform, false);
            go.transform.localPosition = LocalCentre();

            _light = go.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.color = tint;
            _light.range = 2.5f;
            _light.intensity = 0.5f;
            _light.shadows = LightShadows.None;

            // Respect vanilla's point-light budget; LightLod's Awake snapshots range, so add it after.
            LightLod lod = go.AddComponent<LightLod>();
            lod.m_lightLod = true;
            lod.m_lightDistance = 25f;
            lod.m_shadowLod = false;
        }

        private Vector3 LocalCentre()
        {
            bool any = false;
            Bounds b = default;
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r is ParticleSystemRenderer || InscriptionGlow.IsOurs(r.transform, transform)) continue;
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return any ? transform.InverseTransformPoint(b.center) : new Vector3(0f, 0f, 0.4f);
        }

        // ---- layer 4: swing trail vertex colours, per instance (never the shared trail material) --------

        private void TintTrails(Color tint)
        {
            foreach (MeleeWeaponTrail trail in GetComponentsInChildren<MeleeWeaponTrail>(true))
            {
                if (trail == null) continue;
                _trails.Add(trail);
                _trailColours.Add(trail._colors);
                trail._colors = new[] { tint, new Color(tint.r, tint.g, tint.b, 0.5f), new Color(tint.r, tint.g, tint.b, 0f) };
            }
        }

        // ---- undo ---------------------------------------------------------------------------------------

        internal void Undress()
        {
            if (_undressed) return;
            _undressed = true;
            try
            {
                for (int i = 0; i < _renderers.Count; i++)
                    if (_renderers[i] != null) _renderers[i].sharedMaterials = _originals[i];
                foreach (Material m in _clones) if (m != null) Destroy(m);
                _renderers.Clear(); _originals.Clear(); _clones.Clear(); _cloneGain.Clear();
                _cloneBase.Clear(); _cloneByColor.Clear();

                for (int i = 0; i < _trails.Count; i++)
                    if (_trails[i] != null) _trails[i]._colors = _trailColours[i];
                _trails.Clear(); _trailColours.Clear();

                if (_scaler != null)
                {
                    // Back to what SetQuality(quality) leaves: off up to maxQuality, vanilla's ramp above it.
                    if (_scalerGradient != null) _scaler.intensityColorGradient = _scalerGradient;
                    _scaler.intensity = Quality > _scaler.maxQuality
                        ? 1f + (Quality - _scaler.maxQuality) * _scaler.itemDropLevelMultiplier
                        : 0f;
                    _scaler.ApplyIntensity();
                    _scaler = null;
                }
                if (_root != null) Destroy(_root);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Runic: inscription glow undo on '{name}' failed (visuals only): {ex.Message}");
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
}
