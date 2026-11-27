using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>
    /// Sirocco (Hagalaz+Perthro bind-rune, Wastes spell, S): a cone of scorching sand. Foes in it take fire and slash damage
    /// and lose their target for 2 seconds. Burst: a sand-burn hit (fire and slash) on the struck target.
    ///
    /// WASTES TWIST (DESIGN.md §4c, <see cref="WastesCompat"/> only): while a Wastes sandstorm is the current weather the
    /// cone reaches twice as far. <see cref="WastesCompat.IsSandstorm"/> reads the local client's weather, and the cast
    /// runs on the caster's client, so the answer is the caster's; it is false without The Wastes.
    ///
    /// LOSE TARGET goes through the creature's OWNER, like Dagaz's blind: a status effect by hash
    /// (<see cref="SE_LoseTarget"/>) whose update, on the owner only, clears the creature's target and holds its retarget
    /// timer. Players have no AI to blind (PvP foes only take the damage); bosses are spared unless configured.
    /// VISUALS: tinted vanilla sand and fire effects along the cone (networked or broadcast, so every peer sees them).
    /// </summary>
    internal sealed class SiroccoSpell : HeimdallSpell
    {
        public override string RuneId => "Sirocco";

        internal const string BlindName = "Runic_SE_SiroccoBlind";

        private static readonly Color Sand = new Color(0.95f, 0.72f, 0.38f);

        private ConfigEntry<float> _range, _halfAngle, _fire, _slash, _push, _blind, _burstShare;
        private ConfigEntry<int> _maxTargets;
        private ConfigEntry<bool> _bosses;

        public override void Init()
        {
            _range = RunicConfig.Synced(Section, "Range", 9f, "Length of the sand cone in metres (doubled in a Wastes sandstorm).");
            _halfAngle = RunicConfig.Synced(Section, "Cone Half Angle", 40f, "Half-width of the cone in degrees.");
            _fire = RunicConfig.Synced(Section, "Fire Damage", 28f, "Fire damage per foe before skill/class scaling.");
            _slash = RunicConfig.Synced(Section, "Slash Damage", 18f, "Slash damage per foe before skill/class scaling.");
            _push = RunicConfig.Synced(Section, "Push Force", 20f, "Knockback on each foe.");
            _blind = RunicConfig.Synced(Section, "Lose Target Seconds", 2f, "Seconds a creature loses its target and cannot pick a new one, before skill/class scaling.");
            _maxTargets = RunicConfig.Synced(Section, "Max Targets", 12, "Most foes hit per cast.");
            _bosses = RunicConfig.Synced(Section, "Affects Bosses", false, "When off, bosses take the damage but do not lose their target.");
            _burstShare = RunicConfig.Synced(Section, "Burst Share", 0.3f, "Burst: sand-burn damage = item power x this x skill/class (half fire, half slash).");

            RunicWords.Add("$runic_se_siroccoblind", "Sand-Blinded");
            RunicWords.Add("$runic_se_siroccoblind_tt", "Scorching sand in the eyes: no foe can be found.");
            RunicWords.Add("$runic_heimdall_sirocco_storm", "The sandstorm carries the sirocco twice as far.");

            RunicRegistry.AddItemStage("Heimdall Sirocco effects", ItemStage);
        }

        private float BlindSeconds => Mathf.Max(0.5f, _blind.Value);

        private void ItemStage()
        {
            SpellEffects.Ensure<SE_LoseTarget>(BlindName, se =>
            {
                se.m_name = "$runic_se_siroccoblind";
                se.m_tooltip = "$runic_se_siroccoblind_tt";
                se.m_ttl = BlindSeconds;
                se.MaxSeconds = BlindSeconds * MaxCastPower;
                se.Bosses = _bosses.Value;
                SpellEffects.BorrowIcon(se, "Smoked", "Burning", "Frost");
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null) return false;

            Vector3 origin = caster.transform.position;
            Vector3 fwd = ctx.AimDirection;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = caster.transform.forward;
            fwd.Normalize();

            float range = Mathf.Max(1f, _range.Value);
            bool storm = WastesCompat.IsSandstorm();
            if (storm) range *= 2f;

            float power = SpellScaling.SpellPower(ctx);
            var damage = new HitData.DamageTypes { m_fire = Mathf.Max(0f, _fire.Value) * power, m_slash = Mathf.Max(0f, _slash.Value) * power };
            int hash = SpellEffects.Hash(BlindName);
            float blind = BlindSeconds * power;

            int hits = 0;
            foreach (Character c in SpellTargets.FoesInCone(caster, origin, fwd, range, Mathf.Clamp(_halfAngle.Value, 5f, 180f)))
            {
                if (hits >= Mathf.Max(1, _maxTargets.Value)) break;
                if (Vector3.Distance(c.transform.position, origin) >= range + 1f + c.GetRadius()) continue;
                Vector3 to = c.transform.position - origin;
                to.y = 0f;
                SpellHits.Deal(caster, c, Aett.Heimdall, damage, _push.Value, to.sqrMagnitude > 0.0001f ? to : fwd);
                if (!(c is Player) && !c.IsTamed() && (_bosses.Value || !c.IsBoss()))
                    SpellStatus.Apply(c, hash, blind, 1f);
                SpellFx.Play(c.GetCenterPoint(), Quaternion.identity, "vfx_FireballHit", "fx_fenring_flames");
                hits++;
            }

            // The cone itself, for every peer: sand and flame every few metres, plus the rune.
            Quaternion rot = Quaternion.LookRotation(fwd);
            for (float d = 1.5f; d <= range; d += 3f)
            {
                SpellFx.PlayTinted(origin + fwd * d + Vector3.up * 0.4f, rot, Sand, 4f, 0.85f, "fx_ElakingMole_Sandcloud", "fx_fenring_burning_hand", "vfx_SawDust");
                if (d > 4f) SpellRunes.Burst(origin + fwd * d + Vector3.up * 0.6f, RuneId, 0.7f);
            }
            SpellFx.Play(origin, rot, "sfx_fenring_fireclaw", "sfx_trollfire_attack_slam_start");
            SpellRunes.CastGlyph(caster, RuneId, 1f, fwd);
            if (storm) SpellMessages.Tell(caster, "$runic_heimdall_sirocco_storm");
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (!SpellTargets.IsLiveFoe(ctx.Owner, ctx.Target)) return;
            float amount = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (amount <= 0f) return;
            var damage = new HitData.DamageTypes { m_fire = amount * 0.5f, m_slash = amount * 0.5f };
            if (!SpellHits.Deal(ctx.Owner, ctx.Target, Aett.Heimdall, damage, 0f, ctx.Target.transform.position - ctx.Owner.transform.position)) return;
            SpellFx.PlayTinted(ctx.Target.GetCenterPoint(), Quaternion.identity, Sand, 3f, 0.85f, "fx_ElakingMole_Sandcloud", "vfx_FireballHit");
            SpellRunes.Proc(ctx, RuneId);
        }
    }

    /// <summary>
    /// Makes a creature lose its target (Sirocco). Runs on the creature's owner (status effects only live there): each update
    /// drops MonsterAI's creature/static target and holds its retarget timer past the remaining time, so FindEnemy is not
    /// called until the effect ends. A hit during it may set a target again (MonsterAI.OnDamaged); the next update clears it.
    /// The duration the caster sends is clamped here by <see cref="MaxSeconds"/>. (The same idea as Tyr's Dagaz blind; each
    /// feature keeps its own copy, since features depend on Core only.)
    /// </summary>
    public class SE_LoseTarget : StatusEffect
    {
        /// <summary>Longest duration accepted off the wire (set on the template every pass).</summary>
        public float MaxSeconds = 5f;
        /// <summary>Whether bosses lose their target too (config; set on the template every pass).</summary>
        public bool Bosses;

        private bool _calmed;

        public override void SetLevel(int itemLevel, float skillLevel)
        {
            m_ttl = SpellStatus.DurationOf(itemLevel, m_ttl, MaxSeconds);
            _calmed = false;
            base.SetLevel(itemLevel, skillLevel);
        }

        public override void UpdateStatusEffect(float dt)
        {
            base.UpdateStatusEffect(dt);
            if (m_character == null || m_character.m_nview == null || !m_character.m_nview.IsOwner()) return;
            if (m_character.IsBoss() && !Bosses) return;
            if (!(m_character.GetBaseAI() is MonsterAI ai)) return;

            ai.m_targetCreature = null;
            ai.m_targetStatic = null;
            ai.m_beenAtLastPos = true;
            ai.m_updateTargetTimer = Mathf.Max(ai.m_updateTargetTimer, GetRemaningTime() + 0.1f);
            if (!_calmed)
            {
                _calmed = true;
                ai.SetAlerted(false);
            }
        }
    }
}
