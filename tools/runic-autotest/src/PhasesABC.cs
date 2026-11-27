// Phase A (boot), B (authority), C (items).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;

namespace RunicAutoTest
{
    public partial class AutoTest
    {
        static readonly string[] ExpectedFeatures =
            { "AettFreyr", "AettHeimdall", "AettTyr", "Authority", "Casting", "Inscriptions", "Items", "UI", "World" };

        // ------------------------------------------------------------------------------------------ A: boot

        IEnumerator PhaseA()
        {
            // Runic's own list of the features that initialised (Plugin.LoadFeatures drops a feature whose Init threw).
            List<string> names = Wub_Runic.Plugin.Features.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var missing = ExpectedFeatures.Except(names).ToList();
            Check(names.Count == 9 && missing.Count == 0, "Runic features loaded",
                $"{names.Count}: {string.Join(", ", names)}" + (missing.Count > 0 ? "; MISSING " + string.Join(", ", missing) : ""));
            Check(SpellRegistry.All.Count() == RuneCatalog.All.Length, "spells registered", $"{SpellRegistry.All.Count()} of {RuneCatalog.All.Length} ISpell");
            Check(AettSkills.Registered, "aett skills registered", "AettSkills.Registered");

            // Everything logged before this driver loaded (Runic's Awake, its Harmony patches) is in LogOutput.log.
            string logPath = Path.Combine(Paths.BepInExRootPath, "LogOutput.log");
            List<string> lines = ReadShared(logPath);
            string loaded = lines.FirstOrDefault(l => l.Contains("Runic") && l.Contains(" loaded (") && l.Contains("features"));
            Check(loaded != null, "Runic load line", loaded ?? $"no 'Runic ... loaded (N features ...)' line in {logPath} ({lines.Count} lines)");
            var lost = lines.Where(l => l.Contains("Feature Lost")).ToList();
            Check(lost.Count == 0, "no Feature Lost", lost.Count == 0 ? "none" : string.Join(" || ", lost.Take(4).Select(Short)));
            var bad = lines.Where(l => l.Contains("[Error") || l.Contains("[Fatal") || l.Contains("Exception")).ToList();
            var badRunic = bad.Where(ErrorWatch.MentionsRunic).ToList();
            if (badRunic.Count > 0) Result("FAIL", "boot log: Runic errors", $"{badRunic.Count}: " + string.Join(" || ", badRunic.Take(4).Select(Short)));
            else Result(bad.Count == 0 ? "PASS" : "INFO", "boot log: errors so far", bad.Count == 0 ? "none" : $"{bad.Count} non-Runic: " + string.Join(" || ", bad.Take(3).Select(Short)));
            yield break;
        }

