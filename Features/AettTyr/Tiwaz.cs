using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Tiwaz, "Tyr's Mark" (T1, S): marks the foe under the crosshair; it takes extra damage from every
    /// attacker for a while. Burst: a shorter, weaker mark on the struck foe.
    /// The mark is a <see cref="ScaledStats"/> with BaseDamageTaken = 1 (magnitude = the extra fraction), applied by
    /// hash through <see cref="SpellStatus"/>, so it runs on the victim's owner. ScaledStats amplifies the hit in
    /// OnDamaged, before resistances and armour (vanilla SE_Shield's hook), so it also works on resistant creatures;
    /// an m_mods Weak entry would not (DamageModifiers.ShouldOverride never lets Weak replace Resistant/Immune).
    /// </summary>
    public sealed class Tiwaz : TyrSpell
    {
        public const string MarkName = "Runic_SE_Tiwaz";
        public const string BurstMarkName = "Runic_SE_Tiwaz_Burst";

        private readonly ConfigEntry<float> _bonus;
        private readonly ConfigEntry<float> _duration;
        private readonly ConfigEntry<float> _range;
        private readonly ConfigEntry<float> _burstBonus;
        private readonly ConfigEntry<float> _burstDuration;

        public Tiwaz() : base("Tiwaz")
        {
            _bonus = Cfg("Damage Taken Bonus", 0.2f, "Extra damage the marked target takes, as a fraction (0.2 = +20%), before skill/class scaling.");
            _duration = Cfg("Mark Duration", 10f, "Seconds the mark lasts.");
            _range = Cfg("Range", 40f, "Maximum distance to the marked target.");
            _burstBonus = Cfg("Burst Damage Taken Bonus", 0.1f, "Burst mark: extra damage taken as a fraction, before skill/class scaling.");
            _burstDuration = Cfg("Burst Mark Duration", 4f, "Seconds the burst mark lasts.");
        }

        internal override void BuildEffects()
        {
            SpellEffects.Ensure<ScaledStats>(MarkName, se => Configure(se, _duration.Value));
            SpellEffects.Ensure<ScaledStats>(BurstMarkName, se => Configure(se, _burstDuration.Value));
        }

        private static void Configure(ScaledStats se, float seconds)
        {
            se.m_name = "$runic_se_tiwaz";
            se.m_tooltip = "$runic_se_tiwaz_tip";
            se.m_ttl = seconds;
            se.BaseDuration = seconds;
            se.BaseDamageTaken = 1f;
            SpellEffects.BorrowIcon(se, "SpearBronze", "Harpooned", "Burning");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            Character target = ctx.AimTarget;
            if (!SpellTargets.IsLiveFoe(caster, target)
                || Vector3.Distance(caster.transform.position, target.transform.position) > _range.Value)
            {
                SpellMessages.Tell(caster, "$runic_msg_tyr_notarget");
                return false;
            }

            float bonus = _bonus.Value * SpellScaling.SpellPower(ctx);
            SpellStatus.Apply(target, SpellEffects.Hash(MarkName), _duration.Value, bonus);
            SpellFx.Play(target.GetCenterPoint(), "fx_bloodweapon_hit", "vfx_BloodHit");
            SpellFx.Play(caster.GetCenterPoint(), "sfx_metalbars_hit", "sfx_sword_hit");
            // Rune layer: the spear-rune at the caster, a burst on the marked foe, and runes rising round it
            // for as long as the mark lasts.
            SpellRunes.CastGlyph(caster, RuneId);
            SpellRunes.Burst(target.GetCenterPoint(), RuneId);
            SpellRunes.Aura(target, RuneId, _duration.Value, SpellRunes.AuraScaleFor(target));
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            Character target = ctx.Target;
            if (!SpellTargets.IsLiveFoe(ctx.Owner, target)) return;
            float bonus = _burstBonus.Value * SpellScaling.BurstScale(ctx);
            SpellStatus.Apply(target, SpellEffects.Hash(BurstMarkName), _burstDuration.Value, bonus);
            SpellFx.Play(target.GetCenterPoint(), "fx_bloodweapon_hit", "vfx_BloodHit");
            SpellRunes.Proc(ctx, RuneId);
        }
    }
}
