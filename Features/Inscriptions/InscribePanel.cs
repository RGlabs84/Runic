using System.Collections.Generic;
using SharedUI;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Inscriptions
{
    /// <summary>
    /// The Inscribe panel: open while the local player is using the Runic station (the vanilla crafting UI
    /// is up, so the cursor is free and vanilla already blocks attack/move input). Drawn with the shared
    /// gilt-frame theme (FrameStyle.Runic) beside the crafting panel. Pick an item (weapons, shields, bows and, 0.2.0,
    /// helmet / chest / legs), pick a learned rune the item can take (armor: defensive runes only), see the cost as
    /// met / not met per line, then confirm, because an inscription is permanent.
    /// Open/close and the candidate lists are decided in Update (Tick); OnGUI only draws (DESIGN.md §9.22).
    /// Confirming sends an inscribe request to the server (DESIGN.md §7b); the items are spent only on its approval,
    /// and the panel waits (buttons disabled) until the verdict arrives.
    /// </summary>
    internal static class InscribePanel
    {
        private static bool _open;
        private static CraftingStation _station;
        private static int _stationLevel;
        private static readonly List<ItemDrop.ItemData> Items = new List<ItemDrop.ItemData>();
        private static readonly List<RuneDef> Runes = new List<RuneDef>();
        private static ItemDrop.ItemData _item;
        private static RuneDef _rune;
        /// <summary>The cost lines of the picked item + rune, evaluated in Tick (HaveRequirementItems may walk nearby chests
        /// when a chest mod is present: not something to repeat on every IMGUI event).</summary>
        private static List<InscriptionCost.Line> _lines;
        private static RuneDef _linesRune;
        private static bool _confirming;
        private static Vector2 _itemScroll, _runeScroll;
        private static Rect _rect;
        /// <summary>0.1.1: on a screen with no room beside the crafting panel the panel starts folded to a tab (so it
        /// never hides the recipe description unasked); the tab opens it on top, its Hide button folds it back.</summary>
        private static bool _unfolded;
        private static readonly Color OpaqueBack = new Color(0.09f, 0.07f, 0.05f, 1f);
        // The placement is searched at most twice a second and kept while its spot stays free (no jumping panel).
        private static Rect _placed;
        private static bool _placedFits;
        private static float _nextPlace;
        private static int _placedW, _placedH;
        /// <summary>The full panel as drawn this frame (false while folded or closed): the spell bar hides under it.</summary>
        internal static bool Drawn { get; private set; }
        internal static Rect DrawnRect { get; private set; }
        internal const string MailKey = "InscribePanel";   // read by the UI feature's spell bar (Core RunicUiLayout)

        private static void SetDrawn(bool drawn, Rect r = default)
        {
            Drawn = drawn;
            if (drawn) DrawnRect = r;
            RunicUiLayout.Publish(MailKey, drawn, r);
        }
        // Panel-local row styles (MASTER pattern 33 / TerroritySmellatory UI/TerritoryPanel.cs EnsureStyles), rebuilt
        // whenever the shared theme rebuilds (keyed on the GiltFrameTheme.Button instance). The shared theme is untouched.
        private static GUIStyle _themeButton;
        private static GUIStyle _cell, _cellOn, _act, _actMain, _hint, _detail;
        private static float _rowH, _actionH, _markSize = 16f;
        private static Texture2D _tick, _cross;

        /// <summary>A 24x24 white check mark / cross, drawn once (tinted by GUI.color where used).</summary>
        private static Texture2D TickMark() => _tick != null ? _tick : _tick = Mark(true);
        private static Texture2D CrossMark() => _cross != null ? _cross : _cross = Mark(false);

        private static Texture2D Mark(bool tick)
        {
            const int n = 24;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                name = tick ? "Runic_Tick" : "Runic_Cross", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var px = new Color[n * n];
            for (int i = 0; i < px.Length; i++) px[i] = new Color(1f, 1f, 1f, 0f);
            void Line(Vector2 a, Vector2 b)
            {
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        Vector2 p = new Vector2(x + 0.5f, y + 0.5f), ab = b - a;
                        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                        float d = Vector2.Distance(p, a + ab * t);
                        float alpha = Mathf.Clamp01(2.4f - d);   // ~2 px wide, soft edge
                        if (alpha > px[y * n + x].a) px[y * n + x] = new Color(1f, 1f, 1f, alpha);
                    }
            }
            if (tick)
            {
                Line(new Vector2(4f, 12f), new Vector2(9f, 6f));
                Line(new Vector2(9f, 6f), new Vector2(20f, 18f));
            }
            else
            {
                Line(new Vector2(5f, 5f), new Vector2(19f, 19f));
                Line(new Vector2(5f, 19f), new Vector2(19f, 5f));
            }
            tex.SetPixels(px);
            tex.Apply(false);
            return tex;
        }

        /// <summary>A click that changes which controls exist (selection, confirm view) runs only after the layout has
        /// closed (TerroritySmellatory.md §9 "Layout discipline"): changed mid-event, IMGUI's layout and input passes
        /// disagree and GUILayout throws, which closes the panel.</summary>
        private static System.Action _pending;
        private static float _nextRefresh;

        internal static void Close()
        {
            _open = false;
            _station = null;
            _item = null;
            _rune = null;
            _lines = null;
            _linesRune = null;
            _confirming = false;
            _pending = null;
            _unfolded = false;
            _nextPlace = 0f;
            SetDrawn(false);
        }

        internal static void Tick()
        {
            Player player = Player.m_localPlayer;
            CraftingStation station = InventoryGui.IsVisible() ? InscriptionCost.CurrentRunicStation(player) : null;
            if (station == null)
            {
                if (_open) Close();
                return;
            }
            if (!_open || station != _station)
            {
                Close();
                _open = true;
                _station = station;
                _nextRefresh = 0f;
            }

            // The lists are cheap but there is no need to rebuild them every frame.
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;

            _stationLevel = InscriptionCost.StationLevel(station);
            Items.Clear();
            Items.AddRange(InscriptionCost.Candidates(player));
            Runes.Clear();
            foreach (string id in PlayerRunes.GetLearned(player))
            {
                RuneDef r = RuneCatalog.Get(id);
                // A Wastes spell is hidden without The Wastes; with an item picked, only runes it can take (armor: defensive).
                if (r == null || !RuneCatalog.Available(r)) continue;
                if (_item != null && !ItemRunes.CanInscribeWith(_item, r)) continue;
                Runes.Add(r);
            }
            Runes.Sort((a, b) => a.Tier != b.Tier ? a.Tier.CompareTo(b.Tier)
                : a.Aett != b.Aett ? a.Aett.CompareTo(b.Aett) : string.CompareOrdinal(a.Id, b.Id));

            if (_item != null && !Items.Contains(_item)) { _item = null; _confirming = false; }
            if (_rune != null && !Runes.Contains(_rune)) { _rune = null; _confirming = false; }

            _lines = _rune != null && _item != null ? InscriptionCost.Cost(player, _rune) : null;
            _linesRune = _lines != null ? _rune : null;
        }

        internal static void OnGUI()
        {
            if (!_open) return;
            Player player = Player.m_localPlayer;
            if (player == null) return;

            ThemeOptions theme = ThemeOptions.Default;
            theme.Frame = FrameStyle.Runic;
            GiltFrameTheme.EnsureBuilt(theme);
            EnsureStyles();

            if (Time.unscaledTime >= _nextPlace || Screen.width != _placedW || Screen.height != _placedH)
            {
                _nextPlace = Time.unscaledTime + 0.5f;
                _placedW = Screen.width;
                _placedH = Screen.height;
                _placed = Place(out _placedFits);
            }
            _rect = _placed;
            bool fits = _placedFits;
            if (!fits && !_unfolded)
            {
                SetDrawn(false);
                DrawTab();
                RunPending();
                return;
            }
            SetDrawn(true, _rect);
            // Over the crafting panel by the player's choice: opaque (the recipe text must not show through the theme's
            // translucent fill), with a Hide button that folds it back to the tab.
            if (!fits) GiltFrameTheme.DrawFill(_rect, OpaqueBack);
            GiltFrameTheme.DrawWindow(_rect, L("$runic_inscr_title"));
            if (!fits)
            {
                float bw = GiltFrameTheme.S(70f), bh = _actionH;
                Rect hide = new Rect(_rect.xMax - bw - GiltFrameTheme.S(52f), _rect.y + GiltFrameTheme.S(26f), bw, bh);
                if (GUI.Button(hide, L("$runic_inscr_hide"), _act)) _pending = () => _unfolded = false;
            }
            Rect body = GiltFrameTheme.Body(_rect);

            GUILayout.BeginArea(body);
            GUILayout.Label($"<color={GiltFrameTheme.HexMuted}>{L("$runic_station")} · {L("$runic_inscr_station_now")} {_stationLevel}</color>", _hint);
            GUILayout.Space(GiltFrameTheme.S(4f));

            if (_confirming && _item != null && _rune != null) DrawConfirm(player);
            else DrawPickers(player);

            GUILayout.EndArea();
            GUI.Label(GiltFrameTheme.FooterLine(_rect), L("$runic_inscr_footer"), GiltFrameTheme.Footer);
            RunPending();
        }

        private static void RunPending()
        {
            if (_pending == null) return;
            System.Action action = _pending;
            _pending = null;
            action();
        }

        /// <summary>The folded panel: one button at the screen's right edge, just above the crafting panel's top edge (so it
        /// covers no recipe title), or level with it when there is no room above.</summary>
        internal static Rect TabRect() => _tab;

        private static Rect _tab;

        /// <summary>The tab's place, searched with the panel's: above the crafting panel's top-right corner if free, else
        /// left of its top edge, else the free spot nearest that corner; above the corner regardless if none is free.</summary>
        private static Rect PlaceTab(Rect craft, List<Rect> obstacles)
        {
            float w = GiltFrameTheme.S(150f), h = _actionH + GiltFrameTheme.S(6f);
            var corner = new Vector2(craft.xMax, craft.yMin);
            var tries = new List<Rect>
            {
                new Rect(Mathf.Min(craft.xMax, Screen.width - 10f) - w, craft.yMin - h - 6f, w, h),
                new Rect(craft.xMin - w - 8f, craft.yMin, w, h),
            };
            foreach (Rect r in tries) if (OnScreen(r) && Free(r, obstacles, false, default)) return r;
            Rect best = default;
            float bestD = float.MaxValue;
            for (float y = 10f; y + h <= Screen.height - 10f; y += 12f)
                for (float x = 10f; x + w <= Screen.width - 10f; x += 12f)
                {
                    var r = new Rect(x, y, w, h);
                    float d = (r.center - corner).sqrMagnitude;
                    if (d < bestD && Free(r, obstacles, false, default)) { best = r; bestD = d; }
                }
            if (bestD < float.MaxValue) return best;
            Rect fallback = tries[0];
            if (fallback.y < 6f) fallback.y = craft.yMin;
            return fallback;
        }

        private static void DrawTab()
        {
            Rect tab = TabRect();
            if (GUI.Button(tab, L("$runic_inscr_title") + "  \u00AB", _actMain)) _pending = () => _unfolded = true;
        }

        // ---- pick ---------------------------------------------------------------------------------------

        private static void DrawPickers(Player player)
        {
            float listHeight = Mathf.Max(GiltFrameTheme.S(90f), (_rect.height - GiltFrameTheme.S(330f)) * 0.5f);

            GUILayout.Label(L("$runic_inscr_item"), GiltFrameTheme.Header);
            if (Items.Count == 0)
                GUILayout.Label(L("$runic_inscr_no_items"), _hint);
            else
            {
                _itemScroll = GUILayout.BeginScrollView(_itemScroll, GUILayout.Height(listHeight));
                foreach (ItemDrop.ItemData item in Items)
                {
                    string label = $"{L(item.m_shared.m_name)}  <color={GiltFrameTheme.HexMuted}>★{item.m_quality}" +
                                   (ItemRunes.IsArmor(item) ? $" · {L("$runic_inscr_armor_tag")}" : "") +
                                   (item.m_equipped ? $" · {L("$runic_inscr_equipped")}" : "") + "</color>";
                    if (GUILayout.Button(label, item == _item ? _cellOn : _cell))
                    {
                        ItemDrop.ItemData pick = item;
                        _pending = () => { _item = pick; _lines = null; _nextRefresh = 0f; };
                    }
                }
                GUILayout.EndScrollView();
            }

            GUILayout.Space(GiltFrameTheme.S(6f));
            GUILayout.Label(L("$runic_inscr_rune"), GiltFrameTheme.Header);
            if (Runes.Count == 0)
                GUILayout.Label(L(_item != null ? "$runic_inscr_no_runes_item" : "$runic_inscr_no_runes"), _hint);
            else
            {
                _runeScroll = GUILayout.BeginScrollView(_runeScroll, GUILayout.Height(listHeight));
                foreach (RuneDef r in Runes)
                {
                    string hex = "#" + ColorUtility.ToHtmlStringRGB(InscriptionsFeature.AettColor(r.Aett));
                    bool levelOk = _stationLevel >= r.Tier;
                    string state = levelOk
                        ? $"<color={GiltFrameTheme.HexMuted}>T{r.Tier}</color>"
                        : $"<color={GiltFrameTheme.HexLocked}>T{r.Tier} · {L("$runic_inscr_station_level")} {r.Tier}</color>";
                    // A bind-rune shows its two parents ("Thurisaz+Fehu"), then its spell's name.
                    string label = $"<color={hex}>{r.Label}</color>  {L(r.NameToken)}  {state}";
                    if (GUILayout.Button(label, r == _rune ? _cellOn : _cell))
                    {
                        RuneDef pick = r;
                        _pending = () => { _rune = pick; _lines = null; _nextRefresh = 0f; };
                    }
                }
                GUILayout.EndScrollView();
            }

            GUILayout.Space(GiltFrameTheme.S(6f));
            DrawSummary(player, out bool ready);

            if (InscriptionCost.Pending) GUILayout.Label(L("$runic_inscr_waiting"), _hint);
            GUI.enabled = ready && !InscriptionCost.Pending;
            if (GUILayout.Button(L("$runic_inscr_button"), _actMain))
                _pending = () => _confirming = true;
            GUI.enabled = true;
        }

        /// <summary>The selected rune's burst, the cost lines with have/need, and whether all checks pass.</summary>
        private static void DrawSummary(Player player, out bool ready)
        {
            ready = false;
            if (_item == null) { GUILayout.Label(L("$runic_inscr_pick_item"), _hint); return; }
            if (_rune == null) { GUILayout.Label(L("$runic_inscr_pick_rune"), _hint); return; }

            GUILayout.Label($"{L(ItemRunes.IsArmor(_item) ? "$runic_inscr_burst_armor" : "$runic_inscr_burst")}: {L(_rune.BurstTextToken)}", _detail);
            if (ItemRunes.IsArmor(_item))
                GUILayout.Label($"<color={GiltFrameTheme.HexMuted}>{InscriptionsFeature.ArmorHitsToBurst.Value} {L("$runic_inscr_charge_taken")}</color>", _detail);
            GUILayout.Label(L("$runic_inscr_cost"), GiltFrameTheme.Header);
            bool affordable = true;
            if (_lines == null || _linesRune != _rune)
            {
                GUILayout.Label(L("$runic_inscr_cost_checking"), _hint);   // for the one frame before Tick has asked
                affordable = false;
            }
            else
                foreach (InscriptionCost.Line line in _lines)
                {
                    if (line.Need <= 0) continue;
                    // Met / not met only: with a chest mod the true total is not readable the same way for every mod (DESIGN §3d).
                    // The mark is a drawn texture (a tick / a cross), not a font glyph: the theme font may carry neither, and an
                    // unmet cost must never fail to show (GiltFrameTheme's own note on its heart mark).
                    string colour = line.Met ? GiltFrameTheme.HexOpen : GiltFrameTheme.HexLocked;
                    GUILayout.BeginHorizontal();
                    Color prev = GUI.color;
                    GUI.color = line.Met ? new Color(0.53f, 0.82f, 0.47f) : new Color(0.88f, 0.45f, 0.42f);
                    GUILayout.Label(line.Met ? TickMark() : CrossMark(), GUILayout.Width(_markSize), GUILayout.Height(_markSize));
                    GUI.color = prev;
                    GUILayout.Label($"{line.Need} \u00D7 <color={colour}>{line.Label}</color>", _detail);
                    GUILayout.EndHorizontal();
                    if (!line.Met) affordable = false;
                }
            bool levelOk = _stationLevel >= _rune.Tier;
            if (!levelOk)
                GUILayout.Label($"<color={GiltFrameTheme.HexLocked}>{L("$runic_inscr_station_level")} {_rune.Tier}</color>", _detail);
            ready = affordable && levelOk;
        }

        // ---- confirm ------------------------------------------------------------------------------------

        private static void DrawConfirm(Player player)
        {
            string hex = "#" + ColorUtility.ToHtmlStringRGB(InscriptionsFeature.AettColor(_rune.Aett));
            GUILayout.Label($"{L(_item.m_shared.m_name)}  ★{_item.m_quality}", GiltFrameTheme.Header);
            GUILayout.Label($"<color={hex}>{_rune.Label}</color> · {L(_rune.NameToken)} · {InscriptionsFeature.AettName(_rune.Aett)} T{_rune.Tier}", _detail);
            GUILayout.Space(GiltFrameTheme.S(8f));
            GUILayout.Label($"<color={GiltFrameTheme.HexLocked}>{L("$runic_inscr_warning")}</color>", _detail);
            GUILayout.Space(GiltFrameTheme.S(8f));
            DrawSummary(player, out bool ready);
            GUILayout.FlexibleSpace();

            bool waiting = InscriptionCost.Pending;
            if (waiting) GUILayout.Label(L("$runic_inscr_waiting"), _hint);

            // One row: both buttons share one fixed height, no margins, an explicit gap between them.
            GUILayout.BeginHorizontal();
            GUI.enabled = ready && !waiting;
            if (GUILayout.Button(L("$runic_inscr_confirm"), _actMain))
                _pending = () => Confirm(player);
            GUILayout.Space(Gap);
            GUI.enabled = !waiting;
            if (GUILayout.Button(L("$runic_inscr_cancel"), _act, GUILayout.Width(GiltFrameTheme.S(110f))))
                _pending = () => _confirming = false;
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        /// <summary>Sends the inscribe request. Nothing is spent here; the reply spends and writes on approval.</summary>
        private static void Confirm(Player player)
        {
            ItemDrop.ItemData item = _item;
            RuneDef rune = _rune;
            bool sent = InscriptionCost.RequestInscribe(player, item, rune, (ok, msg) =>
            {
                Player now = Player.m_localPlayer;
                if (now != null) now.Message(MessageHud.MessageType.Center, L(msg));
                if (ok && _item == item) _item = null;
                if (ok && _rune == rune) _rune = null;
                _confirming = false;
                _nextRefresh = 0f;
            }, out string message);
            if (!sent)
            {
                player.Message(MessageHud.MessageType.Center, L(message));
                _confirming = false;
                _nextRefresh = 0f;
            }
        }

        // ---- layout -------------------------------------------------------------------------------------

        /// <summary>
        /// Where the panel goes without covering any other window (0.1.1). The obstacles are every visible UI graphic on
        /// screen except the HUD: the vanilla inventory and crafting panels wherever they are, and whatever other mods add
        /// or move (QoLoLoL's equipment panel and carved theme, VikingOS's share box and moved windows). Tried in order:
        /// right of the crafting panel; left of it at the same top edge (vanilla's middle gap); anywhere else free; each
        /// at full size first, then narrower (to <see cref="MinWidth"/>) and shorter (to <see cref="MinHeight"/>). The spell
        /// bar is avoided on a first pass and allowed on a second (it hides under the panel). <paramref name="fits"/> is
        /// false when nothing is free: the rect is then the right edge of the screen, for the tab or the unfolded panel.
        /// The current place is kept while it stays free.
        /// </summary>
        internal static Rect Place(out bool fits)
        {
            fits = true;
            float w = Mathf.Min(GiltFrameTheme.S(440f), Screen.width - 20f);
            float h = Mathf.Min(GiltFrameTheme.S(640f), Screen.height - 40f);
            InventoryGui gui = InventoryGui.instance;
            RectTransform crafting = gui != null ? gui.m_crafting : null;
            if (crafting == null || !crafting.gameObject.activeInHierarchy)
                return new Rect(Screen.width - w - 20f, (Screen.height - h) * 0.5f, w, h);

            Rect craft = ScreenRect(crafting);
            List<Rect> obstacles = Obstacles();
            // The HUD spell bar (UI feature) publishes its rect while it is up or only hidden under this panel.
            bool haveBar = RunicUiLayout.TryRead("SpellBar", out Rect bar);
            float minW = Mathf.Min(GiltFrameTheme.S(MinWidth), w), minH = Mathf.Min(GiltFrameTheme.S(MinHeight), h);

            for (int pass = 0; pass < 2; pass++)
            {
                bool avoidBar = pass == 0 && haveBar;
                if (_placedFits && _placed.width > 0f && OnScreen(_placed) && Free(_placed, obstacles, avoidBar, bar)) return _placed;

                for (float ch = h; ch >= minH - 0.5f; ch -= 40f)
                {
                    float top = Mathf.Clamp(craft.yMin, 10f, Mathf.Max(10f, Screen.height - ch - 10f));
                    for (float cw = w; cw >= minW - 0.5f; cw -= 20f)
                    {
                        var r = new Rect(craft.xMax + 12f, top, cw, ch);   // right of the crafting panel
                        if (OnScreen(r) && Free(r, obstacles, avoidBar, bar)) return r;
                    }
                    for (float cw = w; cw >= minW - 0.5f; cw -= 20f)
                        for (float x = craft.xMin - 12f - cw; x >= 10f; x -= 10f)   // left of it, nearest first
                        {
                            var r = new Rect(x, top, cw, ch);
                            if (Free(r, obstacles, avoidBar, bar)) return r;
                        }
                }
                for (float ch = h; ch >= minH - 0.5f; ch -= 60f)
                    for (float cw = w; cw >= minW - 0.5f; cw -= 40f)
                        for (float y = 10f; y + ch <= Screen.height - 10f; y += 24f)
                            for (float x = Screen.width - 10f - cw; x >= 10f; x -= 24f)   // anywhere, from the right
                            {
                                var r = new Rect(x, y, cw, ch);
                                if (Free(r, obstacles, avoidBar, bar)) return r;
                            }
            }
            fits = false;
            _tab = PlaceTab(craft, obstacles);
            return new Rect(Screen.width - w - 10f, Mathf.Clamp(craft.yMin, 10f, Mathf.Max(10f, Screen.height - h - 10f)), w, h);
        }

        private static bool OnScreen(Rect r) => r.xMin >= 9.5f && r.yMin >= 9.5f && r.xMax <= Screen.width - 9.5f && r.yMax <= Screen.height - 9.5f;

        private static bool Free(Rect r, List<Rect> obstacles, bool avoidBar, Rect bar)
        {
            if (avoidBar && r.Overlaps(bar)) return false;
            Rect grown = new Rect(r.x - 6f, r.y - 6f, r.width + 12f, r.height + 12f);   // a small margin round the panel
            foreach (Rect o in obstacles) if (grown.Overlaps(o)) return false;
            return true;
        }

        /// <summary>The screen rects of every visible UI graphic outside the HUD, each one not already inside a bigger
        /// one (a window's background holds its slots and text, so a few dozen rects stand for thousands of graphics).
        /// Skipped: invisible or fully transparent graphics, full-screen backdrops, world-space canvases, tooltips.</summary>
        internal static List<Rect> Obstacles()
        {
            var raw = new List<Rect>();
            Transform hud = Hud.instance != null ? Hud.instance.transform : null;
            float screenArea = (float)Screen.width * Screen.height;
            foreach (Canvas canvas in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {
                if (!canvas.isRootCanvas || !canvas.enabled || canvas.renderMode == RenderMode.WorldSpace) continue;
                foreach (UnityEngine.UI.Graphic g in canvas.GetComponentsInChildren<UnityEngine.UI.Graphic>(false))
                {
                    if (!Visible(g)) continue;
                    if (hud != null && g.transform.IsChildOf(hud)) continue;
                    if (InTooltip(g.transform)) continue;
                    Rect gr = ScreenRect(g.rectTransform);
                    if (gr.width < 4f || gr.height < 4f || gr.width * gr.height > screenArea * 0.5f) continue;
                    if (gr.xMax < 0f || gr.yMax < 0f || gr.xMin > Screen.width || gr.yMin > Screen.height) continue;   // parked off screen
                    raw.Add(gr);
                }
            }
            raw.Sort((a, b) => (b.width * b.height).CompareTo(a.width * a.height));
            var kept = new List<Rect>();
            foreach (Rect r in raw)
            {
                bool inside = false;
                foreach (Rect k in kept)
                    if (k.xMin <= r.xMin + 0.5f && k.yMin <= r.yMin + 0.5f && k.xMax >= r.xMax - 0.5f && k.yMax >= r.yMax - 0.5f) { inside = true; break; }
                if (!inside) kept.Add(r);
            }
            return kept;
        }

        /// <summary>Drawn and not see-through: enabled, opaque enough in its own colour and in its CanvasGroup fade.</summary>
        internal static bool Visible(UnityEngine.UI.Graphic g)
            => g.enabled && g.color.a >= 0.05f && g.canvasRenderer != null && !g.canvasRenderer.cull
               && g.canvasRenderer.GetInheritedAlpha() >= 0.05f;

        private static bool InTooltip(Transform t)
        {
            for (int i = 0; t != null && i < 8; i++, t = t.parent)
                if (t.name.IndexOf("tooltip", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>A canvas rect in IMGUI screen coordinates (y down).</summary>
        internal static Rect ScreenRect(RectTransform rt)
        {
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);   // 0 bottom-left, 2 top-right
            Canvas canvas = rt.GetComponentInParent<Canvas>(true);
            if (canvas != null) canvas = canvas.rootCanvas;
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 bl = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 tr = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            return Rect.MinMaxRect(bl.x, Screen.height - tr.y, tr.x, Screen.height - bl.y);
        }

        /// <summary>The narrowest the panel goes beside the crafting panel: item and rune names still fit on one row.</summary>
        private const float MinWidth = 300f;

        /// <summary>The shortest: both lists keep three rows (listHeight's floor) above the cost and the button.</summary>
        private const float MinHeight = 510f;

        private static float Gap => GiltFrameTheme.S(8f);

        /// <summary>MASTER_IMPLEMENTATIONS pattern 33 (TerroritySmellatory.md §9, UI/TerritoryPanel.cs EnsureStyles):
        /// GiltFrameTheme's Note is centred, Primary is taller than Button, and no style has margins. So: one
        /// fixedHeight per row kind with a small vertical margin and zero horizontal margins; a lit pick is Button with
        /// its own pressed (active) face and bright text, never Primary; hints are left-aligned and wrap.</summary>
        private static void EnsureStyles()
        {
            if (_cell != null && ReferenceEquals(_themeButton, GiltFrameTheme.Button)) return;
            _themeButton = GiltFrameTheme.Button;

            var sample = new GUIContent("Ag");
            _rowH = Mathf.Ceil(Mathf.Max(GiltFrameTheme.Button.CalcHeight(sample, 200f), GiltFrameTheme.Value.CalcHeight(sample, 200f)));
            _actionH = Mathf.Ceil(Mathf.Max(_rowH, GiltFrameTheme.Primary.CalcHeight(sample, 200f)));

            RectOffset bp = GiltFrameTheme.Button.padding;
            _cell = InRow(GiltFrameTheme.Button, _rowH);
            _cell.alignment = TextAnchor.MiddleLeft;
            _cell.richText = true;
            _cell.wordWrap = false;
            _cell.padding = new RectOffset(Mathf.RoundToInt(GiltFrameTheme.S(10f)), bp.right, bp.top, bp.bottom);
            _cellOn = new GUIStyle(_cell);
            _cellOn.normal.background = GiltFrameTheme.Button.active.background;
            _cellOn.hover.background = GiltFrameTheme.Button.active.background;
            _cellOn.normal.textColor = GiltFrameTheme.GoldBright;
            _cellOn.hover.textColor = GiltFrameTheme.GoldBright;

            // The action row: the main action may keep Primary's face, but both share one height.
            _act = InRow(GiltFrameTheme.Button, _actionH);
            _actMain = InRow(GiltFrameTheme.Primary, _actionH);

            _markSize = Mathf.Ceil(_rowH * 0.8f);
            _hint = Wrapped(GiltFrameTheme.Note);
            _hint.richText = true;
            _detail = Wrapped(GiltFrameTheme.Value);
            _detail.richText = true;
        }

        private static GUIStyle InRow(GUIStyle from, float height)
        {
            var s = new GUIStyle(from)
            {
                fixedHeight = height,
                margin = new RectOffset(0, 0, 2, 2)
            };
            if (s.alignment == TextAnchor.UpperLeft || s.alignment == TextAnchor.LowerLeft) s.alignment = TextAnchor.MiddleLeft;
            return s;
        }

        /// <summary>Left-aligned, wrapping text (a hint under the controls it explains, not a centred note).</summary>
        private static GUIStyle Wrapped(GUIStyle from)
        {
            return new GUIStyle(from)
            {
                alignment = TextAnchor.UpperLeft,
                wordWrap = true,
                fixedHeight = 0f,
                margin = new RectOffset(0, 0, 1, 3)
            };
        }

        private static string L(string token) => Localization.instance != null ? Localization.instance.Localize(token) : token;
    }
}
