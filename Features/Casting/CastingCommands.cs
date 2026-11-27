using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using HarmonyLib;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;

namespace Wub_Runic.Features.Casting
{
    /// <summary>
    /// Console commands. runic_slot and runic_status act on the LOCAL player only (the loadout lives on the
    /// spellbook item, status reads the mirror), which is exactly where a command runs
    /// (libs-Tools/CONSOLE-COMMAND-ROUTING-FACTS.md); they are cheat-gated (devcommands).
    /// Learned runes, aett skills and cooldowns are server-owned (DESIGN.md §7b): runic_learn / runic_forget /
    /// runic_cdreset are thin aliases onto Core's admin commands (Core/Authority/AuthorityCommands.cs), which
    /// forward to the server and run its adminlist check. Not cheat-gated, like the commands they call.
    /// </summary>
    [HarmonyPatch]
    public static class CastingCommands
    {
        private static bool _registered;

        [HarmonyPatch(typeof(Terminal), nameof(Terminal.InitTerminal))]
        [HarmonyPostfix]
        private static void Terminal_InitTerminal_Postfix()
        {
            if (_registered) return;
            _registered = true;
            try
            {
                Register();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: registering runic_* console commands failed: " + ex);
            }
        }

        private static List<string> RuneOptions()
        {
            var list = new List<string> { "all" };
            list.AddRange(RuneCatalog.All.Select(r => r.Id));
            return list;
        }

        private static void Register()
        {
            Alias("runic_learn", "[RuneId|all] - your character learns a rune (alias of: runic_grant me, admin)",
                a => a.Length < 2 ? null : "runic_grant me " + a[1], RuneOptions);
            Alias("runic_forget", "[RuneId|all] - your character forgets a rune (alias of: runic_revoke me, admin)",
                a => a.Length < 2 ? null : "runic_revoke me " + a[1], RuneOptions);
            Alias("runic_cdreset", "- clear your spell cooldowns (alias of: runic_resetcd me, admin)",
                a => "runic_resetcd me", null);

            new Terminal.ConsoleCommand("runic_slot", "[1-4] [RuneId|none] - set a slot of the equipped spellbook", Slot,
                isCheat: true, optionsFetcher: () =>
                {
                    var list = new List<string> { "none" };
                    list.AddRange(RuneCatalog.All.Select(r => r.Id));
                    return list;
                });
            new Terminal.ConsoleCommand("runic_status", "- learned runes, aett skills, loadout and cooldowns", Status,
                isCheat: true);
        }

        /// <summary>Registers <paramref name="name"/> as a forwarder to a Core authority command, unless another mod
        /// already holds the name (CONSOLE-COMMAND-ROUTING-FACTS.md "Aliases").</summary>
        private static void Alias(string name, string description, Func<Terminal.ConsoleEventArgs, string> target,
            Terminal.ConsoleOptionsFetcher options)
        {
            if (Terminal.commands.ContainsKey(name)) return;
            new Terminal.ConsoleCommand(name, description, args =>
            {
                string line = target(args);
                if (line == null) { args.Context.AddString("Usage: " + name + " " + description); return; }
                args.Context.TryRunCommand(line);
            }, optionsFetcher: options);
        }

        private static Player Local(Terminal.ConsoleEventArgs args)
        {
            Player p = Player.m_localPlayer;
            if (p == null) args.Context.AddString("Runic: no local player (load into a world first).");
            return p;
        }

        private static RuneDef FindRune(string id)
            => RuneCatalog.All.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));

        private static void Slot(Terminal.ConsoleEventArgs args)
        {
            Player p = Local(args);
            if (p == null) return;
            if (args.Length < 3
                || !int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot)
                || slot < 1 || slot > ItemRunes.LoadoutSlots)
            {
                args.Context.AddString($"Usage: runic_slot <1-{ItemRunes.LoadoutSlots}> <RuneId|none>");
                return;
            }

            ItemDrop.ItemData book = ItemRunes.EquippedSpellbook(p);
            if (book == null) { args.Context.AddString("Runic: no spellbook equipped (trinket slot)."); return; }

            string id = "";
            if (!args[2].Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                RuneDef rune = FindRune(args[2]);
                if (rune == null) { args.Context.AddString($"Runic: unknown rune '{args[2]}'."); return; }
                id = rune.Id;
            }
            ItemRunes.SetLoadoutSlot(book, slot - 1, id);
            args.Context.AddString("Runic: loadout = " + LoadoutText(book));
        }

        private static void Status(Terminal.ConsoleEventArgs args)
        {
            Player p = Local(args);
            if (p == null) return;

            if (!RunicAuthority.HasState)
                args.Context.AddString("Runic: no state from the server yet; the values below are empty.");
            HashSet<string> learned = PlayerRunes.GetLearned(p);
            args.Context.AddString($"Runic: learned {learned.Count}/{RuneCatalog.All.Length}: " +
                                   (learned.Count == 0 ? "(none)" : string.Join(", ", RuneCatalog.All.Where(r => learned.Contains(r.Id)).Select(r => r.Id))));

            var skills = new StringBuilder("Runic: skills: ");
            foreach (Aett aett in new[] { Aett.Freyr, Aett.Heimdall, Aett.Tyr })
                skills.Append($"{RunicIds.SkillKey[(int)aett]} {AettSkills.Level(p, aett)}  ");
            args.Context.AddString(skills.ToString().TrimEnd());

            ItemDrop.ItemData book = ItemRunes.EquippedSpellbook(p);
            args.Context.AddString("Runic: loadout = " + (book == null ? "(no spellbook equipped)" : LoadoutText(book)));

            var cds = new List<string>();
            foreach (RuneDef r in RuneCatalog.All)
            {
                float t = SpellCooldowns.Get(r.Id);
                if (t > 0f) cds.Add($"{r.Id} {t.ToString("0.#", CultureInfo.InvariantCulture)}s");
            }
            args.Context.AddString("Runic: cooldowns: " + (cds.Count == 0 ? "(none)" : string.Join(", ", cds)));

            var spells = RuneCatalog.All.Count(r => SpellRegistry.Get(r.Id) != null);
            args.Context.AddString($"Runic: {spells}/{RuneCatalog.All.Length} spells implemented.");
        }

        private static string LoadoutText(ItemDrop.ItemData book)
        {
            string[] slots = ItemRunes.GetLoadout(book);
            var parts = new string[slots.Length];
            for (int i = 0; i < slots.Length; i++)
            {
                string id = slots[i];
                if (string.IsNullOrEmpty(id)) { parts[i] = $"{i + 1}: -"; continue; }
                RuneDef r = RuneCatalog.Get(id);
                ISpell s = SpellRegistry.Get(id);
                string flags = (s == null ? " [no spell]" : "") + (r != null && !AettSkills.CanUse(Player.m_localPlayer, r) ? " [skill " + AettSkills.RequiredLevel(r.Tier) + "]" : "");
                parts[i] = $"{i + 1}: {id}{flags}";
            }
            return string.Join("  ", parts);
        }
    }
}
