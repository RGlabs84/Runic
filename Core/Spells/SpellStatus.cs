using UnityEngine;

namespace Wub_Runic.Core.Spells
{
    /// <summary>
    /// The ONE wire encoding for Runic status effects applied by hash (replacing Freyr's "skillLevel = power",
    /// Heimdall's "skillLevel = power, ttl scaled" and Tyr's "itemLevel = tenths, skillLevel = magnitude"):
    ///
    ///   itemLevel  = duration in TENTHS of a second (0 = the effect's own base duration)
    ///   skillLevel = magnitude (1 = the effect's base numbers; 0 = also the base numbers)
    ///
    /// Both travel in SEMan's RPC_AddStatusEffect to the target's owner (SEMan.AddStatusEffect(int, bool, int, float),
    /// 1.0.21), and SEMan calls SetLevel(itemLevel, skillLevel) after Setup on a fresh add and after ResetTime on a
    /// refresh, so the caster's numbers apply on a remote target. They come OFF THE WIRE, so the receiver clamps both
    /// (<see cref="DurationOf"/>, <see cref="MagnitudeOf"/>): a modified client cannot send an endless root.
    ///
    /// Apply by hash ONLY (the instance overload changes the local copy, DESIGN.md §9.5): pattern from
    /// YR Bosses/VariantBehaviour.cs:180-188 (ApplyDebuff: `p.GetSEMan().AddStatusEffect(se.NameHash(), resetTime: true)`).
    ///
    /// Do NOT carry a <see cref="ScaledStats"/> on a projectile's/Aoe's m_statusEffectHash: vanilla fills
    /// HitData.m_skillLevel with the owner's 0..100 skill level and m_itemLevel with the item quality there
    /// (Attack/Projectile/Aoe, 1.0.21). Apply it from the hit instead.
    /// </summary>
    public static class SpellStatus
    {
        /// <summary>Wire ceiling for itemLevel: 36000 tenths = 1 hour (TyrKit.Apply's clamp, Features/AettTyr/TyrKit.cs:93).
        /// The real cap is enforced by the receiver (<see cref="DurationOf"/>).</summary>
        public const int MaxTenths = 36000;

        /// <summary>Applies a status effect by hash with an explicit duration and magnitude.</summary>
        public static void Apply(Character target, int hash, float seconds, float magnitude, bool resetTime = true)
        {
            if (target == null || hash == 0) return;
            SpellKit.ApplyStatus(target, hash, EncodeDuration(seconds), SanitiseMagnitude(magnitude), resetTime);
        }

        /// <summary>Applies a status effect by hash with its BASE duration (itemLevel 0) and the given magnitude.</summary>
        public static void ApplyBaseDuration(Character target, int hash, float magnitude = 1f, bool resetTime = true)
        {
            if (target == null || hash == 0) return;
            SpellKit.ApplyStatus(target, hash, 0, SanitiseMagnitude(magnitude), resetTime);
        }

        /// <summary>By effect, for callers holding the template (uses its NameHash, so .name must be set).</summary>
        public static void Apply(Character target, StatusEffect effect, float seconds, float magnitude, bool resetTime = true)
        {
            if (effect != null) Apply(target, effect.NameHash(), seconds, magnitude, resetTime);
        }

        /// <summary>Seconds to the itemLevel the RPC carries (tenths, 1..<see cref="MaxTenths"/>; 0 for "base").</summary>
        public static int EncodeDuration(float seconds)
        {
            if (float.IsNaN(seconds) || seconds <= 0f) return 0;
            return Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(seconds, MaxTenths / 10f) * 10f), 1, MaxTenths);
        }

        /// <summary>
        /// RECEIVER side: the duration in seconds an itemLevel stands for, clamped to <paramref name="maxSeconds"/>
        /// (&lt;= 0: the synced <see cref="SpellCore.MaxDuration"/>). itemLevel &lt;= 0 returns <paramref name="fallback"/>.
        /// For plain StatusEffect subclasses (blind, recall channel) that carry a duration but no stats.
        /// </summary>
        public static float DurationOf(int itemLevel, float fallback, float maxSeconds = 0f)
        {
            float cap = maxSeconds > 0f ? maxSeconds : SpellCore.MaxDuration;
            if (itemLevel <= 0) return Mathf.Min(fallback, cap);
            return Mathf.Clamp(itemLevel / 10f, 0.1f, cap);
        }

        /// <summary>
        /// RECEIVER side: the magnitude a skillLevel stands for, clamped to 0..<paramref name="maxMagnitude"/>
        /// (&lt;= 0: the synced <see cref="SpellCore.MaxMagnitude"/>). 0, negative, NaN or infinite reads as 1 (the base
        /// numbers), so a plain AddStatusEffect with no level still works.
        /// </summary>
        public static float MagnitudeOf(float skillLevel, float maxMagnitude = 0f)
        {
            float cap = maxMagnitude > 0f ? maxMagnitude : SpellCore.MaxMagnitude;
            if (float.IsNaN(skillLevel) || float.IsInfinity(skillLevel) || skillLevel <= 0f) return Mathf.Min(1f, cap);
            return Mathf.Min(skillLevel, cap);
        }

        private static float SanitiseMagnitude(float m)
            => float.IsNaN(m) || float.IsInfinity(m) || m < 0f ? 0f : m;
    }
}