        static List<string> ReadShared(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs))
                    return r.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            }
            catch (Exception e)
            {
                Log($"could not read {path}: {e.Message}");
                return new List<string>();
            }
        }

        // ------------------------------------------------------------------------------------------ B: authority

        static long HostUid => ZNet.GetUID();
        static string HostKey => RunicAuthority.ServerKey(HostUid);
        static RunicRecord HostRecord => RunicStore.Get(HostKey);

        IEnumerator PhaseB()
        {
            Check(RunicAuthority.IsServerReady, "server store loaded", $"RunicServer.Active {RunicAuthority.IsServerReady}, store path {SafePath()}");
            yield return WaitFor(() => RunicAuthority.HasState, 20f);
            Check(waitOk, "client mirror has state", $"RunicMirror.HasState {RunicMirror.HasState} (the Hello/State round trip in single player)");
            Result("INFO", "record key", $"host uid {HostUid}, key {HostKey ?? "(unresolved)"}");

            for (int attempt = 1; attempt <= 3; attempt++)
            {
                int mark = ConsoleMark();
                Cmd("runic_grant me all");
                Cmd("runic_setskill me all 100");
                yield return WaitFor(() => RunicMirror.Learned.Count == RuneCatalog.All.Length && RunicMirror.Level.All(l => l >= 99.99f), 10f);
                Result("INFO", "admin commands (try " + attempt + ")", string.Join(" / ", ConsoleSince(mark).Where(l => l.Contains("Runic")).Take(4)));
                if (waitOk) break;
                yield return Sec(3f);
            }
            Check(RunicMirror.Learned.Count == RuneCatalog.All.Length, "mirror: all runes learned", $"{RunicMirror.Learned.Count} of {RuneCatalog.All.Length}: {string.Join(",", RunicMirror.Learned.OrderBy(x => x))}");
            Check(RunicMirror.Level.All(l => l >= 99.99f), "mirror: aett skills 100",
                $"Freyr {RunicMirror.Level[0]:0.#}, Heimdall {RunicMirror.Level[1]:0.#}, Tyr {RunicMirror.Level[2]:0.#}");
            Player p = Player.m_localPlayer;
            Check(RuneCatalog.All.All(r => PlayerRunes.IsLearned(p, r.Id) && AettSkills.CanUse(p, r)), "PlayerRunes/AettSkills read the mirror",
                $"IsLearned+CanUse true for {RuneCatalog.All.Count(r => PlayerRunes.IsLearned(p, r.Id) && AettSkills.CanUse(p, r))} of 24; " +
                $"AettSkills.Level F {AettSkills.Level(p, Aett.Freyr)} H {AettSkills.Level(p, Aett.Heimdall)} T {AettSkills.Level(p, Aett.Tyr)}");
            Check(RunicAuthority.ServerLearned(HostUid).Count == RuneCatalog.All.Length && RunicAuthority.ServerLevel(HostUid, Aett.Tyr) == 100, "server record",
                $"learned {RunicAuthority.ServerLearned(HostUid).Count}, levels F {RunicAuthority.ServerLevel(HostUid, Aett.Freyr)} " +
                $"H {RunicAuthority.ServerLevel(HostUid, Aett.Heimdall)} T {RunicAuthority.ServerLevel(HostUid, Aett.Tyr)}");
            // The vanilla skill entries mirror the server's levels (AettSkills.ApplyMirrorToVanilla).
            var skills = p.GetSkills();
            Result("INFO", "vanilla skill levels", string.Join(", ", new[] { Aett.Freyr, Aett.Heimdall, Aett.Tyr }
                .Select(a => $"{a} {skills.GetSkillLevel(AettSkills.For(a)):0.#}")));
            int m2 = ConsoleMark();
            Cmd("runic_who me");
            yield return Sec(0.5f);
            Result("INFO", "runic_who me", string.Join(" / ", ConsoleSince(m2).Where(l => l.Contains("Runic"))));
        }

        static string SafePath()
        {
            try { return ZNet.World != null ? RunicStore.PathFor(ZNet.World.m_name) : "(no world)"; } catch { return "?"; }
        }

        // ------------------------------------------------------------------------------------------ C: items

        static readonly RunicClass[] Classes = { RunicClass.Mage, RunicClass.SpellSword, RunicClass.Paladin };
        static readonly string[] ArmorSlots = { "Helmet", "Chest", "Legs" };

        static string ItemProblem(string name)
        {
            GameObject db = ObjectDB.instance.GetItemPrefab(name);
            if (db == null) return name + ": not in ObjectDB";
            if (ZNetScene.instance.GetPrefab(name) == null) return name + ": not in ZNetScene";
            ItemDrop drop = db.GetComponent<ItemDrop>();
            if (drop == null) return name + ": no ItemDrop";
            var icons = drop.m_itemData?.m_shared?.m_icons;
            if (icons == null || icons.Length == 0 || icons[0] == null) return name + ": no icon";
            return null;
        }

        void CheckItems(string label, IEnumerable<string> names)
        {
            var list = names.ToList();
            var problems = list.Select(ItemProblem).Where(x => x != null).ToList();
            Check(problems.Count == 0, label, $"{list.Count - problems.Count} of {list.Count} in ObjectDB + ZNetScene with an icon" +
                (problems.Count > 0 ? ": " + string.Join("; ", problems.Take(8)) : ""));
        }

        IEnumerator PhaseC()
        {
            CheckItems("spellbook", new[] { RunicIds.Spellbook });
            CheckItems("tablets", RuneCatalog.All.Select(r => RunicIds.Tablet(r.Id)));
            CheckItems("shards", Enumerable.Range(1, 8).Select(RunicIds.Shard));
            CheckItems("class armor", Classes.SelectMany(c => Enumerable.Range(1, 4).SelectMany(t => ArmorSlots.Select(s => RunicIds.Armor(c, t, s)))));

            // Station + extensions: scene prefabs (pieces) with an icon, the right components, on the Hammer.
            var hammer = ObjectDB.instance.GetItemPrefab("Hammer")?.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_buildPieces;
            var pieceNames = new List<string> { RunicIds.Station };
            pieceNames.AddRange(Enumerable.Range(2, 7).Select(RunicIds.StationExtension));
            var pieceProblems = new List<string>();
            foreach (string n in pieceNames)
            {
                GameObject go = ZNetScene.instance.GetPrefab(n);
                if (go == null) { pieceProblems.Add(n + ": not in ZNetScene"); continue; }
                Piece piece = go.GetComponent<Piece>();
                if (piece == null) { pieceProblems.Add(n + ": no Piece"); continue; }
                if (piece.m_icon == null) pieceProblems.Add(n + ": no icon");
                if (n == RunicIds.Station ? go.GetComponent<CraftingStation>() == null : go.GetComponent<StationExtension>() == null)
                    pieceProblems.Add(n + ": no CraftingStation/StationExtension");
                if (hammer == null || !hammer.m_pieces.Contains(go)) pieceProblems.Add(n + ": not on the Hammer");
            }
            Check(pieceProblems.Count == 0, "station + 7 extensions", pieceProblems.Count == 0 ? "8 pieces with icons, on the Hammer" : string.Join("; ", pieceProblems));

            GameObject stone = ZNetScene.instance.GetPrefab(RunicIds.RuneStone);
            Check(stone != null && stone.GetComponent<ZNetView>() != null && stone.GetComponent<Wub_Runic.Features.World.RuneStoneObject>() != null,
                "rune stone prefab", stone == null ? "not in ZNetScene" : $"ZNetView {stone.GetComponent<ZNetView>() != null}, RuneStoneObject {stone.GetComponent<Wub_Runic.Features.World.RuneStoneObject>() != null}");

            // The spellbook in the trinket slot, as the server sees it (character ZDO s_trinketItem).
            Player p = Player.m_localPlayer;
            ItemDrop.ItemData book = Give(RunicIds.Spellbook, 1);
            Check(book != null, "give spellbook", book != null ? $"{book.m_shared.m_name}, type {book.m_shared.m_itemType}" : "AddItem returned null");
            if (book != null)
            {
                bool eq = p.EquipItem(book);
                Check(eq && ItemRunes.EquippedSpellbook(p) == book, "equip spellbook (trinket)", $"EquipItem {eq}, m_trinketItem is the book {p.m_trinketItem == book}");
                int want = RunicHash.Of(RunicIds.Spellbook);
                yield return WaitFor(() => PlayerZdo != null && PlayerZdo.GetInt(ZDOVars.s_trinketItem) == want, 5f);
                Check(waitOk, "spellbook on the character ZDO", $"s_trinketItem {PlayerZdo?.GetInt(ZDOVars.s_trinketItem)} (want {want}): the server's no_book check reads this");
            }

            // Each class's tier-1 set: ClassBonuses.Worn on the client, WornFromZdo as the server reads it.
            foreach (RunicClass cls in Classes)
            {
                var pieces = ArmorSlots.Select(s => Give(RunicIds.Armor(cls, 1, s), 1)).ToList();
                if (pieces.Any(x => x == null))
                {
                    Result("FAIL", $"class set {cls} T1", "could not give all three pieces");
                    foreach (var x in pieces.Where(x => x != null)) p.GetInventory().RemoveItem(x);
                    continue;
                }
                foreach (var x in pieces) p.EquipItem(x);
                RunicClass worn = ClassBonuses.Worn(p);
                Check(worn == cls, $"class set {cls} T1: ClassBonuses.Worn", $"Worn = {worn}; set names {string.Join(",", pieces.Select(x => x.m_shared.m_setName))}");
                yield return WaitFor(() => ClassBonuses.WornFromZdo(PlayerZdo) == cls, 5f);
                Check(waitOk, $"class set {cls} T1: WornFromZdo (server read)", $"WornFromZdo = {ClassBonuses.WornFromZdo(PlayerZdo)}");
                if (cls == RunicClass.Mage)
                    Result("INFO", "Mage set: cooldown multiplier", $"{ClassBonuses.CooldownMultiplier(p)} (0.8 expected while worn)");
                foreach (var x in pieces) { p.UnequipItem(x); p.GetInventory().RemoveItem(x); }
                yield return Sec(0.5f);
            }
            Check(ClassBonuses.Worn(p) == RunicClass.None, "class sets removed", $"Worn = {ClassBonuses.Worn(p)} (phase D casts without a class bonus)");
            yield return Shot("C-spellbook-equipped", null);
        }
    }
}
