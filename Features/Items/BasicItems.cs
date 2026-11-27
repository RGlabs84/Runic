using System.Collections.Generic;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Items
{
    /// <summary>
    /// The spellbook (trinket slot), the 36 rune tablets (24 runes + 12 bind-runes) and the 9 Rune Shards (one per tier
    /// plus the 0.2.0 Wastes shard). Creation once through
    /// PrefabCloner; every value below is re-applied on every registration pass.
    ///
    /// Donors (all verified in the 1.0 ObjectDB tables, libs-Tools/1.0/ASSET-DATA/sf_data.json):
    ///   Spellbook: TrinketBronzeHealth (ItemType.Trinket = 24, the earliest trinket; its adrenaline
    ///              power, equip effect and stat modifiers are stripped below).
    ///   Tablets:   LastBossGate_RuneTile ($item_runetile, a carved rune tile, Material, stack 3),
    ///              falling back to SharpeningStone if a build drops it or it carries no icon.
    ///   Shards:    Crystal (Mountains crystal, Material, stack 50).
    /// </summary>
    internal static class BasicItems
    {
        internal const string SpellbookDonor = "TrinketBronzeHealth";
        private static readonly string[] TabletDonors = { "LastBossGate_RuneTile", "SharpeningStone" };
        private const string ShardDonor = "Crystal";

        /// <summary>Tablet prefab name -> rune. Filled in Init (pure data, no game objects).</summary>
        internal static readonly Dictionary<string, RuneDef> TabletRunes = new Dictionary<string, RuneDef>();

        internal static void BuildLookup()
        {
            TabletRunes.Clear();
            foreach (RuneDef r in RuneCatalog.All)
                TabletRunes[RunicIds.Tablet(r.Id)] = r;
        }

        internal static string TabletNameToken(RuneDef r) => "$runic_tablet_" + r.Id.ToLowerInvariant();
        internal static string ShardNameToken(int tier) => "$runic_shard_t" + tier;

        /// <summary>0.2.0: the Wastes Rune Shard (RunicIds.ShardWastes).</summary>
        internal const string ShardWastesNameToken = "$runic_shard_wastes";

        /// <summary>The name token of the shard a rune's tablet breaks into / its inscription costs (RunicIds.ShardFor).</summary>
        internal static string ShardNameTokenFor(RuneDef r) => r != null && r.WastesOnly ? ShardWastesNameToken : ShardNameToken(r != null ? r.Tier : 1);

        internal static void Ensure()
        {
            EnsureSpellbook();

            string tabletDonor = null;
            foreach (RuneDef r in RuneCatalog.All)
            {
                if (tabletDonor == null) tabletDonor = ItemKit.PickItemDonor(TabletDonors);
                GameObject clone = PrefabCloner.CloneItem(tabletDonor, RunicIds.Tablet(r.Id));
                if (clone == null) continue;
                ItemDrop.ItemData.SharedData s = ItemKit.PrepareItem(clone, TabletNameToken(r), TabletNameToken(r) + "_desc");
                if (s != null)
                {
                    s.m_itemType = ItemDrop.ItemData.ItemType.Material;
                    s.m_maxStackSize = 20;
                    s.m_maxQuality = 1;
                    s.m_weight = 0.5f;
                    s.m_value = 0;
                    s.m_equipStatusEffect = null;
                    ItemIcons.ApplyTablet(s, r);
                }
                PrefabCloner.RegisterInObjectDb(clone);
            }

            for (int tier = 1; tier <= 8; tier++)
            {
                GameObject clone = PrefabCloner.CloneItem(ShardDonor, RunicIds.Shard(tier));
                if (clone == null) continue;
                ItemDrop.ItemData.SharedData s = ItemKit.PrepareItem(clone, ShardNameToken(tier), ShardNameToken(tier) + "_desc");
                if (s != null)
                {
                    s.m_itemType = ItemDrop.ItemData.ItemType.Material;
                    s.m_maxStackSize = 50;
                    s.m_maxQuality = 1;
                    s.m_weight = 0.2f;
                    s.m_value = 0;
                    s.m_equipStatusEffect = null;
                    ItemIcons.Apply(s, $"shard_T{tier}.png");
                }
                PrefabCloner.RegisterInObjectDb(clone);
            }

            // 0.2.0: the Wastes Rune Shard, paid for by Wastes spells and dropped by starred Wastes creatures. Registered whether
            // or not The Wastes is installed (a world that once had it may still hold some); nothing drops it without it.
            {
                GameObject clone = PrefabCloner.CloneItem(ShardDonor, RunicIds.ShardWastes);
                if (clone != null)
                {
                    ItemDrop.ItemData.SharedData s = ItemKit.PrepareItem(clone, ShardWastesNameToken, ShardWastesNameToken + "_desc");
                    if (s != null)
                    {
                        s.m_itemType = ItemDrop.ItemData.ItemType.Material;
                        s.m_maxStackSize = 50;
                        s.m_maxQuality = 1;
                        s.m_weight = 0.2f;
                        s.m_value = 0;
                        s.m_equipStatusEffect = null;
                        ItemIcons.Apply(s, ItemIcons.WastesShard());   // sand-orange, built from the T7 shard; the donor's icon if that is missing
                    }
                    PrefabCloner.RegisterInObjectDb(clone);
                }
            }
        }

        private static void EnsureSpellbook()
        {
            GameObject clone = PrefabCloner.CloneItem(SpellbookDonor, RunicIds.Spellbook);
            if (clone == null) return;

            ItemDrop.ItemData.SharedData s = ItemKit.PrepareItem(clone, "$runic_spellbook", "$runic_spellbook_desc");
            if (s != null)
            {
                s.m_itemType = ItemDrop.ItemData.ItemType.Trinket;
                ItemIcons.Apply(s, "spellbook.png");
                s.m_maxStackSize = 1;
                s.m_maxQuality = 1;
                s.m_weight = 1f;
                s.m_value = 0;
                s.m_useDurability = false;

                // A vanilla trinket's whole job is its adrenaline power. The spellbook competes for the
                // slot on purpose (DESIGN.md §2) but must grant none of it:
                //  - m_fullAdrenalineSE is what Player.AddAdrenaline fires at full adrenaline;
                //  - m_maxAdrenaline is summed into the bar by Player.GetEquipmentModifier(10)
                //    (s_equipmentModifierSources, 1.0.21);
                //  - the other ten s_equipmentModifierSources fields are zeroed for the same reason.
                s.m_fullAdrenalineSE = null;
                s.m_maxAdrenaline = 0f;
                s.m_equipStatusEffect = null;
                s.m_movementModifier = 0f;
                s.m_homeItemsStaminaModifier = 0f;
                s.m_heatResistanceModifier = 0f;
                s.m_jumpStaminaModifier = 0f;
                s.m_attackStaminaModifier = 0f;
                s.m_blockStaminaModifier = 0f;
                s.m_dodgeStaminaModifier = 0f;
                s.m_swimStaminaModifier = 0f;
                s.m_sneakStaminaModifier = 0f;
                s.m_runStaminaModifier = 0f;
                s.m_eitrRegenModifier = 0f;
                s.m_armor = 0f;
                s.m_armorPerLevel = 0f;
                s.m_damageModifiers = new List<HitData.DamageModPair>();
            }
            PrefabCloner.RegisterInObjectDb(clone);
        }
    }
}
