namespace Wub_Runic.Core
{
    /// <summary>
    /// Every persistent string in the mod: prefab names, m_customData keys, ZDO keys, skill ids.
    /// APPEND-ONLY. These are save-file and network identity; renaming one silently deletes players' data.
    /// Prefab names may not contain '(' or a space (PrefabCloner rule 4).
    /// </summary>
    public static class RunicIds
    {
        // ---- Prefabs (items) -------------------------------------------------------------------------
        public const string Spellbook = "Runic_Spellbook";

        /// <summary>One tablet prefab per rune: "Runic_Tablet_Thurisaz".</summary>
        public static string Tablet(string runeId) => "Runic_Tablet_" + runeId;

        /// <summary>One shard prefab per tier 1..8: "Runic_Shard_T3".</summary>
        public static string Shard(int tier) => "Runic_Shard_T" + tier;

        /// <summary>0.2.0: the Wastes Rune Shard (starred Wastes creatures; pays for Wastes spells, DESIGN.md §4c).</summary>
        public const string ShardWastes = "Runic_Shard_Wastes";

        /// <summary>The shard a rune's inscription costs: the Wastes shard for a Wastes spell, else its tier's.</summary>
        public static string ShardFor(RuneDef rune) => rune != null && rune.WastesOnly ? ShardWastes : Shard(rune != null ? rune.Tier : 1);

        /// <summary>Class armor piece: "Runic_Armor_Mage_T2_Chest". slot = "Helmet" | "Chest" | "Legs".</summary>
        public static string Armor(RunicClass cls, int tier, string slot) => $"Runic_Armor_{cls}_T{tier}_{slot}";

        /// <summary>Display-only class set effect: "Runic_SE_Set_Mage".</summary>
        public static string SetEffect(RunicClass cls) => "Runic_SE_Set_" + cls;

        // ---- Prefabs (world / pieces) ----------------------------------------------------------------
        public const string RuneStone = "Runic_RuneStone";
        public const string Station = "Runic_Station";

        /// <summary>Station extension per tier 2..8: "Runic_Station_Ext2".</summary>
        public static string StationExtension(int tier) => "Runic_Station_Ext" + tier;

        // ---- Player.m_customData keys ----------------------------------------------------------------
        /// <summary>LEGACY (pre-authority): comma-separated learned rune ids. No longer read or written; learned runes
        /// live in the server's record (DESIGN.md §7b). Kept because ids are append-only.</summary>
        public const string PlayerLearned = "wubrunic.learned";

        /// <summary>LEGACY (pre-authority): saved spell cooldowns. No longer read; SpellCooldowns.SaveTo removes it.
        /// Cooldowns live in the server's record (DESIGN.md §7b).</summary>
        public const string PlayerCooldowns = "wubrunic.cooldowns";

        /// <summary>0.2.0: the player's chosen glow colour as "RRGGBB" (absent = default). Owned by
        /// <see cref="RunicGlowColor"/>.</summary>
        public const string PlayerGlowColor = "wubrunic.glowcolor";

        // ---- ItemData.m_customData keys --------------------------------------------------------------
        /// <summary>Rune id inscribed on a weapon/bow/shield. Owned by <see cref="ItemRunes"/>.</summary>
        public const string ItemInscription = "wubrunic.inscription";

        /// <summary>Spellbook loadout "Id,Id,,Id" (4 slots, empty = none). Owned by <see cref="ItemRunes"/>.</summary>
        public const string ItemLoadout = "wubrunic.loadout";

        // ---- ZDO keys (int/string, written by owner, read by all) ------------------------------------
        /// <summary>Player ZDO int: Runic Charge 0..N (DESIGN.md §3/§7).</summary>
        public const string ZdoCharge = "wubrunic_charge";

        /// <summary>Player ZDO int: packed inscription glow state (aett, charge, hits needed), owner-written,
        /// read by every peer for the glow. Owned by Inscriptions.</summary>
        public const string ZdoInscribed = "wubrunic_inscribed";

        /// <summary>0.2.0 Player ZDO int: the weapon-slot inscriptions packed 6 bits per slot (36 runes no longer fit
        /// the 5 bits of <see cref="ZdoInscribed"/>, which 0.2.0 stops writing). Owned by Inscriptions.</summary>
        public const string ZdoInscribed2 = "wubrunic_inscribed2";

        /// <summary>0.2.0 Player ZDO int: armor inscriptions (helmet, chest, legs; 6 bits each) + hits needed. Owned by
        /// Inscriptions.</summary>
        public const string ZdoArmorInscribed = "wubrunic_armor_inscribed";

        /// <summary>0.2.0 Player ZDO int: armor charge 0..N (hits taken). Owner-written, read by all for the armor VFX.</summary>
        public const string ZdoArmorCharge = "wubrunic_armor_charge";

        /// <summary>0.2.0 Player ZDO int: the player's chosen glow colour, 0 = default, else 0x1000000 | 0xRRGGBB.
        /// Owned by <see cref="RunicGlowColor"/>.</summary>
        public const string ZdoGlowColor = "wubrunic_glow_color";

        /// <summary>Rune stone ZDO string: the rune id it holds (fixed at creation, visible on hover).</summary>
        public const string ZdoStoneRune = "wubrunic_stone_rune";

        /// <summary>Chest ZDO int: which of Runic's chest rolls the chest has had (DESIGN.md §2, §3). 0 = none, 1 = the tablet roll
        /// (0.1.x/0.2.0), 2 = tablet + Rune Shards (0.2.1, World's ChestLoot.RollVersion). The one-time top-up rolls only what is
        /// missing. Owned by World.</summary>
        public const string ZdoChestToppedUp = "wubrunic_chest_topup";

        /// <summary>Rune stone ZDO int: 1 while a camp stone still needs seating on the ground by its first
        /// owner with loaded terrain. Owned by World.</summary>
        public const string ZdoStoneSnap = "wubrunic_stone_snap";

        /// <summary>Dungeon generator ZDO int: 1 once stones were placed.</summary>
        public const string ZdoDungeonSeeded = "wubrunic_dungeon_seeded";

        // ---- Skills ----------------------------------------------------------------------------------
        /// <summary>Skill identity strings (one word each, so vanilla raiseskill can match them).</summary>
        public static readonly string[] SkillKey = { "FreyrsAett", "HeimdallsAett", "TyrsAett" };

        // ---- Localization ----------------------------------------------------------------------------
        public static string SkillToken(Aett aett) => "$runic_skill_" + SkillKey[(int)aett].ToLowerInvariant();
    }
}
