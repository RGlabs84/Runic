using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>
    /// Eihwaz, "Yew Bark" (T2, M): self damage reduction. ScaledStats' taken-reduction scales every incoming hit down
    /// in StatusEffect.OnDamaged, which Character.RPC_Damage calls (via SEMan.OnDamaged) before armor and resistances;
    /// the magnitude (skill/class) scales the fraction, capped by Max Damage Reduction. Burst: a brief flat armor bonus
    /// (SE_Stats.m_addArmor) worth a share of the item's power; that magnitude is an AMOUNT, so its receiver-side cap is
    /// its own config (Burst Max Armor).
    /// </summary>
    internal sealed class EihwazSpell : HeimdallSpell
    {
        public override string RuneId => "Eihwaz";

        internal const string BarkName = "Runic_SE_Eihwaz";
        internal const string BurstName = "Runic_SE_EihwazBurst";

        private ConfigEntry<float> _reduction, _maxReduction, _seconds, _burstShare, _burstSeconds, _burstMaxArmor;

        public override void Init()
        {
            _reduction = RunicConfig.Synced(Section, "Damage Reduction", 0.25f, "Fraction of incoming damage removed, before skill/class scaling.");
            _maxReduction = RunicConfig.Synced(Section, "Max Damage Reduction", 0.6f, "Cap on the scaled reduction.");
            _seconds = RunicConfig.Synced(Section, "Seconds", 15f, "Duration.");
            _burstShare = RunicConfig.Synced(Section, "Burst Armor Share", 0.15f, "Burst: armor added = item power × this × skill/class.");
            _burstSeconds = RunicConfig.Synced(Section, "Burst Seconds", 6f, "Burst: armor duration.");
            _burstMaxArmor = RunicConfig.Synced(Section, "Burst Max Armor", 100f, "Burst: most armor one burst can add. Also the cap every machine applies to an armor amount received over the network.");

            RunicWords.Add("$runic_spell_eihwaz", "Yew Bark");
            RunicWords.Add("$runic_se_eihwaz", "Yew Bark");
            RunicWords.Add("$runic_se_eihwaz_tt", "Skin hard as yew. Incoming damage is reduced.");
            RunicWords.Add("$runic_se_eihwazburst", "Barkskin");
            RunicWords.Add("$runic_se_eihwazburst_tt", "A brief layer of bark armor.");

            RunicRegistry.AddItemStage("Heimdall Eihwaz effects", ItemStage);
        }

        private float Seconds => Mathf.Max(1f, _seconds.Value);

        private float BurstMaxArmor => Mathf.Max(1f, _burstMaxArmor.Value);

        private void ItemStage()
        {
            SpellEffects.Ensure<ScaledStats>(BarkName, bark =>
            {
                bark.m_name = "$runic_se_eihwaz";
                bark.m_tooltip = "$runic_se_eihwaz_tt";
                bark.m_ttl = Seconds;
                bark.BaseDuration = Seconds;
                bark.MaxDuration = Seconds;          // the cast always sends the base duration
                bark.MaxMagnitude = MaxCastPower;
                bark.BaseTakenReduction = Mathf.Clamp01(_reduction.Value);
                bark.MaxTakenReduction = Mathf.Clamp(_maxReduction.Value, 0f, 0.95f);
                SpellEffects.BorrowIcon(bark, "FineWood", "RoundLog", "Wood");
            });

            SpellEffects.Ensure<ScaledStats>(BurstName, burst =>
            {
                burst.m_name = "$runic_se_eihwazburst";
                burst.m_tooltip = "$runic_se_eihwazburst_tt";
                burst.m_ttl = Mathf.Max(1f, _burstSeconds.Value);
                burst.BaseDuration = burst.m_ttl;
                burst.MaxDuration = burst.m_ttl;
                burst.BaseAddArmor = 1f;             // magnitude = the armor amount itself
                burst.MaxMagnitude = BurstMaxArmor;
                SpellEffects.BorrowIcon(burst, "ShieldWood", "FineWood", "Wood");
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            SpellStatus.ApplyBaseDuration(ctx.Caster, SpellEffects.Hash(BarkName), SpellScaling.SpellPower(ctx));
            SpellFx.Play(ctx.Caster.GetCenterPoint(), "fx_shield_start_frost");
            SpellRunes.CastGlyph(ctx.Caster, RuneId);
            SpellRunes.Aura(ctx.Caster, RuneId, Seconds);   // bark's duration is not scaled
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (ctx.Owner == null) return;
            float armor = Mathf.Min(SpellScaling.BurstAmount(ctx, _burstShare.Value), BurstMaxArmor);
            if (armor < 1f) return;
            SpellStatus.ApplyBaseDuration(ctx.Owner, SpellEffects.Hash(BurstName), armor);
            SpellFx.Play(ctx.Owner.GetCenterPoint(), "fx_shield_start_frost");
            // On armor the burst's Point is where the wearer was hit: draw the rune on the wearer instead.
            SpellRunes.Proc(ctx, RuneId, ctx.FromArmor ? ctx.Owner : null);
        }
    }
}
