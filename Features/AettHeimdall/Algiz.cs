using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>
    /// Algiz, "Elk-Ward" (T6, M): a damage-absorbing ward on the aimed player ally, else on the caster.
    /// Built on vanilla SE_Shield (1.0.21): total absorb = m_absorbDamage + m_absorbDamagePerSkillLevel ×
    /// skillLevel (+ world-level term, zeroed here). With m_absorbDamage = 0 and PerSkillLevel = 1 the
    /// skillLevel argument IS the absorb amount; it travels in RPC_AddStatusEffect, so the caster's
    /// skill/class scaling reaches a remote ally's own copy. Because it comes off the wire, <see cref="AlgizShield"/>
    /// clamps it to the synced Max Absorb on the receiving machine before vanilla's SetLevel sees it (vanilla
    /// SE_Shield has no cap: a modified client could send an unbreakable ward). Duration is the template's m_ttl
    /// (m_ttlPerItemLevel = 0, so itemLevel cannot stretch it). Visuals borrowed from vanilla's staff shield.
    /// Burst: a small self shield worth a share of the item's power (separate effect, so it never
    /// refreshes a stronger cast ward).
    /// </summary>
    internal sealed class AlgizSpell : HeimdallSpell
    {
        public override string RuneId => "Algiz";

        internal const string WardName = "Runic_SE_Algiz";
        internal const string BurstName = "Runic_SE_AlgizBurst";

        private ConfigEntry<float> _absorb, _seconds, _range, _burstShare, _burstSeconds, _maxAbsorb;

        public override void Init()
        {
            _absorb = RunicConfig.Synced(Section, "Absorb", 80f, "Damage the ward absorbs before skill/class scaling.");
            _seconds = RunicConfig.Synced(Section, "Seconds", 30f, "Ward duration (it also ends when broken).");
            _range = RunicConfig.Synced(Section, "Ally Range", 25f, "Max distance to an aimed ally (× Paladin ally radius bonus). Otherwise the caster is warded.");
            _burstShare = RunicConfig.Synced(Section, "Burst Absorb Share", 0.5f, "Burst: absorb = item power × this × skill/class.");
            _burstSeconds = RunicConfig.Synced(Section, "Burst Seconds", 8f, "Burst shield duration.");
            _maxAbsorb = RunicConfig.Synced(Section, "Max Absorb", 400f, "Most damage one ward or burst shield can absorb. Also the cap every machine applies to an absorb amount received over the network.");

            RunicWords.Add("$runic_spell_algiz", "Elk-Ward");
            RunicWords.Add("$runic_se_algiz", "Elk-Ward");
            RunicWords.Add("$runic_se_algiz_tt", "The elk's horns turn blows aside.");
            RunicWords.Add("$runic_se_algizburst", "Elk-Horn");
            RunicWords.Add("$runic_se_algizburst_tt", "A brief ward from your rune.");

            RunicRegistry.AddItemStage("Heimdall Algiz effects", ItemStage);
        }

        private float MaxAbsorb => Mathf.Max(1f, _maxAbsorb.Value);

        private void ItemStage()
        {
            Configure(WardName, "$runic_se_algiz", "$runic_se_algiz_tt", _seconds.Value, MaxAbsorb);
            Configure(BurstName, "$runic_se_algizburst", "$runic_se_algizburst_tt", _burstSeconds.Value, MaxAbsorb);
        }

        private static void Configure(string assetName, string nameTok, string ttTok, float seconds, float maxAbsorb)
        {
            SpellEffects.Ensure<AlgizShield>(assetName, se =>
            {
                se.m_name = nameTok;
                se.m_tooltip = ttTok;
                se.m_ttl = Mathf.Max(1f, seconds);
                se.m_ttlPerItemLevel = 0;
                se.m_absorbDamage = 0f;
                se.m_absorbDamagePerSkillLevel = 1f;
                se.m_absorbDamageWorldLevel = 0f;
                se.m_levelUpSkillOnBreak = Skills.SkillType.None;
                se.MaxAbsorb = maxAbsorb;
                BorrowFromVanillaShield(se);
            });
        }

        /// <summary>Copies icon and effects from vanilla's own SE_Shield (the staff of protection's), including the
        /// shield-only break/hit effects SpellEffects.BorrowEffects does not cover. Retried every pass until the
        /// in-game ObjectDB (which has vanilla's status effects) provides one.</summary>
        internal static void BorrowFromVanillaShield(SE_Shield se)
        {
            if (se.m_icon != null || ObjectDB.instance == null) return;
            SE_Shield donor = null;
            foreach (StatusEffect s in ObjectDB.instance.m_StatusEffects)
            {
                if (!(s is SE_Shield sh) || sh == se || sh is AlgizShield || sh.name.StartsWith("Runic_")) continue;
                if (donor == null || sh.name.IndexOf("staff", System.StringComparison.OrdinalIgnoreCase) >= 0) donor = sh;
            }
            if (donor == null) return;
            se.m_icon = donor.m_icon;
            se.m_startEffects = donor.m_startEffects;
            se.m_stopEffects = donor.m_stopEffects;
            se.m_breakEffects = donor.m_breakEffects;
            se.m_hitEffects = donor.m_hitEffects;
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            Character target = caster;
            float range = SpellScaling.AllyRadius(caster, Mathf.Max(1f, _range.Value));
            if (ctx.AimTarget is Player ally && ally != caster && !ally.IsDead()
                && Vector3.Distance(caster.transform.position, ally.transform.position) <= range)
                target = ally;

            float absorb = Mathf.Clamp(_absorb.Value * SpellScaling.SpellPower(ctx), 1f, MaxAbsorb);
            SpellStatus.ApplyBaseDuration(target, SpellEffects.Hash(WardName), absorb);
            SpellFx.Play(target.GetCenterPoint(), "fx_shield_start_frost");
            SpellRunes.CastGlyph(caster, RuneId);
            // Lasts the ward's full time (the aura does not know when the shield breaks early).
            SpellRunes.Aura(target, RuneId, Mathf.Max(1f, _seconds.Value));
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (ctx.Owner == null || ctx.Owner.IsDead()) return;
            float absorb = Mathf.Min(SpellScaling.BurstAmount(ctx, _burstShare.Value), MaxAbsorb);
            if (absorb < 1f) return;
            SpellStatus.ApplyBaseDuration(ctx.Owner, SpellEffects.Hash(BurstName), absorb);
            // On armor the burst's Point is where the wearer was hit: draw the rune on the wearer instead.
            SpellRunes.Proc(ctx, RuneId, ctx.FromArmor ? ctx.Owner : null);
        }
    }

    /// <summary>
    /// Vanilla SE_Shield with a receiver-side cap on the absorb amount carried in skillLevel. SEMan calls SetLevel on
    /// the TARGET's machine with the values from RPC_AddStatusEffect, so the clamp runs where the shield lives. Uses the
    /// kit's MagnitudeOf (NaN/infinite/≤0 read as 1, then capped at <see cref="MaxAbsorb"/>).
    /// </summary>
    public class AlgizShield : SE_Shield
    {
        /// <summary>Largest absorb accepted off the wire (synced "Max Absorb"), set on the template every pass.</summary>
        public float MaxAbsorb = 400f;

        public override void SetLevel(int itemLevel, float skillLevel)
        {
            base.SetLevel(itemLevel, SpellStatus.MagnitudeOf(skillLevel, Mathf.Max(1f, MaxAbsorb)));
        }
    }
}
