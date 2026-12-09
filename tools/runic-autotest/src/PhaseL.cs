using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Vfx;
using Wub_Runic.Features.Inscriptions;
using Wub_Runic.Features.UI;

namespace RunicAutoTest
{
    /// <summary>
    /// Phase L: what 0.2.0 added (DESIGN.md "2b–4c", approved 2026-11-27).
    ///   L1 catalog: 36 runes, 12 bind-runes, 14 armor runes, Wastes spells hidden without The Wastes, glyph atlas 36.
    ///   L2 armor inscription: a defensive rune goes on, an attack rune is refused.
    ///   L3 armor charge: 5 hits TAKEN (a Greydwarf with its AI off as the attacker) step the ZDO charge 1..4, the 5th resets it
    ///      and bursts the armor runes once each.
    ///   L4 glow colour: Set / Saved / ZDO / For / Reset.
    ///   L5 the spellbook without the inventory: the cursor is free, the book counts as a shop, a cast by rune id goes out.
    ///   L6 inscribing paid from a chest (only when QoLoLoL's CraftyBoxes is loaded: a compat run).
    ///   L7 look-approval screenshots: every class at T1 and T4, inscribed, in 3 colours, at charge 0 and full, plus the
    ///      charge steps and the burst flare on Paladin T4 (morning sun, DESIGN §9 32).
    /// </summary>
    public partial class AutoTest
    {
        static readonly string[] LArmorSlots = { "Helmet", "Chest", "Legs" };
        static readonly (string slot, string rune)[] LArmorRunes = { ("Helmet", "Algiz"), ("Chest", "TyrsOath"), ("Legs", "Berkano") };
        static Character lAttacker;

