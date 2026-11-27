using UnityEngine;
using Wub_Runic.Core.Authority;

namespace Wub_Runic.Core.Vfx
{
    public enum RuneFxKind
    {
        /// <summary>Spray of runes outward from a point (impacts, cast hands).</summary>
        Burst = 0,
        /// <summary>A ring of runes rising off the ground (area spells, nova).</summary>
        Ring = 1,
        /// <summary>Runes rising round a character for a duration (buffs). Follows the character.</summary>
        Aura = 2,
        /// <summary>The spell's own rune, large, flashing in place (cast signature).</summary>
        Glyph = 3
    }

    /// <summary>
    /// Rune effects every player sees. <see cref="Play"/> sends a server-relayed broadcast
    /// (<see cref="RunicRpc.Broadcast"/>: client -> server -> every other player, on each connection's own ZRpc, never a
    /// routed RPC that a mod-enforcement whitelist could kick for), and each machine with a GPU builds the particles
    /// itself, the caster's own one frame later. Nothing networked is spawned, so nothing can leak ZDOs. Colour comes
    /// from the rune's aett. Spells call this at cast and impact; it is purely cosmetic and never throws into gameplay
    /// code. Wire values are clamped on receipt; the server relays only well-formed effects of known runes.
    /// </summary>
    public static class RuneFx
    {
        private const string Rpc = "Runic_RuneFx";
        private static bool _registered;

        /// <summary>Broadcast an effect. follow: character to attach Aura to (ignored for other kinds).</summary>
        public static void Play(RuneFxKind kind, Vector3 position, string runeId, float scale = 1f,
                                Character follow = null, float duration = 4f)
        {
            try
            {
                if (RuneCatalog.Get(runeId) == null) return;
                ZDOID followId = follow != null && follow.m_nview != null && follow.m_nview.IsValid()
                    ? follow.m_nview.GetZDO().m_uid : ZDOID.None;

                EnsureRegistered();
                var pkg = new ZPackage();
                pkg.Write((int)kind);
                pkg.Write(position);
                pkg.Write(runeId);
                pkg.Write(scale);
                pkg.Write(followId);
                pkg.Write(duration);
                if (!RunicRpc.Broadcast(Rpc, pkg))
                    Render(kind, position, runeId, Mathf.Clamp(scale, 0.1f, 6f), followId, Mathf.Clamp(duration, 0.2f, 30f));
            }
            catch (System.Exception ex)
            {
                Plugin.Log.LogWarning("Runic: rune effect failed (cosmetic only): " + ex.Message);
            }
        }

        /// <summary>Registers the broadcast with <see cref="RunicRpc"/> (once; AuthorityFeature.Init calls it before
        /// any connection exists, and RunicRpc adds it to every connection as it opens).</summary>
        public static void EnsureRegistered()
        {
            if (_registered) return;
            _registered = true;
            RunicRpc.RegisterBroadcast(Rpc, OnBroadcast, ServerAccepts);
        }

        private struct Wire
        {
            public RuneFxKind Kind;
            public Vector3 Position;
            public string RuneId;
            public float Scale;
            public ZDOID Follow;
            public float Duration;
        }

        /// <summary>Reads one effect and clamps what a peer can ask us to draw: these values come off the wire.
        /// False for a malformed or meaningless effect.</summary>
        private static bool TryRead(ZPackage pkg, out Wire w)
        {
            w = new Wire
            {
                Kind = (RuneFxKind)pkg.ReadInt(),
                Position = pkg.ReadVector3(),
                RuneId = pkg.ReadString(),
                Scale = pkg.ReadSingle(),
                Follow = pkg.ReadZDOID(),
                Duration = pkg.ReadSingle(),
            };
            if (w.Kind < RuneFxKind.Burst || w.Kind > RuneFxKind.Glyph) return false;
            if (!Finite(w.Position.x) || !Finite(w.Position.y) || !Finite(w.Position.z)) return false;
            if (RuneCatalog.Get(w.RuneId) == null) return false;
            w.Scale = Finite(w.Scale) ? Mathf.Clamp(w.Scale, 0.1f, 6f) : 1f;
            w.Duration = Finite(w.Duration) ? Mathf.Clamp(w.Duration, 0.2f, 30f) : 4f;
            return true;
        }

        private static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        /// <summary>Server: relay only effects every client could draw.</summary>
        private static bool ServerAccepts(RunicSender who, ZPackage pkg) => TryRead(pkg, out _);

        private static void OnBroadcast(ZPackage pkg)
        {
            try
            {
                if (!TryRead(pkg, out Wire w)) return;
                Render(w.Kind, w.Position, w.RuneId, w.Scale, w.Follow, w.Duration);
            }
            catch (System.Exception ex)
            {
                Plugin.Log.LogWarning("Runic: rune effect failed (cosmetic only): " + ex.Message);
            }
        }

