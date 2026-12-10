using System.Collections.Generic;
using UnityEngine;

namespace Wub_Runic.Core.Vfx
{
    /// <summary>
    /// Shared particle setup: the rune atlas as a 5×5 texture sheet, one glyph frozen per particle.
    /// All builders return null on a headless server or when no rune material can be built.
    /// </summary>
    internal static class RunePs
    {
        internal static ParticleSystem Create(Transform parent, string name, Color color, out ParticleSystemRenderer renderer)
        {
            renderer = null;
            if (RuneVisuals.Headless) return null;
            Material mat = RuneMaterials.Get(color);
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
            // The material already carries the tint; a particle shader multiplies texture × tint × vertex colour,
            // so passing the colour again would square it (AvalorBladeRunes note). White = colour applied once.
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

            renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.material = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        /// <summary>Every particle shows this one rune (frame = its atlas cell).</summary>
        internal static void FixGlyph(ParticleSystem ps, string runeId)
        {
            int i = RuneGlyphs.IndexOf(runeId);
            if (ps == null || i < 0) return;
            var sheet = ps.textureSheetAnimation;
            // startFrame is in frames (MistsofAvalor's shipped blade uses 0..16 over a 4×4 sheet), so a constant i
            // is that cell.
            sheet.startFrame = new ParticleSystem.MinMaxCurve(i);
        }

        /// <summary>Quick fade-in, long fade-out.</summary>
        internal static void FadeInOut(ParticleSystem ps, float peakAt = 0.12f)
        {
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, peakAt), new GradientAlphaKey(0.55f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(g);
        }
    }

    /// <summary>
    /// Runes moving on an inscribed item, one motion style per rune (<see cref="RuneVisuals.StyleOf"/>).
    /// Added to a LIVE item instance (the VisEquipment attach object in a hand) by Inscriptions on every peer,
    /// so every player sees every inscribed weapon. Blade geometry is measured, not assumed (AvalorBladeRunes):
    /// in this transform's space the hand is the origin, so the end of the longest mesh axis further from the
    /// origin is the tip. Charge (0..1) makes it busier and brighter.
    /// 0.3.1: a PAIRED weapon (dual axes, fists, Skoll and Hati) is the exception: one skinned model on the character's root,
    /// so its origin is the feet. It gets one emitter on each hand bone instead (<see cref="RunePair"/>).
    /// </summary>
    public sealed class RuneBlade : MonoBehaviour
    {
        private string _rune;
        private float _charge = -1f;
        // One emitter for a held item, two (left and right hand bone) for a paired weapon. They share one style, so one set
        // of base rates serves both.
        private readonly List<ParticleSystem> _emitters = new List<ParticleSystem>(2);
        private BladeStyle _style;
        private float _baseRate, _baseDistanceRate;
        private short _baseBurst;

        /// <summary>Put (or update) the rune effect on a live item model. Safe to call every frame.</summary>
        public static void Apply(GameObject itemInstance, string runeId, float charge01)
        {
            if (itemInstance == null || RuneVisuals.Headless || RuneCatalog.Get(runeId) == null) return;
            // Not `??`: Unity overloads ==, so a destroyed component is not CLR-null (Runic.md §7).
            RuneBlade rb = itemInstance.GetComponent<RuneBlade>();
            if (rb == null) rb = itemInstance.AddComponent<RuneBlade>();
            rb.Set(runeId, charge01);
        }

        public static void Remove(GameObject itemInstance)
        {
            RuneBlade rb = itemInstance != null ? itemInstance.GetComponent<RuneBlade>() : null;
            if (rb != null) Destroy(rb);
        }

        private void Set(string runeId, float charge01)
        {
            if (_rune != runeId)
            {
                _rune = runeId;
                Rebuild();
                _charge = -1f;
            }
            charge01 = Mathf.Clamp01(charge01);
            if (Mathf.Abs(charge01 - _charge) > 0.01f) ApplyCharge(charge01);
        }

        /// <summary>The wearer's colour on every emitter. A pair's emitters hang on the hand bones, outside the item
        /// instance, so a caller cannot find them by searching the instance.</summary>
        public static void SetMaterial(GameObject itemInstance, Material material)
        {
            RuneBlade rb = itemInstance != null ? itemInstance.GetComponent<RuneBlade>() : null;
            if (rb == null || material == null) return;
            foreach (ParticleSystem ps in rb._emitters)
                if (ps != null) ps.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;
        }

        // A pair's emitters are not children of the instance: they must be taken off the body with it.
        private void OnDestroy() => Clear();

        private void Clear()
        {
            foreach (ParticleSystem ps in _emitters)
                if (ps != null) Destroy(ps.gameObject);
            _emitters.Clear();
        }

