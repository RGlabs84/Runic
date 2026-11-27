using System.Text;
using UnityEngine;

namespace Wub_Runic.Core.Spells
{
    /// <summary>
    /// The one scaled SE_Stats for every aett (replacing Features/AettFreyr/RunicScaledStats.cs,
    /// Features/AettHeimdall/HeimdallStats.cs and Features/AettTyr/TyrEffects.cs SE_TyrStats). Encoding: see
    /// <see cref="SpellStatus"/> - itemLevel = duration in tenths of a second, skillLevel = magnitude, BOTH clamped on
    /// the receiving machine (HeimdallStats had no clamp at all: a modified client could send any root strength).
    ///
    /// Configure the TEMPLATE through the Base* fields (per magnitude 1.0) and <see cref="BaseDuration"/>; never the
    /// live vanilla fields they drive. SEMan.AddStatusEffect clones the template (MemberwiseClone), calls Setup, then
    /// SetLevel; a refresh calls ResetTime then SetLevel on the existing clone. SetLevel always recomputes from the
    /// Base* fields, so repeated refreshes never compound (HeimdallStats' rule), and it re-derives the heal-over-time
    /// ticks, which SE_Stats.Setup computes once and ResetTime never redoes (RunicScaledStats' fix: without it a
    /// refresh keeps the old, possibly exhausted, ticks and a changed duration).
    ///
    /// Reference fields (EffectLists, m_mods) stay shared with the template; nothing here mutates them.
    /// Create templates with <see cref="SpellEffects.Ensure{T}"/>.
    /// </summary>
    public class ScaledStats : SE_Stats
    {
        public const string TokenTaken = "$runic_spell_tt_taken";
        public const string TokenReduction = "$runic_spell_tt_reduction";
        public const string TokenDealt = "$runic_spell_tt_dealt";

        /// <summary>Seconds when the applier sends no duration (itemLevel 0). 0 = the template's m_ttl.</summary>
        [Header("__Runic ScaledStats__")]
        public float BaseDuration;
        /// <summary>Cap for a duration off the wire, seconds. 0 = the synced "Max Status Duration".</summary>
        public float MaxDuration;
        /// <summary>Cap for a magnitude off the wire. 0 = the synced "Max Status Magnitude". Set it when the magnitude is
        /// an amount (HP) rather than a multiplier.</summary>
        public float MaxMagnitude;

        // ---- per magnitude 1.0 -----------------------------------------------------------------------------------
        /// <summary>Total HP healed over <see cref="BaseHealthOverTimeDuration"/> (0 = the effect's duration).</summary>
        public float BaseHealthOverTime;
        public float BaseHealthOverTimeDuration;
        /// <summary>HP per m_tickInterval: negative = damage (SE_Stats' tick block; m_healthOverTime ignores negatives,
        /// DESIGN.md §9.5). Set m_tickInterval and m_hitType on the template.</summary>
        public float BaseHealthPerTick;
        public float BaseStaminaOverTime;
        public float BaseStaminaOverTimeDuration;
        /// <summary>Bonus over 1.0, e.g. 0.5 = +50% regen.</summary>
        public float BaseHealthRegenBonus;
        public float BaseStaminaRegenBonus;
        public float BaseEitrRegenBonus;
        /// <summary>Movement speed delta; -1 = rooted. Clamped to -1..+1.5 after scaling.</summary>
        public float BaseSpeed;
        /// <summary>Jump delta (m_jumpModifier.y); -1 = no jump. Clamped to -1..+2 after scaling.</summary>
        public float BaseJump;
        /// <summary>Negative = less drain, e.g. -0.3.</summary>
        public float BaseRunStaminaDrain;
        public float BaseJumpStamina;
        public float BaseAddArmor;
        /// <summary>Armor DELTA (armor *= 1 + m, DESIGN.md §9.1): -0.15 = -15%.</summary>
        public float BaseArmorMultiplier;
        /// <summary>Outgoing damage bonus, e.g. 0.15 = +15% (sets m_modifyAttackSkill = All, DESIGN.md §9.2).</summary>
        public float BaseDamageDealt;
        /// <summary>Extra damage taken from attacked hits, e.g. 0.2 = +20% (Tyr's Mark). Applied in OnDamaged on the
        /// owner before resistances and armour, like vanilla SE_Shield, so it also works on resistant creatures.</summary>
        public float BaseDamageTaken;
        /// <summary>Fraction of every incoming hit removed (Heimdall's Yew Bark), capped by <see cref="MaxTakenReduction"/>.</summary>
        public float BaseTakenReduction;
        public float MaxTakenReduction = 0.75f;

        // ---- live, per instance ------------------------------------------------------------------------------------
        public float Magnitude { get; private set; } = 1f;
        public float TakenBonus { get; private set; }
        public float TakenReduction { get; private set; }

        private bool _ttlCaptured;
        private float _templateTtl;

