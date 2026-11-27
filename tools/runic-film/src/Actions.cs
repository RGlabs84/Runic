// What the hero and the world DO in a shot, every one through Runic's own code path (README.md "Real code paths"):
//   cast      -> CastPipeline.TryCast(player, 0)            (what Alt+1 calls; the server approves, the spell's Cast runs)
//   attack    -> Humanoid.StartAttack                       (Runic Charge counts the hit in its Character.Damage hook)
//   block     -> Player.SetControls(blockHold)              (Runic Charge counts blocks/parries in its BlockAttack hook)
//   inscribe  -> InscriptionCost.RequestInscribe            (the Inscribe panel's Confirm; RunicAuthority approves)
//   read      -> RuneStoneObject.Interact                   (the stone's client read path; the server teaches the rune)
// Plus the events every take records (clips/<id>.events.json): the casts, the verdicts and every Runic Charge burst, with
// their capture frame, so the edit can put the strike exactly on the beat.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;
using Wub_Runic.Features.Casting;
using Wub_Runic.Features.Inscriptions;
using Wub_Runic.Features.UI;
using Wub_Runic.Features.World;

namespace RunicFilm
{
    public partial class Film
    {
        // ------------------------------------------------------------------------------------------ patches and events

        static void InstallPatches()
        {
            Patch(typeof(GameCamera), "LateUpdate", null, postfix: nameof(GameCameraLateUpdatePostfix));
            HookClutter();
            Patch(typeof(PlayerController), "FixedUpdate", null, prefix: nameof(PlayerControllerFixedUpdatePrefix));
            Patch(typeof(CastPipeline), "OnVerdict", null, prefix: nameof(OnVerdictPrefix));
            Patch(typeof(RunicCharge), "Burst", null, postfix: nameof(BurstPostfix));
            Patch(typeof(Player), nameof(Player.Message), new[] { typeof(MessageHud.MessageType), typeof(string), typeof(int), typeof(Sprite), typeof(bool) },
                postfix: nameof(OnMessagePostfix));
            int hooked = 0;
            var done = new HashSet<MethodInfo>();
            foreach (ISpell spell in SpellRegistry.All)
            {
                MethodInfo m = CastImpl(spell);
                if (m == null || !done.Add(m)) continue;
                try { H.Patch(m, finalizer: new HarmonyMethod(typeof(Film), nameof(CastFinalizer))); hooked++; }
                catch (Exception e) { Log($"hook {spell.RuneId}.Cast failed: {e.Message}"); }
            }
            Log($"hooked {hooked} spell Cast bodies for {SpellRegistry.All.Count()} spells");
        }

        /// <summary>The most derived Cast(SpellContext) of a spell (RunicAutoTest PhaseD.CastImpl).</summary>
        static MethodInfo CastImpl(ISpell spell)
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            for (Type k = spell.GetType(); k != null && k != typeof(object); k = k.BaseType)
            {
                MethodInfo m = k.GetMethod("Cast", all, null, new[] { typeof(SpellContext) }, null);
                if (m != null && !m.IsAbstract) return m;
            }
            InterfaceMapping map = spell.GetType().GetInterfaceMap(typeof(ISpell));
            for (int i = 0; i < map.InterfaceMethods.Length; i++)
                if (map.InterfaceMethods[i].Name == "Cast" && !map.TargetMethods[i].IsAbstract) return map.TargetMethods[i];
            return null;
        }

        static readonly List<KeyValuePair<int, string>> events = new List<KeyValuePair<int, string>>();
        static int recFrame = -1;   // the capture frame while a take runs, -1 between takes
        static readonly List<string> pendingSlow = new List<string>();

        internal static void Event(string name)
        {
            Log($"EVENT {name} at frame {recFrame}");
            if (recFrame < 0) return;
            events.Add(new KeyValuePair<int, string>(recFrame, name));
            pendingSlow.Add(name);
        }

        static Exception CastFinalizer(object __instance, bool __result, Exception __exception)
        {
            if (__instance is ISpell spell)
                Event((__exception == null && __result ? "cast:" : "castfail:") + spell.RuneId);
            return __exception;
        }

