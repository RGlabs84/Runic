using System.Collections.Generic;

namespace Wub_Runic.Core
{
    public enum Aett
    {
        Freyr = 0,
        Heimdall = 1,
        Tyr = 2
    }

    /// <summary>S = attacks, M = defence/control/support, L = each aett's ultimate (DESIGN.md §2).</summary>
    public enum CooldownClass
    {
        Short,
        Medium,
        Long
    }

    /// <summary>One of the 24 Elder Futhark runes, or (0.2.0) one of the 12 bind-runes. <see cref="Id"/> is save-file
    /// identity (learned runes, inscriptions, loadouts, prefab names): never rename one.</summary>
    public sealed class RuneDef
    {
        public string Id;            // "Thurisaz"
        public Aett Aett;
        public int Tier;             // 1 (Meadows) .. 8 (Deep North)
        public string SpellName;     // "Thurs-Thorn"
        public CooldownClass Cooldown;
        public string SpellText;     // one line, DESIGN.md §4
        public string BurstText;     // one line, DESIGN.md §4

        /// <summary>0.2.0 bind-runes: the two parent runes of the same aett drawn as one glyph (null for the 24 base
        /// runes). The id is the spell's own name, e.g. "BrambleBlight" (DESIGN.md §4b).</summary>
        public string[] BindOf;

        /// <summary>May be inscribed on armor (helmet, chest, legs): defensive/healing runes only (DESIGN.md §3b).</summary>
        public bool ArmorOk;

        /// <summary>A Wastes spell: obtainable only in The Wastes, hidden and never rolled when The Wastes is not
        /// installed (<see cref="WastesCompat.Installed"/>). Its <see cref="Tier"/> is <see cref="RuneCatalog.WastesTier"/>
        /// for skill and station gates; its shard is <see cref="RunicIds.ShardWastes"/> (DESIGN.md §4c).</summary>
        public bool WastesOnly;

        public bool IsBind => BindOf != null && BindOf.Length == 2;

        /// <summary>What to print where a rune's name goes: "Thurisaz" or "Thurisaz+Fehu".</summary>
        public string Label => IsBind ? BindOf[0] + "+" + BindOf[1] : Id;

        /// <summary>Localization token for the spell name, e.g. "$runic_spell_thurisaz".</summary>
        public string NameToken => "$runic_spell_" + Id.ToLowerInvariant();
        /// <summary>The spell line in the player's language (9L): <see cref="SpellText"/> is its English.</summary>
        public string SpellTextToken => NameToken + "_desc";
        /// <summary>The burst line in the player's language (9L): <see cref="BurstText"/> is its English.</summary>
        public string BurstTextToken => NameToken + "_burst";
        /// <summary>Valheim's own biome word for this rune's tier ("$biome_" + Heightmap.Biome lower-cased, as
        /// BiomeSector.GetBiomeName builds it, assembly_valheim.decompiled.cs:94760); "$runic_ui_wastes" for a Wastes spell.</summary>
        public string BiomeToken => WastesOnly ? "$runic_ui_wastes" : "$biome_" + TierBiomeEnum[Tier < 1 ? 1 : Tier > 8 ? 8 : Tier].ToString().ToLowerInvariant();
        private static readonly Heightmap.Biome[] TierBiomeEnum =
        {
            Heightmap.Biome.Meadows, Heightmap.Biome.Meadows, Heightmap.Biome.BlackForest, Heightmap.Biome.Swamp, Heightmap.Biome.Mountain,
            Heightmap.Biome.Plains, Heightmap.Biome.Mistlands, Heightmap.Biome.AshLands, Heightmap.Biome.DeepNorth,
        };
    }

    /// <summary>The 24-rune roster from DESIGN.md §4 (tiers kept as drafted, decided 2026-11-17), then the 12
    /// bind-runes of 0.2.0 (DESIGN.md §4b, approved 2026-11-27). APPEND-ONLY ORDER: the array index is packed into
    /// ZDO ints (Inscriptions) and is the glyph atlas order for the base runes.</summary>
    public static class RuneCatalog
    {
        /// <summary>Skill/station tier the Wastes spells use (The Wastes sits between Ashlands and Deep North).</summary>
        public const int WastesTier = 7;