        IEnumerator PhaseL()
        {
            Player p = Player.m_localPlayer;
            ResetPlayer();
            var given = new List<ItemDrop.ItemData>();

            // ---- L1 catalog
            int binds = RuneCatalog.All.Count(r => r.IsBind), armor = RuneCatalog.All.Count(r => r.ArmorOk), wastes = RuneCatalog.All.Count(r => r.WastesOnly);
            Check(RuneCatalog.All.Length == 36 && binds == 12 && armor == 14 && wastes == 3, "L1 catalog",
                $"{RuneCatalog.All.Length} runes, {binds} bind-runes, {armor} armor runes, {wastes} Wastes spells (expected 36/12/14/3)");
            Check(SpellRegistry.All.Count() == RuneCatalog.All.Length && RuneCatalog.All.All(r => SpellRegistry.Get(r.Id) != null), "L1 every rune has a spell",
                $"{SpellRegistry.All.Count()} registered; missing: {string.Join(", ", RuneCatalog.All.Where(r => SpellRegistry.Get(r.Id) == null).Select(r => r.Id))}");
            bool wastesLoaded = WastesCompat.Installed;
            int shown = new[] { Aett.Freyr, Aett.Heimdall, Aett.Tyr }.Sum(a => RuneCatalog.OfAett(a).Count());
            Check(shown == (wastesLoaded ? 36 : 33), "L1 Wastes spells shown only with The Wastes", $"The Wastes {(wastesLoaded ? "loaded" : "not loaded")}; the book lists {shown} runes");
            Check(RuneGlyphs.Count == 36 && RuneGlyphs.Order[35] == "RallyingLight" && RuneCatalog.All.Where(r => r.IsBind).All(r => RuneGlyphs.IndexOf(r.Id) >= 24),
                "L1 glyph atlas", $"Count {RuneGlyphs.Count}, last {RuneGlyphs.Order[35]}, every bind-rune in cells 24-35");

            // ---- L2 armor inscription
            ItemDrop.ItemData chest = Give(RunicIds.Armor(RunicClass.Paladin, 1, "Chest"), 1);
            given.Add(chest);
            yield return JInscribe(chest, "TyrsOath");
            ItemDrop.ItemData legs = Give(RunicIds.Armor(RunicClass.Paladin, 1, "Legs"), 1);
            given.Add(legs);
            RuneDef kenaz = RuneCatalog.Get("Kenaz");
            bool sent = InscriptionCost.RequestInscribe(p, legs, kenaz, (o, m) => { }, out string why);
            Check(!sent && !ItemRunes.CanInscribeWith(legs, kenaz) && !ItemRunes.IsInscribed(legs), "L2 attack rune refused on armor",
                $"RequestInscribe sent={sent} ({Localize(why)}), CanInscribeWith={ItemRunes.CanInscribeWith(legs, kenaz)}, inscribed={ItemRunes.IsInscribed(legs)}");
            InventoryGui.instance?.Hide();
            yield return Sec(0.3f);

            // ---- L3 armor charge from hits taken
            yield return LDressSet(RunicClass.Paladin, 1, given);
            // 0.2.2: with Item Glow off (the default) inscribed armor keeps its own materials (no per-wearer glow clones).
            VisEquipment vis = p.m_visEquipment;
            var worn = new List<GameObject>();
            if (vis != null)
            {
                if (vis.m_helmetItemInstance != null) worn.Add(vis.m_helmetItemInstance);
                if (vis.m_chestItemInstances != null) worn.AddRange(vis.m_chestItemInstances.Where(g => g != null));
                if (vis.m_legItemInstances != null) worn.AddRange(vis.m_legItemInstances.Where(g => g != null));
            }
            int armorLit = worn.Count(g => g.GetComponent<ArmorGlow>() != null);
            int armorClones = worn.SelectMany(g => g.GetComponentsInChildren<Renderer>(true)).Where(r => r != null)
                .SelectMany(r => r.sharedMaterials).Count(m => m != null && (m.name.EndsWith("_Worn", StringComparison.Ordinal) || m.name.EndsWith("_RunicArmor", StringComparison.Ordinal)));
            bool armorGlowOn = InscriptionsFeature.ItemGlowOn;
            Check(worn.Count > 0 && (armorGlowOn ? armorLit > 0 : armorLit == 0 && armorClones == 0),
                armorGlowOn ? "L3 inscribed armor is lit (Item Glow on)" : "L3 inscribed armor keeps its own materials (Item Glow off)",
                $"Item Glow {(armorGlowOn ? "on" : "off")}; {worn.Count} armor instances, {armorLit} with ArmorGlow, {armorClones} glow material clone(s)");
            yield return LSpawnAttacker();
            int needed = ArmorCharge.HitsNeeded();
            var steps = new List<int>();
            for (int i = 1; i < needed; i++)
            {
                yield return LHit(p);
                steps.Add(LCharge(p));
            }
            var before = new HashSet<string>(p.GetSEMan().GetStatusEffects().Select(se => se.name));
            yield return LHit(p);
            int after = LCharge(p);
            yield return Sec(0.6f);
            var gained = p.GetSEMan().GetStatusEffects().Select(se => se.name).Where(n => !before.Contains(n)).ToList();
            Check(steps.SequenceEqual(Enumerable.Range(1, needed - 1)) && after == 0, "L3 armor charge steps and resets",
                $"charge after hits 1..{needed - 1}: [{string.Join(",", steps)}], after hit {needed}: {after} (needed {needed})");
            Check(gained.Count > 0, "L3 armor burst fired", gained.Count > 0 ? "new effects on the wearer: " + string.Join(", ", gained) : "no new status effect on the wearer after the burst");

            // ---- L4 glow colour
            Color ice = RunicGlowColor.Swatches[2];
            RunicGlowColor.Set(p, ice);
            yield return Sec(0.2f);
            int zv = p.m_nview.GetZDO().GetInt(RunicIds.ZdoGlowColor.GetStableHashCode());
            Color drawn = RunicGlowColor.For(p);
            Check(Near(RunicGlowColor.Saved(p), ice) && Near(drawn, ice) && (zv & 0x1000000) != 0, "L4 glow colour set + published",
                $"saved {Hex(RunicGlowColor.Saved(p))}, ZDO 0x{zv:X7}, For(player) {Hex(drawn)}, expected {Hex(ice)}");
            RunicGlowColor.Reset(p);
            yield return Sec(0.2f);
            Check(Near(RunicGlowColor.For(p), RunicGlowColor.Default) && p.m_nview.GetZDO().GetInt(RunicIds.ZdoGlowColor.GetStableHashCode()) == 0, "L4 glow colour reset",
                $"For(player) {Hex(RunicGlowColor.For(p))} (default {Hex(RunicGlowColor.Default)})");

            // ---- L5 the spellbook without the inventory, and a cast by rune id
            yield return LBook(p, given);

            // ---- L6 inscribing paid from a nearby chest (compat run only)
            yield return LChestPaid(p, given);

            // ---- L7 look-approval screenshots
            yield return LLookShots(p, given);

            // ---- cleanup
            foreach (var it in given.Where(x => x != null))
            {
                if (p.IsItemEquiped(it)) p.UnequipItem(it, false);
                p.GetInventory().RemoveItem(it);
            }
            if (lAttacker != null) Remove(lAttacker.gameObject);
            lAttacker = null;
            RunicGlowColor.Reset(p);
            yield return Sec(0.5f);
            ResetPlayer();
        }

