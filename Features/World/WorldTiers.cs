using System;
using System.Collections.Generic;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>Tier of a spot (DESIGN.md §4: one tier per biome), random runes, and prefab lookups by name.</summary>
    internal static class WorldTiers
    {
        /// <summary>
        /// Outdoor camp locations, by the location prefab name (ZoneLocation.m_prefab.Name, which ZoneSystem copies
        /// into m_prefabName). Checked against the 1.0.15 location lists (BetterContinents-TestMaps
        /// locations_1.0.15_summary.txt, every entry enabled); config-editable for 1.0.21 renames. Swamp and
        /// Mountains have no clear outdoor camp; their tiers come from crypts / frost caves (dungeon stones).
        /// </summary>
        internal const string DefaultCampLocations =
            "WoodVillage1,WoodFarm1," +                                 // Meadows: draugr village, draugr farm
            "Greydwarf_camp1," +                                        // Black Forest: greydwarf camp
            "GoblinCamp2,StoneTower1,StoneTower3," +                    // Plains: fuling village, fuling towers
            "Mistlands_Excavation1,Mistlands_Excavation2,Mistlands_Excavation3," + // Mistlands: dvergr digs
            "CharredFortress," +                                        // Ashlands: charred fortress
            "NorthVillage,LumberCamp";                                  // Deep North: villages, lumber camp

        /// <summary>Tier 1..8 of a world position, from the biome under it. Ocean takes the tier of the NEAREST
        /// land biome (decided 2026-11-17): rings of samples outward every 100 m, up to 3 km.</summary>
        internal static int TierAt(Vector3 point)
        {
            WorldGenerator wg = WorldGenerator.instance;
            if (wg == null) return 1;
            Heightmap.Biome b = wg.GetBiome(point);
            if (b != Heightmap.Biome.Ocean) return TierOf(b);
            for (float r = 100f; r <= 3000f; r += 100f)
            {
                int samples = Mathf.Clamp(Mathf.RoundToInt(r / 25f), 8, 96);
                for (int i = 0; i < samples; i++)
                {
                    float a = i * Mathf.PI * 2f / samples;
                    Heightmap.Biome nb = wg.GetBiome(point.x + Mathf.Cos(a) * r, point.z + Mathf.Sin(a) * r);
                    if (nb != Heightmap.Biome.Ocean && nb != Heightmap.Biome.None) return TierOf(nb);
                }
            }
            return 4;   // open ocean with no land in 3 km
        }

        /// <summary>
        /// Tier of a biome. 0.2.0 bug fix: the default arm used to answer 1 for every biome it did not know, so The Wastes (an
        /// Expand World Data biome, id 1024 in tests) rolled MEADOWS-tier stones, tablets and shards. A Wastes biome now counts as
        /// <see cref="RuneCatalog.WastesTier"/> (T7, between Ashlands and Deep North). The check goes through
        /// <see cref="WastesCompat"/> (by plugin GUID and reflection, no reference to The Wastes), so it is false without it.
        /// Then Ninefall's realm tier (<see cref="NinefallCompat"/>, same rules), then the vanilla switch.
        /// </summary>
        internal static int TierOf(Heightmap.Biome biome)
        {
            if (WastesCompat.IsWastes(biome)) return RuneCatalog.WastesTier;
            // Ninefall (DESIGN §4d): its answer for a partner realm's own biome id. Vanilla ids keep their vanilla numbers there,
            // and 0 (not installed, not linked, unknown, or the server's "Ninefall Link" off) falls through to the vanilla switch.
            int realm = WorldConfig.NinefallLinkOn ? NinefallCompat.RealmTier(biome) : 0;
            if (realm > 0) return realm;
            switch (biome)
            {
                case Heightmap.Biome.Meadows: return 1;
                case Heightmap.Biome.BlackForest: return 2;
                case Heightmap.Biome.Swamp: return 3;
                case Heightmap.Biome.Mountain: return 4;
                case Heightmap.Biome.Plains: return 5;
                case Heightmap.Biome.Mistlands: return 6;
                case Heightmap.Biome.AshLands: return 7;
                case Heightmap.Biome.DeepNorth: return 8;
                default: return 1;
            }
        }

        /// <summary>True when this exact point is in The Wastes (never for the ocean next to it, whose TIER follows the nearest land
        /// but which is not a Wastes spot). Only then do stones, chests and shards use the Wastes pool.</summary>
        internal static bool IsWastesSpot(Vector3 point) => WastesCompat.IsWastesAt(point);

        /// <summary>An item prefab by name (ObjectDB first, then ZNetScene), or null if the Items feature did not make it.</summary>
        internal static GameObject ItemPrefab(string name)
        {
            GameObject go = null;
            if (ObjectDB.instance != null) go = ObjectDB.instance.GetItemPrefab(name);
            if (go == null && ZNetScene.instance != null) go = ZNetScene.instance.GetPrefab(name);
            return go != null && go.GetComponent<ItemDrop>() != null ? go : null;
        }

        private static string _campRaw;
        private static HashSet<string> _camps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal static bool IsCamp(string locationName)
        {
            if (string.IsNullOrEmpty(locationName) || WorldConfig.CampLocations == null) return false;
            string raw = WorldConfig.CampLocations.Value ?? "";
            if (!ReferenceEquals(raw, _campRaw))
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string part in raw.Split(','))
                {
                    string t = part.Trim();
                    if (t.Length > 0) set.Add(t);
                }
                _camps = set;
                _campRaw = raw;
            }
            return _camps.Contains(locationName);
        }

        /// <summary>
        /// A fresh ItemData for <paramref name="prefab"/>, ready for Inventory.AddItem(ItemData) or ItemDrop.DropItem.
        /// Vanilla's own recipe, DropTable.AddItemToList (1.0.21 decompile 67917-67927): Clone the prefab's data, set
        /// m_dropPrefab, m_stack and m_worldLevel. MoA Gear/AvalorLootManager.cs:263-292 is why m_dropPrefab matters:
        /// a prefab's Awake never ran, so a bare Clone() has it null, Inventory.Save writes "" and the item vanishes
        /// on the next load. One clone per AddItem call: AddItem stores the very object it is given.
        /// </summary>
        internal static ItemDrop.ItemData MakeItem(GameObject prefab, int stack)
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
        /// Puts items into a player's inventory, dropping at their feet only what does not fit; never both.
        /// MoA Gear/AvalorLootManager.cs:268-316: split the amount by the item's max stack, ask CanAddItem before every
        /// AddItem. The CanAddItem check is made on the SAME ItemData that is then added (1.0.21 Inventory.CanAddItem
        /// 68087-68104 / AddItem 68106-68167): the GameObject overload measured the prefab's m_worldLevel (0) while
        /// AddItem(GameObject) stamps Game.m_worldLevel, so on a world-level world CanAddItem could count stack space
        /// AddItem would not use, AddItem would add part and return false, and the whole chunk was dropped too.
        /// </summary>
        internal static void GiveOrDrop(Player player, GameObject prefab, int amount)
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
                // Did not fit (CanAddItem false: nothing was added). One networked stack at the player's feet, like
                // vanilla's own overflow drop (ItemDrop.DropItem 71036).
                Vector3 at = player.transform.position + Vector3.up + UnityEngine.Random.insideUnitSphere * 0.3f;
                ItemDrop.DropItem(MakeItem(prefab, n), n, at, Quaternion.Euler(0f, UnityEngine.Random.Range(0, 360), 0f));
            }
        }

        // ---- Tablet pool (chest tablets) ---------------------------------------------------------------------
        //
        // MoA Gear/AvalorLootManager.cs:110-137 + IMPLEMENTATIONS/MistsofAvalor.md §17: bands gated by tier, the
        // favoured band weighted in cheaply by adding its entries more than once, and distinct picks by retry with
        // a cap against a "used" set (AvalorLootManager.cs:78-89). Here the bands are rune tiers: every rune of the
        // area's tier or lower once (DESIGN.md §2), the area's own tier ownTierWeight times in all.

        /// <summary>Weighted rune pool for an area tier: tiers 1..tier once each, the area's own tier
        /// <paramref name="ownTierWeight"/> times (1 = flat, DESIGN's plain "tier or lower"). For a Wastes spot
        /// (<paramref name="wastes"/>, tier 7) the Wastes spells are added on top, each <see cref="WorldConfig.WastesSpellWeight"/>
        /// times, so they come up meaningfully; <see cref="RuneCatalog.AtOrBelowTier"/> never carries them, so every other spot
        /// is untouched, and <see cref="RuneCatalog.WastesRunes"/> is empty without The Wastes.</summary>
        internal static List<RuneDef> TabletPool(int tier, int ownTierWeight, bool wastes = false)
        {
            tier = Mathf.Clamp(tier, 1, 8);
            var pool = new List<RuneDef>();
            foreach (RuneDef r in RuneCatalog.AtOrBelowTier(tier))
            {
                int copies = r.Tier == tier ? Math.Max(1, ownTierWeight) : 1;
                for (int i = 0; i < copies; i++) pool.Add(r);
            }
            if (wastes)
            {
                int weight = WorldConfig.WastesSpellWeight != null ? Math.Max(1, WorldConfig.WastesSpellWeight.Value) : 5;
                foreach (RuneDef r in RuneCatalog.WastesRunes())
                    for (int i = 0; i < weight; i++) pool.Add(r);
            }
            return pool;
        }

        /// <summary>Up to <paramref name="count"/> DISTINCT runes from a weighted pool (fewer if the pool runs out).
        /// <paramref name="rng"/>: an own generator (stone placement: SpawnLocation re-seeds UnityEngine.Random per
        /// location); null = UnityEngine.Random (chests).</summary>
        internal static List<RuneDef> PickDistinct(List<RuneDef> pool, int count, System.Random rng = null)
        {
            var picks = new List<RuneDef>();
            if (pool == null || pool.Count == 0) return picks;
            var used = new HashSet<string>();
            for (int i = 0; i < count; i++)
            {
                for (int attempt = 0; attempt < 8; attempt++)   // MoA's retry cap
                {
                    RuneDef cand = pool[Next(rng, pool.Count)];
                    if (used.Add(cand.Id)) { picks.Add(cand); break; }
                }
            }
            return picks;
        }

        /// <summary>
        /// The runes for <paramref name="count"/> new rune stones in one dungeon or camp (DESIGN.md §2, decided
        /// 2026-11-17: the chests' pool, weighted toward the area's own tier by "Own Tier Weight"). Distinct where the
        /// pool allows (<see cref="PickDistinct"/>); a low tier with fewer runes than stones repeats weighted picks so
        /// the configured stone count still stands. A Wastes spot (<paramref name="wastes"/>) adds the Wastes spells.
        /// </summary>
        internal static List<RuneDef> StoneRunes(int tier, int count, System.Random rng, bool wastes = false)
        {
            List<RuneDef> pool = TabletPool(tier, WorldConfig.ChestOwnTierWeight != null ? WorldConfig.ChestOwnTierWeight.Value : 1, wastes);
            List<RuneDef> picks = PickDistinct(pool, count, rng);
            while (pool.Count > 0 && picks.Count < count) picks.Add(pool[Next(rng, pool.Count)]);
            return picks;
        }

        private static int Next(System.Random rng, int max) => rng != null ? rng.Next(max) : UnityEngine.Random.Range(0, max);
    }
}
