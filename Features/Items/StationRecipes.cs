using System.Collections.Generic;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Items
{
    /// <summary>
    /// Recipes at the Runic station: the spellbook (level 1) and the 36 class armor pieces (YR Recipes.cs
    /// pattern: Recipe objects made once, every field re-applied each pass, re-entrant m_recipes add).
    ///
    /// Armor cost = a fresh copy of the DONOR's own vanilla recipe requirements (biome materials, the
    /// per-level upgrade costs and the Upgrader idol, so the Forge of Potential treats them like vanilla
    /// gear) plus Rune Shards of the armor tier's biome. Station level: GetRequiredStationLevel(q) =
    /// max(1, m_minStationLevel) + (q - 1) (DESIGN.md §9.11), floors 1/3/4/5 per tier, so every tier reaches ★4 at station level 8.
    ///
    /// A recipe is withheld while the station isn't built yet (it needs ZNetScene); a stationless recipe
    /// would be craftable anywhere. That is why this runs as both an item stage and a scene stage.
    /// </summary>
    internal static class StationRecipes
    {
        private static readonly Dictionary<string, Recipe> Recipes = new Dictionary<string, Recipe>();

        internal static void Ensure()
        {
            if (!PrefabCloner.IsObjectDbReady()) return;

            CraftingStation station = StationPieces.Station;
            if (station == null)
            {
                RunicConfig.LogDebug("Items: Runic station not built yet - station recipes withheld this pass.");
                return;
            }

            EnsureSpellbook(station);
            foreach (ArmorSets.ArmorDef d in ArmorSets.All)
                EnsureArmor(d, station);
        }

        private static Recipe GetOrCreate(string itemPrefab)
        {
            if (Recipes.TryGetValue(itemPrefab, out Recipe r) && ItemKit.IsAlive(r)) return r;
            r = ScriptableObject.CreateInstance<Recipe>();
            r.name = "Recipe_" + itemPrefab;
            r.hideFlags = HideFlags.HideAndDontSave;
            Recipes[itemPrefab] = r;
            return r;
        }

        private static void Publish(Recipe r)
        {
            List<Recipe> list = ObjectDB.instance.m_recipes;
            if (!list.Contains(r)) list.Add(r);
        }

        private static void EnsureSpellbook(CraftingStation station)
        {
            GameObject book = PrefabCloner.Get(RunicIds.Spellbook);
            ItemDrop drop = book != null ? book.GetComponent<ItemDrop>() : null;
            if (drop == null) return;

            Recipe r = GetOrCreate(RunicIds.Spellbook);
            r.m_item = drop;
            r.m_amount = 1;
            r.m_enabled = true;
            r.m_craftingStation = station;
            r.m_repairStation = null;
            r.m_minStationLevel = 1;
            r.m_requireOnlyOneIngredient = false;
            r.m_listSortWeight = 10;   // first in the "weight" sort (InventoryGui.UpdateRecipeList bySortWeight)
            r.m_resources = ItemKit.Reqs(
                ItemKit.Req("DeerHide", 4),
                ItemKit.Req("LeatherScraps", 6),
                ItemKit.Req("Resin", 5),
                ItemKit.Req("HardAntler", 1));
            Publish(r);
        }

        private static void EnsureArmor(ArmorSets.ArmorDef d, CraftingStation station)
        {
            GameObject item = PrefabCloner.Get(d.Prefab);
            ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
            if (drop == null) return;

            var reqs = new List<Piece.Requirement>();
            Recipe vanilla = ItemKit.FindRecipeFor(d.Donor);
            if (vanilla != null && vanilla.m_resources != null)
            {
                foreach (Piece.Requirement req in vanilla.m_resources)
                    if (req != null && ItemKit.IsAlive(req.m_resItem)) reqs.Add(ItemKit.Copy(req));
            }
            else
            {
                Plugin.Log.LogWarning($"Runic: no vanilla recipe found for donor '{d.Donor}' - '{d.Prefab}' costs only Rune Shards.");
            }

            Piece.Requirement shards = ItemKit.Req(RunicIds.Shard(d.ShardTier),
                ItemsConfig.ArmorShardsPerPiece.Value, ItemsConfig.ArmorShardsPerUpgrade.Value);
            if (shards != null) reqs.Add(shards);

            if (reqs.Count == 0) return;   // never publish a free recipe

            Recipe r = GetOrCreate(d.Prefab);
            r.m_item = drop;
            r.m_amount = 1;
            r.m_enabled = true;
            r.m_craftingStation = station;
            r.m_repairStation = null;
            r.m_minStationLevel = d.MinStationLevel;
            r.m_requireOnlyOneIngredient = false;
            // Default 100 for all 36 would leave the "weight" sort to fall back to item weight then name, which
            // interleaves the tiers; this groups by tier, then class, then helmet/chest/legs.
            r.m_listSortWeight = 100 + d.Tier * 20 + (int)d.Class * 3 + (int)d.Slot;   // class 1..3, slot 0..2: < 20
            r.m_resources = reqs.ToArray();
            Publish(r);
        }
    }
}
