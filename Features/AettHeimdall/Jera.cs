using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>
    /// Jera, "Harvest" (T4, M): drains every foe around the caster and heals the caster by a share of the
    /// nominal damage. Damage is untyped (HitData m_damage) and sent with Character.Damage, which routes
    /// to each victim's owner; foes are filtered by SpellTargets (SpellKit.IsFoe: PvP + BaseAI.IsEnemy) and
    /// every hit is built by SpellHits. The heal uses the nominal amount of the hits actually sent, since
    /// remote resistances are not known on the caster's client.
    /// Burst: a small drain on the struck target.
    /// </summary>
    internal sealed class JeraSpell : HeimdallSpell
    {
        public override string RuneId => "Jera";

        private ConfigEntry<float> _damage, _radius, _healShare, _burstShare, _burstHealShare;
        private ConfigEntry<int> _maxTargets;

        public override void Init()
        {
            _damage = RunicConfig.Synced(Section, "Drain Damage", 20f, "Damage to each foe before skill/class scaling.");
            _radius = RunicConfig.Synced(Section, "Radius", 8f, "Drain radius around the caster.");
            _maxTargets = RunicConfig.Synced(Section, "Max Targets", 6, "Most foes drained per cast (nearest first).");
            _healShare = RunicConfig.Synced(Section, "Heal Share", 0.5f, "Caster heals this fraction of the total drained.");
            _burstShare = RunicConfig.Synced(Section, "Burst Drain Share", 0.12f, "Burst: drain = item power × this × skill/class.");
            _burstHealShare = RunicConfig.Synced(Section, "Burst Heal Share", 1f, "Burst: owner heals this fraction of the drain.");

            RunicWords.Add("$runic_spell_jera", "Harvest");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            var foes = SpellTargets.FoesInRange(caster, caster.transform.position, Mathf.Max(1f, _radius.Value), Mathf.Max(1, _maxTargets.Value));
            if (foes.Count == 0)
            {
                SpellMessages.Tell(caster, "$runic_heimdall_nofoes");
                return false;
            }

            float each = Mathf.Max(0f, _damage.Value) * SpellScaling.SpellPower(ctx);
            int drained = 0;
            foreach (Character foe in foes)
            {
                if (!SpellHits.Deal(caster, foe, Aett.Heimdall, new HitData.DamageTypes { m_damage = each })) continue;
                drained++;
                SpellFx.Play(foe.GetCenterPoint(), "vfx_blob_frost_hit");
                SpellRunes.Burst(foe.GetCenterPoint(), RuneId, 0.7f);
            }

            caster.Heal(each * drained * Mathf.Max(0f, _healShare.Value));
            SpellFx.Play(caster.transform.position, "vfx_Potion_health_medium");
            SpellRunes.CastGlyph(caster, RuneId);
            SpellRunes.Ring(caster.transform.position, RuneId, Mathf.Max(1f, _radius.Value));
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (!SpellTargets.IsLiveFoe(ctx.Owner, ctx.Target)) return;
            float drain = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (drain <= 0f) return;
            if (!SpellHits.Deal(ctx.Owner, ctx.Target, Aett.Heimdall, new HitData.DamageTypes { m_damage = drain })) return;
            ctx.Owner.Heal(drain * Mathf.Max(0f, _burstHealShare.Value));
            SpellFx.Play(ctx.Target.GetCenterPoint(), "vfx_blob_frost_hit");
            SpellRunes.Proc(ctx, RuneId);
        }
    }
}
