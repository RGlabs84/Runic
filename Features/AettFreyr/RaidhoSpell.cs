using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Raidho, "Swift Road" (T4, M): faster movement and cheaper running/jumping for every player in range.
    /// Burst: a short self speed boost.
    ///
    /// SE_Stats m_speedModifier / m_runStaminaDrainModifier / m_jumpStaminaUseModifier via
    /// <see cref="ScaledStats"/>, applied by hash (<see cref="SpellStatus.ApplyBaseDuration"/>) so remote allies get
    /// it with the caster's power as its magnitude, clamped on the receiver.
    /// </summary>
    internal sealed class RaidhoSpell : FreyrSpellBase
    {
        public const string EffectName = "Runic_SE_Raidho";
        public const string BurstEffectName = "Runic_SE_RaidhoBurst";

        private ScaledStats _se;

        private ConfigEntry<float> _radius;
        private ConfigEntry<float> _duration;
        private ConfigEntry<float> _speed;
        private ConfigEntry<float> _runDrain;
        private ConfigEntry<float> _jumpStamina;
        private ConfigEntry<float> _burstSpeed;
        private ConfigEntry<float> _burstDuration;

        public override string RuneId => "Raidho";

        protected override void Bind()
        {
            _radius = Cfg("Radius", 15f, "Players within this many metres receive Swift Road (Paladin set: x1.5).");
            _duration = Cfg("Duration", 45f, "Seconds Swift Road lasts.");
            _speed = Cfg("Move Speed Bonus", 0.12f, "Movement speed bonus, 0.12 = +12%, before skill and Mage scaling (capped at +150%).");
            _runDrain = Cfg("Run Stamina Drain", -0.3f, "Change to running stamina drain, -0.3 = 30% less, before scaling (capped at -95%).");
            _jumpStamina = Cfg("Jump Stamina", -0.2f, "Change to jump stamina cost, -0.2 = 20% less, before scaling.");
            _burstSpeed = Cfg("Burst Move Speed Bonus", 0.1f, "Burst speed bonus, scaled by aett skill (not by item damage).");
            _burstDuration = Cfg("Burst Duration", 5f, "Seconds the burst's speed lasts.");

            RunicWords.Add(Tok + "_se", "Swift Road");
            RunicWords.Add(Tok + "_se_tip", "Raidho speeds the road: faster feet, lighter breath.");
            RunicWords.Add(Tok + "_burst_se", "Swift Step");
            RunicWords.Add(Tok + "_burst_se_tip", "A brief burst of speed.");
        }

        public override void ItemStage()
        {
            _se = SpellEffects.Ensure<ScaledStats>(EffectName, se =>
            {
                se.m_name = Tok + "_se";
                se.m_tooltip = Tok + "_se_tip";
                se.m_ttl = Mathf.Max(1f, _duration.Value);
                se.BaseSpeed = _speed.Value;
                se.BaseRunStaminaDrain = _runDrain.Value;
                se.BaseJumpStamina = _jumpStamina.Value;
                se.MaxMagnitude = 3f;
                SpellEffects.BorrowIcon(se, "MeadHasty", "MeadStaminaMedium", "Feathers");
            });

            SpellEffects.Ensure<ScaledStats>(BurstEffectName, b =>
            {
                b.m_name = Tok + "_burst_se";
                b.m_tooltip = Tok + "_burst_se_tip";
                b.m_ttl = Mathf.Max(1f, _burstDuration.Value);
                b.BaseSpeed = _burstSpeed.Value;
                b.MaxMagnitude = 4f;
                SpellEffects.BorrowIcon(b, "MeadHasty", "MeadStaminaMedium", "Feathers");
            });
        }

        public override void SceneStage()
        {
            if (_se != null) _se.m_startEffects = SpellEffects.NetworkedEffects("vfx_Potion_stamina_medium");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null) return false;

            float power = SpellScaling.SpellPower(ctx);
            int hash = SpellEffects.Hash(EffectName);
            float radius = SpellScaling.AllyRadius(caster, _radius.Value);
            float duration = Mathf.Max(1f, _duration.Value);
            foreach (Player p in SpellTargets.AlliesInRange(caster, caster.transform.position, radius))
            {
                SpellStatus.ApplyBaseDuration(p, hash, power);
                SpellRunes.Aura(p, RuneId, duration);
            }

            SpellRunes.CastGlyph(caster, RuneId, 0.8f, ctx.AimDirection);
            SpellRunes.Ring(caster.transform.position, RuneId, radius);

            SpellFx.Play(caster.transform.position, Quaternion.identity, "fx_DvergerMage_Support_start", "vfx_offering");
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (ctx.Owner == null) return;
            SpellStatus.ApplyBaseDuration(ctx.Owner, SpellEffects.Hash(BurstEffectName), SpellScaling.BurstScale(ctx));
            SpellRunes.Proc(ctx, RuneId);
        }
    }
}
