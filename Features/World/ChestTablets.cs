using System;
using System.Collections.Generic;
using HarmonyLib;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// Runic's loot in dungeon and camp chests (DESIGN.md §2 "Tablets in chests", §3 chest shards): which chests, the flag on a
    /// chest that has had Runic's roll, and the roll itself for the chest's own inventory.
    ///
    /// Which chests: a Container with a non-empty m_defaultItems table (the world's loot chests; vanilla's own build pieces,
    /// carts and tombstones have none), not an auto-destroying loot bag/crate, and since 0.2.2 NOT one a player built
    /// (<see cref="WorldChests"/>: other mods put the loot chest prefabs in the build menu, table and all).
    ///
    /// The flag (<see cref="RunicIds.ZdoChestToppedUp"/>): 0 = the chest is owed the whole roll (tablet + shards), 1 = owed
    /// the shards (0.1.x/0.2.0 rolled the tablet), <see cref="ChestLoot.RollVersion"/> = settled.
    ///
    /// 1. The fill. Container.Awake (1.0.32 Container.cs:93-97) calls AddDefaultItems only on the ZDO OWNER and only while
    ///    s_addedDefaultItems is false. Since 0.2.2 Runic adds NOTHING there: a chest a player is placing fills inside
    ///    Player.PlacePiece's Instantiate, before SetCreator writes who built it (Player.cs:3103 vs 3113). The postfix only
    ///    makes sure the flag reads 0, so a chest another mod fills a second time is owed a roll again, as before.
    /// 2. The roll: a postfix on Container.CheckForChanges (InvokeRepeating from 0 s, every second, on every instance, right
    ///    after vanilla's own Load; an Invoke never runs inside the call that instantiated the chest, so the creator is
    ///    written by then). On the owner only, for a filled chest that is not player-built: roll what the chest is owed
    ///    (flag 0: tablet + shards; flag 1: shards only), then the flag = RollVersion, looted or not. This is one path for a
    ///    chest that filled a moment ago and for one that filled before Runic (the old "top-up"). A chest the server
    ///    generated for a far zone is destroyed again at once (ghost); its roll is paid by the first owner that loads it.
    ///    libs-Tools/IMPLEMENTATIONS/ContainerInventoryGuard.md ritual: reload when the cached revision is behind the ZDO,
    ///    skip while a player is browsing, write only as the owner, flag before the add so the add's Save stamps the final
    ///    revision. A player-built chest is never flagged and never written to; it is only skipped.
    ///
    /// Per-player loot mods (HearthShare) roll the chest PREFAB's table themselves; that roll carries Runic's loot inside
    /// it (<see cref="ChestLoot"/>), with the same player-built check.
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
                ChestLoot.EndFill(__instance);   // first, so the watch never outlives this fill
                if (!IsLootChest(__instance)) return;
                ZNetView view = __instance.m_nview;
                if (view == null || !view.IsValid() || !view.IsOwner()) return;
                // No Runic loot at the fill (0.2.2): who built the chest is not on its ZDO yet (see the class comment). A fill
                // leaves the chest owed one whole roll, paid by CheckForChanges_Postfix. On a first fill the flag is 0 already;
                // this only matters when another mod fills a settled chest again.
                ZDO zdo = view.GetZDO();
                if (zdo.GetInt(RunicIds.ZdoChestToppedUp, 0) != 0) zdo.Set(RunicIds.ZdoChestToppedUp, 0);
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
                if (!zdo.GetBool(ZDOVars.s_addedDefaultItems)) return;   // never filled: nothing is owed yet
                if (WorldChests.IsPlayerBuilt(zdo))   // 0.2.2: a chest a player built gets no Runic loot, and no flag
                {
                    WorldChests.SaySkipped(__instance, done == 0 ? "top-up" : "top-up (shards)");
                    return;
                }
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