        public static readonly RuneDef[] All =
        {
            // ---- Freyr's aett ----
            R("Thurisaz", Aett.Freyr, 1, "Thurs-Thorn", CooldownClass.Short, "Lightning strike at the crosshair", "Small lightning hit"),
            A(R("Fehu", Aett.Freyr, 1, "Plenty", CooldownClass.Medium, "Group health + stamina regen", "Brief self regen")),
            R("Kenaz", Aett.Freyr, 2, "Torch", CooldownClass.Short, "Fire bolt that burns", "Burn on target"),
            R("Uruz", Aett.Freyr, 3, "Aurochs Rush", CooldownClass.Medium, "Forward charge with knockback", "Knockback on hit"),
            R("Raidho", Aett.Freyr, 4, "Swift Road", CooldownClass.Medium, "Group move speed, less stamina drain", "Self speed"),
            R("Ansuz", Aett.Freyr, 5, "Odin's Word", CooldownClass.Medium, "Cone shout: stagger/fear", "Stagger"),
            A(R("Gebo", Aett.Freyr, 6, "Gift", CooldownClass.Medium, "Heal an ally with your own health", "Heal nearest ally")),
            A(R("Wunjo", Aett.Freyr, 7, "Joy", CooldownClass.Long, "Group cleanse + big buff", "Self cleanse")),

            // ---- Heimdall's aett ----
            R("Isa", Aett.Heimdall, 1, "Ice Lock", CooldownClass.Medium, "Freeze/root target", "Short slow"),
            A(R("Eihwaz", Aett.Heimdall, 2, "Yew Bark", CooldownClass.Medium, "Self damage reduction", "Brief armor buff")),
            A(R("Nauthiz", Aett.Heimdall, 2, "Need-fire", CooldownClass.Medium, "Self heal, bigger at low health", "Small heal at low health")),
            R("Hagalaz", Aett.Heimdall, 3, "Hailstorm", CooldownClass.Short, "Ground-target hail area", "Frost hit"),
            R("Jera", Aett.Heimdall, 4, "Harvest", CooldownClass.Medium, "Drain nearby foes, heal self", "Small life drain"),
            R("Perthro", Aett.Heimdall, 5, "Lot-cup", CooldownClass.Medium, "Random boon (gamble)", "Random small boon"),
            A(R("Algiz", Aett.Heimdall, 6, "Elk-Ward", CooldownClass.Medium, "Ward on an ally that absorbs damage", "Small self shield")),
            R("Sowilo", Aett.Heimdall, 8, "Sunburst", CooldownClass.Long, "Spirit nova, extra against undead", "Spirit damage hit"),

            // ---- Tyr's aett ----
            R("Tiwaz", Aett.Tyr, 1, "Tyr's Mark", CooldownClass.Short, "Mark a target: it takes more damage", "Short mark"),
            A(R("Berkano", Aett.Tyr, 2, "Birch Bloom", CooldownClass.Medium, "Burst heal on self or ally", "Small self heal")),
            R("Laguz", Aett.Tyr, 2, "Undertow", CooldownClass.Short, "Water wave: knockback + Wet", "Applies Wet"),
            R("Ehwaz", Aett.Tyr, 3, "Sleipnir's Stride", CooldownClass.Medium, "Short blink/leap", "Brief speed"),
            R("Mannaz", Aett.Tyr, 4, "Kinship", CooldownClass.Medium, "Group damage buff (war cry)", "Self damage buff"),
            R("Ingwaz", Aett.Tyr, 5, "Seed of Ing", CooldownClass.Short, "Planted delayed explosion", "Delayed small blast"),
            A(R("Dagaz", Aett.Tyr, 6, "Dawnbreak", CooldownClass.Medium, "Blinding flash: foes lose their target", "Stagger")),
            R("Othala", Aett.Tyr, 8, "Homecoming", CooldownClass.Long, "Channel, then recall to bed (no ore)", "None (utility)"),

            // ---- 0.2.0 bind-runes (DESIGN.md §4b). Ids are the spell names: save identity, never rename. ----
            // Freyr's aett
            B("BrambleBlight", Aett.Freyr, 3, "Bramble Blight", CooldownClass.Short, "Thorn patch at the aimed point: poison over time + slow", "Poison on target", "Thurisaz", "Fehu"),
            B("ChainLightning", Aett.Freyr, 5, "Chain Lightning", CooldownClass.Short, "Bolt that jumps to 3 more foes, weaker each jump", "Arc to one nearby foe", "Thurisaz", "Raidho"),
            W(A(B("OasisBloom", Aett.Freyr, WastesTier, "Oasis Bloom", CooldownClass.Medium, "Spring ring for 10 s: allies inside heal over time; in the Wastes it cools the heat meter and leaving grants heat resistance", "Heal pulse (on armor: slows heat build-up)", "Fehu", "Gebo"))),
            A(B("MendingLight", Aett.Freyr, 7, "Mending Light", CooldownClass.Medium, "Big heal on one ally, clears burning and poison", "Clear one damage-over-time effect from self", "Gebo", "Wunjo")),
            // Heimdall's aett
            A(B("GjallarCall", Aett.Heimdall, 2, "Gjallar Call", CooldownClass.Medium, "Taunt: nearby foes turn on you; you gain armor + stagger resist", "Brief armor buff", "Algiz", "Nauthiz")),
            B("FrostLance", Aett.Heimdall, 4, "Frost Lance", CooldownClass.Short, "Ice spear through 2 foes, slows", "Frost hit", "Isa", "Hagalaz"),
            A(B("WardensAegis", Aett.Heimdall, 5, "Warden's Aegis", CooldownClass.Medium, "Smaller absorb shield on every ally in range", "Small absorb shield", "Algiz", "Eihwaz")),
            W(B("Sirocco", Aett.Heimdall, WastesTier, "Sirocco", CooldownClass.Short, "Cone of scorching sand: fire + slash, foes lose their target 2 s; double reach in a Wastes sandstorm", "Sand-burn hit", "Hagalaz", "Perthro")),
            // Tyr's aett
            B("StormSurge", Aett.Tyr, 5, "Storm Surge", CooldownClass.Short, "Lightning bolt; double damage + stun on Wet foes", "Lightning hit, more on Wet foes", "Laguz", "Tiwaz"),
            A(B("TyrsOath", Aett.Tyr, 6, "Tyr's Oath", CooldownClass.Medium, "Allies in range take 20% less damage; you gain armor", "Brief damage reduction", "Tiwaz", "Mannaz")),
            W(B("SunforgeBrand", Aett.Tyr, WastesTier, "Sunforge Brand", CooldownClass.Short, "Sun-fire pillar on the aimed point after 1 s: fire + spirit, burning ground; +50% by day in the Wastes", "Fire hit", "Ingwaz", "Dagaz")),
            A(B("RallyingLight", Aett.Tyr, 8, "Rallying Light", CooldownClass.Long, "Group heal + cleanse, then 3 s of 90% damage reduction", "None on weapons; on armor: small heal pulse + 2 s of 40% damage reduction", "Berkano", "Dagaz")),
        };