        IEnumerator LDressSet(RunicClass cls, int tier, List<ItemDrop.ItemData> given)
        {
            Player p = Player.m_localPlayer;
            foreach (var it in p.GetInventory().GetAllItems().Where(i => i.m_equipped && ItemRunes.IsArmor(i)).ToList()) p.UnequipItem(it, false);
            // The previous set this phase gave goes back now, not at the end: in a full run (phases C to K before L) the 32-slot
            // inventory filled up after a few sets, and the next pieces and their inscription materials could not be given
            // (2026-12-08, results-20261208-100156-full: "could not be given", "You lack the materials").
            foreach (var it in given.Where(i => i != null && ItemRunes.IsArmor(i) && !i.m_equipped && p.GetInventory().ContainsItem(i)).ToList())
            {
                p.GetInventory().RemoveItem(it);
                given.Remove(it);
            }
            foreach (var (slot, rune) in LArmorRunes)
            {
                ItemDrop.ItemData piece = Give(RunicIds.Armor(cls, tier, slot), 1);
                given.Add(piece);
                if (piece == null) { Result("FAIL", $"L {cls} T{tier} {slot}", "could not be given"); continue; }
                yield return JInscribe(piece, rune);
                p.EquipItem(piece, false);
            }
            yield return Sec(1f);
        }

        IEnumerator LSpawnAttacker()
        {
            if (lAttacker != null) yield break;
            Player p = Player.m_localPlayer;
            GameObject go = Spawn(JDummyPrefab, OnGround(p.transform.position + Fwd * 4f) + Vector3.up * 0.1f, Quaternion.LookRotation(-Fwd));
            lAttacker = go != null ? go.GetComponent<Character>() : null;
            if (lAttacker != null)
            {
                foreach (var ai in go.GetComponents<BaseAI>()) ai.enabled = false;   // a stand-in attacker, it must not fight back
                lAttacker.SetMaxHealth(100000f);
                lAttacker.SetHealth(100000f);
            }
            Check(lAttacker != null, "L spawn the attacker", lAttacker != null ? $"{JDummyPrefab}, AI off" : "could not spawn " + JDummyPrefab);
            yield return Sec(0.8f);
        }

        /// <summary>One hit TAKEN: the attacker "hits" the player through the real Character.Damage → RPC_Damage path.</summary>
        IEnumerator LHit(Player p)
        {
            if (lAttacker == null) yield break;
            p.Heal(1000f, false);
            var hit = new HitData();
            hit.m_damage.m_blunt = 20f;   // after armor still well above 0.1 (T4 heavy ~130 armor: 20*20/130 = 3); god mode keeps the tester alive
            hit.m_point = p.GetCenterPoint();
            hit.m_dir = (p.transform.position - lAttacker.transform.position).normalized;
            hit.m_blockable = false;
            hit.m_dodgeable = false;
            hit.m_pushForce = 0f;
            hit.m_staggerMultiplier = 0f;
            hit.m_hitType = HitData.HitType.EnemyHit;
            hit.SetAttacker(lAttacker);
            p.Damage(hit);
            yield return Sec(0.35f);
            p.Heal(1000f, false);
        }

        static int LCharge(Player p) => p.m_nview.GetZDO().GetInt(RunicIds.ZdoArmorCharge.GetStableHashCode());

