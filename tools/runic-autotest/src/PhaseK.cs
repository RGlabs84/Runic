// Phase K (0.1.1): the UI layout.
//  - The Inscribe panel at the Runic station, at several window sizes and GUI scales: beside the crafting panel and never
//    over it when there is room (narrowed to the room), folded to a tab above the crafting panel when there is not, and
//    unfolded on top only when asked (the owner's screenshot of 2026-11-18: the panel over the recipe description).
//  - The spell bar's move mode in the open inventory: a real drag through SpellBar.OnGUI (IMGUI events set as
//    Event.current, the way the game's own OnGUI hands them over), saved to the Spell Bar Offset X/Y config on mouse-up,
//    kept on screen, right-click back to the default, no drag while an inventory item is carried.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using SharedUI;
using Wub_Runic.Core;
using Wub_Runic.Features.Inscriptions;
using Wub_Runic.Features.UI;

namespace RunicAutoTest
{
    public partial class AutoTest
    {
        static readonly (int w, int h, float scale)[] LayoutSizes =
        {
            (1280, 720, 1f), (1280, 720, 1.3f), (1024, 768, 1f), (1600, 900, 1f), (1920, 1080, 1f), (1920, 1080, 1.5f),
        };

        IEnumerator PhaseK()
        {
            Player p = Player.m_localPlayer;
            ResetPlayer();
            if (ItemRunes.EquippedSpellbook(p) == null)
            {
                ItemDrop.ItemData book = Give(RunicIds.Spellbook, 1);
                if (book != null) p.EquipItem(book);
            }
            Check(ItemRunes.EquippedSpellbook(p) != null, "spellbook equipped (the bar shows)", "");
            if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("wubarrk.VikingOS")) StartCoroutine(TraceBar(12f));
            if (Give("SwordIron", 1) == null) Log("K: no SwordIron given");   // an item the Inscribe list can show

            CraftingStation cs = EnsureStation();
            if (cs == null) { Result("FAIL", "place Runic station", "could not be instantiated"); yield break; }
            yield return Sec(1f);
            float useDistance = cs.m_useDistance;
            bool noCost = p.m_noPlacementCost;
            cs.m_useDistance = 10f;
            p.m_noPlacementCost = true;
            cs.Interact(p, false, false);
            yield return Sec(0.5f);
            if (p.GetCurrentCraftingStation() != cs)
            {
                p.SetCraftingStation(cs);
                InventoryGui.instance.Show(null, 3);
                yield return Sec(0.5f);
            }
            Check(InscriptionCost.CurrentRunicStation(p) == cs && InventoryGui.IsVisible(), "at the Runic station, inventory open", "");
            Log($"K: bar at start {(SpellBar._bar != null ? SpellBar._bar.anchoredPosition.ToString() : "none")}, active {SpellBar._bar?.gameObject.activeInHierarchy}, held {SpellBar.HeldElsewhere}");

