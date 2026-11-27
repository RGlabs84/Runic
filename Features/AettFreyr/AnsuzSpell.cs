using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Ansuz, "Odin's Word" (T5, M): a shout in a forward cone that staggers every foe in it and sends
    /// non-boss creatures fleeing. Burst: stagger the struck target.
    ///
    /// STAGGER: <see cref="SpellHits.Stagger"/> (zero damage, m_staggerMultiplier 100 forces Stagger() on the victim's
    /// owner in Character.RPC_Damage, 1.0.21 - BEFORE the PvP check, which is why the kit gates it on IsLiveFoe).
    /// Targets come from <see cref="SpellTargets.FoesInCone"/>.
    ///
    /// FEAR: AI state can only be changed by the creature's owner (ShadowsOfMidgard AlertDriver.cs:360-385).
    /// So fear is a status effect added by HASH (routes to the owner) and a MonsterAI.UpdateAI postfix
    /// (<see cref="FreyrPatches"/>, Priority.Last) that, on the owner only, overrides the movement with vanilla
    /// BaseAI.Flee away from the nearest player while the effect lasts. Bosses and tames are never feared;
    /// players are only staggered (there is no AI to scare). The fear's duration travels as the kit's itemLevel
    /// seconds (<see cref="SpellStatus.Apply(Character, int, float, float, bool)"/>), clamped on the owner to
    /// 3 x the configured duration (the old power cap).
    /// </summary>
    internal sealed class AnsuzSpell : FreyrSpellBase
    {
        public const string FearEffectName = "Runic_SE_AnsuzFear";
        private static int _fearHash;

        public static int FearHash => _fearHash != 0 ? _fearHash : (_fearHash = SpellEffects.Hash(FearEffectName));

        /// <summary>Rune bursts on at most this many shouted-at foes (additive runes: a crowd would bloom white).</summary>
        private const int MaxHitBursts = 5;

        private ConfigEntry<float> _range;
        private ConfigEntry<float> _angle;
        private ConfigEntry<float> _fearDuration;
        private ConfigEntry<bool> _staggerBosses;
        private ConfigEntry<float> _burstFearChance;

        public override string RuneId => "Ansuz";

        protected override void Bind()
        {
            _range = Cfg("Range", 12f, "Length of the shout's cone in metres (Mage set scales it with spell power).");
            _angle = Cfg("Cone Angle", 90f, "Full width of the cone in degrees.");
            _fearDuration = Cfg("Fear Duration", 4f, "Seconds a non-boss creature flees, before skill and Mage scaling.");
            _staggerBosses = Cfg("Stagger Bosses", false, "When on, the shout and burst also stagger bosses.");
            _burstFearChance = Cfg("Burst Fear Chance", 0f, "Chance (0-1) the burst also frightens a non-boss creature for 2 seconds.");
            RunicWords.Add(Tok + "_fear", "Terrified");
        }

        public override void ItemStage()
        {
            SpellEffects.Ensure<AnsuzFearEffect>(FearEffectName, se =>
            {
                se.m_name = Tok + "_fear";
                se.m_tooltip = "";
                se.m_ttl = FearSeconds;
                se.MaxDuration = FearSeconds * MaxFearPower;   // the old cap: power <= 3
            });
        }

        /// <summary>Largest power the fear duration could be stretched by (AnsuzFearEffect's old clamp).</summary>
        private const float MaxFearPower = 3f;

        private float FearSeconds => Mathf.Max(0.5f, _fearDuration.Value);

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null) return false;

            float power = SpellScaling.SpellPower(ctx);
            Vector3 origin = caster.transform.position;
            Vector3 fwd = ctx.AimDirection;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = caster.transform.forward;
            fwd.Normalize();
            float range = Mathf.Max(1f, _range.Value) * ClassBonuses.SpellPowerMultiplier(caster);
            float halfAngle = Mathf.Clamp(_angle.Value, 10f, 360f) * 0.5f;

            int hits = 0;
            float fearSeconds = FearSeconds * Mathf.Clamp(power, 0.1f, MaxFearPower);
            foreach (Character c in SpellTargets.FoesInCone(caster, origin, fwd, range, halfAngle, 0.5f))
            {
                Stagger(caster, c, _staggerBosses.Value);
                if (!(c is Player) && !c.IsBoss())
                    SpellStatus.Apply(c, FearHash, fearSeconds, 1f);
                if (hits < MaxHitBursts) SpellRunes.Burst(c.GetCenterPoint(), RuneId, 0.5f);
                hits++;
            }
            if (hits == 0) return false;   // nothing in the cone: don't spend the cooldown (like Jera/Sowilo/Isa)

            Vector3 mouth = caster.GetHeadPoint() + fwd * 0.5f;
            SpellFx.Play(mouth, Quaternion.LookRotation(fwd), "sfx_gdking_scream", "sfx_trollfire_roar", "sfx_lox_shout");
            SpellFx.Play(origin + fwd * 2f, Quaternion.LookRotation(fwd), "fx_eikthyr_forwardshockwave", "vfx_lox_groundslam");
            SpellRunes.CastGlyph(caster, RuneId, 0.9f, fwd);
            SpellRunes.Ring(origin, RuneId, 2.5f);
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            Character target = SpellTargets.BurstTarget(ctx);
            if (target == null || ctx.Owner == null) return;
            Stagger(ctx.Owner, target, _staggerBosses.Value);
            if (!(target is Player) && !target.IsBoss() && Random.value < _burstFearChance.Value)
                SpellStatus.Apply(target, FearHash, 2f, 1f);
            SpellFx.Play(target.GetCenterPoint(), Quaternion.identity, "vfx_HitSparks");
            SpellRunes.Proc(ctx, RuneId, target);
        }

        /// <summary>Forced stagger away from the attacker (live foes only, bosses only when allowed).</summary>
        private static void Stagger(Character attacker, Character target, bool bosses)
        {
            if (target.IsBoss() && !bosses) return;
            SpellHits.Stagger(attacker, target, Aett.Freyr, attacker.transform.position);
        }

        /// <summary>Owner-side fear driver, called from the MonsterAI.UpdateAI postfix.</summary>
        internal static void DriveFear(MonsterAI ai, float dt)
        {
            Character self = ai.m_character;
            if (self == null || self.IsBoss() || self.IsTamed() || ai.IsSleeping()) return;
            SEMan seman = self.GetSEMan();
            if (seman == null || !seman.HaveStatusEffect(FearHash)) return;

            Player from = Player.GetClosestPlayer(self.transform.position, 50f);
            if (from == null) return;
            ai.Flee(dt, from.transform.position);
        }
    }

    /// <summary>
    /// Marker effect for Ansuz's fear: the work happens in the MonsterAI.UpdateAI postfix on the creature's
    /// owner. A <see cref="ScaledStats"/> with no stats, so the duration the caster sends (itemLevel seconds) is
    /// clamped by <see cref="ScaledStats.MaxDuration"/> on the owner and never compounds on refresh.
    /// </summary>
    public class AnsuzFearEffect : ScaledStats
    {
    }
}
