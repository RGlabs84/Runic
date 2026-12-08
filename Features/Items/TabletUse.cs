using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;

namespace Wub_Runic.Features.Items
{
    /// <summary>
    /// Using a rune tablet (inventory right-click or hotbar key), pattern ValtimaOnline
    /// TreasureMaps/TreasurePatches.cs:35. Humanoid.UseItem (1.0.21) would otherwise try the hovered
    /// Interactable, then ToggleEquipped, then print "use on what?"; the prefix replaces all of that for
    /// tablets only, for the local player only.
    ///
    /// SERVER AUTHORITY (DESIGN.md §7b, FEATURES.md "Authority API"): the server owns the learned set, so a use is a
    /// request (RunicAuthority.RequestLearnFromTablet) and nothing is spent until the verdict arrives:
    /// Learned = consume the tablet; AlreadyKnown = the duplicate rule (the tablet breaks into shards of the rune's
    /// tier, or Wastes shards for a Wastes spell, DESIGN.md §2); anything else (not ready, rate limited, timeout, unknown) = keep the tablet and say why.
    /// One request per rune in flight; a second use of the same rune's tablet before the answer is ignored.
    /// </summary>
    [HarmonyPatch]
    public static class TabletUse
    {
        private static bool _loggedFailure;

        /// <summary>Rune ids with a learn request awaiting the server's verdict.</summary>
        private static readonly HashSet<string> InFlight = new HashSet<string>();

        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.UseItem))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        private static bool UseItem_Prefix(Humanoid __instance, Inventory inventory, ItemDrop.ItemData item)
        {
            try
            {
                RuneDef rune = TabletRune(item);
                if (rune == null) return true;                     // not ours: vanilla as usual
                if (!(__instance is Player player) || player != Player.m_localPlayer) return false;

                Inventory inv = inventory != null ? inventory : player.GetInventory();
                if (inv == null || !inv.ContainsItem(item)) return false;
                if (!InFlight.Add(rune.Id)) return false;          // already asking for this rune

                string tabletPrefab = item.m_dropPrefab.name;
                try
                {
                    RunicAuthority.RequestLearnFromTablet(rune.Id, verdict =>
                    {
                        InFlight.Remove(rune.Id);
                        try { OnVerdict(verdict, rune, inv, item, tabletPrefab); }
                        catch (Exception ex) { LogOnce("tablet verdict failed", ex); }
                    });
                }
                catch
                {
                    InFlight.Remove(rune.Id);
                    throw;
                }
                return false;
            }
            catch (Exception ex)
            {
                LogOnce("tablet use failed", ex);
                return true;
            }
        }

        private static void OnVerdict(LearnVerdict verdict, RuneDef rune, Inventory inv, ItemDrop.ItemData item, string tabletPrefab)
        {
            Player player = Player.m_localPlayer;
            if (player == null) return;
            LearnOutcome outcome = verdict != null ? verdict.Outcome : LearnOutcome.Timeout;

            switch (outcome)
            {
                case LearnOutcome.Learned:
                    // The server has learned it already; the tablet is spent whether or not it is still here.
                    if (!ConsumeTablet(player, inv, item, tabletPrefab))
                        Plugin.Log.LogWarning($"Runic: learned {rune.Id} from a tablet that left the inventory before the server answered.");
                    player.Message(MessageHud.MessageType.Center,
                        Localization.instance.Localize("$runic_msg_tablet_learned", rune.Label, Localization.instance.Localize(rune.NameToken)));
                    return;

                case LearnOutcome.AlreadyKnown:
                    BreakIntoShards(player, rune, inv, item, tabletPrefab);
                    return;

                default:
                    // Not ready, rate limited, timed out, unknown: keep the tablet.
                    player.Message(MessageHud.MessageType.Center,
                        Localization.instance.Localize("$runic_refuse_" + ReasonFor(outcome)));
                    return;
            }
        }

        /// <summary>Already known: the tablet breaks into shards of the rune's tier (DESIGN.md §2). Shards are given
        /// only for a tablet actually removed, so moving the tablet away during the round trip can't mint shards.</summary>
        private static void BreakIntoShards(Player player, RuneDef rune, Inventory inv, ItemDrop.ItemData item, string tabletPrefab)
        {
            if (!ConsumeTablet(player, inv, item, tabletPrefab))
            {
                player.Message(MessageHud.MessageType.Center, Localization.instance.Localize("$runic_refuse_" + RefuseReason.AlreadyKnown));
                return;
            }

            int amount = ItemsConfig.DuplicateTabletShards.Value;
            GameObject shard = PrefabCloner.Get(RunicIds.ShardFor(rune));   // a Wastes spell's tablet breaks into Wastes shards
            if (amount <= 0 || shard == null || shard.GetComponent<ItemDrop>() == null)
            {
                player.Message(MessageHud.MessageType.Center,
                    Localization.instance.Localize("$runic_msg_tablet_known_nothing", rune.Label));
                return;
            }

            GiveOrDrop(player, shard, amount);
            player.Message(MessageHud.MessageType.Center,
                Localization.instance.Localize("$runic_msg_tablet_known", rune.Label, amount.ToString(),
                    Localization.instance.Localize(BasicItems.ShardNameTokenFor(rune))));
        }

        /// <summary>Removes one tablet: the one that was used if it is still carried, else another of the same
        /// prefab in the player's inventory (the stack may have been moved or split during the round trip).</summary>
        private static bool ConsumeTablet(Player player, Inventory inv, ItemDrop.ItemData item, string tabletPrefab)
        {
            if (inv != null && inv.ContainsItem(item))
            {
                inv.RemoveOneItem(item);
                return true;
            }
            Inventory own = player.GetInventory();
            if (own == null) return false;
            foreach (ItemDrop.ItemData other in own.GetAllItems())
            {
                if (other?.m_dropPrefab == null || other.m_dropPrefab.name != tabletPrefab) continue;
                own.RemoveOneItem(other);
                return true;
            }
            return false;
        }

        private static string ReasonFor(LearnOutcome outcome)
        {
            switch (outcome)
            {
                case LearnOutcome.NotReady: return RefuseReason.NotReady;
                case LearnOutcome.RateLimited: return RefuseReason.RateLimited;
                case LearnOutcome.UnknownRune: return RefuseReason.UnknownRune;
                case LearnOutcome.AlreadyKnown: return RefuseReason.AlreadyKnown;
                default: return RefuseReason.Timeout;
            }
        }

        internal static RuneDef TabletRune(ItemDrop.ItemData item)
        {
            GameObject prefab = item?.m_dropPrefab;
            if (prefab == null) return null;
            return BasicItems.TabletRunes.TryGetValue(prefab.name, out RuneDef r) ? r : null;
        }

        private static ItemDrop.ItemData MakeItem(GameObject prefab, int stack)
        {
            ItemDrop drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
            if (drop == null) return null;
            ItemDrop.ItemData data = drop.m_itemData.Clone();
            data.m_dropPrefab = prefab;
            data.m_stack = Math.Max(1, stack);
            data.m_worldLevel = (byte)Game.m_worldLevel;
            return data;
        }

        /// <summary>
        /// Into the inventory, dropping at the player's feet only what does not fit; never both. Same discipline as
        /// World's WorldTiers.GiveOrDrop (MoA Gear/AvalorLootManager.cs:268-316): split by max stack, and ask
        /// CanAddItem on the SAME ItemData that AddItem then takes (1.0.21 Inventory.CanAddItem/AddItem(ItemData)),
        /// because the GameObject overload measures the prefab's world level 0 while AddItem(GameObject) stamps
        /// Game.m_worldLevel: on a world-level world it could count space AddItem won't use, add part, return false,
        /// and the old code then dropped the whole chunk as well.
        /// </summary>
        private static void GiveOrDrop(Player player, GameObject prefab, int amount)
        {
            if (player == null || prefab == null || amount <= 0) return;
            ItemDrop.ItemData shape = MakeItem(prefab, 1);
            if (shape == null) return;
            Inventory inv = player.GetInventory();
            int maxStack = Math.Max(1, shape.m_shared.m_maxStackSize);
            int left = amount;
            while (left > 0)
            {
                int n = Math.Min(left, maxStack);
                left -= n;
                ItemDrop.ItemData chunk = MakeItem(prefab, n);
                if (inv != null && inv.CanAddItem(chunk) && inv.AddItem(chunk)) continue;
                // Did not fit (CanAddItem false: nothing was added). One networked stack at the player's feet.
                Vector3 at = player.transform.position + Vector3.up + UnityEngine.Random.insideUnitSphere * 0.3f;
                ItemDrop.DropItem(MakeItem(prefab, n), n, at, Quaternion.Euler(0f, UnityEngine.Random.Range(0, 360), 0f));
            }
        }

        private static void LogOnce(string what, Exception ex)
        {
            if (_loggedFailure) return;
            _loggedFailure = true;
            Plugin.Log.LogError($"Runic: {what} (logged once): {ex}");
        }
    }
}
