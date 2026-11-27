using System.Collections;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Sunforge Brand (Ingwaz+Dagaz bind-rune, Wastes spell, S): a sun-fire pillar called down on the aimed point after one
    /// second. It deals fire and spirit damage to every foe in it and leaves burning ground for a few seconds. Burst: a fire
    /// hit on the struck target.
    ///
    /// WASTES TWIST (DESIGN.md §4c, <see cref="WastesCompat"/> only): +50% damage while it is day in the Wastes at the point
    /// (<see cref="WastesCompat.IsWastesDay"/>; false without The Wastes, and the spell works the same anywhere).
    ///
    /// Timed on the caster's client like Ingwaz's seed: the delay, the pillar and each tick of burning ground are kit hits
    /// (<see cref="SpellHits.Deal"/>: live foes only, PvP and tames respected, no Aoe so no random skill roll) and every
    /// visual is a networked vanilla effect (tinted sun-gold through the broadcast) or a Core rune effect, so every peer sees
    /// the warning, the pillar and the flames. Fire damage also sets the foe Burning through vanilla.
    /// </summary>
    public sealed class SunforgeBrand : TyrSpell
    {
        private static readonly Color Sun = new Color(1f, 0.72f, 0.22f);

        private readonly ConfigEntry<float> _range;
        private readonly ConfigEntry<float> _delay;
        private readonly ConfigEntry<float> _radius;
        private readonly ConfigEntry<float> _fire;
        private readonly ConfigEntry<float> _spirit;
        private readonly ConfigEntry<float> _push;
        private readonly ConfigEntry<float> _groundSeconds;
        private readonly ConfigEntry<float> _groundShare;
        private readonly ConfigEntry<float> _dayBonus;
        private readonly ConfigEntry<float> _burstShare;

        public SunforgeBrand() : base("SunforgeBrand")
        {
            _range = Cfg("Max Range", 35f, "Farthest point the pillar can be called down, in metres.");
            _delay = Cfg("Delay", 1f, "Seconds between marking the ground and the pillar.");
            _radius = Cfg("Radius", 4f, "Radius of the pillar and of the burning ground, in metres.");
            _fire = Cfg("Fire Damage", 55f, "Fire damage per foe in the pillar, before skill/class scaling.");
            _spirit = Cfg("Spirit Damage", 35f, "Spirit damage per foe in the pillar, before skill/class scaling.");
            _push = Cfg("Knockback", 20f, "Push force of the pillar.");
            _groundSeconds = Cfg("Burning Ground Seconds", 6f, "Seconds the ground burns after the pillar.");
            _groundShare = Cfg("Burning Ground Share", 0.12f, "Fire damage per second to foes on the burning ground, as a share of the pillar's fire damage.");
            _dayBonus = Cfg("Wastes Day Bonus", 0.5f, "Extra damage by day in The Wastes (0.5 = +50%). Does nothing anywhere else, or without The Wastes.");
            _burstShare = Cfg("Burst Fire Share", 0.3f, "Burst fire damage as a share of the item's power.");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null || Plugin.Instance == null) return false;

            Vector3 eye = caster.GetEyePoint();
            Vector3 point = ctx.AimPoint;
            float range = Mathf.Max(2f, _range.Value);
            if ((point - eye).sqrMagnitude > range * range) point = eye + ctx.AimDirection.normalized * range;
            point = SpellTargets.GroundPoint(point);

            float radius = Mathf.Max(1f, _radius.Value);
            float power = SpellScaling.SpellPower(ctx);
            float bonus = WastesCompat.IsWastesDay(point) ? 1f + Mathf.Max(0f, _dayBonus.Value) : 1f;
            float fire = Mathf.Max(0f, _fire.Value) * power * bonus;
            float spirit = Mathf.Max(0f, _spirit.Value) * power * bonus;

            // The warning, for everyone: the brand's rune over the spot and a ring on the ground.
            SpellRunes.Glyph(point + Vector3.up * 1.2f, RuneId, 1.2f);
            SpellRunes.Ring(point, RuneId, radius);
            SpellFx.PlayTinted(point, Quaternion.identity, Sun, 2f, 0.8f, "fx_guardstone_activate", "vfx_GodExplosion");
            SpellRunes.CastGlyph(caster, RuneId, 1f, point - caster.transform.position);

            Plugin.Instance.StartCoroutine(Pillar(caster, point, radius, Mathf.Max(0.1f, _delay.Value), fire, spirit));
            return true;
        }

        private IEnumerator Pillar(Character caster, Vector3 point, float radius, float delay, float fire, float spirit)
        {
            yield return new WaitForSeconds(delay);
            // The caster logged out or the world unloaded during the delay: nothing to attribute the pillar to.
            if (caster == null || ZNetScene.instance == null) yield break;

            SpellFx.PlayTinted(point, Quaternion.identity, Sun, 5f, 0.85f, "vfx_GodExplosion", "fx_fireball_staff_explosion", "fx_redlightning_burst");
            SpellFx.Play(point, Quaternion.identity, "fx_fireball_staff_explosion", "fx_dynamite_explosion");
            SpellFx.Play(point, Quaternion.identity, "sfx_staff_lightning_fire", "sfx_imp_fireball_explode");
            SpellRunes.Burst(point + Vector3.up * 0.8f, RuneId, 2f);

            var pillar = new HitData.DamageTypes { m_fire = fire, m_spirit = spirit };
            foreach (Character c in SpellTargets.FoesInRange(caster, point, radius + 2f))
            {
                Vector3 to = c.transform.position - point;
                to.y = 0f;
                if (to.magnitude > radius + c.GetRadius()) continue;
                SpellHits.Deal(caster, c, Aett.Tyr, pillar, _push.Value, to);
            }

            // Burning ground: a small fire tick each second, flames drawn for every peer.
            float seconds = Mathf.Max(0f, _groundSeconds.Value);
            float perTick = fire * Mathf.Max(0f, _groundShare.Value);
            for (float t = 1f; t <= seconds; t += 1f)
            {
                yield return new WaitForSeconds(1f);
                if (caster == null || ZNetScene.instance == null) yield break;

                Vector2 r = Random.insideUnitCircle * radius * 0.8f;
                SpellFx.PlayTinted(point + new Vector3(r.x, 0f, r.y), SpellFx.RandomYaw(), Sun, 3f, 0.7f, "fx_fenring_flames", "vfx_FireballHit", "vfx_Burning");
                if (t % 2f < 1f) SpellRunes.Ring(point, RuneId, radius);
                if (perTick <= 0f) continue;
                foreach (Character c in SpellTargets.FoesInRange(caster, point, radius + 2f))
                {
                    Vector3 to = c.transform.position - point;
                    to.y = 0f;
                    if (to.magnitude > radius + c.GetRadius()) continue;
                    SpellHits.Deal(caster, c, Aett.Tyr, new HitData.DamageTypes { m_fire = perTick }, 0f, to);
                }
            }
        }

        public override void Burst(BurstContext ctx)
        {
            Character target = SpellTargets.BurstTarget(ctx);
            if (target == null || ctx.Owner == null) return;
            float dmg = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (dmg <= 0f) return;

            Vector3 center = target.GetCenterPoint();
            if (!SpellHits.Deal(ctx.Owner, target, Aett.Tyr, new HitData.DamageTypes { m_fire = dmg }, 0f, center - ctx.Owner.transform.position)) return;
            SpellFx.PlayTinted(center, Quaternion.identity, Sun, 3f, 0.8f, "vfx_FireballHit", "fx_fireball_staff_explosion");
            SpellRunes.Proc(ctx, RuneId, target);
        }
    }
}
