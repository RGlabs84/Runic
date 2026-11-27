using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>
    /// Nauthiz, "Need-fire" (T2, M): an instant self heal that grows as health falls.
    /// heal = base × (1 + LowHealthBonus × missing fraction) × skill/class. Character.Heal routes to the owner.
    /// Burst: a small heal (item power × share) that only fires while the owner is below the threshold.
    /// </summary>
    internal sealed class NauthizSpell : HeimdallSpell
    {
        public override string RuneId => "Nauthiz";

        private ConfigEntry<float> _baseHeal, _lowBonus, _burstShare, _burstThreshold;

        public override void Init()
        {
            _baseHeal = RunicConfig.Synced(Section, "Base Heal", 30f, "Heal at full health missing nothing, before skill/class scaling.");
            _lowBonus = RunicConfig.Synced(Section, "Low Health Bonus", 2f, "Extra heal multiplier at 0% health (linear): 2 = up to 3× at the brink.");
            _burstShare = RunicConfig.Synced(Section, "Burst Heal Share", 0.12f, "Burst: heal = item power × this × skill/class.");
            _burstThreshold = RunicConfig.Synced(Section, "Burst Health Threshold", 0.5f, "Burst only heals while the owner's health is below this fraction.");

            RunicWords.Add("$runic_spell_nauthiz", "Need-fire");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            float pct = caster.GetHealthPercentage();
            if (pct >= 0.999f)
            {
                SpellMessages.Tell(caster, "$runic_heimdall_fullhealth");
                return false;
            }
            float missing = Mathf.Clamp01(1f - pct);
            float heal = Mathf.Max(0f, _baseHeal.Value) * (1f + Mathf.Max(0f, _lowBonus.Value) * missing) * SpellScaling.SpellPower(ctx);
            caster.Heal(heal);
            SpellFx.Play(caster.transform.position, "vfx_Potion_health_medium");
            SpellFx.Play(caster.GetCenterPoint(), "fx_shield_start_frost");
            SpellRunes.CastGlyph(caster, RuneId);
            SpellRunes.Burst(caster.GetCenterPoint(), RuneId);
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            Character owner = ctx.Owner;
            if (owner == null || owner.IsDead()) return;
            if (owner.GetHealthPercentage() >= Mathf.Clamp01(_burstThreshold.Value)) return;
            float heal = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (heal <= 0f) return;
            owner.Heal(heal);
            SpellFx.Play(owner.transform.position, "vfx_Potion_health_medium");
            // On armor the burst's Point is where the wearer was hit: draw the rune on the wearer instead.
            SpellRunes.Proc(ctx, RuneId, ctx.FromArmor ? ctx.Owner : null);
        }
    }
}
