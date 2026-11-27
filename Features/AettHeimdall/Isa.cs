using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>
    /// Isa, "Ice Lock" (T1, M): roots the aimed foe in place. Burst: a short slow on the struck target.
    /// The root is a ScaledStats speed delta of −1 (SE_Stats.ModifySpeed: speed += base × m; clamped at 0) plus a
    /// jump delta of −1; it stops movement for creatures and players alike (Character movement funnels through
    /// SEMan.ApplyStatusEffectSpeedMods), but a rooted foe can still turn and swing. Applied by hash through
    /// SpellStatus so it reaches the target's owner: the caster sends the root's SECONDS (skill/class, boss factor),
    /// and the receiver clamps them to Root Seconds × the largest legitimate cast power (and the magnitude to 1), so a
    /// modified client cannot send an endless root.
    /// </summary>
    internal sealed class IsaSpell : HeimdallSpell
    {
        public override string RuneId => "Isa";

        internal const string RootName = "Runic_SE_Isa";
        internal const string SlowName = "Runic_SE_IsaSlow";

        private ConfigEntry<float> _rootSeconds, _bossFactor, _range, _slowAmount, _slowSeconds;

        public override void Init()
        {
            _rootSeconds = RunicConfig.Synced(Section, "Root Seconds", 4f, "Base root duration before skill/class scaling.");
            _bossFactor = RunicConfig.Synced(Section, "Boss Duration Factor", 0.3f, "Root duration multiplier against bosses (0 = bosses immune).");
            _range = RunicConfig.Synced(Section, "Range", 30f, "Maximum distance to the aimed target.");
            _slowAmount = RunicConfig.Synced(Section, "Burst Slow", 0.4f, "Burst: movement slow fraction (0.4 = 40% slower), scaled by skill/class, capped at 80%.");
            _slowSeconds = RunicConfig.Synced(Section, "Burst Slow Seconds", 3f, "Burst: slow duration.");

            RunicWords.Add("$runic_spell_isa", "Ice Lock");
            RunicWords.Add("$runic_se_isa", "Ice Lock");
            RunicWords.Add("$runic_se_isa_tt", "Frozen in place.");
            RunicWords.Add("$runic_se_isaslow", "Rime");
            RunicWords.Add("$runic_se_isaslow_tt", "Slowed by creeping ice.");

            RunicRegistry.AddItemStage("Heimdall Isa effects", ItemStage);
        }

        private float RootSeconds => Mathf.Max(0.5f, _rootSeconds.Value);

        private float SlowFraction => Mathf.Clamp01(_slowAmount.Value);

        /// <summary>Burst slow magnitude cap: the slow never exceeds 80%, so a burst never roots.</summary>
        private float MaxSlowMagnitude => 0.8f / Mathf.Max(0.05f, SlowFraction);

        private void ItemStage()
        {
            SpellEffects.Ensure<ScaledStats>(RootName, root =>
            {
                root.m_name = "$runic_se_isa";
                root.m_tooltip = "$runic_se_isa_tt";
                root.m_ttl = RootSeconds;
                root.BaseDuration = RootSeconds;
                // The longest root a real cast can send (boss factor > 1 is allowed by config).
                root.MaxDuration = RootSeconds * MaxCastPower * Mathf.Max(1f, _bossFactor.Value);
                root.MaxMagnitude = 1f;      // a root is all-or-nothing; the duration carries the scaling
                root.BaseSpeed = -1f;
                root.BaseJump = -1f;
                SpellEffects.BorrowIcon(root, "Frost");
                SpellEffects.BorrowEffects(root, "Frost");
            });

            SpellEffects.Ensure<ScaledStats>(SlowName, slow =>
            {
                slow.m_name = "$runic_se_isaslow";
                slow.m_tooltip = "$runic_se_isaslow_tt";
                slow.m_ttl = Mathf.Max(0.5f, _slowSeconds.Value);
                slow.BaseDuration = slow.m_ttl;
                slow.MaxDuration = slow.m_ttl;   // bursts always send the base duration
                slow.MaxMagnitude = MaxSlowMagnitude;
                slow.BaseSpeed = -SlowFraction;
                SpellEffects.BorrowIcon(slow, "Frost");
                SpellEffects.BorrowEffects(slow, "Frost");
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            Character target = ctx.AimTarget;
            if (!SpellTargets.IsLiveFoe(ctx.Caster, target)
                || Vector3.Distance(ctx.Caster.transform.position, target.transform.position) > _range.Value)
            {
                SpellMessages.Tell(ctx.Caster, "$runic_heimdall_notarget");
                return false;
            }

            // Power = duration multiplier: skill/class, reduced against bosses.
            float power = SpellScaling.SpellPower(ctx);
            if (target.IsBoss()) power *= Mathf.Max(0f, _bossFactor.Value);
            if (power <= 0.01f)
            {
                SpellMessages.Tell(ctx.Caster, "$runic_heimdall_notarget");
                return false;
            }

            SpellStatus.Apply(target, SpellEffects.Hash(RootName), RootSeconds * power, 1f);
            SpellFx.Play(target.GetCenterPoint(), "fx_iceshard_hit");
            SpellFx.Play(target.transform.position, "vfx_ice_hit");
            SpellRunes.CastGlyph(ctx.Caster, RuneId);
            SpellRunes.Burst(target.GetCenterPoint(), RuneId);
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (!SpellTargets.IsLiveFoe(ctx.Owner, ctx.Target)) return;
            // Magnitude scales the slow fraction (capped at 80% so a burst never roots).
            float magnitude = Mathf.Min(SpellScaling.BurstScale(ctx), MaxSlowMagnitude);
            SpellStatus.ApplyBaseDuration(ctx.Target, SpellEffects.Hash(SlowName), magnitude);
            SpellFx.Play(ctx.Target.GetCenterPoint(), "fx_iceshard_hit");
            SpellRunes.Proc(ctx, RuneId);
        }
    }
}
