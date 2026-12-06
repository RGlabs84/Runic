// Phase M (0.2.2): Runic's chest loot only in chests the world made, never in one a player built (owner 2026-12-06: other
// mods put the crypt chests in the build menu and every placed chest paid out shards).
//   M1 a loot chest with no creator (as world generation leaves it) holds NO Runic loot at the moment it fills, and has
//      its whole roll one tick later (the roll moved off the fill, where a chest being placed still reads creator 0).
//   M2 the same chest prefab instantiated and then given a creator, the way a blueprint mod does it: no Runic loot, no flag.
//   M3 the same prefab through the real Player.PlacePiece (only if the prefab has a Piece; a build-menu mod adds one).
//   M4 a player-built chest that is "owed shards" (flag 1, the 0.2.0 state): still nothing.
//   M5 a world chest owed shards (flag 1): gets its shard roll once, and no second tablet (0.2.1's top-up still works).
//   M6 the per-player path (HearthShare's server-side roll of the chest PREFAB's table at a position): Runic loot at the
//      world chest's position, none at the built chest's.
// Tablet Chance and Shard Chance are set to 1 for the phase (single player: this client is the server) and put back.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Features.World;

namespace RunicAutoTest
{
    public partial class AutoTest
    {
        static readonly string[] MChestPrefabs = { "TreasureChest_meadows", "TreasureChest_forestcrypt", "TreasureChest_sunkencrypt", "TreasureChest_blackforest" };

        static HashSet<string> mRunicLoot;

        static bool MIsShard(string name) => name != null && name.StartsWith("Runic_Shard_", StringComparison.Ordinal);

        static void MCount(IEnumerable<ItemDrop.ItemData> items, out int tablets, out int shards)
        {
            tablets = 0;
            shards = 0;
            foreach (ItemDrop.ItemData it in items)
            {
                string name = it?.m_dropPrefab != null ? it.m_dropPrefab.name : null;
                if (name == null || !mRunicLoot.Contains(name)) continue;
                if (MIsShard(name)) shards += it.m_stack; else tablets += it.m_stack;
            }
        }

        static void MCount(Container c, out int tablets, out int shards) => MCount(c.GetInventory().GetAllItems(), out tablets, out shards);

        static int MFlag(Container c) => c.m_nview.GetZDO().GetInt(RunicIds.ZdoChestToppedUp, 0);

        static string MState(Container c)
        {
            MCount(c, out int t, out int s);
            ZDO z = c.m_nview.GetZDO();
            return $"flag {MFlag(c)}, creator {z.GetLong(ZDOVars.s_creator, 0L)}, filled {z.GetBool(ZDOVars.s_addedDefaultItems)}, " +
                   $"{t} tablets, {s} shards, {c.GetInventory().NrOfItems()} stacks in all";
        }

        IEnumerator PhaseM()
        {
            Player p = Player.m_localPlayer;
            ResetPlayer();
            mRunicLoot = new HashSet<string>(RuneCatalog.All.Select(r => RunicIds.Tablet(r.Id)));
            for (int tier = 1; tier <= 8; tier++) mRunicLoot.Add(RunicIds.Shard(tier));
            mRunicLoot.Add(RunicIds.ShardWastes);

            string prefabName = MChestPrefabs.FirstOrDefault(n =>
            {
                GameObject g = ZNetScene.instance.GetPrefab(n);
                return g != null && ChestTablets.IsLootChest(g.GetComponent<Container>());
            });
            if (prefabName == null || !ChestTablets.TabletsReady())
            {
                Result("FAIL", "M a loot chest prefab", prefabName == null ? "none of " + string.Join(", ", MChestPrefabs) + " is a loot chest" : "Runic's tablets are not registered");
                yield break;
            }
            Container template = ZNetScene.instance.GetPrefab(prefabName).GetComponent<Container>();
            bool hasPiece = template.GetComponent<Piece>() != null;
            Log($"M: chest prefab {prefabName}, Piece on the prefab: {hasPiece}");

            float tabletChance = WorldConfig.ChestTabletChance.Value, shardChance = WorldConfig.ChestShardChance.Value;
            WorldConfig.ChestTabletChance.Value = 1f;
            WorldConfig.ChestShardChance.Value = 1f;
            var made = new List<GameObject>();
            yield return MBody(p, prefabName, template, hasPiece, made);
            WorldConfig.ChestTabletChance.Value = tabletChance;
            WorldConfig.ChestShardChance.Value = shardChance;
            foreach (GameObject go in made.Where(g => g != null)) Remove(go);
            yield return Sec(0.5f);
            ResetPlayer();
        }

