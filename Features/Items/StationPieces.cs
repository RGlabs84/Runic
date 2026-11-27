using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Items
{
    /// <summary>
    /// The Runic station (Hammer piece, cloned from the Galdr table <c>piece_magetable</c>) and its seven
    /// biome extensions. Station level = 1 + extensions, so 8 with all of them (CraftingStation.GetLevel).
    ///
    /// IDENTITY (DESIGN.md §9.12): StationExtension.FindExtensions matches an extension to a station by
    /// <c>CraftingStation.m_name</c> and de-duplicates by <c>Piece.m_name</c>; recipes and
    /// Player.RequiredCraftingStation / KnowStationLevel also compare <c>CraftingStation.m_name</c>. So the
    /// station gets its own <see cref="StationToken"/> (no vanilla recipe or extension can attach to it), and
    /// every extension a unique piece name (all seven count toward the level).
    ///
    /// Donors verified in the 1.0 ZNetScene/piece tables (sf_data.json): piece_magetable,
    /// piece_workbench_ext1..4, piece_magetable_ext, piece_magetable_ext3, piece_magetable_ext4, piece_workbench.
    /// The donors give the WORKING parts only: <see cref="StationLook"/> replaces their look with our own models
    /// (ASSET-003) and falls back to the donor look if the bundle or a donor material is missing.
    /// </summary>
    internal static class StationPieces
    {
        internal const string StationToken = "$runic_station";
        private const string StationDonor = "piece_magetable";
        private const string BuildStationDonor = "piece_workbench";

        internal static string ExtToken(int tier) => "$runic_station_ext" + tier;

        /// <summary>The extension's build-menu icon in Assets/Icons/generated/ (embedded as Runic.Icons.&lt;file&gt;).</summary>
        internal static string ExtIconFile(int tier) => "station_ext" + tier + ".png";

        internal sealed class ExtDef
        {
            public int Tier;
            public string Donor;
            public string DisplayName;
            public string[] Items;
            public int[] Amounts;
        }

        /// <summary>Tiers 2..8, index = tier - 2. Costs come from that tier's biome.</summary>
        internal static readonly ExtDef[] Extensions =
        {
            E(2, "piece_workbench_ext1", "Carving Block", new[] { "FineWood", "Bronze", "GreydwarfEye" }, new[] { 10, 3, 10 }),
            E(3, "piece_workbench_ext2", "Hide Stretcher", new[] { "ElderBark", "Iron", "Guck" }, new[] { 10, 4, 5 }),
            E(4, "piece_workbench_ext3", "Frost Whetstone", new[] { "Silver", "Obsidian", "FreezeGland" }, new[] { 5, 8, 4 }),
            E(5, "piece_workbench_ext4", "Linen Scroll Rack", new[] { "BlackMetal", "LinenThread", "Needle" }, new[] { 5, 10, 5 }),
            E(6, "piece_magetable_ext", "Galdr Lectern", new[] { "YggdrasilWood", "BlackMarble", "Eitr" }, new[] { 10, 10, 5 }),
            E(7, "piece_magetable_ext3", "Ember Reliquary", new[] { "FlametalNew", "Blackwood", "SulfurStone" }, new[] { 5, 10, 5 }),
            E(8, "piece_magetable_ext4", "Northern Rune Loom", new[] { "Gold", "MooseHide", "SealHide" }, new[] { 6, 4, 6 }),
        };

        private static ExtDef E(int tier, string donor, string name, string[] items, int[] amounts)
            => new ExtDef { Tier = tier, Donor = donor, DisplayName = name, Items = items, Amounts = amounts };

        /// <summary>The station's CraftingStation (on the inactive template), or null until a world is up.</summary>
        internal static CraftingStation Station
        {
            get
            {
                GameObject go = PrefabCloner.Get(RunicIds.Station);
                return go != null ? go.GetComponent<CraftingStation>() : null;
            }
        }

        internal static void Ensure()
        {
            // Piece costs need ObjectDB items; clones need ZNetScene. Both are up on the world-load pass.
            if (ZNetScene.instance == null || !PrefabCloner.IsObjectDbReady()) return;

            CraftingStation station = EnsureStation();
            if (station == null) return;

            foreach (ExtDef d in Extensions)
                EnsureExtension(d, station);

            AddToHammer();
        }

        private static CraftingStation EnsureStation()
        {
            GameObject clone = PrefabCloner.CloneScenePrefab(StationDonor, RunicIds.Station);
            if (clone == null) return null;

            Piece piece = clone.GetComponent<Piece>();
            CraftingStation cs = clone.GetComponent<CraftingStation>();
            if (piece == null || cs == null)
            {
                Plugin.Log.LogError($"Runic: Feature Lost - Runic station. Donor '{StationDonor}' has no Piece/CraftingStation.");
                return null;
            }

            cs.m_name = StationToken;

            piece.m_name = StationToken;
            Sprite stationIcon = ItemIcons.Get("station.png");
            if (stationIcon != null) piece.m_icon = stationIcon;
            piece.m_description = StationToken + "_desc";
            piece.m_enabled = true;
            piece.m_dlc = "";
            piece.m_category = Piece.PieceCategory.Crafting;
            // 1.0's build menu filters by m_usage, not m_category (KeeperStone.cs:513, DESIGN.md §9.13).
            piece.m_usage = Piece.UsageTagFlags.Crafting;
            piece.m_onlyInBiome = Heightmap.Biome.None;

            GameObject wb = ZNetScene.instance.GetPrefab(BuildStationDonor);
            piece.m_craftingStation = wb != null ? wb.GetComponent<CraftingStation>() : null;

            // Meadows after Eikthyr (DESIGN.md §6). The piece is only offered once every material is known,
            // so Hard Antler is the Eikthyr gate.
            piece.m_resources = ItemKit.Reqs(
                ItemKit.Req("Wood", 20),
                ItemKit.Req("Stone", 10),
                ItemKit.Req("HardAntler", 2));

            StationLook.Dress(clone);   // our approved model on the Galdr table's working parts (vanilla look if it can't)
            PrefabCloner.RegisterInZNetScene(clone);
            return cs;
        }

        private static void EnsureExtension(ExtDef d, CraftingStation station)
        {
            string prefabName = RunicIds.StationExtension(d.Tier);
            GameObject clone = PrefabCloner.CloneScenePrefab(d.Donor, prefabName);
            if (clone == null) return;

            Piece piece = clone.GetComponent<Piece>();
            StationExtension ext = clone.GetComponent<StationExtension>();
            if (piece == null || ext == null)
            {
                Plugin.Log.LogError($"Runic: Feature Lost - '{prefabName}'. Donor '{d.Donor}' has no Piece/StationExtension.");
                return;
            }

            // Unique piece m_name: FindExtensions de-duplicates by it, so seven distinct names = seven levels.
            piece.m_name = ExtToken(d.Tier);
            // Our own build-menu icon, rendered from our textured model (tools/make_icons.py --station-ext); the clone
            // keeps its donor's icon if the file is missing (ItemIcons warns once).
            Sprite extIcon = ItemIcons.Get(ExtIconFile(d.Tier));
            if (extIcon != null) piece.m_icon = extIcon;
            piece.m_description = ExtToken(d.Tier) + "_desc";
            piece.m_enabled = true;
            piece.m_dlc = "";
            piece.m_category = Piece.PieceCategory.Crafting;
            piece.m_usage = Piece.UsageTagFlags.Crafting;
            piece.m_onlyInBiome = Heightmap.Biome.None;
            piece.m_craftingStation = station;   // built next to the Runic station

            ext.m_craftingStation = station;     // matched by CraftingStation.m_name = $runic_station
            ext.m_stack = false;

            var reqs = new Piece.Requirement[d.Items.Length];
            for (int i = 0; i < d.Items.Length; i++)
                reqs[i] = ItemKit.Req(d.Items[i], d.Amounts[i]);
            piece.m_resources = ItemKit.Reqs(reqs);

            StationLook.Dress(clone);   // our approved model on the donor's working parts (vanilla look if it can't)
            PrefabCloner.RegisterInZNetScene(clone);
        }

        private static void AddToHammer()
        {
            GameObject hammer = ObjectDB.instance.GetItemPrefab("Hammer");
            PieceTable table = ItemKit.IsAlive(hammer) ? hammer.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_buildPieces : null;
            if (table == null)
            {
                Plugin.Log.LogWarning("Runic: the Hammer's PieceTable was not found - the Runic station can't be built this session.");
                return;
            }

            AddOne(table, PrefabCloner.Get(RunicIds.Station));
            for (int tier = 2; tier <= 8; tier++)
                AddOne(table, PrefabCloner.Get(RunicIds.StationExtension(tier)));
        }

        private static void AddOne(PieceTable table, GameObject piece)
        {
            if (piece == null || table.m_pieces.Contains(piece)) return;
            table.m_pieces.Add(piece);
            RunicConfig.LogDebug($"Added '{piece.name}' to the Hammer.");
        }
    }
}
