using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Fehu, "Plenty" (T1, M): health and stamina regeneration for every player in range, caster included.
    /// Burst: a brief heal-over-time on the inscribed item's owner.
    ///
    /// Applied by hash through <see cref="SpellStatus"/> (base duration, magnitude = spell power), so it reaches
    /// remote allies; <see cref="ScaledStats"/> applies the magnitude on the receiving owner, clamped there.
    /// The burst's magnitude is an AMOUNT (total HP healed), so it carries its own <see cref="ScaledStats.MaxMagnitude"/>.
    /// </summary>
    internal sealed class FehuSpell : FreyrSpellBase
    {
        public const string EffectName = "Runic_SE_Fehu";
        public const string BurstEffectName = "Runic_SE_FehuBurst";

        /// <summary>Largest burst heal (HP) any peer can send (RunicScaledStats' old MaxPower for this effect).</summary>
        private const float MaxBurstHeal = 2000f;

        private ScaledStats _se;
        private ScaledStats _burstSe;

        private ConfigEntry<float> _radius;
        private ConfigEntry<float> _duration;
        private ConfigEntry<float> _heal;
        private ConfigEntry<float> _healthRegen;
        private ConfigEntry<float> _staminaRegen;
        private ConfigEntry<float> _burstDuration;
        private ConfigEntry<float> _burstShare;

        public override string RuneId => "Fehu";

        protected override void Bind()
        {
            _radius = Cfg("Radius", 15f, "Players within this many metres receive Plenty (Paladin set: x1.5).");
            _duration = Cfg("Duration", 30f, "Seconds Plenty lasts.");
            _heal = Cfg("Heal Over Duration", 40f, "Health restored over the whole duration, before skill and Mage scaling.");
            _healthRegen = Cfg("Health Regen Bonus", 0.5f, "Extra health regeneration, 0.5 = +50%, before scaling.");
            _staminaRegen = Cfg("Stamina Regen Bonus", 0.5f, "Extra stamina regeneration, 0.5 = +50%, before scaling.");
            _burstDuration = Cfg("Burst Duration", 6f, "Seconds the burst's self-regeneration lasts.");
            _burstShare = Cfg("Burst Share", 0.15f, "Burst healing over its duration as a share of the inscribed item's power.");

            RunicWords.Add(Tok + "_se", "Plenty");
            RunicWords.Add(Tok + "_se_tip", "Freyr's plenty: health and stamina flow back faster.");
            RunicWords.Add(Tok + "_burst_se", "Plenty's Echo");
            RunicWords.Add(Tok + "_burst_se_tip", "A brief surge of Freyr's plenty.");
        }

        public override void ItemStage()
        {
            _se = SpellEffects.Ensure<ScaledStats>(EffectName, se =>
            {
                se.m_name = Tok + "_se";
                se.m_tooltip = Tok + "_se_tip";
                se.m_ttl = Mathf.Max(1f, _duration.Value);
                se.m_healthOverTimeInterval = 2f;
                se.BaseHealthOverTimeDuration = 0f;   // = the effect's duration
                se.BaseHealthOverTime = Mathf.Max(0f, _heal.Value);
                se.BaseHealthRegenBonus = Mathf.Max(0f, _healthRegen.Value);
                se.BaseStaminaRegenBonus = Mathf.Max(0f, _staminaRegen.Value);
                se.MaxMagnitude = 3f;
                SpellEffects.BorrowIcon(se, "MeadHealthMinor", "Raspberry");
            });

            _burstSe = SpellEffects.Ensure<ScaledStats>(BurstEffectName, b =>
            {
                b.m_name = Tok + "_burst_se";
                b.m_tooltip = Tok + "_burst_se_tip";
                b.m_ttl = Mathf.Max(1f, _burstDuration.Value);
                b.m_healthOverTimeInterval = 1f;
                b.BaseHealthOverTimeDuration = 0f;
                b.BaseHealthOverTime = 1f;            // magnitude = total HP healed
                b.BaseStaminaRegenBonus = 0f;
                b.MaxMagnitude = MaxBurstHeal;        // an amount, not a multiplier: its own cap
                SpellEffects.BorrowIcon(b, "MeadHealthMinor", "Raspberry");
            });
        }

        public override void SceneStage()
        {
            if (_se != null) _se.m_startEffects = SpellEffects.NetworkedEffects("vfx_Potion_health_medium");
            if (_burstSe != null) _burstSe.m_startEffects = SpellEffects.NetworkedEffects("vfx_Potion_health_medium");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null) return false;

            float power = SpellScaling.SpellPower(ctx);
            int hash = SpellEffects.Hash(EffectName);
            float radius = SpellScaling.AllyRadius(caster, _radius.Value);
            float duration = Mathf.Max(1f, _duration.Value);
            foreach (Player p in SpellTargets.AlliesInRange(caster, caster.transform.position, radius))
            {
                SpellStatus.ApplyBaseDuration(p, hash, power);
                SpellRunes.Aura(p, RuneId, duration);
            }

            SpellRunes.CastGlyph(caster, RuneId, 0.8f, ctx.AimDirection);
            SpellRunes.Ring(caster.transform.position, RuneId, radius);

            SpellFx.Play(caster.transform.position, Quaternion.identity, "vfx_HealthUpgrade", "vfx_offering");
            SpellFx.Play(caster.transform.position, Quaternion.identity, "sfx_Potion_health_medium");
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (ctx.Owner == null) return;
            float heal = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (heal <= 0f) return;
            SpellStatus.ApplyBaseDuration(ctx.Owner, SpellEffects.Hash(BurstEffectName), heal);
            // On armor the burst's Point is where the wearer was hit: draw the rune on the wearer instead.
            SpellRunes.Proc(ctx, RuneId, ctx.FromArmor ? ctx.Owner : null);
        }
    }
}
