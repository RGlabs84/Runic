using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>
    /// Gjallar Call (Algiz+Nauthiz bind-rune, T2, M): Heimdall's horn. Foes nearby turn on the caster for a few seconds and
    /// the caster gains armor and stagger resistance. Burst: a brief armor buff on the wearer.
    ///
    /// TAUNT goes through the creature's OWNER, like Dagaz's blind (AI state can only be changed by whoever owns the
    /// creature): a zero-damage spell hit carries the <see cref="SE_RunicTaunt"/> hash, duration and the caster as its
    /// attacker. Character.RPC_Damage runs on the victim's owner, adds the effect there, calls SetAttacker(caster), and the
    /// effect's own update (owner only) points MonsterAI at the caster every frame. Players, tames and (by default) bosses
    /// are never taunted; players have no AI to turn.
    /// SELF: <see cref="GjallarStats"/>, a <see cref="ScaledStats"/> with armor and a stagger-resistance field.
    /// </summary>
    internal sealed class GjallarCallSpell : HeimdallSpell
    {
        public override string RuneId => "GjallarCall";

        internal const string TauntName = "Runic_SE_GjallarTaunt";
        internal const string SelfName = "Runic_SE_Gjallar";
        internal const string BurstName = "Runic_SE_GjallarBurst";

        private ConfigEntry<float> _radius, _tauntSeconds, _armor, _stagger, _seconds, _burstShare, _burstSeconds, _burstMaxArmor;
        private ConfigEntry<bool> _bosses;

        public override void Init()
        {
            _radius = RunicConfig.Synced(Section, "Radius", 14f, "Foes within this many metres are taunted (Paladin set: x1.5).");
            _tauntSeconds = RunicConfig.Synced(Section, "Taunt Seconds", 6f, "Seconds a taunted creature fights the caster, before skill/class scaling.");
            _armor = RunicConfig.Synced(Section, "Armor Bonus", 30f, "Flat armor the caster gains, before skill/class scaling.");
            _stagger = RunicConfig.Synced(Section, "Stagger Resistance", 0.5f, "Share of stagger the caster shrugs off (0.5 = half), before skill/class scaling, capped at 90%.");
            _seconds = RunicConfig.Synced(Section, "Seconds", 12f, "How long the caster's armor and stagger resistance last.");
            _bosses = RunicConfig.Synced(Section, "Taunts Bosses", false, "When on, bosses are taunted too.");
            _burstShare = RunicConfig.Synced(Section, "Burst Armor Share", 0.12f, "Burst: armor added = item power x this x skill/class.");
            _burstSeconds = RunicConfig.Synced(Section, "Burst Seconds", 6f, "Burst: armor duration.");
            _burstMaxArmor = RunicConfig.Synced(Section, "Burst Max Armor", 80f, "Most armor one burst can add. Also the cap every machine applies to an armor amount received over the network.");

            RunicWords.Add("$runic_heimdall_gjallarcall_taunt", "Taunted");
            RunicWords.Add("$runic_heimdall_gjallarcall_taunt_tt", "Heimdall's horn rings out: you cannot look away from its bearer.");
            RunicWords.Add("$runic_heimdall_gjallarcall_se", "Gjallar Call");
            RunicWords.Add("$runic_heimdall_gjallarcall_se_tt", "The horn's blast steels you: more armor, and blows barely move you.");
            RunicWords.Add("$runic_heimdall_gjallarcall_burst", "Horn-Note");
            RunicWords.Add("$runic_heimdall_gjallarcall_burst_tt", "A brief layer of armor from your rune.");

            RunicRegistry.AddItemStage("Heimdall GjallarCall effects", ItemStage);
        }

        private float Seconds => Mathf.Max(1f, _seconds.Value);

        private float BurstMaxArmor => Mathf.Max(1f, _burstMaxArmor.Value);

        private void ItemStage()
        {
            SpellEffects.Ensure<SE_RunicTaunt>(TauntName, se =>
            {
                se.m_name = "$runic_heimdall_gjallarcall_taunt";
                se.m_tooltip = "$runic_heimdall_gjallarcall_taunt_tt";
                float seconds = Mathf.Max(1f, _tauntSeconds.Value);
                se.m_ttl = seconds;
                // The longest legitimate taunt: base seconds x the largest cast power.
                se.MaxSeconds = seconds * MaxCastPower;
                se.Bosses = _bosses.Value;
                SpellEffects.BorrowIcon(se, "Harpooned", "Burning", "Frost");
            });

            SpellEffects.Ensure<GjallarStats>(SelfName, se =>
            {
                se.m_name = "$runic_heimdall_gjallarcall_se";
                se.m_tooltip = "$runic_heimdall_gjallarcall_se_tt";
                se.m_ttl = Seconds;
                se.BaseDuration = Seconds;
                se.MaxDuration = Seconds;
                se.MaxMagnitude = MaxCastPower;
                se.BaseAddArmor = Mathf.Max(0f, _armor.Value);
                se.BaseStaggerResist = Mathf.Clamp01(_stagger.Value);
                SpellEffects.BorrowIcon(se, "ShieldIron", "ShieldWood", "FineWood");
            });

            SpellEffects.Ensure<ScaledStats>(BurstName, burst =>
            {
                burst.m_name = "$runic_heimdall_gjallarcall_burst";
                burst.m_tooltip = "$runic_heimdall_gjallarcall_burst_tt";
                burst.m_ttl = Mathf.Max(1f, _burstSeconds.Value);
                burst.BaseDuration = burst.m_ttl;
                burst.MaxDuration = burst.m_ttl;
                burst.BaseAddArmor = 1f;             // magnitude = the armor amount itself
                burst.MaxMagnitude = BurstMaxArmor;
                SpellEffects.BorrowIcon(burst, "ShieldIron", "ShieldWood", "FineWood");
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null) return false;

            float power = SpellScaling.SpellPower(ctx);
            float radius = SpellScaling.AllyRadius(caster, _radius.Value);
            Vector3 center = caster.transform.position;
            int hash = SpellEffects.Hash(TauntName);
            float seconds = Mathf.Max(1f, _tauntSeconds.Value) * power;
            bool bosses = _bosses.Value;

            int taunted = 0;
            foreach (Character c in SpellTargets.FoesInRange(caster, center, radius))
            {
                if (c is Player || c.IsTamed() || (c.IsBoss() && !bosses)) continue;
                // A zero-damage hit that carries the effect: RPC_Damage adds it on the creature's owner and tells it who
                // the attacker is (SE_RunicTaunt.SetAttacker). itemLevel is a short on the wire: clamp it.
                HitData hit = SpellHits.Make(caster, c, Aett.Heimdall, c.transform.position - center);
                hit.m_statusEffectHash = hash;
                hit.m_itemLevel = (short)Mathf.Clamp(SpellStatus.EncodeDuration(seconds), 1, short.MaxValue);
                hit.m_skillLevel = 1f;
                if (SpellHits.Send(caster, c, hit)) taunted++;
            }

            SpellStatus.ApplyBaseDuration(caster, SpellEffects.Hash(SelfName), power);

            SpellFx.Play(caster.GetHeadPoint(), Quaternion.identity, "sfx_goblinking_taunt", "sfx_fader_taunt");
            SpellFx.Play(center, Quaternion.identity, "fx_gjall_taunt", "fx_Fader_Roar");
            SpellFx.Play(caster.GetCenterPoint(), "fx_shield_start_frost");
            SpellRunes.CastGlyph(caster, RuneId, 1.1f, ctx.AimDirection);
            SpellRunes.Ring(center, RuneId, Mathf.Min(radius, 6f));
            SpellRunes.Aura(caster, RuneId, Seconds, SpellRunes.AuraScaleFor(caster));
            RunicConfig.LogDebug($"Heimdall: Gjallar Call taunted {taunted} foe(s).");
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (ctx.Owner == null || ctx.Owner.IsDead()) return;
            float armor = Mathf.Min(SpellScaling.BurstAmount(ctx, _burstShare.Value), BurstMaxArmor);
            if (armor < 1f) return;
            SpellStatus.ApplyBaseDuration(ctx.Owner, SpellEffects.Hash(BurstName), armor);
            SpellRunes.Proc(ctx, RuneId, ctx.FromArmor ? ctx.Owner : null);
        }
    }

    /// <summary>The caster's side of Gjallar Call: <see cref="ScaledStats"/> armor plus stagger resistance. SE_Stats'
    /// m_staggerModifier is a delta on the stagger a hit deals (Character.GetStaggerDamage via SEMan.ModifyStagger):
    /// -0.5 = half as much.</summary>
    public class GjallarStats : ScaledStats
    {
        /// <summary>Stagger shrugged off per magnitude 1.0 (0.5 = half). Clamped to 90% after scaling.</summary>
        public float BaseStaggerResist;

        protected override void ApplyMagnitude(float m)
        {
            base.ApplyMagnitude(m);
            m_staggerModifier = -Mathf.Clamp(BaseStaggerResist * m, 0f, 0.9f);
        }
    }

    /// <summary>
    /// A taunt. Lives on the creature's owner (status effects only run there): each update points that creature's MonsterAI at
    /// whoever taunted it (the attacker RPC_Damage hands to <see cref="SetAttacker"/>) and keeps its retarget timer from
    /// choosing someone else. Does nothing to players, tames, or bosses unless <see cref="Bosses"/> is set. The duration the
    /// caster sends is clamped here by <see cref="MaxSeconds"/>.
    /// </summary>
    public class SE_RunicTaunt : StatusEffect
    {
        /// <summary>Longest taunt accepted off the wire (set on the template every pass).</summary>
        public float MaxSeconds = 12f;
        /// <summary>Whether bosses can be taunted (config; set on the template every pass).</summary>
        public bool Bosses;

        private Character _taunter;

        public override void SetAttacker(Character attacker)
        {
            _taunter = attacker;
        }

        public override void SetLevel(int itemLevel, float skillLevel)
        {
            m_ttl = SpellStatus.DurationOf(itemLevel, m_ttl, MaxSeconds);
            base.SetLevel(itemLevel, skillLevel);
        }

        public override void UpdateStatusEffect(float dt)
        {
            base.UpdateStatusEffect(dt);
            if (m_character == null || m_character.m_nview == null || !m_character.m_nview.IsOwner()) return;
            if (_taunter == null || _taunter.IsDead() || m_character.IsTamed()) return;
            if (m_character.IsBoss() && !Bosses) return;
            if (!(m_character.GetBaseAI() is MonsterAI ai) || ai.IsSleeping()) return;
            if ((_taunter.transform.position - m_character.transform.position).sqrMagnitude > 60f * 60f) return;

            ai.m_targetCreature = _taunter;
            ai.m_targetStatic = null;
            ai.m_beenAtLastPos = false;
            // Hold the retarget timer past the taunt so FindEnemy cannot pick someone else mid-taunt.
            ai.m_updateTargetTimer = Mathf.Max(ai.m_updateTargetTimer, GetRemaningTime() + 0.1f);
            ai.SetAlerted(true);
        }
    }
}
