using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Storm Surge (Laguz+Tiwaz bind-rune, T5, S): a lightning bolt on the foe under the crosshair. A foe that is WET takes
    /// double damage and is stunned. Burst: a lightning hit that hurts Wet foes more.
    ///
    /// WHY A STATUS EFFECT: whether a creature is Wet lives in its SEMan, and status effects exist only on the creature's
    /// OWNER (a remote peer cannot see them: only four attribute bits replicate, DESIGN.md §9.5). So the caster cannot test
    /// Wet. The bolt is therefore two things: the ordinary lightning hit (<see cref="SpellHits"/>), and a
    /// <see cref="SE_StormShock"/> sent by hash with the BONUS damage and the stun time. The effect lands on the owner,
    /// looks at its own Wet, and only then deals the bonus and stuns. Without Wet it lapses at once and does nothing.
    ///
    /// VISUALS: vanilla <c>lightningAOE</c> spawned on the foe through <see cref="SpellFx.Spawn"/> (networked, always
    /// removed), with its Aoe children removed from the owning instance so it hurts nobody (Thurisaz's recipe: the damage
    /// is the kit's filtered hit, not the prefab's Aoes, which would hit tames and neutral Dvergr).
    /// </summary>
    public sealed class StormSurge : TyrSpell
    {
        public const string ShockName = "Runic_SE_StormShock";

        private const string StrikePrefab = "lightningAOE";

        private readonly ConfigEntry<float> _range;
        private readonly ConfigEntry<float> _damage;
        private readonly ConfigEntry<float> _wetMultiplier;
        private readonly ConfigEntry<float> _stun;
        private readonly ConfigEntry<float> _push;
        private readonly ConfigEntry<float> _burstShare;
        private readonly ConfigEntry<float> _burstWetMultiplier;
        private readonly ConfigEntry<float> _maxBonus;

        public StormSurge() : base("StormSurge")
        {
            _range = Cfg("Max Range", 35f, "Farthest foe the bolt can strike, in metres.");
            _damage = Cfg("Lightning Damage", 46f, "Lightning damage of the bolt, before skill/class scaling.");
            _wetMultiplier = Cfg("Wet Damage Multiplier", 2f, "Total damage multiplier against a Wet foe (2 = double). The bonus lands on the foe's own machine, where its Wet is known.");
            _stun = Cfg("Wet Stun Seconds", 2f, "Seconds a Wet foe is stunned (rooted and staggered), before skill/class scaling. Bosses are never stunned.");
            _push = Cfg("Push Force", 10f, "Knockback of the bolt.");
            _burstShare = Cfg("Burst Share", 0.25f, "Burst lightning damage as a share of the item's power.");
            _burstWetMultiplier = Cfg("Burst Wet Damage Multiplier", 1.6f, "Burst damage multiplier against a Wet foe.");
            _maxBonus = Cfg("Max Wet Bonus Damage", 400f, "Most bonus damage a Wet foe takes from one bolt. Also the cap every machine applies to a bonus received over the network.");
        }

        internal override void BuildEffects()
        {
            SpellEffects.Ensure<SE_StormShock>(ShockName, se =>
            {
                se.m_name = "$runic_se_stormsurge";
                se.m_tooltip = "$runic_se_stormsurge_tip";
                se.m_ttl = 0.5f;
                se.MaxStunSeconds = Mathf.Max(0.5f, _stun.Value) * 2.5f;   // base x the largest legitimate cast power
                se.MaxBonus = Mathf.Max(1f, _maxBonus.Value);
                SpellEffects.BorrowIcon(se, "Lightning", "Wet", "Frost");
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            Character target = ctx.AimTarget;
            if (!SpellTargets.IsLiveFoe(caster, target)) target = SpellTargets.NearestFoe(caster, ctx.AimPoint, 4f);
            if (target == null || (target.transform.position - caster.transform.position).sqrMagnitude > _range.Value * _range.Value)
            {
                SpellMessages.Tell(caster, "$runic_msg_tyr_notarget");
                return false;
            }

            float power = SpellScaling.SpellPower(ctx);
            float damage = Mathf.Max(0f, _damage.Value) * power;
            Vector3 center = target.GetCenterPoint();
            Strike(caster, target, damage, Mathf.Max(1f, _wetMultiplier.Value), Mathf.Max(0f, _stun.Value) * power, _push.Value);

            GameObject bolt = SpellFx.Spawn(target.transform.position, SpellFx.RandomYaw(), 8f, 1f, StrikePrefab);
            if (bolt != null)
                foreach (Aoe aoe in bolt.GetComponentsInChildren<Aoe>(true)) Object.DestroyImmediate(aoe);
            SpellFx.Play(center, Quaternion.identity, "fx_lightningweapon_hit", "fx_lightningstaffprojectile_hit");
            SpellFx.Play(caster.GetEyePoint(), Quaternion.identity, "sfx_staff_lightning_fire", "sfx_StaffLightning_fire");
            SpellRunes.CastGlyph(caster, RuneId, 0.8f, ctx.AimDirection);
            SpellRunes.Burst(center, RuneId, 1f);
            return true;
        }

        /// <summary>The bolt plus the Wet rider. False if the target is not a living foe.</summary>
        private bool Strike(Character attacker, Character target, float damage, float wetMultiplier, float stunSeconds, float push)
        {
            Vector3 dir = target.transform.position - attacker.transform.position;
            if (!SpellHits.Deal(attacker, target, Aett.Tyr, new HitData.DamageTypes { m_lightning = damage }, push, dir)) return false;
            float bonus = Mathf.Min(damage * Mathf.Max(0f, wetMultiplier - 1f), Mathf.Max(1f, _maxBonus.Value));
            if (bonus > 0f || stunSeconds > 0f)
                SpellStatus.Apply(target, SpellEffects.Hash(ShockName), stunSeconds, Mathf.Max(0.01f, bonus));
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            Character target = SpellTargets.BurstTarget(ctx);
            if (target == null || ctx.Owner == null) return;
            float dmg = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (dmg <= 0f) return;

            // The burst stuns nobody: damage only, with the Wet bonus.
            if (!Strike(ctx.Owner, target, dmg, Mathf.Max(1f, _burstWetMultiplier.Value), 0f, 3f)) return;
            SpellFx.Play(target.GetCenterPoint(), Quaternion.identity, "fx_lightningweapon_hit", "fx_chainlightning_hit");
            SpellRunes.Proc(ctx, RuneId, target);
        }
    }

    /// <summary>
    /// The Wet rider of Storm Surge. Lives on the struck creature's OWNER (status effects only run there), where its Wet is
    /// known. <see cref="SetLevel"/> (called by SEMan right after the effect is added, or refreshed) decides everything:
    /// a Wet target takes <c>skillLevel</c> more lightning damage and, for <c>itemLevel</c> tenths of a second, is staggered
    /// and rooted (bosses only take the damage); a dry one gets nothing and the marker lapses. Both numbers come off the
    /// wire, so both are clamped here (<see cref="MaxBonus"/>, <see cref="MaxStunSeconds"/>).
    /// </summary>
    public class SE_StormShock : StatusEffect
    {
        /// <summary>Largest bonus damage accepted off the wire (set on the template every pass).</summary>
        public float MaxBonus = 400f;
        /// <summary>Longest stun accepted off the wire, seconds (set on the template every pass).</summary>
        public float MaxStunSeconds = 5f;

        private bool _stunned;

        public override void SetLevel(int itemLevel, float skillLevel)
        {
            base.SetLevel(itemLevel, skillLevel);
            _stunned = false;
            m_ttl = 0.3f;
            if (m_character == null || m_character.IsDead()) return;
            SEMan seman = m_character.GetSEMan();
            if (seman == null || !seman.HaveStatusEffect(SEMan.s_statusEffectWet)) return;

            float bonus = SpellStatus.MagnitudeOf(skillLevel, MaxBonus);
            // MagnitudeOf reads 0 as 1; the caster always sends a real bonus, so only a malformed one lands here.
            var hit = new HitData
            {
                m_point = m_character.GetCenterPoint(),
                m_hitType = HitData.HitType.Undefined,
                m_blockable = false,
                m_dodgeable = false,
            };
            hit.m_damage.m_lightning = bonus;
            m_character.Damage(hit);

            Vector3 at = m_character.GetCenterPoint();
            SpellFx.Play(at, Quaternion.identity, "fx_redlightning_burst", "fx_lightningweapon_hit");

            float stun = itemLevel > 0 ? SpellStatus.DurationOf(itemLevel, 0f, MaxStunSeconds) : 0f;
            if (stun > 0f && !m_character.IsBoss() && !m_character.IsDead())
            {
                _stunned = true;
                m_ttl = stun;
                m_character.Stagger(Vector3.zero);
            }
        }

        public override void ModifySpeed(float baseSpeed, ref float speed, Character character, Vector3 dir)
        {
            if (_stunned) speed = 0f;
        }
    }
}
