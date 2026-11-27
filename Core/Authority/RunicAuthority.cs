using System;
using System.Collections.Generic;

namespace Wub_Runic.Core.Authority
{
    /// <summary>
    /// THE feature-facing API of the server-authority layer (DESIGN.md §7b, FEATURES.md "Authority API").
    ///
    /// CLIENT side (the local player's own game; also works on a listen host / single player, where the host is the
    /// server): requests with callbacks. Callbacks always run later on the main thread (next frame at the earliest),
    /// exactly once, with a timeout verdict after ~6 s if the server never answers.
    ///
    /// SERVER side (only where ZNet.IsServer()): direct reads/writes of a player's record, addressed by peer
    /// id (ZNetPeer.m_uid, or ZNet.GetUID() for the host's own player). Every write pushes the new state to that
    /// player.
    ///
    /// Reads of the local mirror stay in the old Core APIs: PlayerRunes.GetLearned/IsLearned,
    /// SpellCooldowns.Get/IsReady, AettSkills.Level/Factor/CanUse.
    /// </summary>
    public static class RunicAuthority
    {
        // ================================================================ client

        /// <summary>True once the server's state has arrived for the local player this session.</summary>
        public static bool HasState => RunicMirror.HasState;

        /// <summary>Fired on the client after every state push (learned set, skills, cooldowns). UI refresh hook.</summary>
        public static event Action StateChanged
        {
            add => RunicMirror.StateChanged += value;
            remove => RunicMirror.StateChanged -= value;
        }

        /// <summary>
        /// Ask the server to cast <paramref name="runeId"/>. On approval the server has already started the cooldown
        /// (the mirror shows it); run ISpell.Cast with <c>SkillFactor = verdict.SkillFactor</c>. If Cast returns false,
        /// call <see cref="VoidCast"/>(verdict.Seq) to get the cooldown back. Cast XP is granted by the server once the
        /// void window (config "Cast Void Window") passes without a void - never raise cast XP on the client.
        /// </summary>
        public static void RequestCast(string runeId, Action<CastVerdict> onReply) => RunicMirror.RequestCast(runeId, onReply);

        /// <summary>The approved cast did not fire: refund its cooldown (accepted only within the void window).</summary>
        public static void VoidCast(int seq) => RunicMirror.VoidCast(seq);

        /// <summary>Cut the cooldown of a spell declared with <see cref="ServerRules.DeclareCancelCooldown"/> (Othala) to
        /// its cancel value. Accepted once, only inside the declared window after an approved cast. Fire and forget:
        /// the server pushes the new cooldown.</summary>
        public static void RequestCancelRefund(string runeId) => RunicMirror.RequestCancelRefund(runeId);

        /// <summary>Tablet use: the server learns the rune into the record (rate-limited, logged) and grants learn XP.
        /// Consume the tablet only on <see cref="LearnOutcome.Learned"/>; on AlreadyKnown apply the duplicate rule
        /// (shards). Anything else: keep the tablet.</summary>
        public static void RequestLearnFromTablet(string runeId, Action<LearnVerdict> onReply) => RunicMirror.RequestLearn(runeId, onReply);

        /// <summary>Inscription: the server checks the rune is learned and a Runic station is within range of the player.
        /// Spend the items and write the inscription only when approved.</summary>
        public static void RequestInscribe(string runeId, Action<InscribeVerdict> onReply) => RunicMirror.RequestInscribe(runeId, onReply);

        /// <summary>Minor XP the client observed (inscription bursts, spell hits). Batched every 2 s; the server caps it
        /// per aett per minute (config "Reported XP Per Minute"). Amount is in vanilla RaiseSkill "factor" units.</summary>
        public static void ReportXp(Aett aett, float amount) => RunicMirror.QueueXp(aett, amount);

        // ================================================================ server

        /// <summary>True on the machine that owns progression (dedicated server, listen host, single player) once the
        /// world's record file has been loaded.</summary>
        public static bool IsServerReady => RunicServer.Active;

        /// <summary>SERVER: learn a rune for the player behind <paramref name="peerUid"/> (World calls this when it approves
        /// a stone read). Grants learn XP and pushes the state. NotReady when the player's character isn't known yet.</summary>
        public static LearnOutcome ServerLearn(long peerUid, string runeId, string source = "stone")
        {
            RunicRecord rec = RunicServer.RecordForUid(peerUid, out string key);
            if (rec == null) return LearnOutcome.NotReady;
            return RunicServer.LearnInto(rec, key, runeId, source ?? "server", RunicRpc.ResolveUid(peerUid)?.ToString() ?? key);
        }

        /// <summary>SERVER: does this player know the rune? (e.g. World choosing between "learn" and "break into shards").</summary>
        /// <summary>SERVER: consume this player's most recent approved cast of runeId if it was approved within
        /// withinSeconds. One approval authorises exactly one follow-up request (Wunjo's cleanse, for example).</summary>
        public static bool ServerConsumeRecentCast(long peerUid, string runeId, float withinSeconds = 5f)
            => RunicServer.ConsumeRecentCast(peerUid, runeId, withinSeconds);

        public static bool ServerIsLearned(long peerUid, string runeId)
        {
            RunicRecord rec = RunicServer.RecordForUid(peerUid, out _);
            return rec != null && rec.IsLearned(runeId);
        }

        /// <summary>SERVER: the player's learned rune ids (a copy). Empty when unknown.</summary>
        public static HashSet<string> ServerLearned(long peerUid)
        {
            RunicRecord rec = RunicServer.RecordForUid(peerUid, out _);
            return rec != null ? new HashSet<string>(rec.Learned) : new HashSet<string>();
        }

        /// <summary>SERVER: integer aett level 0..100 (-1 when the player is unknown).</summary>
        public static int ServerLevel(long peerUid, Aett aett)
        {
            RunicRecord rec = RunicServer.RecordForUid(peerUid, out _);
            return rec != null ? (int)(rec.Level[(int)aett] + 0.001f) : -1;
        }

        /// <summary>SERVER: grant XP directly (vanilla raise math, the world's skill-gain modifier applies). Not capped.</summary>
        public static void ServerRaiseXp(long peerUid, Aett aett, float amount)
        {
            if (amount <= 0f) return;
            RunicRecord rec = RunicServer.RecordForUid(peerUid, out string key);
            if (rec == null) return;
            RunicServer.RaiseXp(rec, aett, amount);
            RunicStore.MarkDirty();
            RunicServer.PushKey(key);
        }

        /// <summary>SERVER: the record key "&lt;platformId&gt;:&lt;playerId&gt;" for a peer, or null if not resolvable yet.</summary>
        public static string ServerKey(long peerUid) => RunicRpc.ResolveUid(peerUid)?.Key;
    }
}
