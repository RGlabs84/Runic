using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// Rune tablets in dungeon and camp chests (DESIGN.md §2 "Tablets in chests").
    ///
    /// Which chests: a Container with a non-empty m_defaultItems table (world loot chests; player-built chests,
    /// carts and tombstones have none), not an auto-destroying loot bag/crate.
    ///
    /// 1. New fills. Container.Awake (1.0.21 decompile 122972-123007) calls AddDefaultItems only on the ZDO OWNER
    ///    and only while s_addedDefaultItems is false, into the brand-new inventory, and every AddItem saves (owner,
    ///    OnContainerChanged 123370). A postfix there flags the chest topped up, then rolls, so the top-up below never
    ///    adds a second roll. Vanilla's own fill is untouched.
    /// 2. One-time top-up of chests that already filled before the mod: a postfix on Container.CheckForChanges
    ///    (123062; InvokeRepeating every second on every instance, right after vanilla's own Load 123387). On the
    ///    owner only, when s_addedDefaultItems is set and RunicIds.ZdoChestToppedUp is not: one roll, then the
    ///    flag = 1, looted or not. libs-Tools/IMPLEMENTATIONS/ContainerInventoryGuard.md ritual: reload when the
    ///    cached revision is behind the ZDO, skip while a player is browsing, write only as the owner, flag before
    ///    the add so the add's Save stamps the final revision. A chest nobody has opened yet is left to path 1.
    ///
    /// What goes in and how (ported from MoA, see RollTablet / AddOne): a rune of the area's tier or lower from a
    /// pool weighted toward the area's own tier, distinct per chest, cloned donor ItemData, CanAddItem before
    /// AddItem, the chest's own size respected.
    /// </summary>
    [HarmonyPatch]
    internal static class ChestTablets
    {
        private static bool IsLootChest(Container c)
        {
            return c != null && !c.m_autoDestroyEmpty && c.m_defaultItems != null
                   && c.m_defaultItems.m_drops != null && c.m_defaultItems.m_drops.Count > 0;
        }

        /// <summary>True once the Items feature's tablets exist this session (otherwise leave chests unflagged).</summary>
        private static bool TabletsReady() => WorldTiers.ItemPrefab(RunicIds.Tablet(RuneCatalog.All[0].Id)) != null;

        [HarmonyPatch(typeof(Container), "AddDefaultItems")]
        [HarmonyPostfix]
        private static void AddDefaultItems_Postfix(Container __instance)
        {
            try
            {
                if (!IsLootChest(__instance)) return;
                ZNetView view = __instance.m_nview;
                if (view == null || !view.IsValid() || !view.IsOwner()) return;
                if (!TabletsReady()) return;   // flag stays 0: the top-up rolls once the tablets exist
                ZDO zdo = view.GetZDO();
                zdo.Set(RunicIds.ZdoChestToppedUp, 1);
                RollTablet(__instance, "fill");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: adding a tablet to a filling chest failed: " + ex.Message);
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
                if (zdo.GetInt(RunicIds.ZdoChestToppedUp, 0) != 0) return;
                if (!zdo.GetBool(ZDOVars.s_addedDefaultItems)) return;   // never filled: path 1 handles it
                if (__instance.IsInUse()) return;   // a player is browsing (owner-side m_inUse)
                if (!TabletsReady()) return;

                // The guard: the Inventory is a cache of s_items; bring it up to the ZDO before writing.
                if (__instance.m_lastRevision != zdo.DataRevision && !__instance.Load()) return;
                if (__instance.m_lastRevision != zdo.DataRevision) return;

                zdo.Set(RunicIds.ZdoChestToppedUp, 1);   // before the add, so the add's Save stamps the final revision
                RollTablet(__instance, "top-up");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: chest tablet top-up failed: " + ex.Message);
            }
        }

        /// <summary>
        /// The tablet roll(s) for one chest. Which tablets: MoA's banded pool (WorldTiers.TabletPool, after
        /// Gear/AvalorLootManager.cs:110-137), each roll at the synced chance, distinct runes per chest
        /// (AvalorLootManager.cs:78-89). DESIGN.md §2's "one tablet roll" is the default (Tablet Rolls = 1).
        /// </summary>
        private static void RollTablet(Container c, string why)
        {
            float chance = WorldConfig.ChestTabletChance.Value;
            if (chance <= 0f) return;
            int rolls = 0;
            int maxRolls = Math.Max(1, WorldConfig.ChestTabletRolls.Value);
            for (int i = 0; i < maxRolls; i++)
                if (UnityEngine.Random.value <= chance) rolls++;
            if (rolls == 0) return;

            int tier = WorldTiers.TierAt(c.transform.position);
            // A chest in The Wastes also rolls the Wastes spells (WorldTiers.TabletPool); nowhere else does.
            List<RuneDef> pool = WorldTiers.TabletPool(tier, WorldConfig.ChestOwnTierWeight.Value, WorldTiers.IsWastesSpot(c.transform.position));
            foreach (RuneDef rune in WorldTiers.PickDistinct(pool, rolls))
            {
                GameObject tablet = WorldTiers.ItemPrefab(RunicIds.Tablet(rune.Id));
                if (tablet == null) continue;
                if (!AddOne(c, tablet)) break;   // chest full: the rest would not fit either
                RunicConfig.LogDebug($"World: chest {c.name} ({why}, tier {tier}) got tablet {rune.Id}.");
            }
        }

        /// <summary>
        /// One item into a chest, MoA's insertion discipline (Gear/AvalorLootManager.cs:250-316, and MistsofAvalor.md
        /// "1.0.2": ask CanAddItem before adding): a fresh clone of the donor ItemData with m_dropPrefab set
        /// (WorldTiers.MakeItem), CanAddItem first, then AddItem. The chest keeps its own size (never resized: these are
        /// vanilla chests other mods and players rely on); a full chest is logged, never a silent drop, never a
        /// partial add. The cheat flag mirrors vanilla's AddDefaultItems (1.0.21 decompile 123010-123020).
        /// </summary>
        private static bool AddOne(Container c, GameObject prefab)
        {
            Inventory inv = c.GetInventory();
            ItemDrop.ItemData item = WorldTiers.MakeItem(prefab, 1);
            if (inv == null || item == null) return false;
            if (c.m_nview.GetZDO().GetInt(ZDOVars.s_cheated) == 2 && !PlayerProfile.s_bypassCheatChecks) item.m_cheated = true;
            if (!inv.CanAddItem(item))
            {
                Plugin.Log.LogInfo($"Runic: chest {c.name} at {c.transform.position:F0} is full ({inv.GetEmptySlots()} free of " +
                                   $"{inv.GetWidth() * inv.GetHeight()}); its rune tablet ({prefab.name}) was not added.");
                return false;
            }
            if (!inv.AddItem(item))   // owner: Inventory.Changed -> Container.OnContainerChanged -> Save (s_items)
            {
                Plugin.Log.LogWarning($"Runic: chest {c.name} refused {prefab.name} although CanAddItem said it fits.");
                return false;
            }
            return true;
        }
    }
}
