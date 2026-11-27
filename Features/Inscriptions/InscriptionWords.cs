using Wub_Runic.Core;

namespace Wub_Runic.Features.Inscriptions
{
    /// <summary>Every player-visible string of the feature, as $runic_inscr_* tokens (FEATURES.md rule 5).</summary>
    internal static class InscriptionWords
    {
        internal static void Register()
        {
            RunicWords.Add("$runic_inscr_title", "Inscribe");
            RunicWords.Add("$runic_inscr_item", "Item");
            RunicWords.Add("$runic_inscr_rune", "Rune");
            RunicWords.Add("$runic_inscr_cost", "Cost");
            RunicWords.Add("$runic_inscr_no_items", "Nothing here can take a rune. Carry a melee weapon, bow, crossbow, shield, helmet, chest piece or leggings that has none.");
            RunicWords.Add("$runic_inscr_no_runes", "You know no runes yet. Read a rune stone or a tablet.");
            RunicWords.Add("$runic_inscr_pick_item", "Choose an item.");
            RunicWords.Add("$runic_inscr_pick_rune", "Choose a rune.");
            RunicWords.Add("$runic_inscr_station_level", "Needs station level");
            RunicWords.Add("$runic_inscr_station_now", "station is level");
            RunicWords.Add("$runic_inscr_button", "Inscribe");
            RunicWords.Add("$runic_inscr_confirm", "Inscribe permanently");
            RunicWords.Add("$runic_inscr_cancel", "Cancel");
            RunicWords.Add("$runic_inscr_hide", "Hide");
            RunicWords.Add("$runic_inscr_warning", "An inscription is permanent. It can never be removed or replaced.");
            RunicWords.Add("$runic_inscr_lacking", "You lack the materials.");
            RunicWords.Add("$runic_inscr_done", "The rune is cut into");
            RunicWords.Add("$runic_inscr_failed", "The inscription failed.");
            RunicWords.Add("$runic_inscr_waiting", "The runes are weighing your request...");
            RunicWords.Add("$runic_inscr_footer", "Runes: learned only. Items: carried, uninscribed. Armor takes defensive runes.");
            RunicWords.Add("$runic_inscr_armor_tag", "armor");
            RunicWords.Add("$runic_inscr_no_runes_item", "You know no rune this item can take. Armor takes defensive runes only.");
            RunicWords.Add("$runic_inscr_cannot_rune", "This item cannot take that rune.");
            RunicWords.Add("$runic_inscr_cost_checking", "Checking your stores...");
            RunicWords.Add("$runic_inscr_burst_armor", "Armor burst");
            RunicWords.Add("$runic_inscr_charge_taken", "hits taken fill the armor charge");
            RunicWords.Add("$runic_inscr_equipped", "equipped");

            // Tooltip
            RunicWords.Add("$runic_inscr_tooltip", "Inscribed");
            RunicWords.Add("$runic_inscr_burst", "Burst");
            RunicWords.Add("$runic_inscr_charge_hits", "hits fill the Runic Charge");
            RunicWords.Add("$runic_inscr_charge_blocks", "blocks fill the Runic Charge");
            RunicWords.Add("$runic_inscr_tooltip_armor", "Inscribed armor");
            RunicWords.Add("$runic_inscr_armor_note", "When it fills, each different rune on your worn armor bursts once.");
            RunicWords.Add("$runic_inscr_unknown_spell", "This rune's burst is not bound yet.");
        }
    }
}
