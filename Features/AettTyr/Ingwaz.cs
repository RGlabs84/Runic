using System.Collections;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Ingwaz, "Seed of Ing" (T5, S): plants a seed at the crosshair point that bursts after a delay,
    /// damaging and knocking back every foe in the radius. Burst: a smaller seed at the hit point.
    ///
    /// The delay and the blast run on the caster's client (a coroutine on the plugin). The blast is
    /// applied per character with SpellHits.Deal (Character.Damage routes to each victim's owner; SpellHits
    /// refuses anyone SpellTargets.IsLiveFoe rejects) rather than through a cloned Aoe: that gives exactly
    /// the PvP behaviour ConfigureAoeForCaster would, without needing a donor prefab, without the Aoe's random
    /// skill roll (DESIGN.md §9.6b), and does not chip buildings or trees. The planted seed is visible to everyone
    /// through broadcast effects at plant time, a pulse each second while it ripens, and the blast.
    /// </summary>
    public sealed class Ingwaz : TyrSpell
    {
        private readonly ConfigEntry<float> _range;
        private readonly ConfigEntry<float> _delay;
        private readonly ConfigEntry<float> _radius;
        private readonly ConfigEntry<float> _damage;
        private readonly ConfigEntry<float> _fireFraction;
        private readonly ConfigEntry<float> _push;
        private readonly ConfigEntry<float> _burstDelay;
        private readonly ConfigEntry<float> _burstRadius;
        private readonly ConfigEntry<float> _burstShare;

        public Ingwaz() : base("Ingwaz")
        {
            _range = Cfg("Range", 30f, "Maximum distance from the caster to the planted seed.");
            _delay = Cfg("Delay", 2.5f, "Seconds between planting and the blast.");
            _radius = Cfg("Radius", 5f, "Blast radius in metres.");
            _damage = Cfg("Damage", 50f, "Blast damage per foe, before skill/class scaling.");
            _fireFraction = Cfg("Fire Fraction", 0.3f, "Share of the blast damage dealt as fire (the rest is blunt).");
            _push = Cfg("Knockback", 60f, "Blast push force, before skill/class scaling.");
            _burstDelay = Cfg("Burst Delay", 1.5f, "Seconds before the burst seed bursts.");
            _burstRadius = Cfg("Burst Radius", 3f, "Burst blast radius in metres.");
            _burstShare = Cfg("Burst Damage Share", 0.35f, "Burst blast damage as a share of the item's power.");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            Vector3 point = ctx.AimPoint;
            if (Vector3.Distance(caster.transform.position, point) > _range.Value)
            {
                SpellMessages.Tell(caster, "$runic_msg_tyr_toofar");
                return false;
            }

            float power = SpellScaling.SpellPower(ctx);
            Plant(caster, point, _delay.Value, _radius.Value, _damage.Value * power, _push.Value * power, false);
            SpellRunes.CastGlyph(caster, RuneId, 1f, point - caster.transform.position);
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (ctx.Owner == null) return;
            Vector3 point = ctx.Target != null ? ctx.Target.transform.position : ctx.Point;
            float dmg = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (dmg <= 0f) return;
            Plant(ctx.Owner, point, _burstDelay.Value, _burstRadius.Value, dmg, _push.Value * 0.5f * SpellScaling.BurstScale(ctx), true);
            SpellRunes.Proc(ctx, RuneId);
        }

        /// <param name="small">Inscription seed: lighter rune visuals (no glyph/ring at plant, smaller blast).</param>
        private void Plant(Character owner, Vector3 point, float delay, float radius, float damage, float push, bool small)
        {
            SpellFx.PlayTinted(point, Aett.Tyr, "fx_gdking_rootspawn", "vfx_greydwarf_root_destroyed", "vfx_HitSparks");
            if (!small)
            {
                // The seed's rune stands over the spot and a ring marks the blast area, for every player.
                SpellRunes.Glyph(point + Vector3.up * 1f, RuneId, 1.1f);
                SpellRunes.Ring(point, RuneId, radius);
            }
            if (Plugin.Instance != null)
                Plugin.Instance.StartCoroutine(Ripen(owner, point, Mathf.Max(0.1f, delay), radius, damage, push, small));
        }

        private IEnumerator Ripen(Character owner, Vector3 point, float delay, float radius, float damage, float push, bool small)
        {
            float t = 0f;
            float nextPulse = 1f;
            while (t < delay)
            {
                yield return null;
                t += Time.deltaTime;
                if (t >= nextPulse && t < delay)
                {
                    nextPulse += 1f;
                    SpellFx.Play(point, "vfx_HitSparks", "fx_bloodweapon_hit");
                }
            }

            // The caster logged out or the world unloaded mid-delay: nothing to attribute the blast to.
            if (owner == null || ZNetScene.instance == null) yield break;

            SpellFx.Play(point, "fx_dynamite_explosion", "fx_fireball_staff_explosion", "fx_redlightning_burst");
            SpellFx.Play(point, "sfx_bombdynamite_explosion", "sfx_imp_fireball_explode");
            SpellRunes.Burst(point + Vector3.up * 0.6f, RuneId, small ? 1f : Mathf.Clamp(radius * 0.4f, 1.2f, 2.2f));

            float fire = Mathf.Clamp01(_fireFraction.Value);
            var dmg = new HitData.DamageTypes { m_blunt = damage * (1f - fire), m_fire = damage * fire };
            foreach (Character c in SpellTargets.FoesInRange(owner, point, radius))
                SpellHits.Deal(owner, c, Aett.Tyr, dmg, push, c.transform.position - point);
        }
    }
}