            int folded = 0, beside = 0;
            foreach (var (w, h, scale) in LayoutSizes)
            {
                Screen.SetResolution(w, h, FullScreenMode.Windowed);
                GuiScaler.SetScale(scale);
                yield return Sec(1.5f);
                string size = $"{Screen.width}x{Screen.height} GUI x{scale:0.0#}";
                Log($"K: bar at {size}: {(SpellBar._bar != null ? SpellBar._bar.anchoredPosition.ToString() : "none")}, active {SpellBar._bar?.gameObject.activeInHierarchy}, under panel {SpellBar.UnderPanel}");
                string tag = $"{Screen.width}x{Screen.height}-gui{Mathf.RoundToInt(scale * 100)}";
                if (Screen.width != w || Screen.height != h) Log($"K: asked {w}x{h}, the window is {Screen.width}x{Screen.height}");
                InscribePanel._unfolded = false;
                yield return null;

                Rect craft = CraftingRectImgui();
                InscribePanel._nextPlace = 0f;      // place for this size now, not on the half-second beat
                yield return Sec(0.4f);
                bool fits = InscribePanel._placedFits;
                Rect r = InscribePanel._placed;
                string geo = $"{size}: crafting x {craft.xMin:0}-{craft.xMax:0} y {craft.yMin:0}-{craft.yMax:0}; panel x {r.xMin:0}-{r.xMax:0} y {r.yMin:0}-{r.yMax:0} ({r.width:0}x{r.height:0}), fits {fits}";
                Check(InscribePanel._open, $"Inscribe panel open at {size}", "");
                if (fits)
                {
                    beside++;
                    var hits = CoveredBy(InscribePanel.DrawnRect);
                    Check(InscribePanel.Drawn && hits.Count == 0, $"Inscribe covers no window at {size}",
                        geo + (hits.Count == 0 ? "; 0 visible UI elements under it" : $"; {hits.Count} under it: " + string.Join(" | ", hits.Take(6))));
                    BarVsPanel(size);
                    yield return Shot("K-inscribe-" + tag, null, keepHud: true);
                }
                else
                {
                    folded++;
                    Rect tab = InscribePanel.TabRect();
                    Check(!InscribePanel._unfolded && !InscribePanel.Drawn, $"Inscribe folded to a tab at {size}", geo);
                    Check(!tab.Overlaps(craft), $"the tab covers no part of the crafting panel at {size}",
                        $"tab x {tab.xMin:0}-{tab.xMax:0} y {tab.yMin:0}-{tab.yMax:0}; crafting top {craft.yMin:0}");
                    var tabHits = CoveredBy(tab);
                    Check(tabHits.Count == 0, $"the tab covers no window at {size}",
                        tabHits.Count == 0 ? "0 visible UI elements under it" : $"{tabHits.Count} under it: " + string.Join(" | ", tabHits.Take(4)));
                    yield return Shot("K-inscribe-" + tag + "-folded", null, keepHud: true);
                    InscribePanel._unfolded = true;
                    yield return Sec(0.3f);
                    BarVsPanel(size + " unfolded");
                    yield return Shot("K-inscribe-" + tag + "-unfolded", null, keepHud: true);
                    InscribePanel._unfolded = false;
                }
            }
            if (beside == 0) Result("SKIP", "Inscribe covers no window", "NOT ASSESSED: no size had room");
            if (folded == 0) Result("SKIP", "Inscribe folded to a tab", "NOT ASSESSED: every size had room beside it");