        IEnumerator LBook(Player p, List<ItemDrop.ItemData> given)
        {
            ItemDrop.ItemData book = ItemRunes.EquippedSpellbook(p);
            if (book == null)
            {
                book = Give(RunicIds.Spellbook, 1);
                given.Add(book);
                if (book != null) p.EquipItem(book, false);
                yield return Sec(0.5f);
            }
            if (ItemRunes.EquippedSpellbook(p) == null) { Result("FAIL", "L5 spellbook", "no spellbook equipped"); yield break; }
            InventoryGui.instance?.Hide();
            yield return Sec(0.5f);
            SpellbookWindow.Open();
            yield return Sec(0.6f);
            bool shop = StoreGui.IsVisible();
            bool free = Cursor.visible && Cursor.lockState == CursorLockMode.None;
            Check(SpellbookWindow.IsOpen && !InventoryGui.IsVisible() && shop && free, "L5 book open without the inventory, mouse free",
                $"open {SpellbookWindow.IsOpen}, inventory {InventoryGui.IsVisible()}, counts as shop {shop}, cursor visible {Cursor.visible} lock {Cursor.lockState}");
            yield return Shot("L-book", null, true);
            SpellbookWindow.Close();
            yield return Sec(0.4f);
            Check(!SpellbookWindow.IsOpen && !StoreGui.IsVisible(), "L5 book closes", $"open {SpellbookWindow.IsOpen}, shop {StoreGui.IsVisible()}");

            string runeId = "FrostLance";
            if (!SpellCooldowns.IsReady(runeId)) yield return WaitFor(() => SpellCooldowns.IsReady(runeId), 20f);
            bool cast = RunicCasting.TryCastRune(p, runeId);
            yield return WaitFor(() => !SpellCooldowns.IsReady(runeId), 6f);
            Check(cast && !SpellCooldowns.IsReady(runeId), "L5 cast by rune id (book right-click path)",
                $"TryCastRune sent {cast}; server started the cooldown: {!SpellCooldowns.IsReady(runeId)} ({SpellCooldowns.Get(runeId):0.0} s)");
        }

        IEnumerator LChestPaid(Player p, List<ItemDrop.ItemData> given)
        {
            if (!Chainloader.PluginInfos.ContainsKey("com.monkeymagicman.qolololol"))
            {
                // L6 is a compat check: it belongs to the run with QoLoLoL in the profile (run-autotest.ps1 -Only BEGL
                // -ExtraPlugins <QoLoLoL folder>), reported there. The full run is kept without QoLoLoL: its TweakStamina
                // module changes block stamina and would fail phase J's guard checks (2026-12-08, results-*-v22-full).
                Result("INFO", "L6 inscribe paid from a chest", "this run has no QoLoLoL: L6 runs in the compat run (-Only BEGL -ExtraPlugins <QoLoLoL>)");
                yield break;
            }
            CraftingStation cs = EnsureStation();
            ItemDrop.ItemData axe = Give("AxeBronze", 1);
            given.Add(axe);
            RuneDef rune = RuneCatalog.Get("Kenaz");
            if (cs == null || axe == null) { Result("FAIL", "L6 inscribe paid from a chest", "no station or axe"); yield break; }
            // The cost goes into a chest beside the station, none of it in the inventory.
            var cost = InscriptionCost.Cost(p, rune);
            foreach (var line in cost.Where(l => Tok(l) != null)) p.GetInventory().RemoveItem(Tok(line), 9999, -1, false);
            GameObject chestGo = Spawn("piece_chest_wood", OnGround(cs.transform.position + Vector3.Cross(Vector3.up, Fwd).normalized * 2.5f), Quaternion.identity);
            Container box = chestGo != null ? chestGo.GetComponent<Container>() : null;
            if (box == null) { Result("FAIL", "L6 inscribe paid from a chest", "could not place piece_chest_wood"); yield break; }
            yield return Sec(1.5f);
            var before = new Dictionary<string, int>();
            foreach (var line in cost.Where(l => l.Need > 0 && !l.Missing))
            {
                GameObject prefab = ObjectDB.instance.GetItemPrefab(line.Prefab);
                box.GetInventory().AddItem(prefab, line.Need + 1);   // CraftyBoxes "Leave one item" (New Dawn: on) keeps one per chest
                before[Tok(line)] = box.GetInventory().CountItems(Tok(line));
            }
            yield return Sec(0.5f);
            int invBefore = cost.Sum(l => p.GetInventory().CountItems(Tok(l) ?? "", -1, false));
            bool metBefore = InscriptionCost.CanAfford(p, rune);
            yield return JInscribe(axe, rune.Id);
            var chestLeft = cost.Where(l => Tok(l) != null && before.ContainsKey(Tok(l)))
                .Select(l => $"{Localize(Tok(l))} {before[Tok(l)]}→{box.GetInventory().CountItems(Tok(l))}").ToList();
            bool paidFromChest = cost.Where(l => Tok(l) != null && before.ContainsKey(Tok(l))).All(l => box.GetInventory().CountItems(Tok(l)) == before[Tok(l)] - l.Need);
            Check(invBefore == 0 && metBefore && jOk && paidFromChest, "L6 inscribe paid from a chest (QoLoLoL CraftyBoxes)",
                $"inventory held {invBefore} of the cost; cost met before {metBefore}; inscribed {jOk}; chest {string.Join(", ", chestLeft)}");
            Remove(chestGo);
        }