        private void Rebuild()
        {
            Clear();
            if (RunePair.IsPair(gameObject))
            {
                // Never fall through to the measurement below: for this model it lands at the feet.
                foreach (RunePair.Blade side in RunePair.BladesOf(gameObject))
                    AddEmitter(side.Bone, side.Base * RunePair.BoneUnit, side.Tip * RunePair.BoneUnit, side.Width, (side.Tip - side.Base).magnitude, RunePair.BoneUnit);
                return;
            }

            MeshFilter blade = LargestMesh();
            if (blade == null) return;

            Matrix4x4 m = transform.worldToLocalMatrix * blade.transform.localToWorldMatrix;
            Bounds bb = blade.sharedMesh.bounds;
            int longAxis = LongestAxis(bb.size);
            Vector3 centre = m.MultiplyPoint3x4(bb.center);
            Vector3 half = m.MultiplyVector(Axis(longAxis) * bb.extents[longAxis]);
            Vector3 a = centre + half, b = centre - half;
            bool aIsGrip = a.sqrMagnitude <= b.sqrMagnitude;
            Vector3 grip = aIsGrip ? a : b, tip = aIsGrip ? b : a;
            Vector3 span = tip - grip;
            if (span.sqrMagnitude < 1e-8f) return;
            int wideAxis = SecondAxis(bb.size, longAxis);
            float width = Mathf.Max(0.02f, m.MultiplyVector(Axis(wideAxis) * bb.size[wideAxis]).magnitude);

            // Prefer the weapon's own authored cutting edge: the MeleeWeaponTrail's _base/_tip (ported from YR
            // Runecrafting/WeaponDress.cs:168-180; fields reached through the publicizer). It marks exactly the steel,
            // so multi-mesh weapons whose largest mesh is the haft still drip from the blade, and no "blade starts at
            // 32%" guess is needed. Shields, bows and trail-less items keep the largest-mesh measurement.
            float bladeStart = 0.32f;
            MeleeWeaponTrail trail = GetComponentInChildren<MeleeWeaponTrail>(true);
            if (trail != null && trail._base != null && trail._tip != null)
            {
                Vector3 g = transform.InverseTransformPoint(trail._base.position);
                Vector3 tp = transform.InverseTransformPoint(trail._tip.position);
                if ((tp - g).sqrMagnitude > 0.01f)
                {
                    grip = g;
                    tip = tp;
                    span = tip - grip;
                    bladeStart = 0f;
                }
            }

            // Without a trail, runes come off the outer part only, not the grip and fist (Avalor).
            Vector3 from = grip + span * bladeStart;
            AddEmitter(transform, from, tip, width, span.magnitude * (1f - bladeStart), 1f);
        }

        /// <summary>One emitter along the blade from <paramref name="from"/> to <paramref name="to"/>, both in
        /// <paramref name="parent"/>'s space. <paramref name="width"/> and <paramref name="length"/> are in the emitter's own
        /// units; <paramref name="scale"/> turns those into the parent's.</summary>
        private void AddEmitter(Transform parent, Vector3 from, Vector3 to, float width, float length, float scale)
        {
            ParticleSystem ps = RunePs.Create(parent, "Runic_RuneBlade", RuneVisuals.Primary(_rune), out _);
            if (ps == null) return;
            _emitters.Add(ps);

            Transform t = ps.transform;
            t.localPosition = (from + to) * 0.5f;
            t.localRotation = Quaternion.FromToRotation(Vector3.up, (to - from).normalized);   // local +Y = along the blade
            t.localScale = Vector3.one * scale;

            _style = RuneVisuals.StyleOf(_rune);
            float rune = Mathf.Clamp(width * 0.55f, 0.03f, 0.14f);
            ConfigureStyle(ps, _style, rune, width, length);
            RunePs.FadeInOut(ps, _style == BladeStyle.Crackle ? 0.05f : 0.12f);

            var em = ps.emission;
            _baseRate = em.rateOverTimeMultiplier;
            _baseDistanceRate = em.rateOverDistanceMultiplier;
            _baseBurst = em.burstCount > 0 ? (short)em.GetBurst(0).maxCount : (short)0;
            ps.Play();
        }

        private static void ConfigureStyle(ParticleSystem ps, BladeStyle style, float rune, float width, float length)
        {
            var main = ps.main;
            var em = ps.emission;
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(width * 0.55f, length, width * 0.55f);
            main.loop = true;
            main.maxParticles = 90;
            main.startSize = new ParticleSystem.MinMaxCurve(rune * 0.6f, rune * 1.4f);

            switch (style)
            {
                case BladeStyle.Drip:
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.9f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.12f);
                    main.gravityModifier = 0.35f;
                    em.rateOverTime = 9f;
                    em.rateOverDistance = 7f;
                    break;

                case BladeStyle.Rise:
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(1.0f, 2.2f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.15f);
                    main.gravityModifier = -0.12f;
                    em.rateOverTime = 8f;
                    em.rateOverDistance = 4f;
                    var riseNoise = ps.noise;
                    riseNoise.enabled = true;
                    riseNoise.strength = 0.15f;
                    riseNoise.frequency = 0.8f;
                    break;

                case BladeStyle.Swirl:
                    // Local space so the swirl stays wrapped round the steel through a swing.
                    main.simulationSpace = ParticleSystemSimulationSpace.Local;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.0f);
                    main.startSpeed = 0f;
                    main.gravityModifier = 0f;
                    sh.scale = new Vector3(width * 1.6f, length, width * 1.6f);
                    em.rateOverTime = 12f;
                    var vol = ps.velocityOverLifetime;
                    vol.enabled = true;
                    vol.space = ParticleSystemSimulationSpace.Local;
                    vol.orbitalY = new ParticleSystem.MinMaxCurve(2.5f, 4.0f);   // round the blade's long axis
                    vol.y = new ParticleSystem.MinMaxCurve(-0.04f, 0.04f);
                    vol.radial = new ParticleSystem.MinMaxCurve(0.02f);
                    break;

