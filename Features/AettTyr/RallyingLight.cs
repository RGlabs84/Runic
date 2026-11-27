using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Rallying Light (Berkano+Dagaz bind-rune, T8, L, Tyr's ultimate): every ally in range, caster included, is healed and
    /// cleansed of harmful effects, then takes 90% less damage for 3 seconds. Burst: none on a weapon (an ultimate); on armor
    /// a small heal on the wearer and allies close by plus a very brief damage reduction, so the inscription is never dead
    /// weight (DESIGN.md §3b: armor bursts only ever help the wearer and allies).
    ///
    /// HEAL: <c>Character.Heal</c> routes to the ally's owner. CLEANSE: a status effect by hash (<see cref="SE_RallyingPurge"/>)
    /// whose owner-side code removes the listed effects (the same recipe as Mending Light; no request to the server, see
    /// Freyr's Mending Light for why). DAMAGE REDUCTION: <see cref="ScaledStats"/> at a fixed magnitude of 1, so the 90% never
    /// scales past itself and the receiver clamps it.
    /// </summary>
    public sealed class RallyingLight : TyrSpell
    {
        public const string PurgeName = "Runic_SE_RallyingPurge";
        public const string ShieldName = "Runic_SE_RallyingShield";
        public const string BurstName = "Runic_SE_RallyingBurst";

        private const string DefaultCleanse = "Burning,Frost,Lightning,Poison,Spirit,Smoked,Tared,Wet,Harpooned,Immobilized,Slimed";

        private readonly ConfigEntry<float> _radius;
        private readonly ConfigEntry<float> _flat;
        private readonly ConfigEntry<float> _percent;
        private readonly ConfigEntry<float> _shieldSeconds;
        private readonly ConfigEntry<float> _shieldReduction;
        private readonly ConfigEntry<string> _cleanse;
        private readonly ConfigEntry<float> _burstShare;
        private readonly ConfigEntry<float> _burstRadius;
        private readonly ConfigEntry<float> _burstReduction;
        private readonly ConfigEntry<float> _burstSeconds;

        public RallyingLight() : base("RallyingLight")
        {
            _radius = Cfg("Radius", 20f, "Rally radius in metres (x Paladin ally radius).");
            _flat = Cfg("Heal Flat", 60f, "Flat health restored to every ally, before skill/class scaling.");
            _percent = Cfg("Heal Percent Of Max", 0.3f, "Extra heal as a fraction of each ally's maximum health, before skill/class scaling.");
            _shieldSeconds = Cfg("Reduction Seconds", 3f, "Seconds of heavy damage reduction after the heal.");
            _shieldReduction = Cfg("Damage Reduction", 0.9f, "Fraction of incoming damage removed during that time (0.9 = 90%). Fixed: it does not scale with skill.");
            _cleanse = RunicConfig.Synced(Section, "Cleansed Effects", DefaultCleanse,
                "Comma-separated status effect names (the effect's .name) the rally removes. Unknown names are ignored.");
            _burstShare = Cfg("Armor Burst Heal Share", 0.1f, "Armor burst: heal as a share of the armor piece's value.");
            _burstRadius = Cfg("Armor Burst Radius", 8f, "Armor burst: allies this close to the wearer share the heal, in metres.");
            _burstReduction = Cfg("Armor Burst Damage Reduction", 0.4f, "Armor burst: fraction of incoming damage removed for its short duration.");
            _burstSeconds = Cfg("Armor Burst Seconds", 2f, "Armor burst: seconds the reduction lasts.");
        }

        internal override void BuildEffects()
        {
            SpellEffects.Ensure<SE_RallyingPurge>(PurgeName, se =>
            {
                se.m_name = "$runic_se_rallyingpurge";
                se.m_tooltip = "";
                se.m_ttl = 0.6f;
                se.Names = _cleanse.Value;
                se.Notice = "$runic_msg_rallying_cleansed";
            });

            float seconds = Mathf.Max(0.5f, _shieldSeconds.Value);
            SpellEffects.Ensure<ScaledStats>(ShieldName, se =>
            {
                se.m_name = "$runic_se_rallyingshield";
                se.m_tooltip = "$runic_se_rallyingshield_tip";
                se.m_ttl = seconds;
                se.BaseDuration = seconds;
                se.MaxDuration = seconds;
                se.MaxMagnitude = 1f;                  // fixed strength: the magnitude cannot stretch the 90%
                se.BaseTakenReduction = Mathf.Clamp(_shieldReduction.Value, 0f, 0.95f);
                se.MaxTakenReduction = Mathf.Clamp(_shieldReduction.Value, 0f, 0.95f);
                SpellEffects.BorrowIcon(se, "ShieldIron", "SpearBronze", "GP_Moder");
            });

            float burstSeconds = Mathf.Max(0.5f, _burstSeconds.Value);
            SpellEffects.Ensure<ScaledStats>(BurstName, se =>
            {
                se.m_name = "$runic_se_rallyingburst";
                se.m_tooltip = "$runic_se_rallyingburst_tip";
                se.m_ttl = burstSeconds;
                se.BaseDuration = burstSeconds;
                se.MaxDuration = burstSeconds;
                se.MaxMagnitude = 1f;
                se.BaseTakenReduction = Mathf.Clamp(_burstReduction.Value, 0f, 0.6f);
                se.MaxTakenReduction = Mathf.Clamp(_burstReduction.Value, 0f, 0.6f);
                SpellEffects.BorrowIcon(se, "ShieldIron", "SpearBronze", "GP_Moder");
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            float power = SpellScaling.SpellPower(ctx);
            float radius = SpellScaling.AllyRadius(caster, _radius.Value);
            float seconds = Mathf.Max(0.5f, _shieldSeconds.Value);
            int purge = SpellEffects.Hash(PurgeName);
            int shield = SpellEffects.Hash(ShieldName);

            foreach (Player p in SpellTargets.AlliesInRange(caster, caster.transform.position, radius, includeCaster: true))
            {
                float amount = (Mathf.Max(0f, _flat.Value) + Mathf.Max(0f, _percent.Value) * p.GetMaxHealth()) * power;
                p.Heal(amount, true);
                SpellStatus.ApplyBaseDuration(p, purge);
                SpellStatus.ApplyBaseDuration(p, shield, 1f);
                SpellFx.Play(p.GetCenterPoint(), Quaternion.identity, "fx_DvergerMage_Support_hit", "vfx_HealthUpgrade");
                SpellRunes.Aura(p, RuneId, seconds, 1f);
            }

            SpellFx.PlayTinted(caster.transform.position, Aett.Tyr, "fx_GP_Activation", "fx_GP_Player");
            SpellFx.Play(caster.transform.position, Quaternion.identity, "fx_guardstone_activate", "vfx_odin_despawn");
            SpellFx.Play(caster.transform.position, "sfx_Potion_health_large", "sfx_Potion_health_medium");
            SpellRunes.CastGlyph(caster, RuneId, 1.3f, ctx.AimDirection);
            SpellRunes.Ring(caster.transform.position, RuneId, radius);
            SpellRunes.Burst(caster.GetCenterPoint(), RuneId, 1.6f);
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            // A weapon burst is none (DESIGN.md §4b). Only armor gets the small echo.
            Character owner = ctx.Owner;
            if (!ctx.FromArmor || owner == null || owner.IsDead()) return;

            float heal = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (heal > 0f)
            {
                foreach (Player p in SpellTargets.AlliesInRange(owner, owner.transform.position, Mathf.Max(1f, _burstRadius.Value)))
                {
                    p.Heal(heal, true);
                    SpellFx.Play(p.GetCenterPoint(), Quaternion.identity, "fx_DvergerMage_Support_hit", "vfx_HealthUpgrade");
                }
            }
            SpellStatus.ApplyBaseDuration(owner, SpellEffects.Hash(BurstName), 1f);
            SpellRunes.Proc(ctx, RuneId, owner);
        }
    }

    /// <summary>
    /// The cleanse of Rallying Light as a status effect (see Freyr's SE_MendingPurge for the reasoning): applied by hash, so
    /// SEMan routes it to the target's owner, and it acts in <see cref="SetLevel"/>, right after SEMan adds it (or refreshes
    /// it): the owner's own SEMan removes the listed effects, then this marker lapses. Never removed from inside
    /// UpdateStatusEffect, which would break SEMan.Update's index loop.
    /// </summary>
    public class SE_RallyingPurge : StatusEffect
    {
        /// <summary>Comma-separated status effect names to remove. Set on the template every pass from config.</summary>
        public string Names = "";
        /// <summary>Token shown (top left, on the cleansed player's own screen) when something was actually removed.</summary>
        public string Notice = "";

        private static readonly Dictionary<string, List<int>> Parsed = new Dictionary<string, List<int>>();

        public override void SetLevel(int itemLevel, float skillLevel)
        {
            base.SetLevel(itemLevel, skillLevel);
            if (m_character == null) return;
            SEMan seman = m_character.GetSEMan();
            if (seman == null) return;
            bool any = false;
            foreach (int hash in Parse(Names))
            {
                if (hash == NameHash()) continue;
                if (seman.RemoveStatusEffect(hash, quiet: true)) any = true;
            }
            if (any && !string.IsNullOrEmpty(Notice)) m_character.Message(MessageHud.MessageType.TopLeft, Notice);
        }

        private static List<int> Parse(string raw)
        {
            raw = raw ?? "";
            if (Parsed.TryGetValue(raw, out List<int> list)) return list;
            list = new List<int>();
            foreach (string part in raw.Split(','))
            {
                string n = part.Trim();
                if (n.Length > 0) list.Add(n.GetStableHashCode());
            }
            Parsed[raw] = list;
            return list;
        }
    }
}
