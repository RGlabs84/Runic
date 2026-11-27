namespace Wub_Runic.Core
{
    /// <summary>
    /// Per-item data in ItemData.m_customData: the inscription on a weapon/bow/shield, and the 4-slot
    /// loadout on a spellbook. m_customData travels with the item (chests, drops, item stands, Clone()).
    /// TRAP: a forge upgrade REPLACES the item and wipes m_customData; the Inscriptions feature carries it
    /// across (YR Imbues.cs:238-290 pattern).
    /// </summary>
    public static class ItemRunes
    {
        public const int LoadoutSlots = 4;

        // ---- Inscriptions ----------------------------------------------------------------------------

        public static RuneDef GetInscription(ItemDrop.ItemData item)
        {
            if (item?.m_customData == null) return null;
            return item.m_customData.TryGetValue(RunicIds.ItemInscription, out string id) ? RuneCatalog.Get(id) : null;
        }

        public static bool IsInscribed(ItemDrop.ItemData item) => GetInscription(item) != null;

        /// <summary>Permanent: refuses to overwrite an existing inscription (DESIGN.md §3), and refuses a rune the item
        /// may not take (<see cref="CanInscribeWith"/>: attack runes on armor, an unavailable Wastes spell).</summary>
        public static bool Inscribe(ItemDrop.ItemData item, string runeId)
        {
            RuneDef rune = RuneCatalog.Get(runeId);
            if (item == null || rune == null || IsInscribed(item) || !CanInscribeWith(item, rune)) return false;
            item.m_customData[RunicIds.ItemInscription] = runeId;
            return true;
        }

        /// <summary>Helmet, chest or legs (0.2.0 armor inscriptions, DESIGN.md §3b). Capes/utility/trinkets are not armor here.</summary>
        public static bool IsArmor(ItemDrop.ItemData item)
        {
            if (item?.m_shared == null) return false;
            switch (item.m_shared.m_itemType)
            {
                case ItemDrop.ItemData.ItemType.Helmet:
                case ItemDrop.ItemData.ItemType.Chest:
                case ItemDrop.ItemData.ItemType.Legs:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>This item can take this rune: an inscribable item, the rune available, and on armor a rune with
        /// <see cref="RuneDef.ArmorOk"/>.</summary>
        public static bool CanInscribeWith(ItemDrop.ItemData item, RuneDef rune)
        {
            if (rune == null || !RuneCatalog.Available(rune) || !CanBeInscribed(item)) return false;
            return !IsArmor(item) || rune.ArmorOk;
        }

        /// <summary>Weapons (melee), bows/crossbows, shields and (0.2.0) helmet/chest/legs. Use
        /// <see cref="CanInscribeWith"/> for a specific rune: armor takes defensive runes only.</summary>
        public static bool CanBeInscribed(ItemDrop.ItemData item)
        {
            if (item?.m_shared == null) return false;
            switch (item.m_shared.m_itemType)
            {
                case ItemDrop.ItemData.ItemType.OneHandedWeapon:
                case ItemDrop.ItemData.ItemType.TwoHandedWeapon:
                case ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft:
                case ItemDrop.ItemData.ItemType.Bow:
                case ItemDrop.ItemData.ItemType.Shield:
                    // Staves are TwoHandedWeapon + AnimationState.Staves; they are not in the inscribable list.
                    return item.m_shared.m_animationState != ItemDrop.ItemData.AnimationState.Staves;
                case ItemDrop.ItemData.ItemType.Helmet:
                case ItemDrop.ItemData.ItemType.Chest:
                case ItemDrop.ItemData.ItemType.Legs:
                    return true;
                default:
                    return false;
            }
        }

        // ---- Spellbook ---------------------------------------------------------------------------------

        public static bool IsSpellbook(ItemDrop.ItemData item)
            => item?.m_dropPrefab != null && item.m_dropPrefab.name == RunicIds.Spellbook;

        /// <summary>The spellbook the player has equipped in the trinket slot, or null.</summary>
        public static ItemDrop.ItemData EquippedSpellbook(Humanoid humanoid)
        {
            ItemDrop.ItemData trinket = humanoid?.m_trinketItem;
            return IsSpellbook(trinket) ? trinket : null;
        }

        /// <summary>Always returns LoadoutSlots entries; empty string = empty slot.</summary>
        public static string[] GetLoadout(ItemDrop.ItemData book)
        {
            var slots = new string[LoadoutSlots];
            for (int i = 0; i < LoadoutSlots; i++) slots[i] = "";
            if (book?.m_customData == null) return slots;
            if (!book.m_customData.TryGetValue(RunicIds.ItemLoadout, out string raw) || string.IsNullOrEmpty(raw))
                return slots;
            string[] parts = raw.Split(',');
            for (int i = 0; i < LoadoutSlots && i < parts.Length; i++)
                slots[i] = RuneCatalog.Get(parts[i]) != null ? parts[i] : "";
            return slots;
        }

        public static void SetLoadoutSlot(ItemDrop.ItemData book, int slot, string runeId)
        {
            if (book == null || slot < 0 || slot >= LoadoutSlots) return;
            string[] slots = GetLoadout(book);
            slots[slot] = RuneCatalog.Get(runeId) != null ? runeId : "";
            // A rune sits in at most one slot.
            for (int i = 0; i < LoadoutSlots; i++)
                if (i != slot && slots[i] == slots[slot] && slots[slot] != "") slots[i] = "";
            book.m_customData[RunicIds.ItemLoadout] = string.Join(",", slots);
        }
    }
}
