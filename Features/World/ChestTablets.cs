using System;
using System.Collections.Generic;
using HarmonyLib;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// Runic's loot in dungeon and camp chests (DESIGN.md §2 "Tablets in chests", §3 chest shards): which chests, the flag on a
    /// chest that has had Runic's roll, and the one-time top-up of chests that filled without it.
    ///
    /// Which chests: a Container with a non-empty m_defaultItems table (world loot chests; player-built chests,
    /// carts and tombstones have none), not an auto-destroying loot bag/crate.
    ///
    /// 0.2.1: the roll itself (a tablet roll plus a Rune Shard roll) rides INSIDE the chest's loot-table roll, see
    /// <see cref="ChestLoot"/>, so every roller of the table gets it (vanilla's fill, HearthShare's personal shares). This class
    /// no longer adds anything at fill time; it only flags the chest.
    ///
    /// 1. New fills. Container.Awake (1.0.32 Container.cs:93-97) calls AddDefaultItems only on the ZDO OWNER and only while
    ///    s_addedDefaultItems is false; vanilla's AddDefaultItems rolls m_defaultItems.GetDropListItems, where ChestLoot adds
    ///    Runic's loot. A postfix here then flags the chest at <see cref="ChestLoot.RollVersion"/>, so the top-up below never
    ///    adds a second roll. If a mod replaced the fill and the table was never rolled (ChestLoot.BeginFill/EndFill watch),
    ///    the postfix adds Runic's loot directly, as 0.2.0 did.
    /// 2. One-time top-up of chests that filled before (no flag: before Runic, or Runic not ready; flag 1: 0.1.x/0.2.0 rolled
    ///    the tablet only): a postfix on Container.CheckForChanges (InvokeRepeating every second on every instance, right after
    ///    vanilla's own Load). On the owner only: roll what the chest has not had yet (flag 0: tablet + shards; flag 1: shards
    ///    only), then the flag = RollVersion, looted or not. libs-Tools/IMPLEMENTATIONS/ContainerInventoryGuard.md ritual:
    ///    reload when the cached revision is behind the ZDO, skip while a player is browsing, write only as the owner, flag
    ///    before the add so the add's Save stamps the final revision. A chest nobody has opened yet is left to path 1.
    ///
    /// Insertion (top-up only; ported from MoA, see AddOne): CanAddItem before AddItem, the chest's own size respected.
    /// </summary>
    [HarmonyPatch]
    internal static class ChestTablets
    {
        internal static bool IsLootChest(Container c)
        {
            return c != null && !c.m_autoDestroyEmpty && c.m_defaultItems != null
                   && c.m_defaultItems.m_drops != null && c.m_defaultItems.m_drops.Count > 0;
        }

        /// <summary>True once the Items feature's tablets exist this session (otherwise leave chests unflagged).</summary>
        internal static bool TabletsReady() => WorldTiers.ItemPrefab(RunicIds.Tablet(RuneCatalog.All[0].Id)) != null;

        [HarmonyPatch(typeof(Container), "AddDefaultItems")]
        [HarmonyPrefix]
        private static void AddDefaultItems_Prefix(Container __instance) => ChestLoot.BeginFill(__instance);

        [HarmonyPatch(typeof(Container), "AddDefaultItems")]
        [HarmonyPostfix]
        private static void AddDefaultItems_Postfix(Container __instance)
        {
            try
            {
                bool rolled = ChestLoot.EndFill(__instance);   // first, so the watch never outlives this fill
                if (!IsLootChest(__instance)) return;
                ZNetView view = __instance.m_nview;
                if (view == null || !view.IsValid() || !view.IsOwner()) return;
                if (!TabletsReady()) return;   // the fill carried no Runic loot: flag stays 0, the top-up rolls once the items exist
                view.GetZDO().Set(RunicIds.ZdoChestToppedUp, ChestLoot.RollVersion);
                if (rolled) return;

                // Another mod replaced vanilla's fill without rolling the chest's table: add Runic's loot directly (0.2.0's way).
                foreach (ItemDrop.ItemData item in ChestLoot.Roll(__instance.transform.position, tablets: true, shards: true,
                             __instance.name, "fill (direct)"))
                    if (!AddOne(__instance, item)) break;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: chest loot at fill failed: " + ex.Message);
            }
        }

        [HarmonyPatch(typeof(Container), "CheckForChanges")]
        [HarmonyPostfix]
        private static void CheckForChanges_Postfix(Container __instance)
        {
            try
            {
                if (!IsLootChest(__instance)) return;
                ZNetView view = __instance.m_nview;
                if (view == null || !view.IsValid() || !view.IsOwner()) return;
                ZDO zdo = view.GetZDO();
                int done = zdo.GetInt(RunicIds.ZdoChestToppedUp, 0);
                if (done >= ChestLoot.RollVersion) return;
                if (!zdo.GetBool(ZDOVars.s_addedDefaultItems)) return;   // never filled: path 1 handles it
                if (__instance.IsInUse()) return;   // a player is browsing (owner-side m_inUse)
                if (!TabletsReady()) return;

                // The guard: the Inventory is a cache of s_items; bring it up to the ZDO before writing.
                if (__instance.m_lastRevision != zdo.DataRevision && !__instance.Load()) return;
                if (__instance.m_lastRevision != zdo.DataRevision) return;

                zdo.Set(RunicIds.ZdoChestToppedUp, ChestLoot.RollVersion);   // before the add, so the add's Save stamps the final revision
                string why = done == 0 ? "top-up" : "top-up (shards)";
                List<ItemDrop.ItemData> loot = ChestLoot.Roll(__instance.transform.position, tablets: done < 1, shards: true,
                    __instance.name, why);
                foreach (ItemDrop.ItemData item in loot)
                    if (!AddOne(__instance, item)) break;   // chest full: the rest would not fit either
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: chest loot top-up failed: " + ex.Message);
            }
        }

        /// <summary>
        /// One item into a chest, MoA's insertion discipline (Gear/AvalorLootManager.cs:250-316, and MistsofAvalor.md
        /// "1.0.2": ask CanAddItem before adding). The item is a fresh clone with m_dropPrefab set (WorldTiers.MakeItem via
        /// ChestLoot.Roll). The chest keeps its own size (never resized: these are vanilla chests other mods and players rely on);
        /// a full chest is logged, never a silent drop, never a partial add. The cheat flag mirrors vanilla's AddDefaultItems
        /// (1.0.32 Container.cs:106-109).
        /// </summary>
        private static bool AddOne(Container c, ItemDrop.ItemData item)
        {
            Inventory inv = c.GetInventory();
            if (inv == null || item == null) return false;
            if (c.m_nview.GetZDO().IsCheated() && !PlayerProfile.s_bypassCheatChecks) item.m_cheated = true;
            string what = item.m_dropPrefab != null ? item.m_dropPrefab.name : item.m_shared.m_name;
            if (!inv.CanAddItem(item))
            {
                Plugin.Log.LogInfo($"Runic: chest {c.name} at {c.transform.position:F0} is full ({inv.GetEmptySlots()} free of " +
                                   $"{inv.GetWidth() * inv.GetHeight()}); its {what} x{item.m_stack} was not added.");
                return false;
            }
            if (!inv.AddItem(item))   // owner: Inventory.Changed -> Container.OnContainerChanged -> Save (s_items)
            {
                Plugin.Log.LogWarning($"Runic: chest {c.name} refused {what} although CanAddItem said it fits.");
                return false;
            }
            return true;
        }
    }
}
