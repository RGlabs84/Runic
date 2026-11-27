using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Gebo, "Gift" (T6, M): give part of your own health to an ally, who receives more than you gave.
    /// Burst: heal the nearest ally.
    ///
    /// The caster's own health is taken locally (the caster owns their own ZDO). The ally is healed with
    /// Character.Heal, which routes itself to the ally's owner (RPC_Heal). Target: the ally under the
    /// crosshair, else the most wounded ally in range. Fails (no cooldown) with no wounded ally or too little
    /// health to give.
    /// </summary>
    internal sealed class GeboSpell : FreyrSpellBase
    {
        private ConfigEntry<float> _range;
        private ConfigEntry<float> _costFraction;
        private ConfigEntry<float> _minHealthLeft;
        private ConfigEntry<float> _efficiency;
        private ConfigEntry<float> _burstRange;
        private ConfigEntry<float> _burstShare;

        public override string RuneId => "Gebo";

        protected override void Bind()
        {
            _range = Cfg("Range", 25f, "Farthest ally the gift can reach, in metres (Paladin set: x1.5).");
            _costFraction = Cfg("Health Given", 0.3f, "Share of your CURRENT health you give away.");
            _minHealthLeft = Cfg("Minimum Health Kept", 15f, "You never drop below this much health; the gift fails if it would.");
            _efficiency = Cfg("Gift Multiplier", 1.5f, "The ally receives the health you gave x this, before skill and Mage scaling.");
            _burstRange = Cfg("Burst Range", 15f, "Farthest ally the burst can heal, in metres.");
            _burstShare = Cfg("Burst Share", 0.2f, "Burst healing as a share of the inscribed item's power.");
            RunicWords.Add(Tok + "_noally", "No wounded ally to receive your gift.");
            RunicWords.Add(Tok + "_tooweak", "You have too little life to give.");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null || caster.IsDead()) return false;

            float range = SpellScaling.AllyRadius(caster, _range.Value);
            Player target = ctx.AimTarget as Player;
            if (!IsWoundedAlly(caster, target) || (target.transform.position - caster.transform.position).sqrMagnitude > range * range)
                target = MostWoundedAlly(caster, caster.transform.position, range);
            if (target == null)
            {
                SpellMessages.Tell(caster, Tok + "_noally");
                return false;
            }

            float health = caster.GetHealth();
            float cost = health * Mathf.Clamp01(_costFraction.Value);
            float keep = Mathf.Max(1f, _minHealthLeft.Value);
            if (health - cost < keep) cost = health - keep;
            if (cost < 1f)
            {
                SpellMessages.Tell(caster, Tok + "_tooweak");
                return false;
            }

            caster.SetHealth(health - cost);
            target.Heal(cost * Mathf.Max(0f, _efficiency.Value) * SpellScaling.SpellPower(ctx), true);

            SpellFx.Play(caster.GetCenterPoint(), Quaternion.identity, "fx_DvergerMage_Support_start", "vfx_offering");
            SpellFx.Play(target.GetCenterPoint(), Quaternion.identity, "fx_DvergerMage_Support_hit", "vfx_HealthUpgrade");
            SpellFx.Play(target.transform.position, Quaternion.identity, "sfx_dverger_heal_finish", "sfx_greydwarf_shaman_heal");
            Vector3 toward = target.transform.position - caster.transform.position;
            SpellRunes.CastGlyph(caster, RuneId, 0.8f, toward.sqrMagnitude > 0.01f ? toward : ctx.AimDirection);
            SpellRunes.Burst(caster.GetCenterPoint(), RuneId, 0.5f);   // the life given...
            SpellRunes.Burst(target.GetCenterPoint(), RuneId, 1f);     // ...and received
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (ctx.Owner == null) return;
            float heal = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (heal <= 0f) return;
            Player ally = MostWoundedAlly(ctx.Owner, ctx.Owner.transform.position, Mathf.Max(1f, _burstRange.Value), nearestFirst: true);
            // Armor burst (DESIGN.md §3b): the wearer is the other beneficiary, so with no wounded ally near, they get the gift.
            if (ally == null && ctx.FromArmor && ctx.Owner is Player self && !self.IsDead()) ally = self;
            if (ally == null) return;
            ally.Heal(heal, true);
            SpellFx.Play(ally.GetCenterPoint(), Quaternion.identity, "fx_DvergerMage_Support_hit", "vfx_HealthUpgrade");
            SpellRunes.Proc(ctx, RuneId, ally);
        }

        private static bool IsWoundedAlly(Character caster, Player p)
            => p != null && p != caster && !p.IsDead() && p.GetHealth() < p.GetMaxHealth() - 0.5f;

        /// <summary>A wounded ally in range: the lowest health share, or (nearestFirst) the closest.</summary>
        private static Player MostWoundedAlly(Character caster, Vector3 center, float range, bool nearestFirst = false)
        {
            Player best = null;
            float bestScore = float.MaxValue;
            foreach (Player p in SpellTargets.AlliesInRange(caster, center, range, includeCaster: false))
            {
                if (!IsWoundedAlly(caster, p)) continue;
                float score = nearestFirst
                    ? (p.transform.position - center).sqrMagnitude
                    : p.GetHealth() / Mathf.Max(1f, p.GetMaxHealth());
                if (score < bestScore)
                {
                    bestScore = score;
                    best = p;
                }
            }
            return best;
        }
    }
}
