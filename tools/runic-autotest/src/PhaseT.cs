// Phase T (0.3.0, 9L): Runic in the player's language (libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md, the in-game gate).
// For each of the ten languages, through Localization.SetLanguage (the game settings' own path: Clear + SetupLanguage):
//   T1 every Runic token localizes to exactly the word Runic ships for that language (English where it has none), and no
//      Runic token is left showing as "[runic_...]"
//   T2 a message with values ($runic_msg_tablet_learned, "$1: $2") gets both values in
//   T3 Valheim's own biome word for a tier is translated by the game (the spellbook's biome line)
// and, for German, Russian, Chinese, Japanese and Korean, a picture of the open spellbook (CJK and Cyrillic glyphs, long
// German words). The player's language is put back at the end; the runner also restores HKCU\Software\IronGate.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Features.Inscriptions;
using Wub_Runic.Features.UI;

namespace RunicAutoTest
{
    public partial class AutoTest
    {
        static readonly string[] TLanguages = { "English", "German", "French", "Spanish", "Portuguese_Brazilian", "Russian", "Polish", "Chinese", "Korean", "Japanese" };
        static readonly string[] TShots = { "German", "Russian", "Chinese", "Japanese", "Korean" };
        static readonly Regex TMissing = new Regex(@"\[runic_[a-z0-9_]+\]");

        IEnumerator PhaseT()
        {
            Player p = Player.m_localPlayer;
            Localization loc = Localization.instance;
            string before = loc.GetSelectedLanguage();
            var given = new List<ItemDrop.ItemData>();
            Result("INFO", "T languages", $"{RunicWords.English.Count} tokens; built in: {string.Join(", ", RunicWords.Languages.Keys.OrderBy(k => k))}");

            foreach (string lang in TLanguages)
            {
                loc.SetLanguage(lang);
                yield return Sec(0.2f);

                int wrong = 0, missing = 0, translated = 0;
                string firstWrong = null;
                RunicWords.Languages.TryGetValue(lang, out Dictionary<string, string> shipped);
                foreach (var kv in RunicWords.English)
                {
                    string want = shipped != null && shipped.TryGetValue(kv.Key, out string w) ? w : kv.Value;
                    if (shipped != null && shipped.ContainsKey(kv.Key)) translated++;
                    string got = loc.Localize("$" + kv.Key);
                    if (TMissing.IsMatch(got)) missing++;
                    // Compared as written: Runic's words hold no other token (tools/check_translations.py), and running a word with
                    // $1/$2 through Localize again would rewrite the placeholders (the first run of T, 2026-12-08: 3 of 478 per language).
                    if (got != want) { wrong++; if (firstWrong == null) firstWrong = $"{kv.Key}: got '{got}', want '{want}'"; }
                }
                Check(wrong == 0 && missing == 0 && (lang == "English" || translated > 0), $"T1 {lang}: every Runic token in {lang}",
                    $"{RunicWords.English.Count - wrong} of {RunicWords.English.Count} right, {translated} translated, {missing} showing as [token]" +
                    (firstWrong != null ? "; first wrong: " + firstWrong : ""));

                string msg = loc.Localize("$runic_msg_tablet_learned", "ᚦ", "Xyz");
                Check(msg.Contains("ᚦ") && msg.Contains("Xyz") && !msg.Contains("$1") && !msg.Contains("$2"), $"T2 {lang}: a message keeps its values", msg);

                string biome = loc.Localize(RuneCatalog.Get("Thurisaz")?.BiomeToken ?? "$biome_meadows");
                Check(!string.IsNullOrEmpty(biome) && !biome.StartsWith("[", StringComparison.Ordinal), $"T3 {lang}: the game's biome word", biome);

                if (TShots.Contains(lang))
                {
                    if (ItemRunes.EquippedSpellbook(p) == null)
                    {
                        ItemDrop.ItemData book = Give(RunicIds.Spellbook, 1);
                        given.Add(book);
                        if (book != null) p.EquipItem(book, false);
                        yield return Sec(0.4f);
                    }
                    InventoryGui.instance?.Hide();
                    SpellbookWindow.Open();
                    yield return Sec(0.8f);
                    yield return Shot("T-book-" + lang, null, true);
                    SpellbookWindow.Close();
                    yield return Sec(0.3f);
                }
            }

            loc.SetLanguage(before);
            yield return Sec(0.2f);
            Check(loc.GetSelectedLanguage() == before, "T4 the player's language is put back", before);
            foreach (ItemDrop.ItemData it in given)
                if (it != null) { p.UnequipItem(it, false); p.GetInventory().RemoveItem(it); }
        }
    }
}
