using System;
using System.Collections.Generic;
using HarmonyLib;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Inscriptions
{
    /// <summary>
    /// Trap 10: a forge upgrade REMOVES the old item and adds a fresh one from the prefab, so the
    /// inscription in m_customData would be lost (port of YR Imbues.cs ImbueUpgradeHooks).
    ///
    /// Verified against InventoryGui.DoCrafting in the 1.0.21 decompile: the upgrade item's m_gridPos is
    /// taken as `position`, the item is unequipped and removed, then one of
    ///  - normal station:          AddItem(prefab, ..., quality + 1, ..., position)
    ///  - upgrader success:        AddItem(prefab, ..., quality + 1, ..., position)
    ///  - upgrader fail:           AddItem(prefab, ..., quality - 1, ..., position)   (level lost; keep the rune)
    ///  - upgrader break:          item gone; ingredients maybe returned at (-1,-1) (nothing to restore)
    /// The postfix restores onto the item now at the old grid position only when it is the same item kind
    /// (same m_shared.m_name) and has no inscription of its own, so a returned ingredient that drops into
    /// the freed slot after a break is never touched. Both Runic keys are carried (the inscription and, for
    /// an upgradable spellbook, its loadout).
    /// </summary>
    [HarmonyPatch]
    public static class UpgradeCarry
    {
        private static readonly string[] CarriedKeys = { RunicIds.ItemInscription, RunicIds.ItemLoadout };

        private sealed class Stash
        {
            public Dictionary<string, string> Data;
            public Vector2i GridPos;
            public string SharedName;
            public int Quality;
        }

        [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.DoCrafting))]
        [HarmonyPrefix]
        private static void DoCrafting_Prefix(InventoryGui __instance, out object __state)
        {
            __state = null;
            try
            {
                ItemDrop.ItemData item = __instance.m_craftUpgradeItem;
                if (item?.m_customData == null) return;
                Dictionary<string, string> data = null;
                foreach (string key in CarriedKeys)
                {
                    if (!item.m_customData.TryGetValue(key, out string v) || string.IsNullOrEmpty(v)) continue;
                    if (data == null) data = new Dictionary<string, string>();
                    data[key] = v;
                }
                if (data == null) return;
                __state = new Stash
                {
                    Data = data,
                    GridPos = item.m_gridPos,
                    SharedName = item.m_shared.m_name,
                    Quality = item.m_quality,
                };
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Runic: inscription upgrade stash failed (the rune may be lost on this upgrade): " + ex);
            }
        }

        [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.DoCrafting))]
        [HarmonyPostfix]
        private static void DoCrafting_Postfix(Player player, object __state)
        {
            if (!(__state is Stash stash) || player == null) return;
            try
            {
                ItemDrop.ItemData item = player.GetInventory().GetItemAt(stash.GridPos.x, stash.GridPos.y);
                if (item == null || item.m_shared.m_name != stash.SharedName)
                {
                    // Broke (or DoCrafting bailed after removal, which 1.0.21 never does). Nothing to restore.
                    Plugin.Log.LogInfo($"Runic: '{stash.SharedName}' did not come back from the upgrade; its inscription went with it.");
                    return;
                }
                if (item.m_customData == null) item.m_customData = new Dictionary<string, string>();

                bool restored = false;
                foreach (KeyValuePair<string, string> kv in stash.Data)
                {
                    // Already present = DoCrafting returned early and this is the original item.
                    if (item.m_customData.ContainsKey(kv.Key)) continue;
                    item.m_customData[kv.Key] = kv.Value;
                    restored = true;
                }
                if (!restored) return;

                string outcome = item.m_quality > stash.Quality ? "upgraded" : item.m_quality < stash.Quality ? "level lost" : "unchanged";
                Plugin.Log.LogInfo($"Runic: carried runes across '{item.m_shared.m_name}' {stash.Quality} -> {item.m_quality} ({outcome}).");
                InscriptionSync.Publish(player);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Runic: inscription upgrade carry-over failed (the rune may be lost): " + ex);
            }
        }
    }
}