            // ---- the spell bar, at the autotest's own 1280 x 720, GUI scale 1
            Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            GuiScaler.SetScale(1f);
            yield return Sec(1.5f);
            UIFeature.BarOffsetX.Value = 0f;
            UIFeature.BarOffsetY.Value = SpellBar.DefaultOffsetY;
            yield return Sec(0.3f);
            RectTransform bar = SpellBar._bar;
            bool up = bar != null && bar.gameObject.activeInHierarchy;
            bool heldRun = false;
            foreach (string guid in new[] { "wubarrk.VikingOS" })
                Log($"K: {guid} loaded: {BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(guid)}");
            foreach (var kv in BepInEx.Bootstrap.Chainloader.PluginInfos)
                if (kv.Value.Metadata.Name.IndexOf("QoLoLoL", StringComparison.OrdinalIgnoreCase) >= 0 || kv.Key.IndexOf("VikingOS", StringComparison.OrdinalIgnoreCase) >= 0)
                    Result("PASS", $"compat mod loaded: {kv.Value.Metadata.Name} {kv.Value.Metadata.Version}", kv.Key);
            if (up && SpellBar.HeldElsewhere)
            {
                // Another layout mod (VikingOS with the bar moved in F10) holds it: Runic stands down.
                Vector2 keepAt = bar.anchoredPosition;
                float cx = UIFeature.BarOffsetX.Value, cy = UIFeature.BarOffsetY.Value;
                Check(!SpellBar._moveFrame.gameObject.activeSelf && SpellBar._moveHint.gameObject.activeSelf,
                    "bar held by another layout mod: no move frame, the 'placed by' hint", SpellBar._moveHint.text);
                Vector2 h0 = BarCentre();
                Mouse(EventType.MouseDown, h0, 0);
                Mouse(EventType.MouseDrag, h0 + new Vector2(120f, 60f), 0);
                Mouse(EventType.MouseUp, h0 + new Vector2(120f, 60f), 0);
                yield return Sec(0.3f);
                Check(!SpellBar._dragging && Vector2.Distance(bar.anchoredPosition, keepAt) < 0.5f
                      && UIFeature.BarOffsetX.Value == cx && UIFeature.BarOffsetY.Value == cy,
                    "held bar: Runic's drag stands down, config untouched", $"at {bar.anchoredPosition} (was {keepAt}); config {UIFeature.BarOffsetX.Value},{UIFeature.BarOffsetY.Value}");
                yield return Shot("K-bar-held", null, keepHud: true);
                heldRun = true;   // the move-mode and drag checks below are for a bar Runic places
            }
            else if (up)
            {
                // Simulated holder: any mod that rewrites the bar's position is detected the next frame.
                Vector2 placed = bar.anchoredPosition;
                bar.anchoredPosition = placed + new Vector2(50f, 0f);
                yield return Sec(0.2f);
                bool held = SpellBar.HeldElsewhere;
                Mouse(EventType.MouseDown, BarCentre(), 0);
                bool started = SpellBar._dragging;
                Mouse(EventType.MouseUp, BarCentre(), 0);
                bar.anchoredPosition = placed;
                yield return Sec(0.2f);
                Check(held && !started && !SpellBar.HeldElsewhere, "a bar moved by another mod is detected, and released when it lets go",
                    $"held {held}, drag started {started}, held after release {SpellBar.HeldElsewhere}");
            }
            if (heldRun) Result("SKIP", "spell bar move mode and drag", "NOT ASSESSED in this run: another layout mod holds the bar (checked above)");
            else Check(up && SpellBar._moveFrame != null && SpellBar._moveFrame.gameObject.activeSelf, "spell bar in move mode (inventory open)",
                $"bar active {up}, frame {(SpellBar._moveFrame != null && SpellBar._moveFrame.gameObject.activeSelf)}");
            if (up && !heldRun)
            {
                // drawn above every window over it (QoLoLoL's equipment panel sits on its default place)
                yield return Sec(0.7f);
                Canvas bc = SpellBar._barCanvas;
                int over = int.MinValue;
                string overName = "none";
                if (SpellBar.BarRect(out Rect bme))
                    foreach (Canvas c in UnityEngine.Object.FindObjectsByType<Canvas>(UnityEngine.FindObjectsSortMode.None))
                    {
                        if (c == bc || !c.enabled || c.renderMode == RenderMode.WorldSpace || c.transform.IsChildOf(bar)) continue;
                        foreach (UnityEngine.UI.Graphic g in c.GetComponentsInChildren<UnityEngine.UI.Graphic>(false))
                            if (g.canvas == c && InscribePanel.Visible(g) && InscribePanel.ScreenRect(g.rectTransform).Overlaps(bme))
                            {
                                if (c.sortingOrder > over) { over = c.sortingOrder; overName = UiPath(c.transform); }
                                break;
                            }
                    }
                Check(bc != null && bc.overrideSorting && bc.sortingOrder > over && SpellBar._barRaycaster.enabled,
                    "move mode: the bar draws above every window over it, and takes its own clicks",
                    $"bar canvas override {bc?.overrideSorting}, order {bc?.sortingOrder}; highest overlapping canvas {overName} order {(over == int.MinValue ? "none" : over.ToString())}; raycaster {SpellBar._barRaycaster?.enabled}");
                yield return Shot("K-bar-move-mode", null, keepHud: true);
                Vector2 c0 = BarCentre();
                Mouse(EventType.MouseDown, c0, 0);
                Mouse(EventType.MouseDrag, c0 + new Vector2(80f, 40f), 0);
                Mouse(EventType.MouseDrag, c0 + new Vector2(160f, 120f), 0);
                Mouse(EventType.MouseUp, c0 + new Vector2(160f, 120f), 0);
                yield return null;
                Vector2 c1 = BarCentre();
                Vector2 moved = c1 - c0;
                Vector2 at = bar.anchoredPosition;
                Check(Vector2.Distance(moved, new Vector2(160f, 120f)) < 3f, "drag moves the bar with the mouse",
                    $"moved {moved.x:0.0},{moved.y:0.0} px for a 160,120 drag");
                Check(Mathf.Approximately(UIFeature.BarOffsetX.Value, Mathf.Round(at.x)) && Mathf.Approximately(UIFeature.BarOffsetY.Value, Mathf.Round(at.y))
                      && UIFeature.BarOffsetY.Value > SpellBar.DefaultOffsetY, "mouse-up saves the place to config",
                    $"config {UIFeature.BarOffsetX.Value},{UIFeature.BarOffsetY.Value}; anchoredPosition {at.x:0.0},{at.y:0.0}");
                yield return Shot("K-bar-moved", null, keepHud: true);

                // dragged far off screen: kept on it
                Vector2 c2 = BarCentre();
                Mouse(EventType.MouseDown, c2, 0);
                Mouse(EventType.MouseDrag, c2 + new Vector2(5000f, 5000f), 0);
                Mouse(EventType.MouseUp, c2 + new Vector2(5000f, 5000f), 0);
                yield return null;
                Rect sr = BarScreenRect();
                Check(sr.xMin >= -0.5f && sr.yMin >= -0.5f && sr.xMax <= Screen.width + 0.5f && sr.yMax <= Screen.height + 0.5f,
                    "a drag off the screen keeps the bar on it", $"bar on screen x {sr.xMin:0}-{sr.xMax:0} y {sr.yMin:0}-{sr.yMax:0} of {Screen.width}x{Screen.height}");

                // right-click: back to the default
                Mouse(EventType.MouseDown, BarCentre(), 1);
                yield return null;
                Check(UIFeature.BarOffsetX.Value == 0f && UIFeature.BarOffsetY.Value == SpellBar.DefaultOffsetY
                      && Vector2.Distance(bar.anchoredPosition, new Vector2(0f, SpellBar.DefaultOffsetY)) < 0.5f,
                    "right-click resets the bar", $"config {UIFeature.BarOffsetX.Value},{UIFeature.BarOffsetY.Value}; anchoredPosition {bar.anchoredPosition}");

                // carrying an inventory item: no drag (vanilla drops a carried item on a click outside the grid)
                var carried = new GameObject("RunicAutoTest carried item");
                GameObject keep = InventoryGui.instance.m_dragGo;
                InventoryGui.instance.m_dragGo = carried;
                Vector2 c3 = BarCentre();
                Mouse(EventType.MouseDown, c3, 0);
                bool started = SpellBar._dragging;
                Mouse(EventType.MouseDrag, c3 + new Vector2(100f, 0f), 0);
                Mouse(EventType.MouseUp, c3 + new Vector2(100f, 0f), 0);
                InventoryGui.instance.m_dragGo = keep;
                UnityEngine.Object.Destroy(carried);
                yield return null;
                Check(!started && Vector2.Distance(BarCentre(), c3) < 0.5f, "no bar drag while an item is carried", $"drag started {started}");
            }

