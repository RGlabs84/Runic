using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;

namespace Wub_Runic.Features.Inscriptions
{
    /// <summary>
    /// What an inscription costs and the write itself (YR Imbues.cs TryApply/Consume shape). The rune's
    /// tier picks the shard (RunicIds.ShardFor: a Wastes spell takes the Wastes shard) and the vanilla material; the
    /// station level must reach the rune's tier. Everything is checked before anything is consumed, and nothing is
    /// consumed until the server approves the inscription (DESIGN.md §7b).
    ///
    /// 0.2.0 (DESIGN.md §3d): the cost is a vanilla <c>Piece.Requirement[]</c>, checked with Player.HaveRequirementItems
    /// (a transient Recipe that holds only m_resources) and spent with Player.ConsumeResources, so any chest-crafting
    /// mod that hooks vanilla crafting (QoLoLoL CraftyBoxes, AzuCraftyBoxes) counts the Runic table too. Without such a
    /// mod both calls only look at the player's inventory, exactly like before. Vanilla's own item match applies (an item
    /// below the world level does not count, the same rule a recipe uses).
    /// </summary>
    internal static class InscriptionCost
    {
        internal const string StationName = "$runic_station";

        internal sealed class Line
        {
            public string Prefab;
            public string Label;
            public int Need;
            public bool Missing;   // prefab not found (Items feature not loaded / bad config)
            public bool Met;       // 0.2.0: from HaveRequirementItems, so chest contents count when a chest mod is present
            /// <summary>NOT a count (chest totals are not readable): <see cref="Need"/> when met, else 0. Only here so the
            /// autotest / film tools' "give what is missing" loops (<c>Have &lt; Need</c>) keep working.</summary>
            public int Have => Met ? Need : 0;
            public Piece.Requirement Req;   // null when the prefab is missing
        }

        internal static bool IsRunicStation(CraftingStation station)
            => station != null && station.m_name == StationName;

        /// <summary>The local player's current station if it is the Runic station, else null.</summary>
        internal static CraftingStation CurrentRunicStation(Player player)
        {
            CraftingStation s = player != null ? player.GetCurrentCraftingStation() : null;
            return IsRunicStation(s) ? s : null;
        }

        internal static int StationLevel(CraftingStation station)
            => station != null ? station.GetLevel() : 0;

        /// <summary>Carried items that can take a rune: inscribable type, not inscribed yet, a real
        /// inventory item (never the unarmed prefab). Equipped first, then grid order.</summary>
        internal static List<ItemDrop.ItemData> Candidates(Player player)
        {
            var list = new List<ItemDrop.ItemData>();
            if (player == null) return list;
            foreach (ItemDrop.ItemData item in player.GetInventory().GetAllItems())
            {
                if (!IsEligible(player, item)) continue;
                list.Add(item);
            }
            list.Sort((a, b) =>
            {
                if (a.m_equipped != b.m_equipped) return a.m_equipped ? -1 : 1;
                int row = a.m_gridPos.y.CompareTo(b.m_gridPos.y);
                return row != 0 ? row : a.m_gridPos.x.CompareTo(b.m_gridPos.x);
            });
            return list;
        }

        internal static bool IsEligible(Player player, ItemDrop.ItemData item)
        {
            if (player == null || item == null || item.m_shared == null || item.m_dropPrefab == null) return false;
            if (!ItemRunes.CanBeInscribed(item) || ItemRunes.IsInscribed(item)) return false;
            if (player.m_unarmedWeapon != null && ReferenceEquals(item, player.m_unarmedWeapon.m_itemData)) return false;
            return player.GetInventory().ContainsItem(item);
        }

        /// <summary>The cost of inscribing <paramref name="rune"/> as requirement lines, each with its met flag.
        /// Calls HaveRequirementItems once per line: cheap, but the panel caches it rather than asking every draw.</summary>
        internal static List<Line> Cost(Player player, RuneDef rune)
        {
            var lines = new List<Line>(2);
            if (rune == null) return lines;
            bool upgrader = StationIsUpgrader(player);

            lines.Add(MakeLine(RunicIds.ShardFor(rune), Mathf.Max(0, InscriptionsFeature.ShardCount.Value), upgrader));

            // A Wastes spell pays with a Wastes material instead of a tier's biome drop (DESIGN.md §4c).
            string mat = rune.WastesOnly
                ? InscriptionsFeature.WastesMaterial?.Value
                : InscriptionsFeature.TierMaterial[Mathf.Clamp(rune.Tier, 1, 8)]?.Value;
            int matCount = Mathf.Max(0, InscriptionsFeature.MaterialCount.Value);
            if (!string.IsNullOrEmpty(mat) && matCount > 0)
                lines.Add(MakeLine(mat.Trim(), matCount, upgrader));

            foreach (Line l in lines)
                l.Met = l.Need <= 0 || (!l.Missing && Have(player, new[] { l.Req }));
            return lines;
        }