                case BladeStyle.FlyOff:
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.8f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2.8f);
                    main.gravityModifier = 0f;
                    sh.randomDirectionAmount = 1f;
                    em.rateOverTime = 4f;
                    em.rateOverDistance = 16f;   // a swing flings them off
                    var inherit = ps.inheritVelocity;
                    inherit.enabled = true;
                    inherit.mode = ParticleSystemInheritVelocityMode.Initial;
                    inherit.curve = new ParticleSystem.MinMaxCurve(0.5f);
                    var drag = ps.limitVelocityOverLifetime;
                    drag.enabled = true;
                    drag.drag = new ParticleSystem.MinMaxCurve(2.5f);
                    break;

                case BladeStyle.Crackle:
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.08f, 0.25f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.9f);
                    main.gravityModifier = 0f;
                    sh.randomDirectionAmount = 1f;
                    em.rateOverTime = 2f;
                    em.SetBursts(new[] { new ParticleSystem.Burst(0f, 3, 8, -1, 0.35f) { probability = 0.8f } });
                    var crackleNoise = ps.noise;
                    crackleNoise.enabled = true;
                    crackleNoise.strength = 1.2f;
                    crackleNoise.frequency = 6f;
                    crackleNoise.scrollSpeed = 3f;
                    break;

                case BladeStyle.Pulse:
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 0.9f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
                    main.gravityModifier = 0f;
                    sh.randomDirectionAmount = 1f;
                    em.rateOverTime = 1.5f;
                    em.SetBursts(new[] { new ParticleSystem.Burst(0f, 8, 12, -1, 1.25f) });
                    var size = ps.sizeOverLifetime;
                    size.enabled = true;
                    size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.5f));
                    break;
            }
        }

        private void ApplyCharge(float c)
        {
            _charge = c;
            float mult = 0.6f + 1.4f * c;   // a full charge sheds a lot more
            foreach (ParticleSystem ps in _emitters)
            {
                if (ps == null) continue;
                var em = ps.emission;
                em.rateOverTimeMultiplier = _baseRate * mult;
                em.rateOverDistanceMultiplier = _baseDistanceRate * mult;
                if (em.burstCount > 0 && _baseBurst > 0)
                {
                    ParticleSystem.Burst b = em.GetBurst(0);
                    b.maxCount = (short)Mathf.Max(1, Mathf.RoundToInt(_baseBurst * mult));
                    em.SetBurst(0, b);
                }
                var main = ps.main;
                main.startColor = new Color(1f, 1f, 1f, 0.55f + 0.45f * c);
            }
        }

        private MeshFilter LargestMesh()
        {
            MeshFilter best = null;
            float bestSize = 0f;
            foreach (MeshFilter mf in GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.GetComponentInParent<ParticleSystem>() != null) continue;
                float s = mf.sharedMesh.bounds.size.magnitude;
                if (s > bestSize) { bestSize = s; best = mf; }
            }
            return best;
        }

        private static int LongestAxis(Vector3 s) => (s.x >= s.y && s.x >= s.z) ? 0 : (s.y >= s.z ? 1 : 2);

        private static int SecondAxis(Vector3 s, int main)
        {
            int a = (main + 1) % 3, b = (main + 2) % 3;
            return s[a] >= s[b] ? a : b;
        }

        private static Vector3 Axis(int i) => i == 0 ? Vector3.right : (i == 1 ? Vector3.up : Vector3.forward);
    }

    /// <summary>
    /// A rune trail on a projectile. Add it to a PROJECTILE PREFAB CLONE at registration: serialized public fields
    /// are copied by Instantiate, so every peer's instance builds its own trail in Start (no network traffic).
    /// </summary>
    public sealed class RuneTrail : MonoBehaviour
    {
        public string RuneId = "";
        public float Size = 0.16f;
        public float PerMetre = 10f;

        private void Start()
        {
            RuneDef rune = RuneCatalog.Get(RuneId);
            if (rune == null) { enabled = false; return; }
            ParticleSystem ps = RunePs.Create(transform, "Runic_RuneTrail", RuneVisuals.Primary(rune.Aett), out _);
            if (ps == null) { enabled = false; return; }
            var main = ps.main;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.3f);
            main.startSize = new ParticleSystem.MinMaxCurve(Size * 0.6f, Size * 1.3f);
            main.maxParticles = 120;
            var em = ps.emission;
            em.rateOverTime = 6f;
            em.rateOverDistance = PerMetre;
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = Size * 0.5f;
            RunePs.FadeInOut(ps, 0.08f);
            ps.Play();
        }
    }
}
