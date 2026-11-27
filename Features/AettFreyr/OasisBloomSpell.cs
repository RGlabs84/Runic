using System.Collections;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Oasis Bloom (Fehu+Gebo bind-rune, Wastes spell, M): a spring ring planted at the caster's feet for 10 s. Every player
    /// inside it is healed a little each second. Burst: a small heal pulse on the wearer and allies close by; on armor it
    /// also slows heat build-up.
    ///
    /// WASTES TWIST (DESIGN.md §4c, <see cref="WastesCompat"/> only: no reference to The Wastes' assembly): inside the ring
    /// the vanilla heat meter cools, and when a player leaves it (or it ends) they get The Wastes' own heat-resistance
    /// effect for 180 s. The meter is <c>Character.m_lavaHeatLevel</c> on the LOCAL player (The Wastes' VanillaHeat.cs drives
    /// it through Character.UpdateLava), so nobody else's client can touch it. The multiplayer-correct way is therefore a
    /// status effect: the caster's client refreshes <see cref="SE_OasisCool"/> on every ally in the ring by hash (a short
    /// lifetime, renewed each second), and each affected player's OWN client, where the effect lives, cools their own meter
    /// and, when the effect lapses, grants their own resistance. Outside the Wastes (or without The Wastes installed) the
    /// effect cools nothing and grants nothing: the spell is just a heal ring.
    ///
    /// SEEN BY EVERYONE: the ring is timed on the caster's client; each second's heal is Character.Heal (routes to the
    /// target's owner) and every visual is a networked vanilla effect or a Core rune effect broadcast to every peer.
    /// </summary>
    internal sealed class OasisBloomSpell : FreyrSpellBase
    {
        public const string CoolName = "Runic_SE_OasisCool";
        public const string CoolBurstName = "Runic_SE_OasisCoolBurst";

        /// <summary>Seconds between ring ticks (and between refreshes of the cooling effect).</summary>
        private const float Tick = 1f;

        /// <summary>How long the cooling effect lingers after the last refresh: a leaver loses it this soon.</summary>
        private const float Linger = 2.5f;

        private ConfigEntry<float> _radius;
        private ConfigEntry<float> _duration;
        private ConfigEntry<float> _healPerSecond;
        private ConfigEntry<float> _cooling;
        private ConfigEntry<float> _resistSeconds;
        private ConfigEntry<float> _burstShare;
        private ConfigEntry<float> _burstRadius;
        private ConfigEntry<float> _burstCooling;
        private ConfigEntry<float> _burstCoolSeconds;

        public override string RuneId => "OasisBloom";

        protected override void Bind()
        {
            _radius = Cfg("Radius", 8f, "Radius of the spring ring in metres (Paladin set: x1.5).");
            _duration = Cfg("Duration", 10f, "Seconds the ring lasts.");
            _healPerSecond = Cfg("Heal Per Second", 6f, "Health each player in the ring regains per second, before skill and Mage scaling.");
            _cooling = Cfg("Heat Cooling Per Second", 0.15f, "Wastes only: how much of the heat meter (0 to 1; it burns above 0.7) the ring cools per second.");
            _resistSeconds = Cfg("Heat Resistance Seconds", 180f, "Wastes only: seconds of The Wastes' heat resistance a player gets on leaving the ring (0 = none).");
            _burstShare = Cfg("Burst Heal Share", 0.12f, "Burst heal as a share of the inscribed item's power.");
            _burstRadius = Cfg("Burst Radius", 6f, "Allies this close to the wearer share the burst heal, in metres.");
            _burstCooling = Cfg("Burst Heat Cooling Per Second", 0.04f, "Wastes only: how much the burst cools the heat meter per second (it only slows the build-up).");
            _burstCoolSeconds = Cfg("Burst Cooling Seconds", 8f, "Wastes only: how long the burst's cooling lasts.");

            RunicWords.Add(Tok + "_se", "Oasis");
            RunicWords.Add(Tok + "_se_tip", "A cool spring's breath: the heat of the Wastes loosens its hold.");
            RunicWords.Add(Tok + "_burst_se", "Oasis Breeze");
            RunicWords.Add(Tok + "_burst_se_tip", "A faint coolness slows the heat.");
        }

        public override void ItemStage()
        {
            SpellEffects.Ensure<SE_OasisCool>(CoolName, se =>
            {
                se.m_name = Tok + "_se";
                se.m_tooltip = Tok + "_se_tip";
                se.m_ttl = Linger;
                se.MaxSeconds = 30f;
                se.CoolPerSecond = Mathf.Max(0f, _cooling.Value);
                se.ResistSeconds = Mathf.Max(0f, _resistSeconds.Value);
                SpellEffects.BorrowIcon(se, "Wet", "Rested", "Frost");
            });
            SpellEffects.Ensure<SE_OasisCool>(CoolBurstName, se =>
            {
                se.m_name = Tok + "_burst_se";
                se.m_tooltip = Tok + "_burst_se_tip";
                se.m_ttl = Mathf.Max(1f, _burstCoolSeconds.Value);
                se.MaxSeconds = Mathf.Max(1f, _burstCoolSeconds.Value);
                se.CoolPerSecond = Mathf.Max(0f, _burstCooling.Value);
                se.ResistSeconds = 0f;   // only the ring grants resistance on leaving
                SpellEffects.BorrowIcon(se, "Wet", "Rested", "Frost");
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null || Plugin.Instance == null) return false;

            float radius = SpellScaling.AllyRadius(caster, _radius.Value);
            float duration = Mathf.Max(1f, _duration.Value);
            Vector3 center = caster.transform.position;
            float heal = Mathf.Max(0f, _healPerSecond.Value) * SpellScaling.SpellPower(ctx);

            SpellFx.Play(center, Quaternion.identity, "vfx_MeadSplash", "fx_WaterImpact_Big");
            SpellFx.Play(center, Quaternion.identity, "sfx_land_water", "sfx_dverger_heal_start");
            SpellRunes.CastGlyph(caster, RuneId, 0.9f, ctx.AimDirection);
            SpellRunes.Ring(center, RuneId, radius);

            Plugin.Instance.StartCoroutine(Spring(caster, center, radius, Mathf.Max(1, Mathf.RoundToInt(duration / Tick)), heal));
            return true;
        }

        private IEnumerator Spring(Player caster, Vector3 center, float radius, int ticks, float healPerTick)
        {
            int cool = SpellEffects.Hash(CoolName);
            for (int i = 0; i < ticks; i++)
            {
                if (caster == null || ZNetScene.instance == null) yield break;
                foreach (Player p in SpellTargets.AlliesInRange(caster, center, radius))
                {
                    if (healPerTick > 0f) p.Heal(healPerTick, true);
                    SpellStatus.Apply(p, cool, Linger, 1f);
                    SpellRunes.Aura(p, RuneId, Linger, 0.7f);
                }
                if (i % 3 == 2)
                {
                    SpellRunes.Ring(center, RuneId, radius);
                    SpellFx.Play(center, Quaternion.identity, "vfx_MeadSplash");
                }
                yield return new WaitForSeconds(Tick);
            }
        }

        public override void Burst(BurstContext ctx)
        {
            Character owner = ctx.Owner;
            if (owner == null || owner.IsDead()) return;

            float heal = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (heal > 0f)
            {
                // The wearer and the allies close by: never a foe, never the wearer's attacker.
                foreach (Player p in SpellTargets.AlliesInRange(owner, owner.transform.position, Mathf.Max(1f, _burstRadius.Value)))
                {
                    p.Heal(heal, true);
                    SpellFx.Play(p.GetCenterPoint(), Quaternion.identity, "fx_DvergerMage_Support_hit", "vfx_HealthUpgrade");
                }
            }
            if (ctx.FromArmor)
                SpellStatus.Apply(owner, SpellEffects.Hash(CoolBurstName), Mathf.Max(1f, _burstCoolSeconds.Value), 1f);
            SpellRunes.Proc(ctx, RuneId, ctx.FromArmor ? owner : null);
        }
    }

    /// <summary>
    /// The Oasis Bloom's cooling effect (see <see cref="OasisBloomSpell"/>). It lives on the affected player's OWN machine
    /// (status effects only run on their owner), so it can touch <c>Character.m_lavaHeatLevel</c>, which is the local
    /// player's heat meter: vanilla's day heat, which The Wastes extends to its own biome. While it runs in the Wastes the
    /// meter falls by <see cref="CoolPerSecond"/>; when it lapses after having cooled, the player gets
    /// <see cref="WastesCompat.HeatResistHash"/> for <see cref="ResistSeconds"/> (by hash: ObjectDB knows The Wastes' effect
    /// on every machine that runs it). Without The Wastes <see cref="WastesCompat.IsWastesAt"/> is always false, so both
    /// halves are no-ops. The duration the caster sends is clamped here.
    /// </summary>
    public class SE_OasisCool : StatusEffect
    {
        /// <summary>Heat meter units cooled per second (0..1 scale). Set on the template every pass from config.</summary>
        public float CoolPerSecond = 0.15f;
        /// <summary>Seconds of The Wastes' heat resistance granted when the effect lapses (0 = none).</summary>
        public float ResistSeconds = 180f;
        /// <summary>Longest duration accepted off the wire.</summary>
        public float MaxSeconds = 30f;

        private bool _cooled;
        private float _checkTimer;
        private bool _inWastes;

        public override void SetLevel(int itemLevel, float skillLevel)
        {
            m_ttl = SpellStatus.DurationOf(itemLevel, m_ttl, MaxSeconds);
            base.SetLevel(itemLevel, skillLevel);
        }

        public override void UpdateStatusEffect(float dt)
        {
            base.UpdateStatusEffect(dt);
            if (m_character == null || m_character != Player.m_localPlayer || CoolPerSecond <= 0f) return;

            // The biome lookup is cheap but not free: twice a second is plenty.
            _checkTimer -= dt;
            if (_checkTimer <= 0f)
            {
                _checkTimer = 0.5f;
                _inWastes = WastesCompat.IsWastesAt(m_character.transform.position);
            }
            if (!_inWastes) return;

            m_character.m_lavaHeatLevel = Mathf.Max(0f, m_character.m_lavaHeatLevel - CoolPerSecond * dt);
            _cooled = true;
        }

        public override void Stop()
        {
            base.Stop();
            try
            {
                if (!_cooled || ResistSeconds <= 0f) return;
                if (m_character == null || m_character != Player.m_localPlayer || m_character.IsDead()) return;
                SEMan seman = m_character.GetSEMan();
                if (seman == null) return;
                // We own the local player, so a fresh add hands back the new instance and its lifetime is ours to set; a
                // resistance already running keeps its own.
                StatusEffect resist = seman.AddStatusEffect(WastesCompat.HeatResistHash, true, 0, 0f);
                if (resist != null) resist.m_ttl = ResistSeconds;
            }
            catch (System.Exception ex)
            {
                RunicConfig.LogDebug("Runic Freyr: Oasis Bloom's heat resistance was not granted: " + ex.Message);
            }
        }
    }
}
