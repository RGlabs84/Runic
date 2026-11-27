using System.Collections;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Ehwaz, "Sleipnir's Stride" (T3, M): a forward leap toward the crosshair plus a short speed surge.
    /// A physics leap (Character.ForceJump, as YR WindKit / WotV FlightController) rather than a positional
    /// blink: the body's own collision keeps the caster out of walls and terrain, and ZSyncTransform shows
    /// it to every peer. Ground casts only: casting mid-fall would replace the falling velocity and cancel
    /// fall damage (review 2026-11-17). The arc itself counts as a fall but stays under vanilla's 4 m grace.
    /// TeleportTo is unusable here (2 s delay, cooldown rules; DESIGN.md §9.8).
    /// Burst: the speed surge alone, on the owner.
    /// </summary>
    public sealed class Ehwaz : TyrSpell
    {
        public const string StrideName = "Runic_SE_Ehwaz";
        /// <summary>Separate effect so an inscribed hit never overwrites the stronger cast stride.</summary>
        public const string StrideBurstName = "Runic_SE_Ehwaz_Burst";

        private readonly ConfigEntry<float> _forward;
        private readonly ConfigEntry<float> _up;
        private readonly ConfigEntry<float> _speed;
        private readonly ConfigEntry<float> _speedDuration;
        private readonly ConfigEntry<float> _burstSpeed;
        private readonly ConfigEntry<float> _burstDuration;

        public Ehwaz() : base("Ehwaz")
        {
            _forward = Cfg("Leap Forward Speed", 15f, "Horizontal take-off speed in m/s (scaled by the square root of skill/class power).");
            _up = Cfg("Leap Up Speed", 7f, "Vertical take-off speed in m/s. Keep the arc under ~4 m or landings deal fall damage.");
            _speed = Cfg("Stride Speed Bonus", 0.25f, "Move speed bonus after the leap, as a fraction, before skill/class scaling.");
            _speedDuration = Cfg("Stride Duration", 5f, "Seconds the speed bonus lasts after the leap.");
            _burstSpeed = Cfg("Burst Speed Bonus", 0.15f, "Burst move speed bonus as a fraction, before skill/class scaling.");
            _burstDuration = Cfg("Burst Duration", 3f, "Seconds the burst speed bonus lasts.");
        }

        internal override void BuildEffects()
        {
            SpellEffects.Ensure<ScaledStats>(StrideName, se => Configure(se, _speedDuration.Value));
            SpellEffects.Ensure<ScaledStats>(StrideBurstName, se => Configure(se, _burstDuration.Value));
        }

        // Magnitude = the speed fraction (BaseSpeed 1), as SE_TyrStats' TyrScale.Speed was.
        private static void Configure(ScaledStats se, float seconds)
        {
            se.m_name = "$runic_se_ehwaz";
            se.m_tooltip = "$runic_se_ehwaz_tip";
            se.m_ttl = seconds;
            se.BaseDuration = seconds;
            se.BaseSpeed = 1f;
            SpellEffects.BorrowIcon(se, "GP_Eikthyr", "MeadHasty", "Wet");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster.IsDead() || caster.IsAttached() || caster.GetStandingOnShip() != null
                || caster.IsTeleporting() || caster.IsSwimming() || !caster.IsOnGround())
            {
                SpellMessages.Tell(caster, "$runic_msg_ehwaz_blocked");
                return false;
            }

            Vector3 dir = ctx.AimDirection;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) dir = caster.transform.forward;
            dir.Normalize();

            float power = SpellScaling.SpellPower(ctx);
            SpellFx.PlayTinted(caster.transform.position, Aett.Tyr, "vfx_odin_despawn", "fx_GP_Activation");
            SpellRunes.CastGlyph(caster, RuneId, 1f, dir);
            SpellRunes.Burst(caster.transform.position + Vector3.up * 0.3f, RuneId);

            caster.ForceJump(dir * (_forward.Value * Mathf.Sqrt(power)) + Vector3.up * _up.Value, true);

            SpellStatus.Apply(caster, SpellEffects.Hash(StrideName), _speedDuration.Value, _speed.Value * power);
            if (Plugin.Instance != null) Plugin.Instance.StartCoroutine(WatchLanding(caster));
            return true;
        }

        /// <summary>
        /// Cosmetic only: a rune burst where the leap lands. No patch: the caster's own client watches its own
        /// player leave the ground and touch it again, then broadcasts the burst. Gives up quietly after a few
        /// seconds, on death, or on water, and never touches movement.
        /// </summary>
        private IEnumerator WatchLanding(Player p)
        {
            float t = 0f;
            bool airborne = false;
            while (t < 4f)
            {
                yield return null;
                t += Time.deltaTime;
                if (p == null || p.IsDead() || p.IsSwimming() || p.IsTeleporting()) yield break;
                bool ground = p.IsOnGround();
                if (!ground) airborne = true;
                else if (airborne)
                {
                    SpellRunes.Burst(p.transform.position + Vector3.up * 0.3f, RuneId, 0.9f);
                    yield break;
                }
                else if (t > 0.6f) yield break;   // never left the ground: no landing to mark
            }
        }

        public override void Burst(BurstContext ctx)
        {
            if (ctx.Owner == null || ctx.Owner.IsDead()) return;
            SpellStatus.Apply(ctx.Owner, SpellEffects.Hash(StrideBurstName), _burstDuration.Value, _burstSpeed.Value * SpellScaling.BurstScale(ctx));
            SpellRunes.Proc(ctx, RuneId);
        }
    }
}