        private static void Render(RuneFxKind kind, Vector3 pos, string runeId, float scale, ZDOID follow, float duration)
        {
            if (RuneVisuals.Headless || RuneCatalog.Get(runeId) == null) return;
            if (Player.m_localPlayer != null && Vector3.Distance(Player.m_localPlayer.transform.position, pos) > 120f) return;

            Color color = RuneVisuals.Primary(runeId);
            switch (kind)
            {
                case RuneFxKind.Burst: Burst(pos, color, scale); break;
                case RuneFxKind.Ring: Ring(pos, color, scale); break;
                case RuneFxKind.Glyph: Glyph(pos, color, runeId, scale); break;
                case RuneFxKind.Aura:
                    Transform target = null;
                    if (!follow.IsNone() && ZNetScene.instance != null)
                    {
                        GameObject go = ZNetScene.instance.FindInstance(follow);
                        if (go != null) target = go.transform;
                    }
                    Aura(target, pos, color, scale, duration);
                    break;
            }
        }

        private static ParticleSystem OneShot(Vector3 pos, Color color, string name, float life)
        {
            ParticleSystem ps = RunePs.Create(null, name, color, out _);
            if (ps == null) return null;
            ps.transform.position = pos;
            var main = ps.main;
            main.loop = false;
            main.duration = 0.1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.stopAction = ParticleSystemStopAction.Destroy;
            Object.Destroy(ps.gameObject, life + 1f);   // belt and braces if stopAction never fires
            return ps;
        }

        private static void Burst(Vector3 pos, Color color, float scale)
        {
            ParticleSystem ps = OneShot(pos, color, "Runic_FxBurst", 1.2f);
            if (ps == null) return;
            var main = ps.main;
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
            RunePs.FadeInOut(ps, 0.06f);
            ps.Play();
        }

        private static void Ring(Vector3 pos, Color color, float radius)
        {
            ParticleSystem ps = OneShot(pos + Vector3.up * 0.15f, color, "Runic_FxRing", 1.6f);
            if (ps == null) return;
            ps.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // circle lies flat on the ground
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.2f, 0.4f);
            main.gravityModifier = -0.35f;
            var em = ps.emission;
            em.rateOverTime = 0f;
            short n = (short)Mathf.Clamp(10f * radius, 12f, 90f);
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, n) });
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Circle;
            sh.radius = radius;
            sh.radiusThickness = 0.05f;   // on the edge, not filled
            RunePs.FadeInOut(ps, 0.1f);
            ps.Play();
        }

        private static void Glyph(Vector3 pos, Color color, string runeId, float scale)
        {
            ParticleSystem ps = OneShot(pos, color, "Runic_FxGlyph", 1f);
            if (ps == null) return;
            RunePs.FixGlyph(ps, runeId);
            var main = ps.main;
            main.startRotation = 0f;   // upright, readable
            main.startLifetime = 0.9f;
            main.startSpeed = 0f;
            main.startSize = 0.9f * scale;
            main.gravityModifier = -0.05f;
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.7f, 1f, 1.25f));
            RunePs.FadeInOut(ps, 0.15f);
            ps.Play();
        }

        private static void Aura(Transform target, Vector3 pos, Color color, float scale, float duration)
        {
            ParticleSystem ps = RunePs.Create(target, "Runic_FxAura", color, out _);
            if (ps == null) return;
            if (target == null) ps.transform.position = pos;
            ps.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var main = ps.main;
            main.loop = true;
            main.duration = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;   // they trail as the character moves
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f * scale, 0.24f * scale);
            main.gravityModifier = -0.3f;
            main.maxParticles = 80;
            var em = ps.emission;
            em.rateOverTime = 12f * scale;
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Circle;
            sh.radius = 0.55f * scale;
            sh.radiusThickness = 0.2f;
            RunePs.FadeInOut(ps, 0.12f);
            ps.Play();

            var stopper = ps.gameObject.AddComponent<RuneFxStopper>();
            stopper.StopAfter = duration;
        }
    }

    /// <summary>Stops a looping effect after a time, then lets its particles finish and destroys it.</summary>
    internal sealed class RuneFxStopper : MonoBehaviour
    {
        public float StopAfter = 4f;
        private float _t;
        private bool _stopped;

        private void Update()
        {
            _t += Time.deltaTime;
            if (!_stopped && _t >= StopAfter)
            {
                _stopped = true;
                ParticleSystem ps = GetComponent<ParticleSystem>();
                if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                Destroy(gameObject, 2.5f);
            }
        }
    }
}