        /// <summary>Biome name per tier index 1..8 (index 0 unused).</summary>
        public static readonly string[] TierBiome =
        {
            "", "Meadows", "BlackForest", "Swamp", "Mountains", "Plains", "Mistlands", "Ashlands", "DeepNorth"
        };

        private static Dictionary<string, RuneDef> _byId;

        public static RuneDef Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_byId == null)
            {
                _byId = new Dictionary<string, RuneDef>();
                foreach (RuneDef r in All) _byId[r.Id] = r;
            }
            return _byId.TryGetValue(id, out RuneDef def) ? def : null;
        }

        /// <summary>False for a Wastes spell when The Wastes is not installed: hide it, never roll it.</summary>
        public static bool Available(RuneDef r) => r != null && (!r.WastesOnly || WastesCompat.Installed);

        /// <summary>The aett's AVAILABLE runes (Wastes spells only when The Wastes is installed), catalog order.</summary>
        public static IEnumerable<RuneDef> OfAett(Aett aett)
        {
            foreach (RuneDef r in All)
                if (r.Aett == aett && Available(r)) yield return r;
        }

        /// <summary>The general loot pool for a tier: every rune at or below it, EXCLUDING Wastes spells (those roll
        /// only in Wastes spots, see <see cref="WastesRunes"/>).</summary>
        public static IEnumerable<RuneDef> AtOrBelowTier(int tier)
        {
            foreach (RuneDef r in All)
                if (r.Tier <= tier && !r.WastesOnly) yield return r;
        }

        /// <summary>The Wastes spells, or nothing when The Wastes is not installed.</summary>
        public static IEnumerable<RuneDef> WastesRunes()
        {
            if (!WastesCompat.Installed) yield break;
            foreach (RuneDef r in All)
                if (r.WastesOnly) yield return r;
        }

        private static RuneDef R(string id, Aett aett, int tier, string spell, CooldownClass cd, string spellText, string burstText)
            => new RuneDef { Id = id, Aett = aett, Tier = tier, SpellName = spell, Cooldown = cd, SpellText = spellText, BurstText = burstText };

        private static RuneDef B(string id, Aett aett, int tier, string spell, CooldownClass cd, string spellText, string burstText,
            string parentA, string parentB)
        {
            RuneDef r = R(id, aett, tier, spell, cd, spellText, burstText);
            r.BindOf = new[] { parentA, parentB };
            return r;
        }

        /// <summary>Allowed on armor.</summary>
        private static RuneDef A(RuneDef r) { r.ArmorOk = true; return r; }

        /// <summary>A Wastes spell.</summary>
        private static RuneDef W(RuneDef r) { r.WastesOnly = true; return r; }
    }
}