        /// <summary>The requirement is flagged an upgrader resource exactly when the current station is one: vanilla's
        /// HaveRequirementItems / ConsumeResources skip a requirement whose flag differs from the station's m_upgrader
        /// (1.0.31 Player.cs 2754-2760, 2894-2902), so a plain flag would make the Runic table's own cost invisible.</summary>
        private static bool StationIsUpgrader(Player player)
        {
            CraftingStation s = player != null ? player.GetCurrentCraftingStation() : null;
            return s != null && s.m_upgrader;
        }

        private static Line MakeLine(string prefab, int need, bool upgrader)
        {
            var line = new Line { Prefab = prefab, Need = need };
            GameObject go = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(prefab) : null;
            ItemDrop drop = go != null ? go.GetComponent<ItemDrop>() : null;
            if (drop == null)
            {
                line.Missing = need > 0;
                line.Label = prefab;
                return line;
            }
            line.Label = Localization.instance.Localize(drop.m_itemData.m_shared.m_name);
            line.Req = new Piece.Requirement
            {
                m_resItem = drop,
                m_amount = need,
                m_amountPerLevel = 0,
                m_extraAmountOnlyOneIngredient = 0,
                m_upgraderResource = upgrader,
                m_recover = false,
            };
            return line;
        }

        /// <summary>Vanilla's own check (Player.HaveRequirementItems, private in 1.0.31, open through the publicizer) on a
        /// transient Recipe that holds only the requirements: non-discover mode, quality 1, amount 1. It reads the player's
        /// inventory and the current crafting station and nothing else of the Recipe, so no other field is needed. A
        /// chest mod's Prefix/Finalizer on this very method widens the count to nearby chests.</summary>
        private static bool Have(Player player, Piece.Requirement[] reqs)
        {
            if (player == null || reqs == null) return false;
            Recipe recipe = ScriptableObject.CreateInstance<Recipe>();
            try
            {
                recipe.m_resources = reqs;
                return player.HaveRequirementItems(recipe, false, 1, 1);
            }
            finally
            {
                Object.Destroy(recipe);
            }
        }

        private static Piece.Requirement[] Requirements(List<Line> lines)
        {
            var list = new List<Piece.Requirement>(lines.Count);
            foreach (Line l in lines)
                if (l.Need > 0 && l.Req != null) list.Add(l.Req);
            return list.ToArray();
        }

        internal static bool CanAfford(Player player, RuneDef rune)
        {
            foreach (Line l in Cost(player, rune))
                if (l.Need > 0 && !l.Met) return false;
            return true;
        }

        /// <summary>True while an inscribe request is waiting for the server's verdict (one at a time).</summary>
        internal static bool Pending { get; private set; }

        /// <summary>
        /// The whole inscribe action on the local client (DESIGN.md §7b): every local check, then ask the server
        /// (RunicAuthority.RequestInscribe: rune learned + a Runic station in range), and only on approval check
        /// everything again (the round trip can change the inventory), spend, then write. Nothing is spent before
        /// the approval. Returns false with a message when the request was not sent; otherwise
        /// <paramref name="done"/> runs exactly once, later, with the outcome and a localisable message.
        /// </summary>
        internal static bool RequestInscribe(Player player, ItemDrop.ItemData item, RuneDef rune,
            Action<bool, string> done, out string message)
        {
            message = "$runic_inscr_failed";
            if (Pending) { message = "$runic_inscr_waiting"; return false; }
            if (!Check(player, item, rune, out message)) return false;

            Pending = true;
            try
            {
                RunicAuthority.RequestInscribe(rune.Id, verdict =>
                {
                    Pending = false;
                    bool ok = false;
                    string msg = "$runic_inscr_failed";
                    try
                    {
                        Player now = Player.m_localPlayer;
                        if (verdict == null || !verdict.Approved)
                            msg = "$runic_refuse_" + (verdict != null && !string.IsNullOrEmpty(verdict.Reason) ? verdict.Reason : RefuseReason.Timeout);
                        else if (now == null || now != player)
                            msg = "$runic_inscr_failed";
                        else
                            ok = SpendAndWrite(now, item, rune, out msg);
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.LogError($"Runic: inscribing with {rune.Id} failed after approval: {ex}");
                        ok = false;
                        msg = "$runic_inscr_failed";
                    }
                    done?.Invoke(ok, msg);
                });
            }
            catch
            {
                Pending = false;
                throw;
            }
            message = "$runic_inscr_waiting";
            return true;
        }

