using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Items
{
    /// <summary>Small shared helpers for this feature's registration code.</summary>
    internal static class ItemKit
    {
        internal static bool IsAlive(Object o) => !ReferenceEquals(o, null) && o != null;

        /// <summary>Biome display name per tier 1..8 (index 0 unused).</summary>
        internal static readonly string[] TierBiomeName =
        {
            "", "Meadows", "Black Forest", "Swamp", "Mountains", "Plains", "Mistlands", "Ashlands", "Deep North"
        };

        /// <summary>The biome a rune belongs to, for text: "The Wastes" for a Wastes spell (its Tier 7 is only the skill and station
        /// gate), else its tier's biome.</summary>
        internal static string BiomeNameOf(RuneDef r)
            => r != null && r.WastesOnly ? "The Wastes" : TierBiomeName[r != null ? r.Tier : 1];

        /// <summary>The shard's own adjective: "Wastes" or the biome ("Meadows"), for "X Rune Shards".</summary>
        internal static string ShardBiomeOf(RuneDef r)
            => r != null && r.WastesOnly ? "Wastes" : TierBiomeName[r != null ? r.Tier : 1];

        internal static string AettName(Aett a)
        {
            switch (a)
            {
                case Aett.Freyr: return "Freyr's";
                case Aett.Heimdall: return "Heimdall's";
                default: return "Tyr's";
            }
        }

        /// <summary>
        /// First donor of the list that exists in ObjectDB AND carries an icon (ItemData.GetIcon indexes
        /// m_icons unguarded, so an iconless donor would throw in every inventory draw).
        /// </summary>
        internal static string PickItemDonor(params string[] names)
        {
            ObjectDB db = ObjectDB.instance;
            if (db == null) return names[0];
            foreach (string n in names)
            {
                GameObject go = db.GetItemPrefab(n);
                ItemDrop drop = IsAlive(go) ? go.GetComponent<ItemDrop>() : null;
                Sprite[] icons = drop?.m_itemData?.m_shared?.m_icons;
                if (icons != null && icons.Length > 0 && icons[0] != null) return n;
            }
            return names[names.Length - 1];   // CloneItem logs the Feature Lost line if it is missing too
        }

        internal static ItemDrop.ItemData.SharedData DonorShared(string donorName)
        {
            GameObject go = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(donorName) : null;
            return IsAlive(go) ? go.GetComponent<ItemDrop>()?.m_itemData?.m_shared : null;
        }

        /// <summary>Requirement by prefab name; null (and a warning) if the item is missing.</summary>
        internal static Piece.Requirement Req(string itemName, int amount, int perLevel = 0, bool recover = true)
        {
            if (amount <= 0 && perLevel <= 0) return null;
            GameObject prefab = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(itemName) : null;
            ItemDrop drop = IsAlive(prefab) ? prefab.GetComponent<ItemDrop>() : null;
            if (drop == null)
            {
                Plugin.Log.LogWarning($"Runic: material '{itemName}' not found in ObjectDB - dropped from a cost.");
                return null;
            }
            return new Piece.Requirement { m_resItem = drop, m_amount = amount, m_amountPerLevel = perLevel, m_recover = recover };
        }

        internal static Piece.Requirement[] Reqs(params Piece.Requirement[] reqs) => reqs.Where(r => r != null).ToArray();

        /// <summary>Requirement copy (fresh instance, so nothing we write can reach a vanilla recipe).</summary>
        internal static Piece.Requirement Copy(Piece.Requirement r) => new Piece.Requirement
        {
            m_resItem = r.m_resItem,
            m_amount = r.m_amount,
            m_extraAmountOnlyOneIngredient = r.m_extraAmountOnlyOneIngredient,
            m_amountPerLevel = r.m_amountPerLevel,
            m_upgraderResource = r.m_upgraderResource,
            m_recover = r.m_recover
        };

        /// <summary>The first enabled vanilla recipe that crafts the named item, or null.</summary>
        internal static Recipe FindRecipeFor(string itemPrefabName)
        {
            List<Recipe> recipes = ObjectDB.instance?.m_recipes;
            if (recipes == null) return null;
            Recipe fallback = null;
            foreach (Recipe r in recipes)
            {
                if (r == null || !IsAlive(r.m_item) || r.m_item.gameObject.name != itemPrefabName) continue;
                if (r.m_enabled) return r;
                if (fallback == null) fallback = r;
            }
            return fallback;
        }

        /// <summary>Every-pass basics for an item clone: drop prefab, tokens, no donor set/DLC baggage.</summary>
        internal static ItemDrop.ItemData.SharedData PrepareItem(GameObject clone, string nameToken, string descToken)
        {
            ItemDrop drop = clone.GetComponent<ItemDrop>();
            if (drop == null || drop.m_itemData?.m_shared == null) return null;

            // ItemDrop.Awake never runs on a template under the inactive holder, so m_dropPrefab is never
            // filled the normal way (traders, Inventory.AddItem(GameObject) and DropItem need it).
            drop.m_itemData.m_dropPrefab = clone;

            ItemDrop.ItemData.SharedData s = drop.m_itemData.m_shared;
            s.m_name = nameToken;
            s.m_description = descToken;
            s.m_dlc = "";
            s.m_questItem = false;
            s.m_teleportable = true;
            s.m_setName = "";
            s.m_setSize = 0;
            s.m_setStatusEffect = null;
            return s;
        }
    }
}
