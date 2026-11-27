using System;
using BepInEx.Configuration;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Items
{
    /// <summary>
    /// Synced gameplay numbers for the Items feature. Never cached: every registration pass (and every
    /// SettingChanged, which is how a ServerSync push arrives) re-reads <c>.Value</c> (DESIGN.md §9.15).
    /// </summary>
    internal static class ItemsConfig
    {
        internal static ConfigEntry<int> DuplicateTabletShards;

        internal static ConfigEntry<float> ArmorMultiplierMage;
        internal static ConfigEntry<float> ArmorMultiplierSpellSword;
        internal static ConfigEntry<float> ArmorMultiplierPaladin;
        internal static ConfigEntry<float> MageEitrRegenBonus;
        internal static ConfigEntry<int> ArmorShardsPerPiece;
        internal static ConfigEntry<int> ArmorShardsPerUpgrade;

        /// <summary>Raised (on the main thread) when any of the entries above changes.</summary>
        internal static event Action Changed;

        internal static void Bind()
        {
            DuplicateTabletShards = Synced("Items - Tablets", "Duplicate Tablet Shards", 2,
                "Rune Shards of the rune's tier given when you use a tablet of a rune you already know.",
                new AcceptableValueRange<int>(0, 50));

            ArmorMultiplierMage = Synced("Items - Armor", "Mage Armor Multiplier", 1f,
                "Scales the armor value Mage pieces take from their vanilla donor.",
                new AcceptableValueRange<float>(0.1f, 5f));
            ArmorMultiplierSpellSword = Synced("Items - Armor", "SpellSword Armor Multiplier", 1f,
                "Scales the armor value SpellSword pieces take from their vanilla donor.",
                new AcceptableValueRange<float>(0.1f, 5f));
            ArmorMultiplierPaladin = Synced("Items - Armor", "Paladin Armor Multiplier", 1f,
                "Scales the armor value Paladin pieces take from their vanilla donor.",
                new AcceptableValueRange<float>(0.1f, 5f));
            MageEitrRegenBonus = Synced("Items - Armor", "Mage Eitr Regen Bonus", 0.05f,
                "Eitr regen added to each Mage piece on top of its donor's (0.05 = +5%).",
                new AcceptableValueRange<float>(0f, 1f));
            ArmorShardsPerPiece = Synced("Items - Armor", "Shards Per Piece", 3,
                "Rune Shards (of the armor tier's biome) each class armor piece costs to craft.",
                new AcceptableValueRange<int>(0, 50));
            ArmorShardsPerUpgrade = Synced("Items - Armor", "Shards Per Upgrade", 1,
                "Rune Shards each quality upgrade of a class armor piece costs.",
                new AcceptableValueRange<int>(0, 50));
        }

        private static ConfigEntry<T> Synced<T>(string section, string key, T value, string description, AcceptableValueBase range)
        {
            ConfigEntry<T> entry = RunicConfig.Synced(RunicConfig.File, section, key, value,
                new ConfigDescription(description, range));
            entry.SettingChanged += (s, e) => RaiseChanged();
            return entry;
        }

        private static void RaiseChanged()
        {
            try { Changed?.Invoke(); }
            catch (Exception ex) { Plugin.Log.LogError("Runic: re-applying Items config failed: " + ex); }
        }

        internal static float ArmorMultiplier(RunicClass c)
        {
            switch (c)
            {
                case RunicClass.Mage: return ArmorMultiplierMage.Value;
                case RunicClass.SpellSword: return ArmorMultiplierSpellSword.Value;
                case RunicClass.Paladin: return ArmorMultiplierPaladin.Value;
                default: return 1f;
            }
        }
    }
}
