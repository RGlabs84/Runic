using System;
using BepInEx.Configuration;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// The World feature (DESIGN.md §2 "Learning", §3 shards, §7): rune stones in newly generated dungeons and
    /// camps, server-authoritative reading, chest tablets plus the one-time top-up of existing chests, boss
    /// tablet drops (including Ragnaros', The Wastes' boss), and starred-monster shard drops (Wastes shards in The Wastes). Tablets and shards are the Items feature's prefabs,
    /// looked up by name at runtime (RunicIds.Tablet / RunicIds.Shard).
    /// </summary>
    public sealed class WorldFeature : IRunicFeature
    {
        public string Name => "World";

        public Type[] PatchTypes => new[]
        {
            typeof(StoneReading),
            typeof(StonePlacement),
            typeof(ChestTablets),
            typeof(ShardDrops),
            typeof(BossDrops),
        };

        public void Init()
        {
            WorldConfig.Bind();
            WorldWords.Add();
            RunicRegistry.AddSceneStage("World: rune stone prefab", RuneStonePrefab.Register);
            StoneReading.Register();   // RunicRpc names, attached by Core to every connection
            // Boss tablets are spawned by BossDrops' Character.OnDeath prefix (BWH pattern); no prefab edit, no stage.
        }
    }

    internal static class WorldConfig
    {
        private const string StonesSection = "World - Rune Stones";
        private const string ChestsSection = "World - Chests";
        private const string DropsSection = "World - Drops";

        internal static ConfigEntry<int> StonesPerDungeon;
        internal static ConfigEntry<int> StonesPerCamp;
        internal static ConfigEntry<string> CampLocations;
        internal static ConfigEntry<int> DuplicateShards;
        internal static ConfigEntry<float> ChestTabletChance;
        internal static ConfigEntry<int> ChestTabletRolls;
        internal static ConfigEntry<int> ChestOwnTierWeight;
        internal static ConfigEntry<int> WastesSpellWeight;
        internal static ConfigEntry<bool> BossOnePerPlayer;
        internal static ConfigEntry<float> ShardChanceOneStar;
        internal static ConfigEntry<float> ShardChanceTwoStar;

        internal static void Bind()
        {
            StonesPerDungeon = RunicConfig.Synced(RunicConfig.File, StonesSection, "Stones Per Dungeon", 1,
                new ConfigDescription("Rune stones placed on the room floors of each NEWLY generated dungeon. Dungeons that already exist get none.",
                    new AcceptableValueRange<int>(0, 10)));
            StonesPerCamp = RunicConfig.Synced(RunicConfig.File, StonesSection, "Stones Per Camp", 1,
                new ConfigDescription("Rune stones placed on the ground near the centre of each NEWLY generated camp (see Camp Locations).",
                    new AcceptableValueRange<int>(0, 5)));
            CampLocations = RunicConfig.Synced(StonesSection, "Camp Locations", WorldTiers.DefaultCampLocations,
                "Comma-separated location prefab names that count as camps and get rune stones when first generated.");
            DuplicateShards = RunicConfig.Synced(RunicConfig.File, StonesSection, "Duplicate Stone Shards", 2,
                new ConfigDescription("Rune Shards (of the rune's tier) dropped where the stone stood when a player breaks a stone whose rune they already know.",
                    new AcceptableValueRange<int>(0, 20)));

            ChestTabletChance = RunicConfig.Synced(RunicConfig.File, ChestsSection, "Tablet Chance", 0.25f,
                new ConfigDescription("Chance of each tablet roll (see Tablet Rolls) that a dungeon/camp chest gets a rune tablet of the area's tier or lower: when it fills, and once as the one-time top-up for chests that existed before the mod.",
                    new AcceptableValueRange<float>(0f, 1f)));
            ChestTabletRolls = RunicConfig.Synced(RunicConfig.File, ChestsSection, "Tablet Rolls", 1,
                new ConfigDescription("How many times a chest rolls Tablet Chance (on fill, and once for the top-up). Each success adds a DIFFERENT rune; a full chest takes nothing more.",
                    new AcceptableValueRange<int>(1, 5)));
            ChestOwnTierWeight = RunicConfig.Synced(RunicConfig.File, ChestsSection, "Own Tier Weight", 3,
                new ConfigDescription("How many times more likely a chest tablet or a NEW rune stone is to be a rune of the area's OWN tier than of any lower tier. 1 = every rune of the area's tier or lower equally likely.",
                    new AcceptableValueRange<int>(1, 10)));

            WastesSpellWeight = RunicConfig.Synced(RunicConfig.File, ChestsSection, "Wastes Spell Weight", 5,
                new ConfigDescription("In The Wastes only (and only with The Wastes installed): how many times each Wastes spell (Oasis Bloom, Sirocco, Sunforge Brand) is entered into the rune pool of a NEW stone or a chest tablet, next to the normal tier 7 pool. Higher = the Wastes spells come up more often. Ignored everywhere else.",
                    new AcceptableValueRange<int>(1, 50)));

            BossOnePerPlayer = RunicConfig.Synced(DropsSection, "Boss Tablets One Per Player", false,
                "When on, a boss drops one full set of its tablets for every player within 64 m of the body (at least one set); off = one set per kill.");
            ShardChanceOneStar = RunicConfig.Synced(RunicConfig.File, DropsSection, "Shard Chance 1 Star", 0.15f,
                new ConfigDescription("Chance a 1-star monster drops one Rune Shard of the tier of the biome it died in.",
                    new AcceptableValueRange<float>(0f, 1f)));
            ShardChanceTwoStar = RunicConfig.Synced(RunicConfig.File, DropsSection, "Shard Chance 2 Star", 0.35f,
                new ConfigDescription("Chance a 2-star (or higher) monster drops one Rune Shard of the tier of the biome it died in.",
                    new AcceptableValueRange<float>(0f, 1f)));
        }
    }

    internal static class WorldWords
    {
        internal const string Stone = "$runic_world_stone";
        internal const string Read = "$runic_world_read";
        internal const string Break = "$runic_world_break";
        internal const string Known = "$runic_world_known";
        internal const string KnownHint = "$runic_world_known_hint";
        internal const string Learned = "$runic_world_learned";
        internal const string Broke = "$runic_world_broke";
        internal const string Gone = "$runic_world_gone";
        internal const string TooFar = "$runic_world_toofar";
        internal const string Tier = "$runic_world_tier";
        internal const string Wastes = "$runic_world_wastes";

        internal static string AettToken(Aett aett) => "$runic_world_aett_" + aett.ToString().ToLowerInvariant();

        internal static void Add()
        {
            RunicWords.Add(Stone, "Rune Stone");
            RunicWords.Add(Read, "Read the rune");
            RunicWords.Add(Break, "Break into shards");
            RunicWords.Add(Known, "You already know this rune");
            RunicWords.Add(KnownHint, "Use the stone again to break it into Rune Shards.");
            RunicWords.Add(Learned, "You learned the rune");
            RunicWords.Add(Broke, "The stone breaks into Rune Shards");
            RunicWords.Add(Gone, "The stone has already crumbled");
            RunicWords.Add(TooFar, "You are too far from the stone");
            RunicWords.Add(Tier, "Tier");
            RunicWords.Add(Wastes, "The Wastes");
            RunicWords.Add(AettToken(Aett.Freyr), "Freyr's Aett");
            RunicWords.Add(AettToken(Aett.Heimdall), "Heimdall's Aett");
            RunicWords.Add(AettToken(Aett.Tyr), "Tyr's Aett");
        }
    }
}