        IEnumerator MBody(Player p, string prefabName, Container template, bool hasPiece, List<GameObject> made)
        {
            Vector3 row = p.transform.position + Fwd * 4f;

            // ---- M1 a chest with no creator
            GameObject worldGo = Spawn(prefabName, OnGround(row - Right * 3f), Quaternion.identity);
            made.Add(worldGo);
            Container world = worldGo != null ? worldGo.GetComponent<Container>() : null;
            if (world == null) { Result("FAIL", "M1 spawn the chest", "could not instantiate " + prefabName); yield break; }
            MCount(world, out int t0, out int s0);
            Check(t0 == 0 && s0 == 0 && MFlag(world) == 0 && world.m_nview.GetZDO().GetBool(ZDOVars.s_addedDefaultItems),
                "M1 the fill itself carries no Runic loot", MState(world));
            yield return WaitFor(() => MFlag(world) == ChestLoot.RollVersion, 5f);
            MCount(world, out int t1, out int s1);
            Check(MFlag(world) == ChestLoot.RollVersion && t1 >= 1 && s1 >= 1 && !WorldChests.IsPlayerBuilt(world),
                "M1 a chest with no creator gets its roll on the next tick", MState(world) + " (chances forced to 1)");

            // ---- M2 instantiated, then the creator written (a blueprint mod; also what Player.PlacePiece does, in that order)
            GameObject builtGo = PlacePiece(prefabName, row, Quaternion.identity);
            made.Add(builtGo);
            Container built = builtGo != null ? builtGo.GetComponent<Container>() : null;
            if (built == null) { Result("FAIL", "M2 place the chest", "could not instantiate " + prefabName); yield break; }
            if (!hasPiece) built.m_nview.GetZDO().Set(ZDOVars.s_creator, p.GetPlayerID());   // what Piece.SetCreator writes
            yield return Sec(3.5f);   // three ticks of Container.CheckForChanges
            MCount(built, out int t2, out int s2);
            Check(WorldChests.IsPlayerBuilt(built) && t2 == 0 && s2 == 0 && MFlag(built) == 0,
                "M2 a chest given a creator after it was instantiated gets no Runic loot", MState(built));

            // ---- M3 the real Player.PlacePiece
            if (!hasPiece)
                Result("SKIP", "M3 the same chest through Player.PlacePiece", prefabName + " has no Piece component here (a build-menu mod adds one); M2 writes the creator in the same order");
            else
            {
                var before = new HashSet<Container>(UnityEngine.Object.FindObjectsByType<Container>(FindObjectsSortMode.None));
                bool noCost = p.m_noPlacementCost;
                p.m_noPlacementCost = true;
                string threw = null;
                try { p.PlacePiece(template.GetComponent<Piece>(), OnGround(row + Right * 3f), Quaternion.identity, false); }
                catch (Exception e) { threw = e.Message; }
                p.m_noPlacementCost = noCost;
                Container placed = UnityEngine.Object.FindObjectsByType<Container>(FindObjectsSortMode.None).FirstOrDefault(c => !before.Contains(c));
                if (placed != null) made.Add(placed.gameObject);
                if (placed == null) Result("FAIL", "M3 the same chest through Player.PlacePiece", "no new chest after PlacePiece" + (threw != null ? ": " + threw : ""));
                else
                {
                    yield return Sec(3.5f);
                    MCount(placed, out int t3, out int s3);
                    Check(WorldChests.IsPlayerBuilt(placed) && t3 == 0 && s3 == 0 && MFlag(placed) == 0,
                        "M3 the same chest through Player.PlacePiece gets no Runic loot", MState(placed) + (threw != null ? "; PlacePiece threw: " + threw : ""));
                }
            }

            // ---- M4 a player-built chest in the "owed shards" state of 0.2.0
            built.m_nview.GetZDO().Set(RunicIds.ZdoChestToppedUp, 1);
            yield return Sec(2.5f);
            MCount(built, out int t4, out int s4);
            Check(t4 == 0 && s4 == 0 && MFlag(built) == 1, "M4 a player-built chest owed shards (flag 1) still gets none", MState(built));

            // ---- M5 a world chest owed shards: one shard roll, no second tablet
            foreach (ItemDrop.ItemData it in world.GetInventory().GetAllItems().Where(i => i.m_dropPrefab != null && mRunicLoot.Contains(i.m_dropPrefab.name)).ToList())
                world.GetInventory().RemoveItem(it);
            world.m_nview.GetZDO().Set(RunicIds.ZdoChestToppedUp, 1);
            yield return WaitFor(() => MFlag(world) == ChestLoot.RollVersion, 5f);
            MCount(world, out int t5, out int s5);
            Check(MFlag(world) == ChestLoot.RollVersion && t5 == 0 && s5 >= 1, "M5 a world chest owed shards (flag 1) gets its shard roll, no second tablet", MState(world));

            // ---- M6 a roll of the chest PREFAB's table at a position (HearthShare's server-side Roll, as HearthShareCompat hooks it)
            MPrefabRoll(template, world.transform.position, out bool builtAtWorld, out int t6w, out int s6w);
            MPrefabRoll(template, built.transform.position, out bool builtAtBuilt, out int t6b, out int s6b);
            Check(!builtAtWorld && t6w >= 1 && s6w >= 1, "M6 a per-player roll at a world chest carries Runic loot",
                $"player-built there: {builtAtWorld}; {t6w} tablets, {s6w} shards in the roll");
            Check(builtAtBuilt && t6b == 0 && s6b == 0, "M6 a per-player roll at a player-built chest carries none",
                $"player-built there: {builtAtBuilt}; {t6b} tablets, {s6b} shards in the roll");
        }

        /// <summary>What HearthShareCompat's prefix and finalizer do around HearthShare's Roll(template, position).</summary>
        static void MPrefabRoll(Container template, Vector3 at, out bool playerBuilt, out int tablets, out int shards)
        {
            playerBuilt = WorldChests.IsPlayerBuiltAt(template, at);
            ChestLoot.BeginRollAt(at, playerBuilt);
            try { MCount(template.m_defaultItems.GetDropListItems().ToList(), out tablets, out shards); }
            finally { ChestLoot.EndRollAt(); }
        }
    }
}