        /// <summary>Every local precondition (station and its level, rune learned in the mirror, item eligible,
        /// every cost line met, the write's own refusals). Spends nothing.</summary>
        private static bool Check(Player player, ItemDrop.ItemData item, RuneDef rune, out string message)
        {
            message = "$runic_inscr_failed";
            if (player == null || item == null || rune == null) return false;

            CraftingStation station = CurrentRunicStation(player);
            if (station == null) return false;
            if (StationLevel(station) < rune.Tier)
            {
                message = $"$runic_inscr_station_level {rune.Tier}";
                return false;
            }
            if (!PlayerRunes.IsLearned(player, rune.Id)) { message = "$runic_refuse_" + RefuseReason.NotLearned; return false; }
            if (!IsEligible(player, item)) return false;
            // Armor takes defensive runes only; an unavailable Wastes spell is refused (ItemRunes.Inscribe would too).
            if (!ItemRunes.CanInscribeWith(item, rune)) { message = "$runic_inscr_cannot_rune"; return false; }

            foreach (Line l in Cost(player, rune))
            {
                if (l.Need > 0 && !l.Met)
                {
                    message = "$runic_inscr_lacking";
                    return false;
                }
            }

            // ItemRunes.Inscribe refuses overwrites and unknown ids: verify those before spending anything.
            if (RuneCatalog.Get(rune.Id) == null || ItemRunes.IsInscribed(item)) return false;
            return true;
        }

        /// <summary>After the server's approval: check again, spend, write. Check-everything-then-spend-then-write.</summary>
        private static bool SpendAndWrite(Player player, ItemDrop.ItemData item, RuneDef rune, out string message)
        {
            if (!Check(player, item, rune, out message)) return false;

            // Spent through vanilla's own ConsumeResources: from the inventory, and from nearby chests when a chest mod
            // hooks it. Every line was just checked met (Check above), so nothing is partially paid.
            List<Line> cost = Cost(player, rune);
            player.ConsumeResources(Requirements(cost), 1);

            if (!ItemRunes.Inscribe(item, rune.Id))
            {
                // Should be unreachable after the checks above; never silently eat the materials.
                Plugin.Log.LogError($"Runic: inscribing '{item.m_shared.m_name}' with {rune.Id} failed after paying; refunding.");
                foreach (Line l in cost)
                    if (l.Need > 0 && l.Prefab != null)
                        GiveOrDrop(player, ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(l.Prefab) : null, l.Need);
                message = "$runic_inscr_failed";
                return false;
            }

            Plugin.Log.LogInfo($"Runic: inscribed '{item.m_shared.m_name}' (q{item.m_quality}) with {rune.Id}.");
            message = $"$runic_inscr_done {item.m_shared.m_name}: {rune.NameToken}";

            // Republish the glow now: a same-hash item does not rebuild its instance, so the ZDO int is
            // what tells every peer (YR Imbues.AfterChange).
            InscriptionSync.Publish(player);
            return true;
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
        /// Refund into the inventory, dropping at the player's feet only what does not fit; never lost, never both.
        /// The vanilla AddItem(string, ...) the old refund used returns null for an unstackable item with no free
        /// slot (lost), and for a stackable overflow drops ONE default-stack copy (1.0.21 Inventory.AddItem 961-1018),
        /// losing the rest. Same discipline as World's WorldTiers.GiveOrDrop (MoA Gear/AvalorLootManager.cs:268-316):
        /// split by max stack, CanAddItem on the same ItemData AddItem then takes, else ItemDrop.DropItem.
        /// </summary>
        private static void GiveOrDrop(Player player, GameObject prefab, int amount)
        {
            if (player == null || amount <= 0) return;
            ItemDrop.ItemData shape = MakeItem(prefab, 1);
            if (shape == null)
            {
                Plugin.Log.LogError($"Runic: could not refund {amount} x '{(prefab != null ? prefab.name : "?")}' (no item prefab).");
                return;
            }
            Inventory inv = player.GetInventory();
            int maxStack = Math.Max(1, shape.m_shared.m_maxStackSize);
            int left = amount;
            while (left > 0)
            {
                int n = Math.Min(left, maxStack);
                left -= n;
                ItemDrop.ItemData chunk = MakeItem(prefab, n);
                if (inv != null && inv.CanAddItem(chunk) && inv.AddItem(chunk)) continue;
                Vector3 at = player.transform.position + Vector3.up + UnityEngine.Random.insideUnitSphere * 0.3f;
                ItemDrop.DropItem(MakeItem(prefab, n), n, at, Quaternion.Euler(0f, UnityEngine.Random.Range(0, 360), 0f));
            }
        }
    }
}