        static void OnVerdictPrefix(RuneDef rune, CastVerdict verdict)
        {
            if (rune != null) Event($"verdict:{rune.Id}:{(verdict != null && verdict.Approved ? "ok" : "refused " + verdict?.Reason)}");
        }

        static void BurstPostfix(RuneDef rune, bool fromBlock)
        {
            Event("burst:" + rune?.Id);
            Event(fromBlock ? "burst-block" : "burst");
        }

        static void OnMessagePostfix(Player __instance, MessageHud.MessageType type, string msg)
        {
            if (__instance != Player.m_localPlayer || string.IsNullOrEmpty(msg)) return;
            string shown = Localization.instance != null ? Localization.instance.Localize(msg) : msg;
            try { File.AppendAllText(Path.Combine(Out, "messages.log"), $"[{T}] {type}: {shown}\n"); } catch { }
        }

        // ------------------------------------------------------------------------------------------ controls

        static bool ctrlOn, ctrlBlock;
        static Vector3 ctrlMove;

        /// <summary>While a shot holds the controls, the hero's input is the shot's, not the (unfocused) keyboard's.</summary>
        static bool PlayerControllerFixedUpdatePrefix(PlayerController __instance)
        {
            if (!ctrlOn || __instance == null || __instance.m_character == null) return true;
            __instance.m_character.SetControls(ctrlMove, false, false, false, false, ctrlBlock, ctrlBlock, false, false, false, false, false);
            return false;
        }

        static void Controls(bool on, bool block = false, Vector3 move = default)
        {
            ctrlOn = on;
            ctrlBlock = block;
            ctrlMove = move;
        }

        // ------------------------------------------------------------------------------------------ preparation

        static readonly Dictionary<string, ItemDrop.ItemData> arsenal = new Dictionary<string, ItemDrop.ItemData>(StringComparer.OrdinalIgnoreCase);
        static CraftingStation station;
        static readonly List<GameObject> stationPieces = new List<GameObject>();

        /// <summary>Grant every rune and skill 100 (Runic's own admin commands), the spellbook in the trinket slot, the
        /// station and its 7 extensions at the station stage, and the arsenal inscribed there.</summary>
        IEnumerator Prepare(ShotList list, Action onDone)
        {
            Player p = Player.m_localPlayer;
            yield return WaitFor(() => RunicAuthority.HasState, 30f);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Cmd("runic_grant me all");
                Cmd("runic_setskill me all 100");
                yield return WaitFor(() => RunicMirror.Learned.Count == 24 && RunicMirror.Level.All(l => l >= 99.99f), 10f);
                if (waitOk) break;
            }
            Log($"runes learned {RunicMirror.Learned.Count}/24, levels {string.Join("/", RunicMirror.Level.Select(l => l.ToString("0")))}");

            ItemDrop.ItemData book = p.GetInventory().GetAllItems().FirstOrDefault(ItemRunes.IsSpellbook) ?? Give(RunicIds.Spellbook, 1);
            if (book != null && ItemRunes.EquippedSpellbook(p) != book) p.EquipItem(book);
            yield return Sec(1f);
            Log("spellbook equipped: " + (ItemRunes.EquippedSpellbook(p) != null));
            try { UIFeature.UiScale.Value = list.UiScale; } catch { }

