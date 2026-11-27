using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// Reading a rune stone, with the server as the authority (DESIGN.md §2, §7, §7b; VALtima TreasureServer shape:
    /// the server claims, flags, destroys and hands out the reward itself).
    ///   1. The reader's client sends <see cref="RequestName"/> over its own connection (<see cref="RunicRpc"/>, per-peer
    ///      ZRpc: the connection IS the sender, so no routed-RPC sender guard is needed) with the stone's ZDOID and
    ///      what it wants (Learn, or Break for a rune it already knows). Never while dead or teleporting.
    ///   2. The server checks the stone ZDO still exists, is a rune stone, is not already claimed, and the reader's
    ///      character (from the server's own ZDO, never the payload) is alive and next to it. It reads the rune from the
    ///      stone ZDO and asks the record (<see cref="RunicAuthority.ServerIsLearned"/>):
    ///      - unknown: <see cref="RunicAuthority.ServerLearn"/> writes the learn into the server's record (XP, push),
    ///        then the stone is claimed and destroyed;
    ///      - known, asked to Learn: nothing is consumed; the reply tells the client to explain and arm the break;
    ///      - known, asked to Break: the stone is claimed and destroyed and the SERVER authors the Rune Shards as
    ///        ItemDrop ZDOs where the stone stood (VALtima TreasureItems.Author / TreasureServer.Author).
    ///   3. The client only shows the result (message, crumble effect). Nothing is lost if the reader disconnects
    ///      before the reply arrives: the learn is in the record and the shards lie on the ground.
    /// Why the shards are dropped by the server and not given by the client: a reply to a peer that has just left is
    /// dropped by the transport, so a client-side GiveOrDrop would lose a stone the server had already destroyed. A
    /// server-authored ItemDrop ZDO is persistent and needs no live client; the reader is within 12 m, so it is theirs
    /// to pick up (and DESIGN §2 already says a broken stone is spent for the whole group).
    /// The first request the server sees wins; a second one finds the id claimed or the ZDO gone.
    /// </summary>
    [HarmonyPatch]
    internal static class StoneReading
    {
        internal const string RequestName = "Runic_World_StoneRead";
        internal const string ResultName = "Runic_World_StoneResult";

        private const int ModeLearn = 0;
        private const int ModeBreak = 1;

        private const int CodeLearned = 0;
        private const int CodeGone = 1;
        private const int CodeTooFar = 2;
        private const int CodeKnown = 3;      // known on the server and not asked to break: explain, arm the break
        private const int CodeBroke = 4;
        private const int CodeNotReady = 5;   // the server has no record for this character yet (just joined)
        private const int CodeRefused = 6;    // dead: nothing to say

        private const float MaxReadDistance = 12f;

        /// <summary>Called from WorldFeature.Init on every machine (Core attaches the names to each connection).</summary>
        internal static void Register()
        {
            RunicRpc.RegisterToServer(RequestName, OnRequest);
            RunicRpc.RegisterToClient(ResultName, OnResult);
        }

        /// <summary>A new ZNet is a new session: nothing pending or claimed in the last world carries over.</summary>
        [HarmonyPatch(typeof(ZNet), "Awake")]
        [HarmonyPostfix]
        private static void ZNet_Awake_Postfix()
        {
            Claimed.Clear();
            _pendingId = ZDOID.None;
            _knownId = ZDOID.None;
        }

        // ---------------------------------------------------------------- client: ask

        private static ZDOID _pendingId = ZDOID.None;
        private static float _pendingAt;
        private static ZDOID _knownId = ZDOID.None;
        private static float _knownAt;

        /// <summary>Called from <see cref="RuneStoneObject.Interact"/> on the reader's own client.</summary>
        internal static bool RequestFromClient(Player me, ZDOID stone, RuneDef rune)
        {
            if (me == null || rune == null || stone.IsNone()) return false;
            if (me.IsDead() || me.IsTeleporting()) return false;
            if (!RunicRpc.CanReachServer) return false;
            if (_pendingId == stone && Time.time - _pendingAt < 3f) return true;   // already asked: wait for the answer

            bool armed = _knownId == stone && Time.time - _knownAt <= RuneStoneObject.DoubleUseSeconds;
            int mode = ModeLearn;
            if (armed)
            {
                mode = ModeBreak;
                _knownId = ZDOID.None;
            }
            else if (PlayerRunes.IsLearned(me, rune.Id))
            {
                // The mirror already says known: explain locally (no round trip); a second Use within the window breaks.
                Arm(stone);
                Say(me, WorldWords.Known + ": " + rune.Label + "\n" + WorldWords.KnownHint);
                return true;
            }

            var pkg = new ZPackage();
            pkg.Write(stone);
            pkg.Write(mode);
            if (!RunicRpc.SendToServer(RequestName, pkg)) return false;
            _pendingId = stone;
            _pendingAt = Time.time;
            return true;
        }

        private static void Arm(ZDOID stone)
        {
            _knownId = stone;
            _knownAt = Time.time;
        }

        // ---------------------------------------------------------------- server: decide

        private static readonly HashSet<ZDOID> Claimed = new HashSet<ZDOID>();

        private static void OnRequest(RunicSender who, ZPackage pkg)
        {
            try
            {
                if (who == null || pkg == null || ZDOMan.instance == null) return;
                ZDOID id = pkg.ReadZDOID();
                int mode = pkg.ReadInt();
                if (mode != ModeLearn && mode != ModeBreak) return;

                if (who.Character != null && who.Character.IsValid() && who.Character.GetBool(ZDOVars.s_dead))
                {
                    Reply(who.Uid, id, "", CodeRefused, Vector3.zero);
                    return;
                }
                if (!RunicAuthority.IsServerReady || who.Key == null || !who.TryGetPosition(out Vector3 readerPos))
                {
                    Reply(who.Uid, id, "", CodeNotReady, Vector3.zero);
                    return;
                }

                ZDO stone = ZDOMan.instance.GetZDO(id);
                RuneDef rune = stone != null && stone.IsValid() && stone.GetPrefab() == RuneStonePrefab.Hash
                    ? RuneCatalog.Get(stone.GetString(RunicIds.ZdoStoneRune, ""))
                    : null;
                if (rune == null || Claimed.Contains(id))
                {
                    Reply(who.Uid, id, "", CodeGone, Vector3.zero);
                    return;
                }

                Vector3 at = stone.GetPosition();
                if (Vector3.Distance(readerPos, at) > MaxReadDistance)
                {
                    Reply(who.Uid, id, rune.Id, CodeTooFar, at);
                    return;
                }

                if (!RunicAuthority.ServerIsLearned(who.Uid, rune.Id))
                {
                    // The SERVER writes the learn (XP and the state push happen inside), then the stone goes.
                    LearnOutcome outcome = RunicAuthority.ServerLearn(who.Uid, rune.Id, "stone");
                    switch (outcome)
                    {
                        case LearnOutcome.Learned:
                            Consume(id, stone);
                            RunicConfig.LogDebug($"World: stone {id} ({rune.Id}) read by {who}.");
                            Reply(who.Uid, id, rune.Id, CodeLearned, at);
                            return;
                        case LearnOutcome.AlreadyKnown:
                            break;   // learned some other way a moment ago: the known rules below
                        case LearnOutcome.UnknownRune:
                            Reply(who.Uid, id, "", CodeGone, Vector3.zero);
                            return;
                        default:   // NotReady (the record is not resolvable yet): the stone stays
                            Reply(who.Uid, id, rune.Id, CodeNotReady, at);
                            return;
                    }
                }

                // Known. The first Use only explains (the client arms the break); the second, within the window, breaks.
                if (mode != ModeBreak)
                {
                    Reply(who.Uid, id, rune.Id, CodeKnown, at);
                    return;
                }
                Consume(id, stone);
                int made = DropShards(RunicIds.ShardFor(rune), WorldConfig.DuplicateShards.Value, at);   // a Wastes spell's stone breaks into Wastes shards
                RunicConfig.LogDebug($"World: stone {id} ({rune.Id}) broken by {who} into {made} shard stack(s).");
                Reply(who.Uid, id, rune.Id, CodeBroke, at);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: a rune stone request failed on the server: " + ex);
            }
        }

        /// <summary>Claim and destroy (DestroyZDO is a no-op on a ZDO this peer does not own, hence the claim first;
        /// VALtima TreasureServer.Remove). The id stays in <see cref="Claimed"/> for the session: the race guard.</summary>
        private static void Consume(ZDOID id, ZDO stone)
        {
            Claimed.Add(id);
            stone.SetOwner(ZDOMan.GetSessionID());
            ZDOMan.instance.DestroyZDO(stone);
        }

        /// <summary>
        /// Rune Shards (<paramref name="shardPrefab"/>) on the ground where the stone stood, authored by the server as
        /// persistent ItemDrop ZDOs, split by the item's max stack. Ported from VALtima TreasureServer.Author (prefab
        /// checked with ZNetScene.HasPrefab, CreateNewZDO + SetPrefab, Persistent set by hand, type from the prefab's
        /// ZNetView) and TreasureItems.Author (ItemDrop.SaveToZDO + s_spawnTime: what ItemDrop.DropItem would save; a
        /// dedicated server never instantiates it). Returns the number of stacks made.
        /// </summary>
        private static int DropShards(string shardPrefab, int amount, Vector3 at)
        {
            if (amount <= 0 || ZNetScene.instance == null || ZNet.instance == null) return 0;
            GameObject prefab = WorldTiers.ItemPrefab(shardPrefab);
            int hash = prefab != null ? RunicHash.Of(prefab.name) : 0;
            if (prefab == null || !ZNetScene.instance.HasPrefab(hash))
            {
                Plugin.Log.LogWarning($"Runic: shard prefab {shardPrefab} is not registered (Items feature off?): a broken stone gave no shards.");
                return 0;
            }
            ZNetView view = prefab.GetComponent<ZNetView>();
            ItemDrop.ItemData shape = WorldTiers.MakeItem(prefab, 1);
            int maxStack = Math.Max(1, shape.m_shared.m_maxStackSize);
            int left = amount, made = 0;
            while (left > 0)
            {
                int n = Math.Min(left, maxStack);
                left -= n;
                Vector3 pos = at + Vector3.up * 0.6f + new Vector3(UnityEngine.Random.Range(-0.4f, 0.4f), 0f, UnityEngine.Random.Range(-0.4f, 0.4f));
                ZDO z = ZDOMan.instance.CreateNewZDO(pos, hash);
                z.SetPrefab(hash);                 // CreateNewZDO does not store it
                z.SetPosition(pos);
                z.SetRotation(Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
                z.Persistent = view == null || view.m_persistent;   // ZNetView.Awake does not re-apply the prefab's flag
                z.Distant = false;
                z.Type = view != null ? view.m_type : ZDO.ObjectType.Default;
                ItemDrop.SaveToZDO(WorldTiers.MakeItem(prefab, n), z);
                z.Set(ZDOVars.s_spawnTime, ZNet.instance.GetTime().Ticks);
                ZDOMan.instance.SetDirtySector(z);
                made++;
            }
            return made;
        }

        private static void Reply(long target, ZDOID id, string runeId, int code, Vector3 at)
        {
            var pkg = new ZPackage();
            pkg.Write(id);
            pkg.Write(runeId ?? "");
            pkg.Write(code);
            pkg.Write(at);
            RunicRpc.SendToClient(target, ResultName, pkg);
        }

        // ---------------------------------------------------------------- client: show

        private static void OnResult(ZPackage pkg)
        {
            try
            {
                if (pkg == null) return;
                ZDOID id = pkg.ReadZDOID();
                string runeId = pkg.ReadString();
                int code = pkg.ReadInt();
                Vector3 at = pkg.ReadVector3();
                if (_pendingId == id) _pendingId = ZDOID.None;

                Player me = Player.m_localPlayer;
                if (me == null) return;
                switch (code)
                {
                    case CodeLearned:
                        Crumble(at);
                        Say(me, WorldWords.Learned + ": " + Shown(runeId));
                        break;
                    case CodeBroke:
                        Crumble(at);
                        Say(me, WorldWords.Broke);
                        break;
                    case CodeKnown:
                        Arm(id);
                        Say(me, WorldWords.Known + ": " + Shown(runeId) + "\n" + WorldWords.KnownHint);
                        break;
                    case CodeTooFar:
                        Say(me, WorldWords.TooFar);
                        break;
                    case CodeNotReady:
                        Say(me, "$runic_refuse_" + RefuseReason.NotReady);
                        break;
                    case CodeRefused:
                        break;
                    default:
                        Say(me, WorldWords.Gone);
                        break;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: showing a rune stone result failed: " + ex);
            }
        }

        /// <summary>What to print for a rune id off the wire: "Thurisaz", or "Thurisaz+Fehu" for a bind-rune (whose id is its spell's name).</summary>
        private static string Shown(string runeId) => RuneCatalog.Get(runeId)?.Label ?? runeId;

        private static void Say(Player me, string text)
        {
            if (me == null) return;
            string shown = Localization.instance != null ? Localization.instance.Localize(text) : text;
            me.Message(MessageHud.MessageType.Center, shown);
        }

        /// <summary>A vanilla stone-break effect where the stone stood (networked fx prefab, so everyone sees it).</summary>
        private static void Crumble(Vector3 at)
        {
            if (at == Vector3.zero || ZNetScene.instance == null) return;
            GameObject fx = ZNetScene.instance.GetPrefab("fx_stone_L_destroyed");
            if (fx != null) UnityEngine.Object.Instantiate(fx, at + Vector3.up * 0.8f, Quaternion.identity);
        }
    }
}
