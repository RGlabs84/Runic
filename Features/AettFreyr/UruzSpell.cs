using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Uruz, "Aurochs Rush" (T3, M): a short forward charge that knocks aside every foe it runs through.
    /// Burst: knockback on the struck target.
    ///
    /// The charge is a status effect on the caster (<see cref="UruzChargeEffect"/>), added by hash on the caster's
    /// own SEMan (the owner, so SEMan.AddStatusEffect returns the live instance): its ModifyWalkVelocity hook runs
    /// inside Character.UpdateWalking right before the body velocity is written (1.0.21), so it steers the caster
    /// cleanly on their own client, and every peer sees the motion through the normal ZSyncTransform. Knockback is
    /// a kit hit (<see cref="SpellHits.Make"/>, push and light blunt damage, live foes only) that routes to each
    /// victim's owner (RPC_Damage -> ApplyPushback).
    ///
    /// FALL-DAMAGE EXPLOIT (Rule-0 audit, confirmed): the charge used to reset m_maxAirAltitude and zero ALL fall
    /// damage, so casting it mid-fall cancelled the fall. Now the cast is refused unless the caster stands on the
    /// ground, not attached (helm, chair, bed), not on a ship, not swimming and not teleporting - Tyr's Ehwaz guard
    /// (Features/AettTyr/Ehwaz.cs) plus the attach rule of libs-Tools PLAYER-ATTACH-AND-AIRBORNE-FACTS.md - and the
    /// effect only forgives the charge's own hop: a drop below the altitude the charge started from hurts as usual.
    /// </summary>
    internal sealed class UruzSpell : FreyrSpellBase
    {
        public const string ChargeEffectName = "Runic_SE_UruzCharge";

        private ConfigEntry<float> _speed;
        private ConfigEntry<float> _duration;
        private ConfigEntry<float> _push;
        private ConfigEntry<float> _damage;
        private ConfigEntry<float> _hitRadius;
        private ConfigEntry<float> _burstPush;

        public override string RuneId => "Uruz";

        protected override void Bind()
        {
            _speed = Cfg("Charge Speed", 16f, "Charge speed in metres per second (a run is about 7).");
            _duration = Cfg("Charge Duration", 0.6f, "Seconds the charge lasts.");
            _push = Cfg("Knockback Force", 70f, "Push given to each foe the charge runs through, before skill and Mage scaling.");
            _damage = Cfg("Impact Damage", 15f, "Blunt damage to each foe the charge runs through, before skill and Mage scaling.");
            _hitRadius = Cfg("Hit Radius", 1.6f, "How close (metres) a foe must be to the charging caster to be hit.");
            _burstPush = Cfg("Burst Knockback Force", 40f, "Push of the burst, scaled by aett skill (not by item damage).");
            RunicWords.Add(Tok + "_cant", "No room to charge.");
        }

        public override void ItemStage()
        {
            // Registered so the hash resolves everywhere, even though only the caster ever adds it to themself.
            SpellEffects.Ensure<UruzChargeEffect>(ChargeEffectName, se =>
            {
                se.m_name = "";
                se.m_tooltip = "";
                se.m_ttl = Mathf.Clamp(_duration.Value, 0.1f, 3f);
                se.MaxDuration = 3f;
            });
        }

        /// <summary>Ehwaz's guard (Features/AettTyr/Ehwaz.cs) + IsAttachedToShip (PLAYER-ATTACH-AND-AIRBORNE-FACTS.md).</summary>
        private static bool CanCharge(Player caster)
            => !caster.IsDead() && !caster.IsAttached() && !caster.IsAttachedToShip() && caster.GetStandingOnShip() == null
               && !caster.IsTeleporting() && !caster.IsSwimming() && caster.IsOnGround()
               && !caster.IsEncumbered();

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null || SpellEffects.Get(ChargeEffectName) == null) return false;
            if (!CanCharge(caster))
            {
                SpellMessages.Tell(caster, Tok + "_cant");
                return false;
            }

            Vector3 dir = ctx.AimDirection;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = caster.transform.forward;
            dir.y = 0f;
            dir.Normalize();

            SEMan seman = caster.GetSEMan();
            int hash = SpellEffects.Hash(ChargeEffectName);
            seman.RemoveStatusEffect(hash, quiet: true);
            // By hash on our own SEMan: we own our character, so this returns the live instance.
            UruzChargeEffect live = seman.AddStatusEffect(hash, resetTime: true) as UruzChargeEffect;
            if (live == null) return false;

            float power = SpellScaling.SpellPower(ctx);
            live.Begin(dir, Mathf.Max(1f, _speed.Value), Mathf.Max(0.5f, _hitRadius.Value),
                _push.Value * power, Mathf.Max(0f, _damage.Value) * power, caster.transform.position.y);

            // A small hop unsticks the caster from slopes. The caster is grounded (CanCharge), so vanilla already holds
            // m_maxAirAltitude at their feet; it is NOT reset here (that reset was the fall-cancel exploit).
            caster.ForceJump(dir * _speed.Value + Vector3.up * 2f, effects: false);

            SpellFx.Play(caster.transform.position, Quaternion.LookRotation(dir), "vfx_lox_groundslam", "fx_eikthyr_stomp");
            SpellFx.Play(caster.transform.position, Quaternion.identity, "sfx_lox_shout", "sfx_lox_attack_stomp");
            SpellRunes.CastGlyph(caster, RuneId, 0.8f, dir);
            SpellRunes.Aura(caster, RuneId, live.m_ttl + 0.3f, 1.2f);   // runes stream off the charging caster
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            Character target = SpellTargets.BurstTarget(ctx);
            if (target == null || ctx.Owner == null) return;
            float push = Mathf.Max(0f, _burstPush.Value) * SpellScaling.BurstScale(ctx);
            Vector3 dir = target.transform.position - ctx.Owner.transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) dir = ctx.Owner.transform.forward;
            if (!Knock(ctx.Owner, target, dir.normalized, push, 0f)) return;
            SpellFx.Play(target.transform.position, Quaternion.identity, "vfx_HitSparks");
            SpellRunes.Proc(ctx, RuneId, target);
        }

        /// <summary>Push (and optional blunt damage) on a live foe; routes to its owner. Unblockable, dodgeable.</summary>
        internal static bool Knock(Character attacker, Character target, Vector3 dir, float push, float blunt)
        {
            HitData hit = SpellHits.Make(attacker, target, Aett.Freyr, dir, new HitData.DamageTypes { m_blunt = blunt }, push);
            hit.m_dodgeable = true;
            return SpellHits.Send(attacker, target, hit);
        }
    }

    /// <summary>
    /// The caster's charge. Only the caster adds it (to themself). Hidden from the HUD (no icon).
    /// It forgives only the fall its own hop adds: see <see cref="ModifyFallDamage"/>.
    /// </summary>
    public class UruzChargeEffect : ScaledStats
    {
        private Vector3 _dir;
        private float _speed;
        private float _radius;
        private float _push;
        private float _damage;
        private float _startY;
        private HashSet<Character> _hit;

        public void Begin(Vector3 dir, float speed, float radius, float push, float damage, float startY)
        {
            _dir = dir;
            _speed = speed;
            _radius = radius;
            _push = push;
            _damage = damage;
            _startY = startY;
            _hit = new HashSet<Character>();
        }

        public override void ModifyWalkVelocity(ref Vector3 vel)
        {
            base.ModifyWalkVelocity(ref vel);
            if (_speed <= 0f) return;
            float y = vel.y;
            vel = _dir * _speed;
            vel.y = Mathf.Min(y, 4f);
        }

        /// <summary>
        /// Character.UpdateGroundContact (1.0.21) computes fall damage from m_maxAirAltitude - y as
        /// Clamp01((h - 4) / 16) x 100. While the charge runs, the height is counted from where the charge STARTED
        /// (the lower of that and the real peak), so the hop never hurts but a ledge the charge runs off still does.
        /// It never raises the damage, and outside the charge vanilla applies untouched.
        /// </summary>
        public override void ModifyFallDamage(float baseDamage, ref float damage)
        {
            base.ModifyFallDamage(baseDamage, ref damage);
            if (m_character == null || _speed <= 0f) return;
            float y = m_character.transform.position.y;
            float height = Mathf.Min(m_character.m_maxAirAltitude, _startY) - y;
            float fromStart = height > 4f ? Mathf.Clamp01((height - 4f) / 16f) * 100f : 0f;
            if (fromStart < damage) damage = fromStart;
        }

        public override void UpdateStatusEffect(float dt)
        {
            base.UpdateStatusEffect(dt);
            if (_speed <= 0f || m_character == null || _hit == null) return;

            Vector3 center = m_character.transform.position + _dir * 0.6f;
            float r2 = _radius * _radius;
            foreach (Character c in SpellTargets.FoesInRange(m_character, center, _radius + 3f))
            {
                if (_hit.Contains(c)) continue;
                Vector3 d = c.transform.position - center;
                d.y *= 0.5f;   // forgiving vertically
                if (d.sqrMagnitude > r2 + c.GetRadius() * c.GetRadius()) continue;
                _hit.Add(c);

                // Shove sideways-forward: away from the charge line, mostly along it.
                Vector3 side = c.transform.position - m_character.transform.position;
                side.y = 0f;
                Vector3 push = (_dir * 0.7f + side.normalized * 0.5f).normalized;
                if (!UruzSpell.Knock(m_character, c, push, _push, _damage)) continue;
                SpellFx.Play(c.GetCenterPoint(), Quaternion.identity, "vfx_HitSparks");
                SpellRunes.Burst(c.GetCenterPoint(), "Uruz", 0.8f);
            }
        }
    }
}
