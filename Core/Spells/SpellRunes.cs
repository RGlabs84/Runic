using UnityEngine;
using Wub_Runic.Core.Vfx;

namespace Wub_Runic.Core.Spells
{
    /// <summary>
    /// The rune layer every spell draws on top of vanilla effects, one set of placements for all three aetts (the kits
    /// had three CastGlyph positions and three ProcBurst copies). Thin wrappers over Core.Vfx.RuneFx.Play, which
    /// broadcasts to every peer, spawns nothing networked, clamps scale to 6 and duration to 30 s on receipt, and never
    /// throws into gameplay. Colour comes from the rune's aett. The rune material is additive: keep scales modest.
    /// </summary>
    public static class SpellRunes
    {
        /// <summary>Scale of an inscription proc's rune burst (all three kits used 0.6).</summary>
        public const float ProcScale = 0.6f;

        /// <summary>The spell's own rune flashing in front of the caster's face: the cast signature.
        /// <paramref name="facing"/> defaults to the caster's forward.</summary>
        public static void CastGlyph(Character caster, string runeId, float scale = 1f, Vector3 facing = default(Vector3))
        {
            if (caster == null) return;
            facing.y = 0f;
            if (facing.sqrMagnitude < 0.01f) facing = caster.transform.forward;
            facing.y = 0f;
            facing = facing.sqrMagnitude > 0.0001f ? facing.normalized : Vector3.forward;
            RuneFx.Play(RuneFxKind.Glyph, caster.GetCenterPoint() + facing * 0.6f + Vector3.up * 0.8f, runeId, scale);
        }

        /// <summary>The rune, large, flashing at a point.</summary>
        public static void Glyph(Vector3 pos, string runeId, float scale = 1f)
            => RuneFx.Play(RuneFxKind.Glyph, pos, runeId, scale);

        /// <summary>A spray of runes at a point (impacts).</summary>
        public static void Burst(Vector3 pos, string runeId, float scale = 1f)
            => RuneFx.Play(RuneFxKind.Burst, pos, runeId, scale);

        /// <summary>A ring of runes rising off the ground; radius in metres (drawn at most 6).</summary>
        public static void Ring(Vector3 ground, string runeId, float radius)
            => RuneFx.Play(RuneFxKind.Ring, ground, runeId, Mathf.Clamp(radius, 0.5f, 6f));

        /// <summary>Runes rising round a character for <paramref name="seconds"/> (follows them on every peer).</summary>
        public static void Aura(Character who, string runeId, float seconds, float scale = 1f)
        {
            if (who == null) return;
            RuneFx.Play(RuneFxKind.Aura, who.transform.position, runeId, scale, who, Mathf.Max(0.5f, seconds));
        }

        /// <summary>Aura size for a character: a bit wider round big creatures, never huge (TyrFx.AuraScaleFor).</summary>
        public static float AuraScaleFor(Character who)
            => who == null ? 1f : Mathf.Clamp(who.GetRadius() / 0.5f, 0.8f, 2.2f);

        /// <summary>An inscription proc's small rune burst: on <paramref name="at"/> if given, else the hit point, else the
        /// target, else the owner.</summary>
        public static void Proc(BurstContext ctx, string runeId, Character at = null)
        {
            if (ctx == null) return;
            Vector3 p;
            if (at != null) p = at.GetCenterPoint();
            else if (ctx.Point.sqrMagnitude > 0.01f) p = ctx.Point;
            else if (ctx.Target != null) p = ctx.Target.GetCenterPoint();
            else if (ctx.Owner != null) p = ctx.Owner.GetCenterPoint();
            else return;
            RuneFx.Play(RuneFxKind.Burst, p, runeId, ProcScale);
        }
    }
}
