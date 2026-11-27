using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Mannaz, "Kinship" (T4, M): a war cry that raises the damage of every player in range, caster
    /// included. A <see cref="ScaledStats"/> with BaseDamageDealt = 1 (magnitude = the bonus fraction; the kit sets
    /// m_modifyAttackSkill = All, DESIGN.md §9.2), sent by hash so it lands on each ally's own client, where their
    /// attacks are computed. Burst: a smaller, shorter self buff (a separate effect, so it never overwrites the war cry).
    /// vfx_MeadStrength is a looping networked status start effect: SpellFx.Play gives it a lifetime (the old TyrFx
    /// spawned it with none, so every cast leaked one per ally).
    /// </summary>
    public sealed class Mannaz : TyrSpell
    {
        public const string CryName = "Runic_SE_Mannaz";
        public const string BurstName = "Runic_SE_Mannaz_Burst";

        private readonly ConfigEntry<float> _radius;
        private readonly ConfigEntry<float> _bonus;
        private readonly ConfigEntry<float> _duration;
        private readonly ConfigEntry<float> _burstBonus;
        private readonly ConfigEntry<float> _burstDuration;

        public Mannaz() : base("Mannaz")
        {
            _radius = Cfg("Radius", 15f, "War cry radius in metres (x Paladin ally radius).");
            _bonus = Cfg("Damage Bonus", 0.12f, "Damage bonus as a fraction (0.12 = +12%), before skill/class scaling.");
            _duration = Cfg("Duration", 30f, "Seconds the war cry lasts.");
            _burstBonus = Cfg("Burst Damage Bonus", 0.06f, "Burst self damage bonus as a fraction, before skill/class scaling.");
            _burstDuration = Cfg("Burst Duration", 8f, "Seconds the burst buff lasts.");
        }

        internal override void BuildEffects()
        {
            SpellEffects.Ensure<ScaledStats>(CryName, se => Configure(se, _duration.Value));
            SpellEffects.Ensure<ScaledStats>(BurstName, se => Configure(se, _burstDuration.Value));
        }

        private static void Configure(ScaledStats se, float seconds)
        {
            se.m_name = "$runic_se_mannaz";
            se.m_tooltip = "$runic_se_mannaz_tip";
            se.m_ttl = seconds;
            se.BaseDuration = seconds;
            se.BaseDamageDealt = 1f;
            SpellEffects.BorrowIcon(se, "GP_Moder", "MeadStrength", "Rested");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            float bonus = _bonus.Value * SpellScaling.SpellPower(ctx);
            float radius = SpellScaling.AllyRadius(caster, _radius.Value);
            int hash = SpellEffects.Hash(CryName);
            foreach (Player p in SpellTargets.AlliesInRange(caster, caster.transform.position, radius, includeCaster: true))
            {
                SpellStatus.Apply(p, hash, _duration.Value, bonus);
                if (p != caster) SpellFx.Play(p.transform.position, "vfx_MeadStrength", "fx_GP_Player");
                SpellRunes.Aura(p, RuneId, _duration.Value, 0.8f);
            }
            SpellFx.PlayTinted(caster.transform.position, Aett.Tyr, "fx_GP_Activation", "fx_GP_Player");
            SpellRunes.CastGlyph(caster, RuneId);
            SpellRunes.Ring(caster.transform.position, RuneId, radius);
            SpellFx.Play(caster.transform.position, "sfx_lox_shout", "sfx_eikthyr_alert");
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (ctx.Owner == null || ctx.Owner.IsDead()) return;
            SpellStatus.Apply(ctx.Owner, SpellEffects.Hash(BurstName), _burstDuration.Value, _burstBonus.Value * SpellScaling.BurstScale(ctx));
            SpellFx.Play(ctx.Owner.transform.position, "vfx_MeadStrength", "fx_GP_Player");
            SpellRunes.Proc(ctx, RuneId);
        }
    }
}
