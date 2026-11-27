using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>
    /// Sowilo, "Sunburst" (T8, L): a spirit nova around the caster. Spirit damage (HitData m_spirit) is
    /// vanilla's anti-undead type; on top of that, foes of Character.Faction.Undead take an extra multiplier.
    /// Damage goes through Character.Damage (routes to each victim's owner); foes filtered by
    /// SpellTargets (SpellKit.IsFoe: PvP + BaseAI.IsEnemy), hits built by SpellHits.
    /// Burst: a spirit hit on the struck target, same undead bonus.
    /// </summary>
    internal sealed class SowiloSpell : HeimdallSpell
    {
        public override string RuneId => "Sowilo";

        private ConfigEntry<float> _spirit, _radius, _undead, _push, _burstShare;
        private ConfigEntry<int> _maxTargets;

        public override void Init()
        {
            _spirit = RunicConfig.Synced(Section, "Spirit Damage", 90f, "Spirit damage to each foe before skill/class scaling.");
            _radius = RunicConfig.Synced(Section, "Radius", 12f, "Nova radius around the caster.");
            _undead = RunicConfig.Synced(Section, "Undead Multiplier", 2f, "Extra damage multiplier against Undead-faction foes.");
            _push = RunicConfig.Synced(Section, "Push Force", 40f, "Knockback on each foe.");
            _maxTargets = RunicConfig.Synced(Section, "Max Targets", 20, "Most foes hit per cast (nearest first).");
            _burstShare = RunicConfig.Synced(Section, "Burst Spirit Share", 0.3f, "Burst: spirit damage = item power × this × skill/class.");

            RunicWords.Add("$runic_spell_sowilo", "Sunburst");
        }

        private float UndeadFactor(Character c)
            => c != null && c.GetFaction() == Character.Faction.Undead ? Mathf.Max(1f, _undead.Value) : 1f;

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            Vector3 center = caster.transform.position;
            var foes = SpellTargets.FoesInRange(caster, center, Mathf.Max(1f, _radius.Value), Mathf.Max(1, _maxTargets.Value));
            if (foes.Count == 0)
            {
                SpellMessages.Tell(caster, "$runic_heimdall_nofoes");
                return false;
            }

            float each = Mathf.Max(0f, _spirit.Value) * SpellScaling.SpellPower(ctx);
            foreach (Character foe in foes)
            {
                if (SpellHits.Deal(caster, foe, Aett.Heimdall, new HitData.DamageTypes { m_spirit = each * UndeadFactor(foe) }, Mathf.Max(0f, _push.Value)))
                    SpellFx.Play(foe.GetCenterPoint(), "fx_DvergerMage_Ice_hit");
            }
            SpellFx.Play(center, "fx_fenring_icenova");
            SpellRunes.CastGlyph(caster, RuneId);
            SpellRunes.Ring(center, RuneId, Mathf.Max(1f, _radius.Value));
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (!SpellTargets.IsLiveFoe(ctx.Owner, ctx.Target)) return;
            float spirit = SpellScaling.BurstAmount(ctx, _burstShare.Value) * UndeadFactor(ctx.Target);
            if (spirit <= 0f) return;
            if (!SpellHits.Deal(ctx.Owner, ctx.Target, Aett.Heimdall, new HitData.DamageTypes { m_spirit = spirit })) return;
            SpellFx.Play(ctx.Target.GetCenterPoint(), "fx_DvergerMage_Ice_hit");
            SpellRunes.Proc(ctx, RuneId);
        }
    }
}
