using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Tyr's Oath (Tiwaz+Mannaz bind-rune, T6, M): every ally in range, caster included, takes 20% less damage for a while;
    /// the caster also gains armor. Burst: a brief damage reduction on the wearer.
    ///
    /// All of it is <see cref="ScaledStats"/>, applied by hash so it lands on each ally's own client, where their damage is
    /// taken: <c>BaseTakenReduction</c> trims every incoming hit in OnDamaged (before armor and resistances), clamped by
    /// <c>MaxTakenReduction</c> on the receiving machine. The caster's own armor is a second, separate effect. Never touches a foe.
    /// </summary>
    public sealed class TyrsOath : TyrSpell
    {
        public const string OathName = "Runic_SE_TyrsOath";
        public const string ArmorName = "Runic_SE_TyrsOath_Armor";
        public const string BurstName = "Runic_SE_TyrsOath_Burst";

        private readonly ConfigEntry<float> _radius;
        private readonly ConfigEntry<float> _reduction;
        private readonly ConfigEntry<float> _maxReduction;
        private readonly ConfigEntry<float> _duration;
        private readonly ConfigEntry<float> _armor;
        private readonly ConfigEntry<float> _burstReduction;
        private readonly ConfigEntry<float> _burstDuration;

        public TyrsOath() : base("TyrsOath")
        {
            _radius = Cfg("Radius", 15f, "Oath radius in metres (x Paladin ally radius).");
            _reduction = Cfg("Damage Reduction", 0.2f, "Fraction of incoming damage removed from every ally, before skill/class scaling (0.2 = 20%).");
            _maxReduction = Cfg("Max Damage Reduction", 0.4f, "Cap on the scaled reduction. Also the cap every machine applies to one received over the network.");
            _duration = Cfg("Duration", 20f, "Seconds the oath lasts.");
            _armor = Cfg("Caster Armor", 25f, "Flat armor the caster gains for the same time, before skill/class scaling.");
            _burstReduction = Cfg("Burst Damage Reduction", 0.15f, "Burst: fraction of incoming damage removed, before skill scaling.");
            _burstDuration = Cfg("Burst Duration", 6f, "Burst: seconds the reduction lasts.");
        }

        internal override void BuildEffects()
        {
            float seconds = Mathf.Max(1f, _duration.Value);
            SpellEffects.Ensure<ScaledStats>(OathName, se =>
            {
                se.m_name = "$runic_se_tyrsoath";
                se.m_tooltip = "$runic_se_tyrsoath_tip";
                se.m_ttl = seconds;
                se.BaseDuration = seconds;
                se.MaxDuration = seconds;              // a cast always sends the base duration
                se.MaxMagnitude = 2.5f;                // the largest legitimate SpellPower
                se.BaseTakenReduction = Mathf.Clamp01(_reduction.Value);
                se.MaxTakenReduction = Mathf.Clamp(_maxReduction.Value, 0f, 0.9f);
                SpellEffects.BorrowIcon(se, "SpearBronze", "ShieldIron", "GP_Moder");
            });
            SpellEffects.Ensure<ScaledStats>(ArmorName, se =>
            {
                se.m_name = "$runic_se_tyrsoath_armor";
                se.m_tooltip = "$runic_se_tyrsoath_armor_tip";
                se.m_ttl = seconds;
                se.BaseDuration = seconds;
                se.MaxDuration = seconds;
                se.MaxMagnitude = 2.5f;
                se.BaseAddArmor = Mathf.Max(0f, _armor.Value);
                SpellEffects.BorrowIcon(se, "ShieldIron", "SpearBronze", "GP_Moder");
            });
            float burstSeconds = Mathf.Max(1f, _burstDuration.Value);
            SpellEffects.Ensure<ScaledStats>(BurstName, se =>
            {
                se.m_name = "$runic_se_tyrsoath_burst";
                se.m_tooltip = "$runic_se_tyrsoath_burst_tip";
                se.m_ttl = burstSeconds;
                se.BaseDuration = burstSeconds;
                se.MaxDuration = burstSeconds;
                se.MaxMagnitude = 2f;                  // the largest legitimate BurstScale
                se.BaseTakenReduction = Mathf.Clamp01(_burstReduction.Value);
                se.MaxTakenReduction = 0.3f;
                SpellEffects.BorrowIcon(se, "SpearBronze", "ShieldIron", "GP_Moder");
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            float power = SpellScaling.SpellPower(ctx);
            float radius = SpellScaling.AllyRadius(caster, _radius.Value);
            float seconds = Mathf.Max(1f, _duration.Value);
            int oath = SpellEffects.Hash(OathName);

            foreach (Player p in SpellTargets.AlliesInRange(caster, caster.transform.position, radius, includeCaster: true))
            {
                SpellStatus.ApplyBaseDuration(p, oath, power);
                SpellRunes.Aura(p, RuneId, seconds, 0.8f);
            }
            SpellStatus.ApplyBaseDuration(caster, SpellEffects.Hash(ArmorName), power);

            SpellFx.PlayTinted(caster.transform.position, Aett.Tyr, "fx_GP_Activation", "fx_GP_Player");
            SpellRunes.CastGlyph(caster, RuneId);
            SpellRunes.Ring(caster.transform.position, RuneId, radius);
            SpellFx.Play(caster.transform.position, "sfx_lox_shout", "sfx_eikthyr_alert");
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (ctx.Owner == null || ctx.Owner.IsDead()) return;
            SpellStatus.ApplyBaseDuration(ctx.Owner, SpellEffects.Hash(BurstName), SpellScaling.BurstScale(ctx));
            SpellFx.Play(ctx.Owner.transform.position, "fx_GP_Player", "vfx_MeadStrength");
            SpellRunes.Proc(ctx, RuneId, ctx.FromArmor ? ctx.Owner : null);
        }
    }
}