            if (list.Stages.ContainsKey("station"))
            {
                yield return EnsureStage(list, "station");
                yield return EnsureStation();
                yield return InscribeArsenal(list);
            }
            Log($"arsenal: {arsenal.Count} of {list.Arsenal.Count} inscribed: " +
                string.Join(", ", arsenal.Select(kv => $"{kv.Key}={kv.Value.m_shared.m_name}+{ItemRunes.GetInscription(kv.Value)?.Id}")));
            onDone();
        }

        /// <summary>The station at the station stage's origin, facing the sun side (-x), and the 7 extensions in a half circle
        /// behind it, 2.8 m out (StationExtension.m_maxStationDistance is 5 m).</summary>
        IEnumerator EnsureStation()
        {
            if (station != null) yield break;
            StageSpot s = spots["station"];
            GameObject go = PlacePiece(RunicIds.Station, s.Origin, s.Rot(new Vector3(-1f, 0f, 0f)));
            station = go != null ? go.GetComponent<CraftingStation>() : null;
            if (go != null) stationPieces.Add(go);
            for (int tier = 2; tier <= 8; tier++)
            {
                float deg = -78f + (tier - 2) * 26f;   // round the +x side
                Vector3 local = Quaternion.Euler(0f, deg, 0f) * new Vector3(1f, 0f, 0f) * 2.8f;
                GameObject ext = PlacePiece(RunicIds.StationExtension(tier), s.World(local), s.Rot(-local));
                if (ext != null) stationPieces.Add(ext);
                else Log("could not place " + RunicIds.StationExtension(tier));
            }
            yield return Sec(3f);
            Log($"station: level {(station != null ? station.GetLevel() : 0)}, {stationPieces.Count} pieces");
        }

        IEnumerator InscribeArsenal(ShotList list)
        {
            Player p = Player.m_localPlayer;
            if (station == null) { Log("arsenal: no station"); yield break; }
            StageSpot s = spots["station"];
            PutHero(s.World(new Vector3(-2f, 0f, 0f)), s.Dir(new Vector3(1f, 0f, 0f)));
            yield return Sec(1f);
            float useDistance = station.m_useDistance;
            bool noCost = p.m_noPlacementCost;
            station.m_useDistance = 10f;          // test-only, as RunicAutoTest phase E; the server's 6 m check is untouched
            p.m_noPlacementCost = true;            // the open-air roof check (CraftingStation.CheckUsable honours it)
            station.Interact(p, false, false);
            yield return Sec(0.5f);
            if (p.GetCurrentCraftingStation() != station)
            {
                p.SetCraftingStation(station);
                InventoryGui.instance.Show(null, 3);
                yield return Sec(0.5f);
            }
            foreach (var kv in list.Arsenal)
            {
                RuneDef rune = RuneCatalog.Get(kv.Value.Rune);
                if (rune == null) { Log($"arsenal {kv.Key}: unknown rune {kv.Value.Rune}"); continue; }
                ItemDrop.ItemData item = Give(kv.Value.Item, 1);
                if (item == null) { Log($"arsenal {kv.Key}: no item {kv.Value.Item}"); continue; }
                foreach (var line in InscriptionCost.Cost(p, rune))
                    if (line.Need > 0 && !line.Missing) Give(line.Prefab, line.Need);
                bool done = false, ok = false;
                string msg = null;
                bool sent = InscriptionCost.RequestInscribe(p, item, rune, (o, m) => { done = true; ok = o; msg = m; }, out string why);
                if (sent) yield return WaitFor(() => done, 10f);
                if (sent && ok && ItemRunes.GetInscription(item)?.Id == rune.Id) arsenal[kv.Key] = item;
                else Log($"arsenal {kv.Key}: {kv.Value.Item} + {rune.Id} NOT inscribed (sent {sent}, ok {ok}, {why} {msg})");
            }
            InventoryGui.instance.Hide();
            station.m_useDistance = useDistance;
            p.m_noPlacementCost = noCost;
        }

        // ------------------------------------------------------------------------------------------ the hero

        static readonly Dictionary<string, List<ItemDrop.ItemData>> sets = new Dictionary<string, List<ItemDrop.ItemData>>(StringComparer.OrdinalIgnoreCase);
        static readonly string[] Slots = { "Helmet", "Chest", "Legs" };

        /// <summary>The class set of the shot (RunicIds.Armor(class, tier, slot), the tier from the shot list or
        /// RUNIC_FILM_SETS), the pieces given once and kept. No class: the hero wears no Runic armor.</summary>
        static void Dress(ShotList list, string cls)
        {
            Player p = Player.m_localPlayer;
            foreach (var item in new[] { p.m_helmetItem, p.m_chestItem, p.m_legItem })
                if (item != null) p.UnequipItem(item, false);
            if (string.IsNullOrEmpty(cls)) return;
            if (!Enum.TryParse(cls, true, out RunicClass rc) || rc == RunicClass.None) { Log("unknown class " + cls); return; }
            int tier = list.SetTier.TryGetValue(cls, out int t) ? t : 4;
            string key = cls + tier;
            if (!sets.TryGetValue(key, out var pieces) || pieces.Any(x => x == null || !p.GetInventory().ContainsItem(x)))
            {
                pieces = Slots.Select(s => Give(RunicIds.Armor(rc, tier, s), 1)).ToList();
                sets[key] = pieces;
            }
            foreach (var x in pieces.Where(x => x != null)) p.EquipItem(x, false);
            if (ClassBonuses.Worn(p) != rc) Log($"dress {cls} T{tier}: worn reads {ClassBonuses.Worn(p)} (pieces {string.Join(",", pieces.Select(x => x?.m_shared.m_name ?? "MISSING"))})");
        }

        static void Arm(string weapon, string shield)
        {
            Player p = Player.m_localPlayer;
            if (p.m_rightItem != null) p.UnequipItem(p.m_rightItem, false);
            if (p.m_leftItem != null) p.UnequipItem(p.m_leftItem, false);
            if (!string.IsNullOrEmpty(weapon))
            {
                if (arsenal.TryGetValue(weapon, out var w)) p.EquipItem(w, false);
                else Log("arsenal has no " + weapon);
            }
            if (!string.IsNullOrEmpty(shield))
            {
                if (arsenal.TryGetValue(shield, out var s)) p.EquipItem(s, false);
                else Log("arsenal has no " + shield);
            }
        }

        static List<Renderer> hiddenHero;

        static void HideHero(bool hide)
        {
            Player p = Player.m_localPlayer;
            if (hide && hiddenHero == null)
            {
                hiddenHero = p.GetComponentsInChildren<Renderer>(false).Where(r => r.enabled).ToList();
                foreach (Renderer r in hiddenHero) r.enabled = false;
            }
            else if (!hide && hiddenHero != null)
            {
                foreach (Renderer r in hiddenHero) if (r != null) r.enabled = true;
                hiddenHero = null;
            }
        }

        /// <summary>Full health and stamina every frame, and the enemies' damage scaled to a scratch (Game.m_enemyDamageRate,
        /// re-applied every frame because the world modifiers rewrite it), so a hit never staggers the hero out of a cast.</summary>
        static void KeepHeroFresh()
        {
            Player p = Player.m_localPlayer;
            if (p == null) return;
            Game.m_enemyDamageRate = 0.02f;
            if (p.GetHealth() < p.GetMaxHealth()) p.SetHealth(p.GetMaxHealth());
            p.m_stamina = p.GetMaxStamina();
        }

        // ------------------------------------------------------------------------------------------ foes

        static readonly List<Character> foes = new List<Character>();
        static readonly List<FoeDef> foeDefs = new List<FoeDef>();

        static Character Foe(int i) => i >= 0 && i < foes.Count && foes[i] != null ? foes[i] : null;

        static void SpawnFoes(ShotDef shot)
        {
            foes.Clear();
            foeDefs.Clear();
            Player p = Player.m_localPlayer;
            foreach (FoeDef f in shot.Foes)
            {
                Vector3 at = OnGround(cur.World(f.At)) + Vector3.up * 0.1f;
                Vector3 toHero = p.transform.position - at;
                toHero.y = 0f;
                Quaternion rot = Quaternion.Euler(0f, f.FaceYaw, 0f) * Quaternion.LookRotation(toHero.sqrMagnitude > 0.01f ? toHero.normalized : -cur.Fwd);
                GameObject go = Spawn(f.Prefab, at, rot);
                Character c = go != null ? go.GetComponent<Character>() : null;
                foes.Add(c);
                foeDefs.Add(f);
                if (c == null) continue;
                if (f.Level > 1) c.SetLevel(f.Level);
                if (f.Hp > 0f) { c.SetMaxHealth(f.Hp); c.SetHealth(f.Hp); }
                // Asleep through the settle (BaseAI updates only while enabled); RunShot wakes "awake 0" foes on the take's
                // first frame and the others at their time, so nobody has charged before the camera rolls.
                BaseAI ai = c.GetComponent<BaseAI>();
                if (ai != null) ai.enabled = false;
            }
        }

        static void Wake(Character c)
        {
            if (c == null) return;
            BaseAI ai = c.GetComponent<BaseAI>();
            if (ai == null) return;
            ai.enabled = true;
            if (ai is MonsterAI m && Player.m_localPlayer != null)
            {
                m.m_targetCreature = Player.m_localPlayer;
                m.Alert();
            }
        }

        static void ClearFoes()
        {
            foreach (Character c in foes) if (c != null) Remove(c.gameObject);
            foes.Clear();
            foeDefs.Clear();
        }

        /// <summary>The arena after a take: ragdolls, drops and leftovers of creatures round the stage go.</summary>
        static void SweepArena()
        {
            if (cur == null) return;
            foreach (Character c in Character.GetAllCharacters().ToList())
                if (c != null && !c.IsPlayer() && Vector3.Distance(c.transform.position, cur.Origin) < 60f) Remove(c.gameObject);
            foreach (ItemDrop d in UnityEngine.Object.FindObjectsByType<ItemDrop>(FindObjectsSortMode.None))
                if (d != null && Vector3.Distance(d.transform.position, cur.Origin) < 40f) Remove(d.gameObject);
            foreach (Ragdoll r in UnityEngine.Object.FindObjectsByType<Ragdoll>(FindObjectsSortMode.None))
                if (r != null && Vector3.Distance(r.transform.position, cur.Origin) < 60f) Remove(r.gameObject);
        }

        // ------------------------------------------------------------------------------------------ aim

        static Vector3 AimAt(string at)
        {
            Player p = Player.m_localPlayer;
            if (string.IsNullOrEmpty(at) || at == "ahead") return p.transform.position + cur.Fwd * 8f + Vector3.up * 1.2f;
            if (at == "hero") return p.GetCenterPoint();
            if (at.StartsWith("foe") && int.TryParse(at.Substring(3), out int i))
            {
                Character c = Foe(i);
                if (c != null && !c.IsDead()) return c.GetCenterPoint();
                Character near = foes.Where(x => x != null && !x.IsDead()).OrderBy(x => Vector3.Distance(x.transform.position, p.transform.position)).FirstOrDefault();
                return near != null ? near.GetCenterPoint() : p.transform.position + cur.Fwd * 8f + Vector3.up;
            }
            if (at.StartsWith("stage:"))
            {
                var a = at.Substring(6).Split(',').Select(x => float.Parse(x, IC)).ToArray();
                return cur.World(new Vector3(a[0], a[1], a[2]));
            }
            return p.transform.position + cur.Fwd * 8f + Vector3.up;
        }

        static void FaceTo(Vector3 point)
        {
            Player p = Player.m_localPlayer;
            Vector3 eye = p.m_eye != null ? p.m_eye.position : p.transform.position + Vector3.up * 1.6f;
            Face(point - eye);
        }

        // ------------------------------------------------------------------------------------------ cues

        IEnumerator CastCue(string runeId, string at)
        {
            Player p = Player.m_localPlayer;
            ItemDrop.ItemData book = ItemRunes.EquippedSpellbook(p);
            RuneDef rune = RuneCatalog.Get(runeId);
            if (book == null || rune == null) { Event("castskip:" + runeId); yield break; }
            for (int i = 0; i < 240 && (!SpellCooldowns.IsReady(rune.Id) || CastPipeline.RequestInFlight); i++)
            {
                if (i % 60 == 0 && !SpellCooldowns.IsReady(rune.Id)) Cmd("runic_resetcd me");
                yield return null;
            }
            ItemRunes.SetLoadoutSlot(book, 0, rune.Id);
            Vector3 aim = AimAt(at);
            FaceTo(aim);
            bool sent = WithAimCamera(aim, () => CastPipeline.TryCast(p, 0));
            Event((sent ? "try:" : "tryfail:") + rune.Id);
        }

        static void AttackCue(string at, bool secondary)
        {
            Player p = Player.m_localPlayer;
            if (!string.IsNullOrEmpty(at)) FaceTo(AimAt(at));
            bool ok = p.StartAttack(null, secondary);
            Event(ok ? (secondary ? "attack2" : "attack") : "attackfail");
        }

        IEnumerator RunCue(ShotList list, ShotDef shot, Cue c)
        {
            Player p = Player.m_localPlayer;
            switch (c.Do)
            {
                case "cast": yield return CastCue(c.Rune, c.At); break;
                case "attack": AttackCue(c.At, false); break;
                case "attack2": AttackCue(c.At, true); break;
                case "block": Controls(true, true); Event("block"); break;
                case "unblock": Controls(false); Event("unblock"); break;
                case "face": FaceTo(AimAt(c.At)); break;
                case "wake":
                    if (c.At != null && c.At.StartsWith("foe") && int.TryParse(c.At.Substring(3), out int fi)) Wake(Foe(fi));
                    else foreach (Character f in foes) Wake(f);
                    Event("wake");
                    break;
                case "book": SpellbookWindow.Open(); Event("book"); break;
                case "closebook": SpellbookWindow.Close(); break;
                case "slot":
                {
                    ItemDrop.ItemData book = ItemRunes.EquippedSpellbook(p);
                    ItemRunes.SetLoadoutSlot(book, c.Slot, c.Rune ?? "");
                    SpellbookWindow._selectedSlot = Mathf.Clamp(c.Slot, 0, ItemRunes.LoadoutSlots - 1);
                    Event("slot:" + c.Rune);
                    break;
                }
                case "detail": SpellbookWindow._detailRune = c.Rune; break;
                case "read":
                {
                    RuneStoneObject stone = stoneGo != null ? stoneGo.GetComponent<RuneStoneObject>() : null;
                    bool asked = stone != null && stone.Interact(p, false, false);
                    Event(asked ? "read" : "readfail");
                    break;
                }
                case "marker": Event(c.Name ?? "marker"); break;
                default: Log($"{shot.Id}: unknown cue '{c.Do}'"); break;
            }
        }

        /// <summary>Runic Charge built by REAL hits before the take (Runic counts them; nothing is written to the charge
        /// directly), up to one short of a burst, so the take's next hit or block bursts on camera.</summary>
        IEnumerator Precharge(ShotDef shot)
        {
            Player p = Player.m_localPlayer;
            int need = RunicCharge.HitsNeeded(p);
            float t0 = Time.realtimeSinceStartup;
            if (shot.Precharge == "block")
            {
                foreach (Character f in foes) Wake(f);
                p.SetGhostMode(false);
                Controls(true, true);
                while (RunicCharge.ReadCharge(p) < need - 1 && Time.realtimeSinceStartup - t0 < 45f)
                {
                    KeepHeroFresh();
                    Character f = foes.FirstOrDefault(x => x != null && !x.IsDead());
                    if (f != null) FaceTo(f.GetCenterPoint());
                    yield return null;
                }
                Controls(false);
            }
            else
            {
                int swings = 0;
                while (RunicCharge.ReadCharge(p) < need - 1 && Time.realtimeSinceStartup - t0 < 45f)
                {
                    KeepHeroFresh();
                    Character f = foes.FirstOrDefault(x => x != null && !x.IsDead());
                    if (f == null) break;
                    FaceTo(f.GetCenterPoint());
                    if (p.StartAttack(null, false)) swings++;
                    yield return Sec(1.1f);
                }
                Log($"{shot.Id}: precharge {swings} swings");
            }
            Log($"{shot.Id}: Runic Charge {RunicCharge.ReadCharge(p)}/{need} after {Time.realtimeSinceStartup - t0:0.0} s ({shot.Precharge})");
        }

        // ------------------------------------------------------------------------------------------ the rune stone

        static GameObject stoneGo;
        static string stoneShot;

        static void EnsureStone(ShotDef shot)
        {
            if (string.IsNullOrEmpty(shot.Stone)) return;
            Vector3 at = OnGround(cur.World(shot.StoneAt));
            if (stoneGo != null && Vector3.Distance(stoneGo.transform.position, at) < 0.5f) return;
            if (stoneGo != null) Remove(stoneGo);
            stoneGo = Spawn(RunicIds.RuneStone, at, cur.Rot(new Vector3(-1f, 0f, 0f)));   // its carved face to the sun side
            ZNetView nv = stoneGo != null ? stoneGo.GetComponent<ZNetView>() : null;
            if (nv != null && nv.IsValid()) nv.GetZDO().Set(RunicIds.ZdoStoneRune, shot.Stone);   // what StonePlacement writes
            stoneShot = shot.Id;
            Log($"{shot.Id}: rune stone ({shot.Stone}) at {V(at)}");
        }
    }
}
