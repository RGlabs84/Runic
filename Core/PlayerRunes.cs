using System;
using System.Collections.Generic;
using Wub_Runic.Core.Authority;

namespace Wub_Runic.Core
{
    /// <summary>
    /// Learned runes. SERVER AUTHORITY (DESIGN.md §7b): the server's record is the truth; the local client reads a
    /// mirror the server pushes. Nothing is stored in Player.m_customData any more (the old
    /// <see cref="RunicIds.PlayerLearned"/> key is neither read nor written).
    ///
    /// Client: read with <see cref="GetLearned"/>/<see cref="IsLearned"/> (local player only); learn from a tablet
    /// with <see cref="RunicAuthority.RequestLearnFromTablet"/>.
    /// Server: <see cref="RunicAuthority.ServerLearn"/> / <see cref="RunicAuthority.ServerIsLearned"/> by peer id, or
    /// <see cref="Learn"/>/<see cref="Forget"/> with a Player the server can map to a peer.
    /// </summary>
    public static class PlayerRunes
    {
        /// <summary>Fired on the local client when a server push adds a rune to the mirror (not for the first state
        /// after joining). UI refresh, messages. XP is already granted by the server.</summary>
        public static event Action<Player, RuneDef> Learned;

        /// <summary>The local player's learned runes (a copy of the mirror). Empty for any other player and until the
        /// server's first push.</summary>
        public static HashSet<string> GetLearned(Player player)
        {
            if (player == null || player != Player.m_localPlayer) return new HashSet<string>();
            return new HashSet<string>(RunicMirror.Learned);
        }

        public static bool IsLearned(Player player, string runeId)
            => player != null && player == Player.m_localPlayer && runeId != null && RunicMirror.Learned.Contains(runeId);

        /// <summary>
        /// SERVER ONLY (World, admin): learn a rune into the record of the player behind <paramref name="player"/>
        /// (the host's own player, or a remote player whose character the server can match to a connected peer).
        /// Grants learn XP and pushes the state. Returns false if unknown id, already learned, or not on the server.
        /// On a client this does nothing and returns false: use <see cref="RunicAuthority.RequestLearnFromTablet"/>.
        /// <paramref name="raiseEvent"/> is kept for source compatibility and ignored (the client raises
        /// <see cref="Learned"/> when the push arrives).
        /// </summary>
        public static bool Learn(Player player, string runeId, bool raiseEvent = true)
        {
            if (player == null || RuneCatalog.Get(runeId) == null || !RunicAuthority.IsServerReady) return false;
            long uid = UidOf(player);
            if (uid == 0L) return false;
            return RunicAuthority.ServerLearn(uid, runeId, "server") == LearnOutcome.Learned;
        }

        /// <summary>SERVER ONLY (admin): forget a rune. False on a client.</summary>
        public static bool Forget(Player player, string runeId)
        {
            if (player == null || !RunicAuthority.IsServerReady) return false;
            long uid = UidOf(player);
            if (uid == 0L) return false;
            RunicRecord rec = RunicServer.RecordForUid(uid, out string key);
            return rec != null && RunicServer.Forget(rec, key, runeId);
        }

        /// <summary>Routed peer id of a Player instance, as seen by the server (0 if none).</summary>
        private static long UidOf(Player player)
        {
            if (player == Player.m_localPlayer) return ZNet.GetUID();
            ZNet net = ZNet.instance;
            if (net == null) return 0L;
            ZDOID id = player.GetZDOID();
            foreach (ZNetPeer peer in net.GetPeers())
                if (peer != null && peer.m_characterID == id) return peer.m_uid;
            return 0L;
        }

        internal static void RaiseLearned(Player player, RuneDef rune)
        {
            if (rune == null) return;
            try { Learned?.Invoke(player, rune); }
            catch (Exception ex) { Plugin.Log.LogError("Runic: a Learned handler threw: " + ex); }
        }
    }
}
