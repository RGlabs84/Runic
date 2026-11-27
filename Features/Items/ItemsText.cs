using Wub_Runic.Core;

namespace Wub_Runic.Features.Items
{
    /// <summary>Every player-visible English string of the Items feature, as $runic_ tokens.</summary>
    internal static class ItemsText
    {
        internal static void AddAll()
        {
            // ---- Spellbook ----
            RunicWords.Add("$runic_spellbook", "Runic Spellbook");
            RunicWords.Add("$runic_spellbook_desc",
                "A book bound in hide, its pages heavy with carved staves. Worn in the trinket slot, it lets you " +
                "cast the runes you have learned. Open it to choose the four spells you carry.");

            // ---- Tablets ----
            foreach (RuneDef r in RuneCatalog.All)
            {
                string token = BasicItems.TabletNameToken(r);
                string biome = ItemKit.BiomeNameOf(r);
                string shard = ItemKit.ShardBiomeOf(r);
                // A bind-rune's id is its spell's name (save identity, never shown raw): name it by the spell and show its parents.
                RunicWords.Add(token, r.IsBind ? $"Rune Tablet: {r.SpellName}" : "Rune Tablet: " + r.Id);
                string carved = r.IsBind
                    ? $"a bind-rune of {r.Label}, drawn as one glyph, of {ItemKit.AettName(r.Aett)} aett"
                    : $"{r.Id}, a rune of {ItemKit.AettName(r.Aett)} aett";
                string where = r.WastesOnly
                    ? $"({biome}: found only there, and only with The Wastes installed)"
                    : $"(tier {r.Tier}, {biome})";
                RunicWords.Add(token + "_desc",
                    $"A stone tablet carved with {carved} {where}.\nSpell: {r.SpellName}. {r.SpellText}.\n" +
                    $"Use it to learn the rune. If you already know it, the tablet breaks into {shard} Rune Shards.");
            }

            // ---- Shards ----
            for (int tier = 1; tier <= 8; tier++)
            {
                string biome = ItemKit.TierBiomeName[tier];
                RunicWords.Add(BasicItems.ShardNameToken(tier), biome + " Rune Shard");
                RunicWords.Add(BasicItems.ShardNameToken(tier) + "_desc",
                    $"A splinter of rune-stone from the {biome}. Used to inscribe tier {tier} runes and to craft runic gear.");
            }
            RunicWords.Add(BasicItems.ShardWastesNameToken, "Wastes Rune Shard");
            RunicWords.Add(BasicItems.ShardWastesNameToken + "_desc",
                "A splinter of sun-baked rune-stone from the Wastes. Used to inscribe the Wastes spells: Oasis Bloom, Sirocco and Sunforge Brand.");

            // ---- Messages ----
            RunicWords.Add("$runic_msg_tablet_learned", "You learned $1: $2");
            RunicWords.Add("$runic_msg_tablet_known", "You already know $1. The tablet breaks into $2 $3.");
            RunicWords.Add("$runic_msg_tablet_known_nothing", "You already know $1. The tablet crumbles.");

            // ---- Station and extensions ----
            RunicWords.Add(StationPieces.StationToken, "Runic Station");
            RunicWords.Add(StationPieces.StationToken + "_desc",
                "A carving table for rune-craft. Spellbooks and runic armor are made here; " +
                "each biome adds an extension that raises its level.");
            for (int tier = 2; tier <= 8; tier++)
            {
                StationPieces.ExtDef d = StationPieces.Extensions[tier - 2];
                RunicWords.Add(StationPieces.ExtToken(tier), d.DisplayName);
                RunicWords.Add(StationPieces.ExtToken(tier) + "_desc",
                    $"A {ItemKit.TierBiomeName[tier]} addition to the Runic Station. Build it near the station to raise its level.");
            }

            ArmorSets.AddWords();
        }
    }
}
