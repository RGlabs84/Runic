using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Othala, "Homecoming" (T8, L): channel, then recall to your bed. No burst (utility rune).
    ///
    /// Checks at cast AND at completion: the world allows portals, Humanoid.IsTeleportable(false) (the ore
    /// rule; TortalPortal's filter patches this same method), a custom spawn point exists, and when that
    /// area is loaded a bed there is still yours (vanilla Game.FindSpawnPoint voids a spawn with no bed;
    /// a distant, unloaded bed cannot be checked from the client, so the profile point is trusted).
    /// Cast returns false (no cooldown) when any check fails.
    ///
    /// The channel is <see cref="SE_TyrRecall"/> on the caster. It cancels on damage, attacking, sitting/steering or
    /// moving away, and teleports ONLY from its own completion in UpdateStatusEffect, never from Stop (Stop also
    /// fires on death: the MistsofAvalor SE_AvalorRecall bug). A cancelled or failed recall shortens the
    /// cooldown to "Cancelled Cooldown": the SERVER owns cooldowns (DESIGN.md §7b), so the feature declares the rule
    /// with ServerRules.DeclareCancelCooldown and the client asks once with RunicAuthority.RequestCancelRefund.
    ///
    /// The trip is always TeleportTo(..., distantTeleport: true) (TortalPortal PortalUIManager.cs:1904 and
    /// CorpseRun.cs:992 precedent): a distant teleport waits for the destination area to load and settles on its
    /// floor, whereas a short (non-distant) one that finds no floor puts the player back where they started -
    /// after the channel and cooldown are already spent.
    /// </summary>
    public sealed class Othala : TyrSpell
    {
        public const string ChannelName = "Runic_SE_Othala";

        private static Othala _instance;

        private readonly ConfigEntry<float> _channel;
        private readonly ConfigEntry<float> _maxMove;
        private readonly ConfigEntry<float> _cancelCooldown;

        public Othala() : base("Othala")
        {
            _instance = this;
            _channel = Cfg("Channel Seconds", 5f, "Seconds to stand still before the recall.");
            _maxMove = Cfg("Max Move Distance", 2f, "Moving farther than this (metres) from where the channel began cancels it.");
            _cancelCooldown = Cfg("Cancelled Cooldown", 20f, "Cooldown left after a cancelled or failed recall, instead of the full one.");
        }

        /// <summary>Channel length actually used (the template, the cast's itemLevel and the refund window agree).</summary>
        private float ChannelSeconds => Mathf.Max(0.5f, _channel.Value);

        /// <summary>
        /// Server authority: after an approved Othala cast the server accepts ONE cancel refund within the channel plus
        /// 3 s (the reply's round trip and frame hitches; FEATURES.md "Cancel refund"). Read on the server from its own
        /// synced config. Called from AettTyrFeature.Init on every machine.
        /// </summary>
        internal void DeclareCancelRule()
            => ServerRules.DeclareCancelCooldown(RuneId, () => _cancelCooldown.Value, () => ChannelSeconds + 3f);

        internal override void BuildEffects()
        {
            SpellEffects.Ensure<SE_TyrRecall>(ChannelName, se =>
            {
                se.m_name = "$runic_se_othala";
                se.m_tooltip = "$runic_se_othala_tip";
                se.m_channel = ChannelSeconds;
                se.m_maxMove = Mathf.Max(0.25f, _maxMove.Value);
                se.m_ttl = se.m_channel + 1f;
                SpellEffects.BorrowIcon(se, "Rested", "Resting", "GP_TheElder");
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            Player p = ctx.Caster;
            int hash = SpellEffects.Hash(ChannelName);
            if (p.GetSEMan().HaveStatusEffect(hash)) return false;
            if (p.IsTeleporting() || p.IsDead()) return false;
            if (!CanRecall(p, out _, out string why))
            {
                SpellMessages.Tell(p, why);
                return false;
            }

            // The channel on the caster's own SEMan; itemLevel carries its length (SpellStatus encoding).
            SpellStatus.Apply(p, hash, ChannelSeconds, 0f);
            SpellFx.PlayTinted(p.transform.position, Aett.Tyr, "fx_GP_Activation", "vfx_Place_bed");
            SpellRunes.CastGlyph(p, RuneId);
            // Runes circle the caster for the channel. Cosmetic: a cancelled channel lets it run out on its own.
            SpellRunes.Aura(p, RuneId, ChannelSeconds);
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            // None (utility rune, DESIGN.md §4).
        }

        private static bool CanRecall(Player p, out Vector3 destination, out string why)
        {
            destination = Vector3.zero;
            why = null;
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoPortals))
            {
                why = "$runic_msg_othala_noportals";
                return false;
            }
            if (!p.IsTeleportable(false))
            {
                why = "$runic_msg_othala_items";
                return false;
            }
            PlayerProfile profile = Game.instance != null ? Game.instance.GetPlayerProfile() : null;
            if (profile == null || !profile.HaveCustomSpawnPoint())
            {
                why = "$runic_msg_othala_nobed";
                return false;
            }
            destination = profile.GetCustomSpawnPoint();
            if (ZNetScene.instance != null && ZNetScene.instance.IsAreaReady(destination))
            {
                Bed bed = FindCurrentBed();
                if (bed == null)
                {
                    why = "$runic_msg_othala_nobed";
                    return false;
                }
                destination = bed.GetSpawnPoint();
            }
            return true;
        }

        // Vanilla Game.FindBedNearby (1.0.21) is exactly this scan: the loaded bed that IsCurrent()
        // (yours, and its spawn point within 1 m of the profile's).
        private static Bed FindCurrentBed()
        {
            foreach (Bed bed in Object.FindObjectsByType<Bed>(FindObjectsSortMode.None))
                if (bed != null && bed.IsCurrent()) return bed;
            return null;
        }

        /// <summary>Called by the channel when it completes on the caster's own client.</summary>
        internal static void Complete(Player p)
        {
            if (p == null || p != Player.m_localPlayer || p.IsDead()) return;
            if (!CanRecall(p, out Vector3 dest, out string why))
            {
                SpellMessages.Tell(p, why);
                Refund();
                return;
            }
            Vector3 from = p.transform.position;
            // Always distant (see the class summary): never bounce back to the start after the cast is spent.
            if (!p.TeleportTo(dest, p.transform.rotation, distantTeleport: true))
            {
                SpellMessages.Tell(p, "$runic_msg_othala_failed");
                Refund();
                return;
            }
            SpellFx.PlayTinted(from, Aett.Tyr, "vfx_odin_despawn", "fx_GP_Activation");
            SpellRunes.Glyph(from + Vector3.up * 2.4f, "Othala", 1.2f);
            SpellRunes.Burst(from + Vector3.up * 1f, "Othala", 1.4f);
        }

        internal static void Cancelled(Player p, string why)
        {
            if (p == null || p != Player.m_localPlayer) return;
            SpellMessages.Tell(p, why);
            Refund();
        }

        // Ask the server to cut the remaining cooldown to "Cancelled Cooldown". The server applies the cooldown
        // multipliers, never lengthens what is left, accepts it once per approved cast inside the declared window,
        // and pushes the new cooldown to the mirror (DESIGN.md §7b "Othala refund").
        private static void Refund()
        {
            if (_instance == null) return;
            RunicAuthority.RequestCancelRefund(_instance.RuneId);
        }
    }

    /// <summary>
    /// Othala's channel, on the caster's own SEMan (the owner, so every callback here runs on that client).
    /// itemLevel carries the channel length in tenths of a second (SpellStatus encoding, clamped by DurationOf).
    /// </summary>
    public class SE_TyrRecall : StatusEffect
    {
        internal float m_channel = 5f;
        internal float m_maxMove = 2f;

        private Vector3 _start;
        private bool _finished;

        public override void Setup(Character character)
        {
            base.Setup(character);
            _start = character.transform.position;
            _finished = false;
        }

        public override void SetLevel(int itemLevel, float skillLevel)
        {
            m_channel = SpellStatus.DurationOf(itemLevel, m_channel);
            m_ttl = m_channel + 1f;
            base.SetLevel(itemLevel, skillLevel);
        }

        public override void OnDamaged(HitData hit, Character attacker)
        {
            base.OnDamaged(hit, attacker);
            if (!_finished && hit != null && hit.GetTotalDamage() > 0f)
                Cancel("$runic_msg_othala_hit");
        }

        public override void UpdateStatusEffect(float dt)
        {
            base.UpdateStatusEffect(dt);
            if (_finished) return;
            Player p = m_character as Player;
            if (p == null || p.m_nview == null || !p.m_nview.IsOwner() || p.IsDead())
            {
                _finished = true;
                return;
            }
            if (p.InAttack())
            {
                Cancel("$runic_msg_othala_attack");
                return;
            }
            // Sitting/steering: UpdateAttach would snap the player back to the seat after the teleport, wasting
            // the full cooldown (review 2026-11-17).
            if (p.IsAttached())
            {
                Cancel("$runic_msg_othala_moved");
                return;
            }
            Vector3 d = p.transform.position - _start;
            d.y = 0f;
            if (d.magnitude > m_maxMove)
            {
                Cancel("$runic_msg_othala_moved");
                return;
            }
            if (m_time >= m_channel)
            {
                _finished = true;
                Othala.Complete(p);
            }
        }

        public override bool IsDone() => _finished || base.IsDone();

        private void Cancel(string why)
        {
            _finished = true;
            Othala.Cancelled(m_character as Player, why);
        }
    }
}
