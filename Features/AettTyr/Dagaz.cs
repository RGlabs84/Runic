using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Dagaz, "Dawnbreak" (T6, M): a blinding flash around the caster. Every foe in range is staggered
    /// (zero-damage hit with m_staggerMultiplier >= 100, forced by Character.RPC_Damage on the victim's
    /// owner) and creatures are blinded: they drop their target and cannot pick a new one for a while.
    ///
    /// Losing a target only works on the creature's owner (ShadowsOfMidgard AlertDriver). The blind is
    /// therefore a status effect sent by hash: SEMan routes it to the owner, and its update clears the
    /// MonsterAI target there every frame. No extra RPC needed. Players (PvP) are only staggered.
    /// Burst: stagger the struck foe.
    /// </summary>
    public sealed class Dagaz : TyrSpell
    {
        public const string BlindName = "Runic_SE_Dagaz_Blind";

        private readonly ConfigEntry<float> _radius;
        private readonly ConfigEntry<float> _blind;
        private readonly ConfigEntry<bool> _bosses;

        public Dagaz() : base("Dagaz")
        {
            _radius = Cfg("Radius", 10f, "Flash radius in metres.");
            _blind = Cfg("Blind Duration", 5f, "Seconds a creature stays blind, before skill/class scaling.");
            _bosses = Cfg("Affect Bosses", false, "When off, bosses are neither staggered nor blinded (by the spell or the burst).");
        }

        internal override void BuildEffects()
        {
            SpellEffects.Ensure<SE_TyrBlind>(BlindName, se =>
            {
                se.m_name = "$runic_se_dagaz";
                se.m_tooltip = "$runic_se_dagaz_tip";
                se.m_ttl = _blind.Value;
            });
        }

        private bool Allowed(Character c) => _bosses.Value || !c.IsBoss();

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            Vector3 center = caster.transform.position;
            float seconds = _blind.Value * SpellScaling.SpellPower(ctx);
            int hash = SpellEffects.Hash(BlindName);

            foreach (Character c in SpellTargets.FoesInRange(caster, center, _radius.Value))
            {
                if (!Allowed(c)) continue;
                SpellHits.Stagger(caster, c, Aett.Tyr, center);
                if (!(c is Player)) SpellStatus.Apply(c, hash, seconds, 0f);
            }

            SpellFx.PlayTinted(caster.GetCenterPoint(), Aett.Tyr, "vfx_GodExplosion", "fx_redlightning_burst", "fx_eikthyr_stomp");
            SpellRunes.CastGlyph(caster, RuneId, 1.2f);
            SpellRunes.Ring(center, RuneId, _radius.Value);
            SpellRunes.Burst(caster.GetCenterPoint(), RuneId, 1.6f);
            SpellFx.Play(caster.transform.position, "sfx_staff_lightning_fire", "sfx_StaffLightning_fire");
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            // Weapon: the struck foe. Armor (DESIGN.md §3b): the attacker of the last hit, which may be null or already dead:
            // then the nearest foe to the wearer, or nobody. BurstTarget returns only live foes the owner may hurt.
            Character target = SpellTargets.BurstTarget(ctx);
            if (target == null || !Allowed(target))
            {
                if (ctx.FromArmor && ctx.Owner != null) SpellRunes.Proc(ctx, RuneId, ctx.Owner);   // the wearer still sees the dawn flicker
                return;
            }
            SpellHits.Stagger(ctx.Owner, target, Aett.Tyr, ctx.Owner.transform.position);
            SpellFx.Play(target.GetCenterPoint(), "fx_redlightning_burst", "vfx_HitSparks");
            SpellRunes.Proc(ctx, RuneId, ctx.FromArmor ? target : null);
        }
    }

    /// <summary>
    /// Blindness for creatures. Runs on the creature's owner (status effects only live on the owner's
    /// SEMan): each update drops MonsterAI's creature/static target and holds its retarget timer past the
    /// remaining blind time, so FindEnemy is not called until the blind ends. A hit during the blind may
    /// set a target again (MonsterAI.OnDamaged); the next update clears it.
    /// itemLevel carries the duration in tenths of a second (<see cref="SpellStatus"/>), clamped on this, the
    /// receiving, machine by SpellStatus.DurationOf (the synced "Max Status Duration").
    /// </summary>
    public class SE_TyrBlind : StatusEffect
    {
        private bool _calmed;

        public override void SetLevel(int itemLevel, float skillLevel)
        {
            m_ttl = SpellStatus.DurationOf(itemLevel, m_ttl);
            _calmed = false;
            base.SetLevel(itemLevel, skillLevel);
        }

        public override void UpdateStatusEffect(float dt)
        {
            base.UpdateStatusEffect(dt);
            if (m_character == null || m_character.m_nview == null || !m_character.m_nview.IsOwner()) return;
            if (!(m_character.GetBaseAI() is MonsterAI ai)) return;

            ai.m_targetCreature = null;
            ai.m_targetStatic = null;
            ai.m_beenAtLastPos = true;
            ai.m_updateTargetTimer = Mathf.Max(ai.m_updateTargetTimer, GetRemaningTime() + 0.1f);
            if (!_calmed)
            {
                _calmed = true;
                ai.SetAlerted(false);
            }
        }
    }
}
