using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>
    /// Warden's Aegis (Algiz+Eihwaz bind-rune, T5, M): a damage-absorbing ward on EVERY ally in range, caster included, each
    /// smaller than an Elk-Ward. Burst: a small absorb shield on the wearer.
    ///
    /// Same machinery as Algiz: vanilla SE_Shield through <see cref="AlgizShield"/> (the receiver-side cap on the absorb
    /// amount that rides in skillLevel), applied by hash so it reaches remote allies' own copies. Separate effects from
    /// Algiz's, so an Aegis and an Elk-Ward can stand together. Never a damage spell: it touches allies only.
    /// </summary>
    internal sealed class WardensAegisSpell : HeimdallSpell
    {
        public override string RuneId => "WardensAegis";

        internal const string WardName = "Runic_SE_WardensAegis";
        internal const string BurstName = "Runic_SE_WardensAegisBurst";

        private ConfigEntry<float> _absorb, _seconds, _radius, _burstShare, _burstSeconds, _maxAbsorb;

        public override void Init()
        {
            _absorb = RunicConfig.Synced(Section, "Absorb", 45f, "Damage each ward absorbs before skill/class scaling (Elk-Ward: 80).");
            _seconds = RunicConfig.Synced(Section, "Seconds", 20f, "Ward duration (it also ends when broken).");
            _radius = RunicConfig.Synced(Section, "Radius", 15f, "Allies within this many metres are warded (Paladin set: x1.5).");
            _burstShare = RunicConfig.Synced(Section, "Burst Absorb Share", 0.3f, "Burst: absorb = item power x this x skill/class.");
            _burstSeconds = RunicConfig.Synced(Section, "Burst Seconds", 8f, "Burst shield duration.");
            _maxAbsorb = RunicConfig.Synced(Section, "Max Absorb", 250f, "Most damage one ward or burst shield can absorb. Also the cap every machine applies to an absorb amount received over the network.");

            RunicWords.Add("$runic_se_wardensaegis", "Warden's Aegis");
            RunicWords.Add("$runic_se_wardensaegis_tt", "A shared ward turns blows aside.");
            RunicWords.Add("$runic_se_wardensaegisburst", "Aegis-Flicker");
            RunicWords.Add("$runic_se_wardensaegisburst_tt", "A brief ward from your rune.");

            RunicRegistry.AddItemStage("Heimdall WardensAegis effects", ItemStage);
        }

        private float MaxAbsorb => Mathf.Max(1f, _maxAbsorb.Value);

        private void ItemStage()
        {
            Configure(WardName, "$runic_se_wardensaegis", "$runic_se_wardensaegis_tt", _seconds.Value);
            Configure(BurstName, "$runic_se_wardensaegisburst", "$runic_se_wardensaegisburst_tt", _burstSeconds.Value);
        }

        private void Configure(string assetName, string nameTok, string ttTok, float seconds)
        {
            SpellEffects.Ensure<AlgizShield>(assetName, se =>
            {
                se.m_name = nameTok;
                se.m_tooltip = ttTok;
                se.m_ttl = Mathf.Max(1f, seconds);
                se.m_ttlPerItemLevel = 0;
                se.m_absorbDamage = 0f;
                se.m_absorbDamagePerSkillLevel = 1f;   // skillLevel IS the absorb amount (see Algiz)
                se.m_absorbDamageWorldLevel = 0f;
                se.m_levelUpSkillOnBreak = Skills.SkillType.None;
                se.MaxAbsorb = MaxAbsorb;
                AlgizSpell.BorrowFromVanillaShield(se);
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null) return false;

            float radius = SpellScaling.AllyRadius(caster, _radius.Value);
            float absorb = Mathf.Clamp(_absorb.Value * SpellScaling.SpellPower(ctx), 1f, MaxAbsorb);
            int hash = SpellEffects.Hash(WardName);
            float seconds = Mathf.Max(1f, _seconds.Value);

            foreach (Player p in SpellTargets.AlliesInRange(caster, caster.transform.position, radius))
            {
                SpellStatus.ApplyBaseDuration(p, hash, absorb);
                SpellFx.Play(p.GetCenterPoint(), "fx_shield_start_frost");
                SpellRunes.Aura(p, RuneId, seconds, 0.8f);
            }

            SpellRunes.CastGlyph(caster, RuneId, 1f, ctx.AimDirection);
            SpellRunes.Ring(caster.transform.position, RuneId, radius);
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (ctx.Owner == null || ctx.Owner.IsDead()) return;
            float absorb = Mathf.Min(SpellScaling.BurstAmount(ctx, _burstShare.Value), MaxAbsorb);
            if (absorb < 1f) return;
            SpellStatus.ApplyBaseDuration(ctx.Owner, SpellEffects.Hash(BurstName), absorb);
            SpellFx.Play(ctx.Owner.GetCenterPoint(), "fx_shield_start_frost");
            SpellRunes.Proc(ctx, RuneId, ctx.FromArmor ? ctx.Owner : null);
        }
    }
}