            // ---- inventory closed: the bar stays, the move frame goes
            InventoryGui.instance.Hide();
            yield return Sec(0.6f);
            bool frameOff = SpellBar._moveFrame != null && !SpellBar._moveFrame.gameObject.activeSelf;
            Check(SpellBar._barCanvas != null && !SpellBar._barCanvas.overrideSorting && !SpellBar._barRaycaster.enabled,
                "inventory closed: the bar is back in the HUD's own order, no raycaster", $"override {SpellBar._barCanvas?.overrideSorting}");
            Check(bar != null && bar.gameObject.activeInHierarchy && frameOff, "inventory closed: bar shown, move frame hidden",
                $"bar active {(bar != null && bar.gameObject.activeInHierarchy)}, frame hidden {frameOff}");
            yield return Shot("K-bar-play", null, keepHud: true);

            cs.m_useDistance = useDistance;
            p.m_noPlacementCost = noCost;
            GuiScaler.LoadGuiScale();
        }

        /// <summary>Every visible UI graphic outside the HUD (and not a tooltip) that a panel rect covers, by path:
        /// counted from the raw graphics, not from InscribePanel's merged obstacle list.</summary>
        static List<string> CoveredBy(Rect panel)
        {
            var hits = new List<string>();
            Transform hud = Hud.instance != null ? Hud.instance.transform : null;
            float area = (float)Screen.width * Screen.height;
            foreach (Canvas canvas in UnityEngine.Object.FindObjectsByType<Canvas>(UnityEngine.FindObjectsSortMode.None))
            {
                if (!canvas.isRootCanvas || !canvas.enabled || canvas.renderMode == RenderMode.WorldSpace) continue;
                foreach (UnityEngine.UI.Graphic g in canvas.GetComponentsInChildren<UnityEngine.UI.Graphic>(false))
                {
                    if (!InscribePanel.Visible(g) || (hud != null && g.transform.IsChildOf(hud))) continue;
                    string path = UiPath(g.transform);
                    if (path.IndexOf("tooltip", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    Rect gr = InscribePanel.ScreenRect(g.rectTransform);
                    if (gr.width < 4f || gr.height < 4f || gr.width * gr.height > area * 0.5f) continue;
                    if (gr.Overlaps(panel)) hits.Add($"{path} [{gr.xMin:0},{gr.yMin:0} {gr.width:0}x{gr.height:0}]");
                }
            }
            return hits;
        }

        static string UiPath(Transform t)
        {
            var parts = new List<string>();
            for (int i = 0; t != null && i < 6; i++, t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        /// <summary>The spell bar is either clear of the drawn panel or hidden under it, never half-covered.</summary>
        static void BarVsPanel(string size)
        {
            RectTransform bar = SpellBar._bar;
            if (bar == null) { Result("SKIP", $"spell bar vs Inscribe at {size}", "NOT ASSESSED: no bar"); return; }
            bool active = bar.gameObject.activeInHierarchy;
            bool overlaps = InscribePanel.Drawn && SpellBar.BarRect(out Rect br) && InscribePanel.DrawnRect.Overlaps(br);
            Check(overlaps ? !active && SpellBar.UnderPanel : active, $"spell bar clear of the Inscribe panel or hidden under it at {size}",
                $"overlaps {overlaps}, bar shown {active}, UnderPanel {SpellBar.UnderPanel}");
        }

        /// <summary>Diagnostic, VikingOS runs only: every change of the bar's position and of VikingOS's own entry for it
        /// (baseline, offset; read by reflection, test only) for a few seconds.</summary>
        static IEnumerator TraceBar(float seconds)
        {
            Type eng = AccessTools.TypeByName("BarrkUI.Layout.LayoutEngine");
            var byId = eng != null ? AccessTools.Field(eng, "_byId") : null;
            string last = null;
            float end = Time.realtimeSinceStartup + seconds;
            int frame = 0;
            while (Time.realtimeSinceStartup < end)
            {
                frame++;
                RectTransform bar = SpellBar._bar;
                string vk = "no entry";
                if (byId?.GetValue(null) is System.Collections.IDictionary d && d.Contains("hudroot/Runic Spell Bar"))
                {
                    object e = d["hudroot/Runic Spell Bar"];
                    object bl = AccessTools.Field(e.GetType(), "Baseline").GetValue(e);
                    object off = AccessTools.Field(e.GetType(), "Offset").GetValue(e);
                    vk = $"baseline {(bl == null ? "none" : AccessTools.Field(bl.GetType(), "AnchoredPosition").GetValue(bl).ToString())}, offset {off}";
                }
                RectTransform hp = Hud.instance != null ? Hud.instance.transform.Find("hudroot/healthpanel") as RectTransform : null;
                string now = $"healthpanel {(hp != null ? hp.anchoredPosition.ToString() : "none")}; bar {(bar != null ? bar.anchoredPosition.ToString() : "none")} active {bar?.gameObject.activeInHierarchy}; inv {InventoryGui.IsVisible()} held {SpellBar.HeldElsewhere} onTop {SpellBar._onTop} under {SpellBar.UnderPanel}; VikingOS {vk}";
                if (now != last) { Log($"K trace f{frame}: {now}"); last = now; }
                yield return null;
            }
        }

        /// <summary>The vanilla crafting panel in IMGUI coordinates (y down), as InscribePanel reads it.</summary>
        static Rect CraftingRectImgui()
        {
            RectTransform crafting = InventoryGui.instance != null ? InventoryGui.instance.m_crafting : null;
            if (crafting == null) return new Rect();
            var corners = new Vector3[4];
            crafting.GetWorldCorners(corners);
            Camera cam = CanvasCam(crafting);
            Vector2 bl = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 tr = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            return Rect.MinMaxRect(bl.x, Screen.height - tr.y, tr.x, Screen.height - bl.y);
        }

        static Camera CanvasCam(RectTransform rt)
        {
            Canvas canvas = rt.GetComponentInParent<Canvas>();
            return canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        }

        /// <summary>The bar's rect in screen pixels (y up).</summary>
        static Rect BarScreenRect()
        {
            RectTransform bar = SpellBar._bar;
            var corners = new Vector3[4];
            bar.GetWorldCorners(corners);
            Camera cam = CanvasCam(bar);
            Vector2 bl = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 tr = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            return Rect.MinMaxRect(bl.x, bl.y, tr.x, tr.y);
        }

        static Vector2 BarCentre() => BarScreenRect().center;

        /// <summary>One IMGUI mouse event at a screen point (y up), handed to the bar's real OnGUI handler.</summary>
        static void Mouse(EventType type, Vector2 screen, int button)
        {
            Event keep = Event.current;
            var e = new Event { type = type, mousePosition = new Vector2(screen.x, Screen.height - screen.y), button = button };
            try
            {
                Event.current = e;
                SpellBar.OnGUI();
            }
            finally { Event.current = keep; }
        }
    }
}
