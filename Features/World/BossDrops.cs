using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// DESIGN.md §2 "Boss drops": each boss drops one tablet for every rune at its tier (one set, or one set per
    /// player near the kill when "Boss Tablets One Per Player" is on).
    ///
    /// Ported from BWH (BlightedHeart/BlightedHeartLoot.cs:8-48): a Character.OnDeath PREFIX that acts only when
    /// __instance.IsOwner() and instantiates the drop prefabs straight at the body as networked ItemDrops. It replaces
    /// the old edit of every boss prefab's CharacterDrop.m_drops on every machine, so vanilla's own boss table is
    /// never touched (it still runs from m_onDeath, below the same owner gate, exactly as shipped).
    ///
    /// Verified in the 1.0.21 decompile (libs-Tools/1.0/DECOMPILED/assembly_valheim.decompiled.cs):
    ///  - Character.OnDeath (3080-3174) is reached from CheckDeath (3039, owner-only via CustomFixedUpdate 982-1018)
    ///    and from the animation event CharacterAnimEvent.Die (4912-4915), which fires on EVERY machine that has the
    ///    instance. Its first lines (stats, global keys) run everywhere; then `if (m_nview &amp;&amp; !m_nview.IsOwner())
    ///    return;` (3104). Our prefix uses that same gate, so exactly one machine drops: whoever owns the boss, a
    ///    client or the dedicated server.
    ///  - Prefix, not postfix: OnDeath ends with ZNetScene.Destroy (3172), after which the ZDO and ownership are gone.
    ///  - Vanilla drops: CharacterDrop.OnDeath (5275-5283) or Ragdoll.SaveLootList (17694-17696) roll the boss's own table;
    ///    we neither read nor change it, and our tablets spawn at death, never via the ragdoll, so nothing doubles.
    ///  - The spawn itself is vanilla's static CharacterDrop.DropItems (5382-5406): Instantiate at the centre point,
    ///    stamp m_worldLevel and m_cheated, small upward pop. m_cheated mirrors OnDeath's flag (3084), which vanilla
    ///    only copies into CharacterDrop.m_cheated after our prefix has run, so it is read from the ZDO here
    ///    (CheatUtils.IsCheated, 5461: s_cheated == 2).
    ///  - Vanilla m_onePerPlayer counts every connected player (GenerateDropList 5359 -> ZNet.GetNrOfPlayers 81954);
    ///    DESIGN wants players at the kill, so this counts Player instances in range and, on the server, peers by
    ///    their reported m_refPos (ZNetPeer 79179).
    ///
    /// Boss prefab names verified in libs-Tools/1.0/ASSET-DATA znetscene_prefabs_1.0.15.txt + sf_data.json
    /// (FrozenKing = Kall Fimbulbringer, the Deep North boss). Matched by the ZDO's prefab hash, not the
    /// "(Clone)" GameObject name.
    ///
    /// 0.2.0 tablet counts (DESIGN.md §4b; the loop below takes every NON-Wastes rune of the boss's tier, so the bind-runes
    /// came in on their own): Eikthyr 4, The Elder 6, Bonemass 4, Moder 4, Yagluth 6, The Queen 4, Fader 2, Kall 3.
    /// RAGNAROS, The Wastes' boss, drops one tablet for each Wastes spell (3). Its prefab is "Wastes_colossus": The Wastes
    /// registers the creature spec with key "colossus" (WastesCreatures.Add) and clones every spec as "Wastes_" + key
    /// (WastesCreatures.Setup: CreateClonedPrefab("Wastes_" + spec.Key, spec.Vanilla), here from vanilla Fader); its own boss
    /// arena and colossus code spawn and match the same name (WastesBossArena.cs, WastesColossus.ColHash). Read-only clone:
    /// ~/WubarrkCODING/DesertWastes/TheWastes. Matched by hash like the rest, so this needs no reference to The Wastes.
    /// </summary>
    [HarmonyPatch]
    internal static class BossDrops
    {
        private static readonly KeyValuePair<string, int>[] Bosses =
        {
            new KeyValuePair<string, int>("Eikthyr", 1),
            new KeyValuePair<string, int>("gd_king", 2),
            new KeyValuePair<string, int>("Bonemass", 3),
            new KeyValuePair<string, int>("Dragon", 4),
            new KeyValuePair<string, int>("GoblinKing", 5),
            new KeyValuePair<string, int>("SeekerQueen", 6),
            new KeyValuePair<string, int>("Fader", 7),
            new KeyValuePair<string, int>("FrozenKing", 8),
        };

        /// <summary>Ragnaros, The Wastes' boss (see the class comment): its set is the Wastes spells, not a tier's.</summary>
        private const string RagnarosPrefab = "Wastes_colossus";

        /// <summary>BossTier's answer for Ragnaros.</summary>
        private const int WastesBoss = -1;

        /// <summary>Players within this distance of the body each get a set when one-per-player is on.</summary>
        private const float PlayerRange = 64f;

        /// <summary>Safety cap on sets per kill (vanilla caps a drop amount at 100: GenerateDropList 5361).</summary>
        private const int MaxSets = 10;

        private static Dictionary<int, int> _tierByPrefabHash;

        /// <summary>Instances already handled: a second OnDeath on the owner (e.g. a stray animation event in the
        /// same frame, before the deferred Destroy) must not drop a second set. Weak keys, so nothing leaks.</summary>
        private static readonly ConditionalWeakTable<Character, object> Dropped = new ConditionalWeakTable<Character, object>();

        private static readonly HashSet<string> Warned = new HashSet<string>();

        private static int BossTier(ZDO zdo) => BossTier(zdo.GetPrefab());

        /// <summary>The boss tier of a prefab hash: the vanilla eight and Ragnaros, then Ninefall's realm bosses; 0 for none.</summary>
        private static int BossTier(int hash)
        {
            if (_tierByPrefabHash == null)
            {
                var map = new Dictionary<int, int>();
                foreach (KeyValuePair<string, int> boss in Bosses) map[boss.Key.GetStableHashCode()] = boss.Value;
                map[RagnarosPrefab.GetStableHashCode()] = WastesBoss;
                _tierByPrefabHash = map;
            }
            if (_tierByPrefabHash.TryGetValue(hash, out int tier)) return tier;
            // A Ninefall realm boss (DESIGN §4d). Misses are not cached: Ninefall's bosses register one by one as they are
            // built, and the call is a delegate over static data.
            int realmBoss = WorldConfig.NinefallLinkOn ? NinefallCompat.BossTierByHash(hash) : 0;
            return realmBoss > 0 ? realmBoss : 0;
        }

        // Priority.Last + __runOriginal: if another mod's prefix cancels the death, no tablets either.
        [HarmonyPatch(typeof(Character), nameof(Character.OnDeath))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last)]
        private static void OnDeath_Prefix(Character __instance, bool __runOriginal)
        {
            try
            {
                if (!__runOriginal || __instance == null || __instance.IsPlayer()) return;
                ZNetView view = __instance.m_nview;
                if (view == null || !view.IsValid() || !view.IsOwner()) return;   // vanilla's own gate (3104)
                ZDO zdo = view.GetZDO();
                int tier = BossTier(zdo);
                if (tier == 0) return;
                if (Dropped.TryGetValue(__instance, out _)) return;
                Dropped.Add(__instance, null);

                var set = new List<GameObject>();
                foreach (RuneDef rune in RuneCatalog.All)
                {
                    // A tier boss drops the tier's ordinary runes (the Wastes spells share T7's number but are Ragnaros'
                    // alone); Ragnaros drops the Wastes spells, if The Wastes is there (it is, or he would not exist).
                    if (tier == WastesBoss ? !(rune.WastesOnly && RuneCatalog.Available(rune)) : (rune.Tier != tier || rune.WastesOnly)) continue;
                    GameObject tablet = WorldTiers.ItemPrefab(RunicIds.Tablet(rune.Id));
                    if (tablet != null) set.Add(tablet);
                    else if (Warned.Add(rune.Id))
                        Plugin.Log.LogWarning($"Runic: tablet prefab for {rune.Id} is missing; the boss of {(tier == WastesBoss ? "the Wastes" : "tier " + tier)} will not drop it.");
                }
                if (set.Count == 0) return;

                bool onePerPlayer = WorldConfig.BossOnePerPlayer != null && WorldConfig.BossOnePerPlayer.Value;
                Vector3 centre = __instance.GetCenterPoint();
                int sets = onePerPlayer ? Mathf.Clamp(CountPlayersNear(centre, PlayerRange), 1, MaxSets) : 1;

                var drops = new List<KeyValuePair<GameObject, int>>(set.Count);
                foreach (GameObject tablet in set) drops.Add(new KeyValuePair<GameObject, int>(tablet, sets));

                bool cheated = zdo.GetInt(ZDOVars.s_cheated) == 2;   // CheatUtils.IsCheated (5461)
                // Lifted 1 m like BWH's +2 m offset, spread 1 m: up to 5 tablets x 10 sets should not stack in one spot.
                CharacterDrop.DropItems(drops, centre + Vector3.up, 1f, cheated);
                RunicConfig.LogDebug($"World: boss {(tier == WastesBoss ? "Ragnaros" : "tier " + tier)} dropped {set.Count} tablet(s) x {sets} set(s).");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: boss tablet drop failed: " + ex);
            }
        }

        /// <summary>Distinct players within range of a point, by character ZDOID: loaded Player instances (the
        /// owning client sees everyone near it), plus, on the server, every peer whose reported reference position
        /// is in range (a dedicated server has few or no Player instances).</summary>
        private static int CountPlayersNear(Vector3 point, float range)
        {
            var seen = new HashSet<ZDOID>();
            int noId = 0;
            foreach (Player p in Player.GetAllPlayers())
            {
                if (p == null || p.IsDead() || Vector3.Distance(p.transform.position, point) > range) continue;
                ZDOID id = p.GetZDOID();
                if (id == ZDOID.None) noId++;
                else seen.Add(id);
            }
            ZNet net = ZNet.instance;
            if (net != null && net.IsServer())
            {
                foreach (ZNetPeer peer in net.GetPeers())
                {
                    if (peer == null || peer.m_characterID == ZDOID.None) continue;
                    if (Vector3.Distance(peer.m_refPos, point) <= range) seen.Add(peer.m_characterID);
                }
            }
            return seen.Count + noId;
        }
    }
}