        public override void SetLevel(int itemLevel, float skillLevel)
        {
            base.SetLevel(itemLevel, skillLevel);

            // m_ttl on the clone equals the template's until the first SetLevel changes it: capture it once.
            if (!_ttlCaptured)
            {
                _templateTtl = m_ttl;
                _ttlCaptured = true;
            }
            float fallback = BaseDuration > 0f ? BaseDuration : _templateTtl;
            m_ttl = itemLevel > 0 || fallback > 0f ? SpellStatus.DurationOf(itemLevel, fallback, MaxDuration) : 0f;

            Magnitude = SpellStatus.MagnitudeOf(skillLevel, MaxMagnitude);
            ApplyMagnitude(Magnitude);
        }

        /// <summary>Recomputes every scaled vanilla field from the Base* fields. Override to add your own (call base).</summary>
        protected virtual void ApplyMagnitude(float m)
        {
            m_healthRegenMultiplier = Mathf.Max(0f, 1f + BaseHealthRegenBonus * m);
            m_staminaRegenMultiplier = Mathf.Max(0f, 1f + BaseStaminaRegenBonus * m);
            m_eitrRegenMultiplier = Mathf.Max(0f, 1f + BaseEitrRegenBonus * m);
            m_speedModifier = Mathf.Clamp(BaseSpeed * m, -1f, 1.5f);
            m_jumpModifier = new Vector3(0f, Mathf.Clamp(BaseJump * m, -1f, 2f), 0f);
            m_runStaminaDrainModifier = Mathf.Clamp(BaseRunStaminaDrain * m, -0.95f, 2f);
            m_jumpStaminaUseModifier = Mathf.Clamp(BaseJumpStamina * m, -0.95f, 2f);
            m_addArmor = BaseAddArmor * m;
            m_armorMultiplier = Mathf.Clamp(BaseArmorMultiplier * m, -0.9f, 3f);

            if (BaseDamageDealt != 0f)
            {
                m_modifyAttackSkill = Skills.SkillType.All;
                m_damageModifier = 1f + Mathf.Clamp(BaseDamageDealt * m, -0.9f, 3f);
            }

            TakenBonus = Mathf.Clamp(BaseDamageTaken * m, 0f, 3f);
            TakenReduction = Mathf.Clamp(BaseTakenReduction * m, 0f, Mathf.Clamp01(MaxTakenReduction));

            if (BaseHealthPerTick != 0f) m_healthPerTick = BaseHealthPerTick * m;

            // Stamina over time: SE_Stats.Setup sets the duration to m_ttl only when it is <= 0, before SetLevel moved
            // m_ttl, so derive it here from the base field.
            m_staminaOverTime = BaseStaminaOverTime * m;
            m_staminaOverTimeDuration = BaseStaminaOverTimeDuration > 0f ? BaseStaminaOverTimeDuration : m_ttl;

            // Heal over time: SE_Stats.Setup precomputes the tick count/amount once (1.0.21), ResetTime does not.
            m_healthOverTime = BaseHealthOverTime * m;
            if (m_healthOverTime > 0f && m_healthOverTimeInterval > 0f)
            {
                float duration = BaseHealthOverTimeDuration > 0f ? BaseHealthOverTimeDuration : m_ttl;
                m_healthOverTimeDuration = duration;
                m_healthOverTimeTicks = Mathf.Max(1f, duration / m_healthOverTimeInterval);
                m_healthOverTimeTickHP = m_healthOverTime / m_healthOverTimeTicks;
                m_healthOverTimeTimer = 0f;
            }
            else
            {
                m_healthOverTimeTicks = 0f;
            }
        }

        /// <summary>
        /// SEMan.OnDamaged runs in Character.RPC_Damage on the victim's owner, before resistances and armour (vanilla
        /// SE_Shield edits the hit here the same way). The mark only amplifies attacked hits with damage (not falls or
        /// ticks); the reduction applies to every hit.
        /// </summary>
        public override void OnDamaged(HitData hit, Character attacker)
        {
            base.OnDamaged(hit, attacker);
            if (hit == null) return;
            float mult = 1f;
            if (TakenBonus > 0f && hit.HaveAttacker() && hit.GetTotalDamage() > 0f) mult *= 1f + TakenBonus;
            if (TakenReduction > 0f) mult *= 1f - TakenReduction;
            if (!Mathf.Approximately(mult, 1f)) hit.ApplyModifier(mult);
        }

        public override string GetTooltipString()
        {
            var sb = new StringBuilder(base.GetTooltipString());
            if (TakenBonus > 0f)
                sb.Append('\n').Append(TokenTaken).Append(": <color=orange>+").Append(Mathf.RoundToInt(TakenBonus * 100f)).Append("%</color>");
            if (TakenReduction > 0f)
                sb.Append('\n').Append(TokenReduction).Append(": <color=orange>").Append(Mathf.RoundToInt(TakenReduction * 100f)).Append("%</color>");
            if (BaseDamageDealt != 0f && !Mathf.Approximately(m_damageModifier, 1f))
                sb.Append('\n').Append(TokenDealt).Append(": <color=orange>").Append(((m_damageModifier - 1f) * 100f).ToString("+0;-0")).Append("%</color>");
            return sb.ToString();
        }
    }
}
