using System;
using System.Collections.Generic;

namespace Wub_Runic.Core.Authority
{
    /// <summary>Reason tokens the server sends with a refusal. Show one with
    /// <c>"$runic_refuse_" + reason</c> (Core registers English text for each).</summary>
    public static class RefuseReason
    {
        public const string None = "";
        public const string NotReady = "not_ready";        // the server doesn't know this character yet (just joined): retry
        public const string Timeout = "timeout";           // no answer within a few seconds (client-side)
        public const string Offline = "offline";           // not in a world
        public const string UnknownRune = "unknown_rune";
        public const string NoSpell = "no_spell";          // rune has no ISpell registered on the server
        public const string NotLearned = "not_learned";
        public const string SkillLow = "skill_low";        // the server's aett level is below AettSkills.RequiredLevel(tier)
        public const string Cooldown = "cooldown";         // CastVerdict.Cooldown holds the seconds left
        public const string NoBook = "no_book";            // no spellbook in the trinket slot (character ZDO)
        public const string Dead = "dead";
        public const string Busy = "busy";                 // requests too fast
        public const string RateLimited = "rate_limited";
        public const string AlreadyKnown = "already_known";
        public const string NoStation = "no_station";      // no Runic station within InscribeStationRange
    }

    /// <summary>The server's answer to <see cref="RunicAuthority.RequestCast"/>.</summary>
    public sealed class CastVerdict
    {
        /// <summary>Pass to <see cref="RunicAuthority.VoidCast"/> if the spell then does not fire.</summary>
        public int Seq;
        public string RuneId;
        public bool Approved;
        /// <summary>A <see cref="RefuseReason"/> token when refused.</summary>
        public string Reason = "";
        /// <summary>Server's aett skill factor 0..1 (floor(level)/100). Use it for SpellContext.SkillFactor.</summary>
        public float SkillFactor;
        /// <summary>Approved: the cooldown the server started. Refused for cooldown: the seconds left.</summary>
        public float Cooldown;
        /// <summary>Server's aett level (integer), for "needs level N" messages.</summary>
        public int Level;
    }

    public enum LearnOutcome
    {
        Learned,
        AlreadyKnown,
        UnknownRune,
        NotReady,
        RateLimited,
        Timeout
    }

    /// <summary>The server's answer to <see cref="RunicAuthority.RequestLearnFromTablet"/>.</summary>
    public sealed class LearnVerdict
    {
        public string RuneId;
        public LearnOutcome Outcome;
    }

    /// <summary>The server's answer to <see cref="RunicAuthority.RequestInscribe"/>.</summary>
    public sealed class InscribeVerdict
    {
        public string RuneId;
        public bool Approved;
        public string Reason = "";
    }

    /// <summary>
    /// Server-side rules features can feed. Everything here is read ON THE SERVER, from the server's own config,
    /// so register from Init (spells and config bind on every machine, the dedicated server included).
    /// </summary>
    public static class ServerRules
    {
        private sealed class CancelRule
        {
            public Func<float> CancelSeconds;
            public Func<float> WindowSeconds;
        }

        private static readonly Dictionary<string, CancelRule> Cancels = new Dictionary<string, CancelRule>();

        /// <summary>
        /// A spell whose cast can be cancelled for a shorter cooldown (Othala). After an approved cast the server
        /// accepts ONE <see cref="RunicAuthority.RequestCancelRefund"/> within <paramref name="windowSeconds"/>
        /// (e.g. channel length + a few seconds) and cuts the cooldown to cancelSeconds x the cooldown multipliers
        /// (never longer than what is left).
        /// </summary>
        public static void DeclareCancelCooldown(string runeId, Func<float> cancelSeconds, Func<float> windowSeconds)
        {
            if (RuneCatalog.Get(runeId) == null || cancelSeconds == null || windowSeconds == null) return;
            Cancels[runeId] = new CancelRule { CancelSeconds = cancelSeconds, WindowSeconds = windowSeconds };
        }

        internal static bool TryGetCancel(string runeId, out float cancelSeconds, out float windowSeconds)
        {
            cancelSeconds = windowSeconds = 0f;
            if (runeId == null || !Cancels.TryGetValue(runeId, out CancelRule r)) return false;
            try
            {
                cancelSeconds = Math.Max(0.1f, r.CancelSeconds());
                windowSeconds = Math.Max(0.5f, r.WindowSeconds());
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Runic: cancel rule for {runeId} threw: {ex.Message}");
                return false;
            }
        }

        /// <summary>XP the server grants for an approved cast (after the void window). Casting sets this from its
        /// synced config; default 1 / 2 / 4 for Short / Medium / Long.</summary>
        public static Func<RuneDef, float> CastXp = rune =>
            rune == null ? 0f : rune.Cooldown == CooldownClass.Long ? 4f : rune.Cooldown == CooldownClass.Medium ? 2f : 1f;

        /// <summary>XP the server grants when a rune is learned (stone, tablet). Casting sets this; default 5.</summary>
        public static Func<RuneDef, float> LearnXp = rune => 5f;

        internal static float SafeCastXp(RuneDef rune)
        {
            try { return Math.Max(0f, CastXp?.Invoke(rune) ?? 0f); }
            catch (Exception) { return 0f; }
        }

        internal static float SafeLearnXp(RuneDef rune)
        {
            try { return Math.Max(0f, LearnXp?.Invoke(rune) ?? 0f); }
            catch (Exception) { return 0f; }
        }
    }
}
