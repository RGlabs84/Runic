using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>
    /// Perthro, "Lot-cup" (T5, M): casts the lots and grants ONE random self boon from a small pool
    /// (speed, might, stone-skin armor, vigor regen, warding). Each boon is a code-built ScaledStats whose
    /// strength scales with skill/class (the magnitude rides in skillLevel, clamped on the receiver to the largest
    /// legitimate cast/burst scale; the duration is the boon's own, never taken off the wire beyond it). Burst: a
    /// random weaker, shorter boon from a parallel "lesser" pool, preferring ones not already active so a burst
    /// never overwrites a cast boon.
    /// Bursts here scale by skill/class only: a percentage buff has no sensible "share of item damage".
    /// </summary>
    internal sealed class PerthroSpell : HeimdallSpell
    {
        public override string RuneId => "Perthro";

        private sealed class Boon
        {
            public string Key;          // "Swift"
            public string English;
            public string Tooltip;
            public string[] Icons;
            public System.Action<ScaledStats, float> Configure;  // (se, strength)
        }

        private ConfigEntry<float> _seconds, _burstSeconds, _burstPower;
        private ConfigEntry<float> _speed, _damage, _armor, _regen, _ward;

        private List<Boon> _boons;

        private static string CastName(Boon b) => "Runic_SE_Perthro" + b.Key;
        private static string BurstName(Boon b) => "Runic_SE_Perthro" + b.Key + "Lesser";

        public override void Init()
        {
            _seconds = RunicConfig.Synced(Section, "Seconds", 45f, "Duration of a cast boon.");
            _burstSeconds = RunicConfig.Synced(Section, "Burst Seconds", 10f, "Duration of a burst boon.");
            _burstPower = RunicConfig.Synced(Section, "Burst Strength", 0.5f, "Burst boons are this fraction of a cast boon, before skill/class scaling.");
            _speed = RunicConfig.Synced(Section, "Swift Speed", 0.2f, "Swift: movement speed bonus (0.2 = +20%).");
            _damage = RunicConfig.Synced(Section, "Might Damage", 0.15f, "Might: outgoing damage bonus (0.15 = +15%).");
            _armor = RunicConfig.Synced(Section, "Stone Armor", 15f, "Stone-skin: flat armor bonus.");
            _regen = RunicConfig.Synced(Section, "Vigor Regen", 0.6f, "Vigor: health and stamina regen bonus (0.6 = +60%).");
            _ward = RunicConfig.Synced(Section, "Ward Reduction", 0.15f, "Warding: fraction of incoming damage removed.");

            _boons = new List<Boon>
            {
                new Boon { Key = "Swift", English = "Lot of the Swift", Tooltip = "Fortune favours quick feet.",
                    Icons = new[] { "MeadHasty", "Feathers" }, Configure = (se, s) => se.BaseSpeed = s * _speed.Value },
                new Boon { Key = "Might", English = "Lot of Might", Tooltip = "Fortune favours the strong arm.",
                    Icons = new[] { "MeadStrength", "TrophyDraugr" }, Configure = (se, s) => se.BaseDamageDealt = s * _damage.Value },
                new Boon { Key = "Stone", English = "Lot of Stone", Tooltip = "Fortune hardens your hide.",
                    Icons = new[] { "Stone", "ShieldWood" }, Configure = (se, s) => se.BaseAddArmor = s * _armor.Value },
                new Boon { Key = "Vigor", English = "Lot of Vigor", Tooltip = "Fortune quickens your breath and blood.",
                    Icons = new[] { "MeadHealthMinor", "Honey" }, Configure = (se, s) => { se.BaseHealthRegenBonus = s * _regen.Value; se.BaseStaminaRegenBonus = s * _regen.Value; } },
                new Boon { Key = "Ward", English = "Lot of the Ward", Tooltip = "Fortune turns blows aside.",
                    Icons = new[] { "Crystal", "Resin" }, Configure = (se, s) => { se.BaseTakenReduction = s * _ward.Value; se.MaxTakenReduction = 0.5f; } },
            };

            RunicWords.Add("$runic_spell_perthro", "Lot-cup");
            foreach (Boon b in _boons)
            {
                string tok = "runic_se_perthro_" + b.Key.ToLowerInvariant();
                RunicWords.Add(tok, b.English);
                RunicWords.Add(tok + "_lesser", "Lesser " + b.English);
                RunicWords.Add(tok + "_tt", b.Tooltip);
            }

            RunicRegistry.AddItemStage("Heimdall Perthro effects", ItemStage);
        }

        private void ItemStage()
        {
            foreach (Boon b in _boons)
            {
                string tok = "$runic_se_perthro_" + b.Key.ToLowerInvariant();
                Build(CastName(b), tok, tok + "_tt", b, 1f, _seconds.Value, MaxCastPower);
                Build(BurstName(b), tok + "_lesser", tok + "_tt", b, Mathf.Clamp(_burstPower.Value, 0f, 1f), _burstSeconds.Value, MaxBurstScale);
            }
        }

        private static void Build(string assetName, string nameTok, string ttTok, Boon b, float strength, float seconds, float maxMagnitude)
        {
            SpellEffects.Ensure<ScaledStats>(assetName, se =>
            {
                se.m_name = nameTok;
                se.m_tooltip = ttTok;
                se.m_ttl = Mathf.Max(1f, seconds);
                se.BaseDuration = se.m_ttl;
                se.MaxDuration = se.m_ttl;          // boons always send their base duration
                se.MaxMagnitude = maxMagnitude;     // the largest legitimate skill/class scale
                se.m_startMessage = nameTok;
                se.m_startMessageType = MessageHud.MessageType.Center;
                b.Configure(se, strength);
                SpellEffects.BorrowIcon(se, b.Icons);
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            Boon b = _boons[Random.Range(0, _boons.Count)];
            SpellStatus.ApplyBaseDuration(ctx.Caster, SpellEffects.Hash(CastName(b)), SpellScaling.SpellPower(ctx));
            SpellFx.Play(ctx.Caster.GetCenterPoint(), "fx_shield_start_frost");
            SpellRunes.CastGlyph(ctx.Caster, RuneId);
            SpellRunes.Aura(ctx.Caster, RuneId, Mathf.Max(1f, _seconds.Value));
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            Character owner = ctx.Owner;
            if (owner == null || owner.IsDead() || owner.GetSEMan() == null) return;

            var free = new List<Boon>();
            foreach (Boon b in _boons)
            {
                if (owner.GetSEMan().HaveStatusEffect(SpellEffects.Hash(CastName(b)))) continue;
                if (owner.GetSEMan().HaveStatusEffect(SpellEffects.Hash(BurstName(b)))) continue;
                free.Add(b);
            }
            if (free.Count == 0) return;

            Boon pick = free[Random.Range(0, free.Count)];
            SpellStatus.ApplyBaseDuration(owner, SpellEffects.Hash(BurstName(pick)), SpellScaling.BurstScale(ctx));
            SpellRunes.Proc(ctx, RuneId);
        }
    }
}
