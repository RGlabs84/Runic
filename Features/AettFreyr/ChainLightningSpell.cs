using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Chain Lightning (Thurisaz+Raidho bind-rune, T5, S): a bolt strikes the foe under the crosshair, then jumps to up to
    /// three more foes, each jump weaker than the last. Burst: the hit foe takes a lightning hit and an arc reaches the
    /// nearest other foe.
    ///
    /// Instant (hit-scan), not a projectile: the chain is planned on the caster's client when the key is pressed, then
    /// each link is struck a fraction of a second after the previous one so the jumps read as travel. Every link is a
    /// direct kit hit (<see cref="SpellHits.Deal"/>, which refuses anything but a live foe: PvP, tames and neutral Dvergr
    /// are spared) and every visual is a networked vanilla effect, so everyone sees the same chain.
    /// </summary>
    internal sealed class ChainLightningSpell : FreyrSpellBase
    {
        private ConfigEntry<float> _range;
        private ConfigEntry<int> _jumps;
        private ConfigEntry<float> _jumpRange;
        private ConfigEntry<float> _damage;
        private ConfigEntry<float> _falloff;
        private ConfigEntry<float> _push;
        private ConfigEntry<float> _delay;
        private ConfigEntry<float> _burstShare;
        private ConfigEntry<float> _burstArcRange;

        public override string RuneId => "ChainLightning";

        protected override void Bind()
        {
            _range = Cfg("Max Range", 35f, "Farthest foe the first bolt can strike, in metres.");
            _jumps = Cfg("Extra Jumps", 3, "How many MORE foes the bolt jumps to after the first.");
            _jumpRange = Cfg("Jump Range", 9f, "Farthest a bolt jumps from one foe to the next, in metres.");
            _damage = Cfg("Lightning Damage", 42f, "Lightning damage of the first strike, before skill and Mage scaling.");
            _falloff = Cfg("Jump Falloff", 0.7f, "Each jump deals this share of the previous strike (0.7 = 30% weaker each jump).");
            _push = Cfg("Push Force", 8f, "Knockback of each strike.");
            _delay = Cfg("Jump Delay", 0.12f, "Seconds between one strike and the next jump.");
            _burstShare = Cfg("Burst Share", 0.25f, "Burst lightning damage as a share of the inscribed item's power.");
            _burstArcRange = Cfg("Burst Arc Range", 8f, "How far the burst's arc reaches for a second foe, in metres.");

            RunicWords.Add(Tok + "_notarget", "No foe for the lightning to find.");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null || Plugin.Instance == null) return false;

            float range = Mathf.Max(2f, _range.Value);
            Character first = ctx.AimTarget;
            if (!SpellTargets.IsLiveFoe(caster, first)) first = SpellTargets.NearestFoe(caster, ctx.AimPoint, 4f);
            if (first == null || (first.transform.position - caster.transform.position).sqrMagnitude > range * range)
            {
                SpellMessages.Tell(caster, Tok + "_notarget");
                return false;
            }

            var chain = new List<Character> { first };
            int extra = Mathf.Clamp(_jumps.Value, 0, 8);
            float jump = Mathf.Max(1f, _jumpRange.Value);
            for (int i = 0; i < extra; i++)
            {
                Character next = NearestUnstruck(caster, chain[chain.Count - 1].transform.position, jump, chain);
                if (next == null) break;
                chain.Add(next);
            }

            SpellFx.Play(caster.GetEyePoint(), Quaternion.identity, "sfx_staff_lightning_fire", "sfx_StaffLightning_fire");
            SpellRunes.CastGlyph(caster, RuneId, 0.7f, ctx.AimDirection);
            Plugin.Instance.StartCoroutine(Strike(caster, chain, Mathf.Max(0f, _damage.Value) * SpellScaling.SpellPower(ctx)));
            return true;
        }

        private IEnumerator Strike(Player caster, List<Character> chain, float firstDamage)
        {
            float falloff = Mathf.Clamp(_falloff.Value, 0.05f, 1f);
            float damage = firstDamage;
            Vector3 from = caster != null ? caster.GetEyePoint() : Vector3.zero;
            for (int i = 0; i < chain.Count; i++)
            {
                Character c = chain[i];
                if (caster == null || ZNetScene.instance == null) yield break;
                if (c != null && !c.IsDead())
                {
                    Vector3 center = c.GetCenterPoint();
                    if (i > 0) SpellFx.Play((from + center) * 0.5f, Quaternion.identity, "fx_chainlightning_spread", "fx_chainlightning_spread_red");
                    SpellHits.Deal(caster, c, Aett.Freyr, new HitData.DamageTypes { m_lightning = damage }, _push.Value, center - from);
                    SpellFx.Play(center, Quaternion.identity, "fx_chainlightning_hit", "fx_lightningweapon_hit", "fx_lightningstaffprojectile_hit");
                    SpellRunes.Burst(center, RuneId, 0.6f);
                    from = center;
                }
                damage *= falloff;
                if (i < chain.Count - 1) yield return new WaitForSeconds(Mathf.Max(0.02f, _delay.Value));
            }
        }

        private static Character NearestUnstruck(Character caster, Vector3 from, float range, List<Character> done)
        {
            Character best = null;
            float bestD = float.MaxValue;
            foreach (Character c in SpellTargets.FoesInRange(caster, from, range))
            {
                if (done.Contains(c)) continue;
                float d = (c.transform.position - from).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = c;
                }
            }
            return best;
        }

        public override void Burst(BurstContext ctx)
        {
            Character target = SpellTargets.BurstTarget(ctx);
            if (target == null || ctx.Owner == null) return;
            float dmg = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (dmg <= 0f) return;

            Vector3 center = target.GetCenterPoint();
            SpellHits.Deal(ctx.Owner, target, Aett.Freyr, new HitData.DamageTypes { m_lightning = dmg }, 3f, center - ctx.Owner.transform.position);
            SpellFx.Play(center, Quaternion.identity, "fx_chainlightning_hit", "fx_lightningweapon_hit");

            // The arc: the nearest OTHER foe, at 60% of the strike.
            Character arc = NearestUnstruck(ctx.Owner, center, Mathf.Max(1f, _burstArcRange.Value), new List<Character> { target });
            if (arc != null)
            {
                Vector3 to = arc.GetCenterPoint();
                SpellHits.Deal(ctx.Owner, arc, Aett.Freyr, new HitData.DamageTypes { m_lightning = dmg * 0.6f }, 3f, to - center);
                SpellFx.Play((center + to) * 0.5f, Quaternion.identity, "fx_chainlightning_spread", "fx_chainlightning_spread_red");
                SpellFx.Play(to, Quaternion.identity, "fx_chainlightning_hit", "fx_lightningweapon_hit");
            }
            SpellRunes.Proc(ctx, RuneId, target);
        }
    }
}