        IEnumerator LLookShots(Player p, List<ItemDrop.ItemData> given)
        {
            EnvMan env = EnvMan.instance;
            if (env != null) { env.m_debugTimeOfDay = true; env.m_debugTime = 0.37f; env.m_debugEnv = "Clear"; }
            yield return Sec(2f);
            var colours = new (string name, Color c)[] { ("gold", RunicGlowColor.Default), ("ice", RunicGlowColor.Swatches[2]), ("crimson", RunicGlowColor.Swatches[3]) };
            int needed = ArmorCharge.HitsNeeded();
            int shots = 0;
            foreach (RunicClass cls in new[] { RunicClass.Mage, RunicClass.SpellSword, RunicClass.Paladin })
            {
                foreach (int tier in new[] { 1, 4 })
                {
                    yield return LDressSet(cls, tier, given);
                    foreach (var (cname, c) in colours)
                    {
                        RunicGlowColor.Set(p, c);
                        yield return Sec(0.6f);
                        yield return LFrontShot(p, $"L-look-{cls}-T{tier}-{cname}-charge0"); shots++;
                        for (int i = 1; i < needed; i++) yield return LHit(p);
                        yield return Sec(0.6f);
                        yield return LFrontShot(p, $"L-look-{cls}-T{tier}-{cname}-full"); shots++;
                        if (cls == RunicClass.Paladin && tier == 4 && cname == "gold")
                        {
                            // the burst flare: the shot right after the hit that bursts
                            yield return LHit(p);
                            yield return LFrontShot(p, $"L-look-{cls}-T{tier}-{cname}-burst", 0.05f); shots++;
                            for (int i = 1; i < needed; i++)
                            {
                                yield return LHit(p);
                                yield return LFrontShot(p, $"L-look-{cls}-T{tier}-{cname}-step{i}"); shots++;
                            }
                        }
                        // empty the charge for the next colour: the next hit bursts
                        yield return LHit(p);
                        yield return Sec(1.5f);
                    }
                }
            }
            if (env != null) { env.m_debugTimeOfDay = false; env.m_debugEnv = ""; }
            Result("INFO", "L7 look-approval screenshots", $"{shots} shots in img/ (L-look-*): 3 classes x T1/T4 x gold/ice/crimson at charge 0 and full, plus Paladin T4 burst + steps");
        }

        /// <summary>The front of the player from the sun's side, like phase I's ArmorShots (front only).</summary>
        IEnumerator LFrontShot(Player p, string name, float settle = 0.4f)
        {
            GameCamera gc = GameCamera.instance;
            Camera cam = gc != null ? gc.m_camera : null;
            if (cam == null) { Log("look shots: no game camera"); yield break; }
            Vector3 sunDir = RenderSettings.sun != null ? RenderSettings.sun.transform.forward : Vector3.down;
            var toSun = new Vector3(-sunDir.x, 0f, -sunDir.z);
            if (toSun.sqrMagnitude < 1e-4f) toSun = Fwd;
            toSun.Normalize();
            float fov = cam.fieldOfView;
            ResetPlayer();
            Face(toSun);
            if (settle > 0f) yield return Sec(settle);
            gc.enabled = false;
            try
            {
                Vector3 at = p.transform.position + Vector3.up * ArmorShotHeight;
                Vector3 from = at + toSun * ArmorShotDistance + Vector3.up * 0.25f;
                cam.transform.position = from;
                cam.transform.rotation = Quaternion.LookRotation(at - from);
                cam.fieldOfView = 50f;
            }
            catch (Exception e) { Log("look shots: " + e.Message); }
            yield return Shot(name, null);
            cam.fieldOfView = fov;
            gc.enabled = true;
            Face(Fwd);
        }

        /// <summary>The item name a cost line matches on (InscriptionCost.Line keeps the vanilla requirement since 0.2.0).</summary>
        static string Tok(InscriptionCost.Line l) => l?.Req?.m_resItem?.m_itemData?.m_shared?.m_name;

        static bool Near(Color a, Color b) => Mathf.Abs(a.r - b.r) < 0.01f && Mathf.Abs(a.g - b.g) < 0.01f && Mathf.Abs(a.b - b.b) < 0.01f;
        static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);
    }
}
