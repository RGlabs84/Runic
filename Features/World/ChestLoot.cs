using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// 0.2.1 (DESIGN.md §2 "Tablets in chests", §3 chest shards): Runic's chest loot, a rune tablet roll and a Rune Shard roll,
    /// rides INSIDE a world chest's own loot-table roll, <c>DropTable.GetDropListItems</c>, for every roller of the table
    /// EXCEPT the chest's own fill: HearthShare's personal shares, anything else that rolls the table.
    ///
    /// 0.2.2: only chests the world made (<see cref="WorldChests"/>). The chest's own fill (Container.AddDefaultItems) no
    /// longer carries Runic's roll: during a player's placement the fill runs before vanilla writes who built the chest, so a
    /// built chest cannot be told from a world chest there. The fill leaves the chest owing one roll, paid on the owner's next
    /// tick (<see cref="ChestTablets"/>). Every other roll here is checked: the live chest's ZDO, or for a prefab's table the
    /// chest ZDO at the roll's position.
    ///
    /// Why: 0.2.0 added the tablet to the chest's inventory AFTER vanilla's fill. HearthShare (Twigology, "personal loot chests")
    /// gives every player their own roll, on the server, from the chest PREFAB's table (HearthShare 1.0.2 Plugin.Roll:
    /// <c>template.m_defaultItems.GetDropListItems()</c>, template = ZNetScene's prefab), so its players never saw a tablet
    /// (owner report 2026-12-02).
    ///
    /// Which tables: a loot chest's m_defaultItems (<see cref="ChestTablets.IsLootChest"/>), recognised by its m_drops LIST.
    /// Unity gives every instance its own copy of that list; DropTable.Clone (MemberwiseClone) shares it. So one key covers the
    /// prefab's table, each instance's table and any clone. Prefabs are registered when ZNetScene is up (a scene stage),
    /// instances in a Container.Awake prefix, before vanilla's fill in that same Awake (1.0.32 Container.cs:93-97).
    ///
    /// Where (tier, and The Wastes): the roll's position comes from the context set around the roll
    /// (<see cref="HearthShareCompat"/>: the chest position HearthShare passes to its Roll), else the registered instance
    /// (a mod re-rolling a live chest's table). A prefab's table rolled with no context (an unknown mod) adds nothing and says
    /// so once per chest type.
    ///
    /// GetDropList (the GameObject list) is not hooked: no chest roller uses it (vanilla's containers and HearthShare both
    /// call GetDropListItems), and it also serves pickables, rocks and trees.
    /// </summary>
    [HarmonyPatch]
    internal static class ChestLoot
    {
        /// <summary>The <see cref="RunicIds.ZdoChestToppedUp"/> value of a chest that has had the whole roll: 1 = the tablet
        /// roll (0.1.x/0.2.0), 2 = tablet + shards (0.2.1).</summary>
        internal const int RollVersion = 2;

        private sealed class TableInfo
        {
            public string Chest;
            public Container Instance;   // null for a prefab's table
        }

        private static readonly ConditionalWeakTable<List<DropTable.DropData>, TableInfo> Tables =
            new ConditionalWeakTable<List<DropTable.DropData>, TableInfo>();

        private static readonly HashSet<string> WarnedNoPosition = new HashSet<string>();

        // ---- registration ---------------------------------------------------------------------------------------

        private static void Register(DropTable table, string chest, Container instance)
        {
            if (table == null || table.m_drops == null) return;
            Tables.Remove(table.m_drops);
            Tables.Add(table.m_drops, new TableInfo { Chest = chest, Instance = instance });
        }

        /// <summary>Scene stage: every loot chest prefab ZNetScene knows (vanilla's and other mods'), so a roll of the PREFAB's
        /// table (HearthShare on the server) is recognised. Re-entrant: re-registering a table only replaces its entry.</summary>
        internal static void RegisterPrefabs()
        {
            if (ZNetScene.instance == null) return;
            int n = 0;
            foreach (GameObject go in ZNetScene.instance.m_namedPrefabs.Values)
            {
                Container c = go != null ? go.GetComponent<Container>() : null;
                if (!ChestTablets.IsLootChest(c)) continue;
                Register(c.m_defaultItems, go.name, null);
                n++;
            }
            RunicConfig.LogDebug($"World: {n} loot chest prefabs carry Runic's chest roll.");
        }

        [HarmonyPatch(typeof(Container), "Awake")]
        [HarmonyPrefix]
        private static void Container_Awake_Prefix(Container __instance)
        {
            try
            {
                if (ChestTablets.IsLootChest(__instance))
                    Register(__instance.m_defaultItems, global::Utils.GetPrefabName(__instance.gameObject), __instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: registering a chest's loot table failed: " + ex.Message);
            }
        }

        // ---- the position context ---------------------------------------------------------------------------------

        private struct RollContext
        {
            public Vector3 At;
            public bool PlayerBuilt;
        }

        private static readonly Stack<RollContext> RollAt = new Stack<RollContext>();

        /// <summary>Around a roll whose table is a PREFAB's (no instance, so no position): the chest's world position, and
        /// whether the chest standing there was built by a player (then the roll gets no Runic loot).
        /// Always paired with <see cref="EndRollAt"/> (a Harmony finalizer).</summary>
        internal static void BeginRollAt(Vector3 at, bool playerBuilt = false) =>
            RollAt.Push(new RollContext { At = at, PlayerBuilt = playerBuilt });

        internal static void EndRollAt()
        {
            if (RollAt.Count > 0) RollAt.Pop();
        }

        // ---- the fill watch ------------------------------------------------------------------------------------------
        //
        // The chest whose own fill (Container.AddDefaultItems) is running. A roll of that chest's table during its fill gets
        // no Runic loot (0.2.2): a chest a player is placing fills before its creator is written (WorldChests), so the fill
        // cannot tell a built chest from a world chest. ChestTablets brackets AddDefaultItems with BeginFill / EndFill and
        // pays the roll on the owner's next tick instead.

        private static Container _filling;

        internal static void BeginFill(Container c) => _filling = c;

        internal static void EndFill(Container c) => _filling = null;

        // ---- the hook -----------------------------------------------------------------------------------------------

        [HarmonyPatch(typeof(DropTable), nameof(DropTable.GetDropListItems))]
        [HarmonyPostfix]
        private static void GetDropListItems_Postfix(DropTable __instance, List<ItemDrop.ItemData> __result)
        {
            try
            {
                if (__instance == null || __instance.m_drops == null || __result == null) return;
                if (!Tables.TryGetValue(__instance.m_drops, out TableInfo info)) return;

                Vector3 at;
                string why;
                if (RollAt.Count > 0)
                {
                    RollContext context = RollAt.Peek();
                    if (context.PlayerBuilt)
                    {
                        WorldChests.SaySkipped(info.Chest, context.At, "roll");
                        return;
                    }
                    at = context.At;
                    why = "roll";
                }
                else if (info.Instance != null)
                {
                    // The chest's own fill: no Runic loot here, the owner's next tick pays it (ChestTablets).
                    if (_filling != null && ReferenceEquals(info.Instance, _filling)) return;
                    // Another roller of a live chest's table, after its fill: the creator is on the ZDO by now.
                    if (WorldChests.IsPlayerBuilt(info.Instance))
                    {
                        WorldChests.SaySkipped(info.Instance, "re-roll");
                        return;
                    }
                    at = info.Instance.transform.position;
                    why = "re-roll";
                }
                else
                {
                    if (WarnedNoPosition.Add(info.Chest))
                        Plugin.Log.LogInfo($"Runic: a mod rolled the loot table of '{info.Chest}' with no chest position; that roll gets no " +
                                           "Runic tablet or shards (said once per chest type).");
                    return;
                }
                // GetDropListItems returns its own static list; appending to it is what every caller then reads.
                __result.AddRange(Roll(at, tablets: true, shards: true, info.Chest, why));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: adding Runic loot to a chest roll failed: " + ex.Message);
            }
        }

        // ---- the roll -----------------------------------------------------------------------------------------------

        /// <summary>
        /// Runic's loot for one chest roll at <paramref name="at"/>: the area's tier (WorldTiers.TierAt) and, only with The Wastes
        /// installed and the chest inside it, the Wastes pool and the Wastes shard.
        /// Tablets: Tablet Rolls x Tablet Chance, each success a DIFFERENT rune from MoA's banded pool (WorldTiers.TabletPool,
        /// after Gear/AvalorLootManager.cs:110-137), weighted toward the area's own tier. Shards: Shard Chance once, then
        /// Shard Min..Shard Max Rune Shards of that tier. Fresh ItemData with m_dropPrefab set (WorldTiers.MakeItem), so an
        /// item survives Inventory.Save and HearthShare's own encoding. Empty when the Items feature's prefabs do not exist.
        /// </summary>
        internal static List<ItemDrop.ItemData> Roll(Vector3 at, bool tablets, bool shards, string chest, string why)
        {
            var loot = new List<ItemDrop.ItemData>();
            if (!ChestTablets.TabletsReady()) return loot;
            int tier = WorldTiers.TierAt(at);
            bool wastes = WorldTiers.IsWastesSpot(at);

            if (tablets)
            {
                float chance = WorldConfig.ChestTabletChance.Value;
                int rolls = 0;
                int maxRolls = Math.Max(1, WorldConfig.ChestTabletRolls.Value);
                if (chance > 0f)
                    for (int i = 0; i < maxRolls; i++)
                        if (UnityEngine.Random.value <= chance) rolls++;
                if (rolls > 0)
                {
                    // A chest in The Wastes also rolls the Wastes spells (WorldTiers.TabletPool); nowhere else does.
                    List<RuneDef> pool = WorldTiers.TabletPool(tier, WorldConfig.ChestOwnTierWeight.Value, wastes);
                    foreach (RuneDef rune in WorldTiers.PickDistinct(pool, rolls))
                    {
                        ItemDrop.ItemData tablet = WorldTiers.MakeItem(WorldTiers.ItemPrefab(RunicIds.Tablet(rune.Id)), 1);
                        if (tablet == null) continue;
                        loot.Add(tablet);
                        RunicConfig.LogDebug($"World: chest {chest} ({why}, tier {tier}) got tablet {rune.Id}.");
                    }
                }
            }

            if (shards)
            {
                float chance = WorldConfig.ChestShardChance.Value;
                if (chance > 0f && UnityEngine.Random.value <= chance)
                {
                    int min = Math.Max(1, WorldConfig.ChestShardMin.Value);
                    int max = Math.Max(min, WorldConfig.ChestShardMax.Value);
                    int count = UnityEngine.Random.Range(min, max + 1);
                    // A chest in The Wastes holds the Wastes shard, like its starred monsters (ShardDrops).
                    string shardName = wastes ? RunicIds.ShardWastes : RunicIds.Shard(tier);
                    GameObject prefab = WorldTiers.ItemPrefab(shardName);
                    ItemDrop.ItemData shard = WorldTiers.MakeItem(prefab, 1);
                    if (shard != null)
                    {
                        shard.m_stack = Mathf.Clamp(count, 1, Math.Max(1, shard.m_shared.m_maxStackSize));
                        loot.Add(shard);
                        RunicConfig.LogDebug($"World: chest {chest} ({why}, tier {tier}) got {shard.m_stack} x {shardName}.");
                    }
                }
            }
            return loot;
        }
    }
}
