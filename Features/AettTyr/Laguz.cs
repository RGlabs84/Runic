using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Laguz, "Undertow" (T2, S): a water wave in a cone ahead of the caster. Each foe in the cone takes a
    /// blunt hit with knockback (HitData.m_pushForce, applied by Character.ApplyPushback on the victim's
    /// owner) and vanilla Wet (HitData.m_statusEffectHash, added by RPC_Damage on the owner; a vanilla SE, so it is
    /// safe on a hit - only a ScaledStats must never ride there).
    /// Burst: Wet plus a small shove and splash on the struck foe.
    /// </summary>
    public sealed class Laguz : TyrSpell
    {
        private readonly ConfigEntry<float> _range;
        private readonly ConfigEntry<float> _halfAngle;
        private readonly ConfigEntry<float> _damage;
        private readonly ConfigEntry<float> _push;
        private readonly ConfigEntry<float> _burstShare;
        private readonly ConfigEntry<float> _burstPush;

        public Laguz() : base("Laguz")
        {
            _range = Cfg("Range", 9f, "Length of the wave cone in metres.");
            _halfAngle = Cfg("Cone Half Angle", 50f, "Half-width of the cone in degrees.");
            _damage = Cfg("Damage", 18f, "Blunt damage per foe, before skill/class scaling.");
            _push = Cfg("Knockback", 90f, "Push force per foe, before skill/class scaling.");
            _burstShare = Cfg("Burst Damage Share", 0.1f, "Burst blunt damage as a share of the item's power.");
            _burstPush = Cfg("Burst Knockback", 30f, "Burst push force, before skill/class scaling.");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            Vector3 origin = caster.transform.position;
            Vector3 fwd = ctx.AimDirection;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = caster.transform.forward;
            fwd.Normalize();

            float power = SpellScaling.SpellPower(ctx);
            float range = _range.Value;

            foreach (Character c in SpellTargets.FoesInCone(caster, origin, fwd, range, Mathf.Clamp(_halfAngle.Value, 5f, 180f)))
            {
                // Same 3D bound the old range query had (Character.GetCharactersInRange(origin, range + 1)), so the
                // flat cone does not reach foes far above or below the caster.
                if (Vector3.Distance(c.transform.position, origin) >= range + 1f) continue;
                Vector3 to = c.transform.position - origin;
                to.y = 0f;
                var damage = new HitData.DamageTypes { m_blunt = _damage.Value * power };
                HitData hit = SpellHits.Make(caster, c, Aett.Tyr, to.sqrMagnitude > 0.0001f ? to : fwd, damage, _push.Value * power);
                hit.m_statusEffectHash = SEMan.s_statusEffectWet;
                SpellHits.Send(caster, c, hit);
            }

            Quaternion rot = Quaternion.LookRotation(fwd);
            for (float d = 2f; d <= range; d += 3f)
            {
                SpellFx.Play(origin + fwd * d, rot, "fx_WaterImpact_Big", "vfx_WaterImpact_VikingShip", "vfx_MeadSplash");
                SpellRunes.Burst(origin + fwd * d + Vector3.up * 0.5f, RuneId, 0.7f);
            }
            SpellRunes.CastGlyph(caster, RuneId, 1f, fwd);
            SpellFx.Play(origin, rot, "sfx_land_water");
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            Character target = ctx.Target;
            if (!SpellTargets.IsLiveFoe(ctx.Owner, target)) return;
            var damage = new HitData.DamageTypes { m_blunt = SpellScaling.BurstAmount(ctx, _burstShare.Value) };
            // Zero direction: SpellHits.Make pushes from the owner toward the target (or along -target.forward).
            HitData hit = SpellHits.Make(ctx.Owner, target, Aett.Tyr, Vector3.zero, damage, _burstPush.Value * SpellScaling.BurstScale(ctx));
            hit.m_statusEffectHash = SEMan.s_statusEffectWet;
            SpellHits.Send(ctx.Owner, target, hit);
            SpellFx.Play(target.transform.position, "vfx_MeadSplash", "fx_WaterImpact_Big");
            SpellRunes.Proc(ctx, RuneId);
        }
    }
}
