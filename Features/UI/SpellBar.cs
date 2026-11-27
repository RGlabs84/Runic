using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Wub_Runic.Core;

namespace Wub_Runic.Features.UI
{
    /// <summary>
    /// HUD: the 4 prepared spells with their keys, radial cooldown wipes and timers, plus Runic Charge pips when an
    /// inscribed item is equipped. Local-only display; reads Core state, writes nothing.
    ///
    /// PORTED from BarrkUI (VikingOS) HallOfArms/UI/QuickBar.cs: built once per HUD from a Hud.Awake postfix under the
    /// HUD's own root (hud.m_rootObject = "hudroot") as plain uGUI, TMP font + material copied from hud.m_hoverName (a
    /// bare TextMeshProUGUI has no font in Valheim), refreshed from LateUpdate, key labels read from what is bound
    /// (QuickBar.cs:100; here RunicKeys, which Casting fills). Socket art from NorseArt.cs (see HudArt).
    ///
    /// Living under hudroot gives, for free: the HUD's hide (Valheim parks hudroot at x=10000, never disables it -
    /// libs-Tools/UI-DUMPS/README.md), its teardown on logout, the 1920x1080 canvas units of its GuiScaler, and a place
    /// in VikingOS's F10 layout editor, which discovers every rect under hudroot (BarrkUI Layout/LayoutTarget.cs
    /// LayoutDiscovery.Walk) - no API call, so no dependency. That editor writes baseline+offset to anchoredPosition and
    /// localScale each LateUpdate once the player moves the bar, so this class writes position and scale ONLY at build
    /// and when its own config changes, never per frame, and never saves a position anywhere.
    ///
    /// DEFAULT PLACE (UI dump, canvas units from the bottom-centre): stamina/eitr/adrenaline sit at y 130-162,
    /// action_progress 216-236, MountPanel 60-92 (x -116..84), BuildHud's SelectedInfo 75-278 (place mode only, when
    /// the bar hides). The bar's bottom edge goes at y 244, above all of them; the vanilla hotbar (top-left 47,-44
    /// 552x64), AzuEPI's quick bar (47,-115) and VikingOS's pouch (24,-150) are all top-left and far away.
    /// </summary>
    internal static class SpellBar
    {
        internal const string BarName = "Runic Spell Bar";
        internal const float DefaultOffsetY = 244f;

        private const float Cell = 52f, Gap = 6f, RowGap = 4f, PipH = 7f, PipGap = 3f, PipMaxW = 16f;
        private static float Width => ItemRunes.LoadoutSlots * (Cell + Gap) - Gap;

        private sealed class SlotView
        {
            public Image Well, Rim, Glyph, Wipe;
            public TextMeshProUGUI Key, Name, Timer;
            public string Rune = "\0";       // what the slot currently shows; "\0" forces the first refresh
            public string KeyText;
            public int TimerValue = -1;
        }

        private static RectTransform _bar, _pipRow;
        // 0.1.1, move mode: while the inventory is open (cursor free) the bar shows with a frame and a hint and can be
        // dragged; mouse-up saves the place to the Spell Bar Offset X/Y config (Njord's NjordHudManager.HandleDragging).
        private static Image _moveFrame;
        // Move mode draws the bar above any window over it (QoLoLoL's equipment panel covers its default place): a nested
        // canvas whose sorting is overridden only in move mode, with its own raycaster so a click on the bar never also
        // lands on a slot under it.
        private static Canvas _barCanvas;
        private static GraphicRaycaster _barRaycaster;
        private static bool _onTop;
        private static TextMeshProUGUI _moveHint;
        private static bool _dragging;
        // Another layout mod holds the bar (VikingOS's F10 editor writes baseline + offset every LateUpdate once the player
        // has moved it there): the position on screen is not the one ApplyPlacement wrote. Runic's drag then stands down,
        // so the two never fight and a saved Runic offset never stacks on the other mod's offset next session.
        private static Vector2 _placedAt;
        internal static bool HeldElsewhere { get; private set; }
        /// <summary>Hidden because the Inscribe panel covers it.</summary>
        internal static bool UnderPanel { get; private set; }
        private static Vector2 _dragStartLocal, _dragStartPos;
        private static readonly SlotView[] Slots = new SlotView[ItemRunes.LoadoutSlots];
        private static readonly List<Image> Pips = new List<Image>();
        private static int _pipCount = -1, _pipFilled = -1;
        private static Color _pipColor;
        private static int _builtForHud;
        private static TMP_Text _sample;

        private static bool IsAlive(UnityEngine.Object o) => !ReferenceEquals(o, null) && o != null;

        // ---- build (Hud.Awake postfix, QuickBar.Hud_Awake_Postfix) --------------------------------------------------

        internal static void Build(Hud hud)
        {
            if (hud == null || hud.m_rootObject == null) return;
            _builtForHud = hud.GetInstanceID();
            if (IsAlive(_bar) && _bar.parent == hud.m_rootObject.transform) return;

            Transform root = hud.m_rootObject.transform;
            _sample = hud.m_hoverName != null && hud.m_hoverName.font != null
                ? hud.m_hoverName
                : root.GetComponentInChildren<TMP_Text>(true);   // any HUD text with a real font, if hover name moved

            _bar = NewRect(BarName, root);
            _bar.anchorMin = _bar.anchorMax = new Vector2(0.5f, 0f);
            _bar.pivot = new Vector2(0.5f, 0f);
            _bar.sizeDelta = new Vector2(Width, Cell + RowGap + PipH);

            // Slots: the bottom row. Children are anchored to the bar's bottom-left and placed once (QuickBar layout).
            RectTransform row = NewRect("Runic spell slots", _bar);
            row.anchorMin = row.anchorMax = row.pivot = Vector2.zero;
            row.anchoredPosition = Vector2.zero;
            row.sizeDelta = new Vector2(Width, Cell);
            for (int i = 0; i < Slots.Length; i++) Slots[i] = BuildSlot(row, i);

            // Charge pips: the thin row above the slots, filled in LateUpdate.
            _pipRow = NewRect("Runic charge", _bar);
            _pipRow.anchorMin = _pipRow.anchorMax = _pipRow.pivot = Vector2.zero;
            _pipRow.anchoredPosition = new Vector2(0f, Cell + RowGap);
            _pipRow.sizeDelta = new Vector2(Width, PipH);
            Pips.Clear();
            _pipCount = _pipFilled = -1;

            _moveFrame = Fill(_bar, "Runic spell bar move frame", HudArt.Rim(), new Vector2(-6f, -6f));
            _moveFrame.type = Image.Type.Sliced;
            _moveFrame.color = new Color(HudArt.Gold.r, HudArt.Gold.g, HudArt.Gold.b, 0.75f);
            _moveHint = Text(_bar, 12f, TextAlignmentOptions.Bottom, HudArt.Gold, Vector2.zero);
            _moveHint.gameObject.name = "Runic spell bar move hint";
            RectTransform hint = _moveHint.rectTransform;
            hint.anchorMin = new Vector2(0f, 1f);
            hint.anchorMax = new Vector2(1f, 1f);
            hint.pivot = new Vector2(0.5f, 0f);
            hint.offsetMin = new Vector2(-60f, 8f);
            hint.offsetMax = new Vector2(60f, 26f);
            ShowMoveMode(false);
            _barCanvas = _bar.gameObject.AddComponent<Canvas>();
            _barRaycaster = _bar.gameObject.AddComponent<GraphicRaycaster>();
            _barRaycaster.enabled = false;
            _onTop = false;

            ApplyPlacement();
            _bar.gameObject.SetActive(false);
        }

        private static int _hintState = -1;   // 0 drag hint, 1 held by another mod

        private static void ShowMoveMode(bool on)
        {
            bool frame = on && !HeldElsewhere;
            if (IsAlive(_moveFrame) && _moveFrame.gameObject.activeSelf != frame) _moveFrame.gameObject.SetActive(frame);
            if (IsAlive(_moveFrame)) _moveFrame.raycastTarget = frame;
            SetOnTop(on);
            if (!IsAlive(_moveHint)) return;
            if (_moveHint.gameObject.activeSelf != on) _moveHint.gameObject.SetActive(on);
            int state = HeldElsewhere ? 1 : 0;
            if (on && state != _hintState)
            {
                // Localised as it appears (the HUD can wake before the language is set up).
                _hintState = state;
                string token = state == 1 ? "$runic_ui_bar_held" : "$runic_ui_bar_move_hint";
                _moveHint.text = Localization.instance != null ? Localization.instance.Localize(token)
                    : state == 1 ? "Placed by another layout mod (VikingOS: F10)." : "Drag to move. Right-click to reset.";
            }
        }

        /// <summary>In move mode, sorted one above the highest screen canvas with something visible over the bar; back in
        /// the HUD's own order otherwise. Re-checked each frame in move mode (windows open and close).</summary>
        private static void SetOnTop(bool on)
        {
            if (!IsAlive(_barCanvas) || !_bar.gameObject.activeInHierarchy) return;
            if (!on)
            {
                if (_onTop) { _barCanvas.overrideSorting = false; _barRaycaster.enabled = false; _onTop = false; }
                return;
            }
            int order = OrderAbove();
            if (!_onTop || !_barCanvas.overrideSorting || _barCanvas.sortingOrder != order)
            {
                _barCanvas.overrideSorting = true;   // set while active: Unity drops it when set on an inactive canvas
                _barCanvas.sortingOrder = order;
                _barRaycaster.enabled = true;
                _onTop = true;
            }
        }

        private static float _nextOrderCheck;
        private static int _orderAbove;

        private static int OrderAbove()
        {
            if (Time.unscaledTime < _nextOrderCheck) return _orderAbove;
            _nextOrderCheck = Time.unscaledTime + 0.5f;
            int best = _bar.GetComponentInParent<Canvas>(true) is Canvas own && own.rootCanvas != null ? own.rootCanvas.sortingOrder : 0;
            if (BarRect(out Rect me))
                foreach (Canvas c in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                {
                    if (c == _barCanvas || !c.enabled || c.renderMode == RenderMode.WorldSpace || c.transform.IsChildOf(_bar)) continue;
                    if (c.sortingOrder < best) continue;
                    foreach (Graphic g in c.GetComponentsInChildren<Graphic>(false))
                    {
                        if (g.canvas != c || !g.enabled || g.color.a < 0.05f || g.canvasRenderer.cull) continue;
                        if (!ScreenRect(g.rectTransform).Overlaps(me)) continue;
                        best = Mathf.Max(best, c.sortingOrder);
                        break;
                    }
                }
            _orderAbove = best + 1;
            return _orderAbove;
        }

        /// <summary>Move mode: the inventory is open, so the cursor is free and the bar can be dragged - unless another
        /// layout mod holds it.</summary>
        private static bool Movable => IsAlive(_bar) && _bar.gameObject.activeInHierarchy && InventoryGui.IsVisible() && !HeldElsewhere;

        /// <summary>The drag (RunicUIHost.OnGUI). Left-drag moves the bar, mouse-up saves it to config, right-click puts
        /// it back to the default place. Not while an inventory item is being carried (vanilla would drop it).</summary>
        internal static void OnGUI()
        {
            Event e = Event.current;
            if (e == null) return;
            if (!Movable)
            {
                if (_dragging) EndDrag();
                return;
            }
            if (!e.isMouse) return;
            RectTransform parent = _bar.parent as RectTransform;
            if (parent == null) return;
            Canvas canvas = _bar.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 screen = new Vector2(e.mousePosition.x, Screen.height - e.mousePosition.y);   // IMGUI y grows downward

            switch (e.type)
            {
                case EventType.MouseDown:
                    if (InventoryGui.instance != null && InventoryGui.instance.m_dragGo != null) return;
                    if (!RectTransformUtility.RectangleContainsScreenPoint(_bar, screen, cam)) return;
                    if (e.button == 1)
                    {
                        UIFeature.BarOffsetX.Value = 0f;
                        UIFeature.BarOffsetY.Value = DefaultOffsetY;
                        e.Use();
                        return;
                    }
                    if (e.button != 0) return;
                    if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, cam, out _dragStartLocal)) return;
                    _dragStartPos = _bar.anchoredPosition;
                    _dragging = true;
                    e.Use();
                    break;
                case EventType.MouseDrag:
                    if (!_dragging) return;
                    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, cam, out Vector2 now))
                        _bar.anchoredPosition = ClampToParent(_dragStartPos + (now - _dragStartLocal), parent);
                    e.Use();
                    break;
                case EventType.MouseUp:
                    if (!_dragging) return;
                    EndDrag();
                    e.Use();
                    break;
            }
        }

        /// <summary>A canvas rect in IMGUI screen coordinates (y down). (The Inscribe panel's twin of this lives in the
        /// Inscriptions feature: no feature references another's types.)</summary>
        private static Rect ScreenRect(RectTransform rt)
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

        /// <summary>The bar's rect from its transform (valid while it is inactive too), with its move hint above it.</summary>
        private static bool BarRect(out Rect r)
        {
            var corners = new Vector3[4];
            _bar.GetWorldCorners(corners);
            Canvas canvas = _bar.GetComponentInParent<Canvas>(true);
            if (canvas != null) canvas = canvas.rootCanvas;
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 bl = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 tr = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            float hint = 30f * (tr.y - bl.y) / Mathf.Max(1f, _bar.rect.height);   // the move hint above the bar
            r = Rect.MinMaxRect(bl.x, Screen.height - tr.y - hint, tr.x, Screen.height - bl.y);
            return true;
        }

        private static void EndDrag()
        {
            _dragging = false;
            if (!IsAlive(_bar)) return;
            Vector2 at = _bar.anchoredPosition;
            UIFeature.BarOffsetX.Value = Mathf.Round(at.x);   // saved by BepInEx; ApplyPlacement re-reads both
            UIFeature.BarOffsetY.Value = Mathf.Round(at.y);
        }

        /// <summary>Keeps the whole bar (and its hint) on the HUD canvas: anchored at the bottom-centre, pivot bottom-centre.</summary>
        private static Vector2 ClampToParent(Vector2 at, RectTransform parent)
        {
            Rect pr = parent.rect;
            if (pr.width <= 1f || pr.height <= 1f) return at;
            float w = _bar.sizeDelta.x * _bar.localScale.x, h = (_bar.sizeDelta.y + 30f) * _bar.localScale.y;
            float half = Mathf.Max(0f, (pr.width - w) * 0.5f);
            return new Vector2(Mathf.Clamp(at.x, -half, half), Mathf.Clamp(at.y, 0f, Mathf.Max(0f, pr.height - h)));
        }

        private static SlotView BuildSlot(RectTransform row, int i)
        {
            var v = new SlotView();
            RectTransform cell = NewRect("Runic spell slot " + (i + 1), row);
            cell.anchorMin = cell.anchorMax = cell.pivot = Vector2.zero;
            cell.anchoredPosition = new Vector2(i * (Cell + Gap), 0f);
            cell.sizeDelta = new Vector2(Cell, Cell);

            v.Well = cell.gameObject.AddComponent<Image>();
            v.Well.sprite = HudArt.Socket();
            v.Well.type = Image.Type.Sliced;
            v.Well.raycastTarget = false;

            v.Rim = Fill(cell, "rim", HudArt.Rim(), Vector2.zero);
            v.Rim.type = Image.Type.Sliced;

            v.Glyph = Fill(cell, "glyph", null, new Vector2(5f, 5f));
            v.Glyph.preserveAspect = true;

            // The wipe: a real sprite, Filled/Radial360 from the top, shrinking anticlockwise as the cooldown runs out.
            v.Wipe = Fill(cell, "cooldown", HudArt.White(), new Vector2(4f, 4f));
            v.Wipe.type = Image.Type.Filled;
            v.Wipe.fillMethod = Image.FillMethod.Radial360;
            v.Wipe.fillOrigin = (int)Image.Origin360.Top;
            v.Wipe.fillClockwise = false;
            v.Wipe.color = new Color(0f, 0f, 0f, 0.62f);
            v.Wipe.fillAmount = 0f;
            v.Wipe.enabled = false;

            v.Name = Text(cell, 10f, TextAlignmentOptions.Bottom, HudArt.Bone, new Vector2(2f, 3f));
            v.Name.enableAutoSizing = true;
            v.Name.fontSizeMin = 7f;
            v.Name.fontSizeMax = 10f;
            v.Key = Text(cell, 11f, TextAlignmentOptions.TopLeft, HudArt.Gold, new Vector2(5f, 3f));
            v.Timer = Text(cell, 18f, TextAlignmentOptions.Center, Color.white, Vector2.zero);
            v.Timer.fontStyle = FontStyles.Bold;
            return v;
        }

        /// <summary>Position and scale from config. Only at build, on a config change and on the end of a drag (move mode
        /// writes the config): VikingOS's F10 editor (if the player uses it on the bar) owns the per-frame writes from then on.</summary>
        internal static void ApplyPlacement()
        {
            if (!IsAlive(_bar)) return;
            _placedAt = new Vector2(UIFeature.BarOffsetX.Value, UIFeature.BarOffsetY.Value);
            _bar.anchoredPosition = _placedAt;
            HeldElsewhere = false;
            float s = Mathf.Clamp(UIFeature.UiScale.Value, 0.3f, 3f);
            _bar.localScale = new Vector3(s, s, 1f);
        }

        // ---- refresh (QuickBar.LateUpdate) -----------------------------------------------------------------------------

        internal static void LateUpdate()
        {
            if (!IsAlive(_bar))
            {
                // A HUD that woke before our patch (or a rebuilt one we missed): build once per HUD instance.
                if (Hud.instance != null && Hud.instance.GetInstanceID() != _builtForHud) Build(Hud.instance);
                if (!IsAlive(_bar)) return;
            }

            Player p = Player.m_localPlayer;
            ItemDrop.ItemData book = p != null ? ItemRunes.EquippedSpellbook(p) : null;
            // Runic Charge belongs to the inscribed WEAPON, not the book (DESIGN §3): a melee player with an inscribed
            // item and no spellbook still sees the pips; the four spell slots need the book.
            bool inscribed = p != null && (ItemRunes.IsInscribed(p.m_rightItem) || ItemRunes.IsInscribed(p.m_leftItem));
            bool show = p != null && (book != null || inscribed) && UIFeature.ShowSpellBar.Value && !p.IsDead()
                        && !Hud.IsUserHidden() && !p.InPlaceMode() && !Minimap.IsOpen()
                        && !SpellbookWindow.IsOpen;
            // Under the Inscribe panel (no room elsewhere, or unfolded on top): hidden, never half-covered.
            // The Inscribe panel (Inscriptions feature) publishes its drawn rect through the mailbox.
            UnderPanel = show && IsAlive(_bar) && RunicUiLayout.TryRead("InscribePanel", out Rect panel) && BarRect(out Rect me)
                         && panel.Overlaps(me);
            if (UnderPanel) show = false;
            if (_bar.gameObject.activeSelf != show) _bar.gameObject.SetActive(show);
            // Tell the Inscribe panel (Inscriptions feature, through the mailbox) where the bar is while it is up or only
            // hidden under that panel, so the panel keeps off it.
            Rect mailed = default;
            RunicUiLayout.Publish("SpellBar", (show || UnderPanel) && BarRect(out mailed), mailed);
            if (!show) { _dragging = false; return; }
            if (!_dragging) HeldElsewhere = (_bar.anchoredPosition - _placedAt).sqrMagnitude > 0.25f;
            ShowMoveMode(InventoryGui.IsVisible());   // 0.1.1: the bar stays up in the inventory, framed, to be dragged

            bool slots = book != null;
            for (int i = 0; i < Slots.Length; i++)
                if (Slots[i].Well.gameObject.activeSelf != slots) Slots[i].Well.gameObject.SetActive(slots);
            if (slots)
            {
                string[] loadout = ItemRunes.GetLoadout(book);
                for (int i = 0; i < Slots.Length; i++) RefreshSlot(p, Slots[i], i, RuneCatalog.Get(loadout[i]));
            }
            RefreshCharge(p);
        }

        private static void RefreshSlot(Player p, SlotView v, int index, RuneDef rune)
        {
            string key = RunicKeys.Slot(index);
            if (v.KeyText != key) { v.KeyText = key; v.Key.text = key; }

            string id = rune?.Id ?? "";
            if (v.Rune != id)
            {
                v.Rune = id;
                Color aett = rune != null ? UIFeature.AettColor(rune.Aett) : HudArt.GoldDeep;
                v.Rim.color = rune != null ? aett : new Color(aett.r, aett.g, aett.b, 0.45f);
                v.Well.color = rune != null ? Color.white : new Color(0.75f, 0.75f, 0.75f, 0.85f);
                Sprite glyph = rune != null ? HudArt.Glyph(rune.Id) : null;
                v.Glyph.sprite = glyph;
                v.Glyph.color = aett;
                v.Glyph.enabled = glyph != null;
                v.Name.text = rune != null ? rune.Label : "";   // a bind-rune shows its two parents
                v.Name.color = glyph != null ? HudArt.Bone : aett;   // no glyph: the name is the slot's face, in aett colour
            }

            float remaining = rune != null ? SpellCooldowns.Get(rune.Id) : 0f;
            bool cooling = remaining > 0f;
            if (v.Wipe.enabled != cooling) v.Wipe.enabled = cooling;
            if (cooling) v.Wipe.fillAmount = Mathf.Clamp01(remaining / FullCooldown(p, rune, remaining));

            // Seconds under a minute, whole minutes above; only re-set the TMP text when the shown number changes.
            bool minutes = remaining >= 60f;
            int shown = !cooling ? -1 : minutes ? Mathf.CeilToInt(remaining / 60f) : Mathf.CeilToInt(remaining);
            int code = minutes ? shown + 100000 : shown;
            if (v.TimerValue != code)
            {
                v.TimerValue = code;
                v.Timer.text = !cooling ? "" : minutes ? shown + "m" : shown.ToString();
            }
        }

        /// <summary>The cooldown's whole length, as the server computes it (base x Cooldown Multiplier x Mage set), and
        /// never less than what is left (joining mid-cooldown, a set swapped since the cast).</summary>
        private static float FullCooldown(Player p, RuneDef rune, float remaining)
        {
            float baseCd = SpellRegistry.Get(rune.Id)?.BaseCooldown ?? SpellRegistry.DefaultCooldown(rune.Cooldown);
            float full = baseCd * RunicConfig.CooldownMultiplier.Value * ClassBonuses.CooldownMultiplier(p);
            return Mathf.Max(full, remaining, 0.01f);
        }

        private static void RefreshCharge(Player p)
        {
            RuneDef rune = ItemRunes.GetInscription(p.m_rightItem) ?? ItemRunes.GetInscription(p.m_leftItem);
            bool show = rune != null;
            if (_pipRow.gameObject.activeSelf != show) _pipRow.gameObject.SetActive(show);
            if (!show) return;

            ZDO zdo = p.m_nview != null && p.m_nview.IsValid() ? p.m_nview.GetZDO() : null;
            int charge = zdo != null ? zdo.GetInt(RunicIds.ZdoCharge) : 0;
            int needed = Mathf.Max(1, RunicConfig.ChargeHitsToBurst.Value - ClassBonuses.ChargeHitReduction(p));
            Color c = UIFeature.AettColor(rune.Aett);

            if (needed != _pipCount) LayoutPips(needed);
            if (charge == _pipFilled && c == _pipColor) return;
            _pipFilled = charge;
            _pipColor = c;
            for (int i = 0; i < Pips.Count; i++)
                Pips[i].color = i < charge ? c : new Color(c.r * 0.5f, c.g * 0.5f, c.b * 0.5f, 0.35f);
        }

        /// <summary>Pips centred over the slot row; only this row's own children move, never the bar.</summary>
        private static void LayoutPips(int n)
        {
            _pipCount = n;
            _pipFilled = -1;
            while (Pips.Count < n)
            {
                RectTransform rt = NewRect("Runic charge pip", _pipRow);
                rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.zero;
                Image img = rt.gameObject.AddComponent<Image>();
                img.sprite = HudArt.White();
                img.raycastTarget = false;
                Pips.Add(img);
            }
            float w = Mathf.Min(PipMaxW, (Width - (n - 1) * PipGap) / n);
            float x0 = (Width - (n * w + (n - 1) * PipGap)) * 0.5f;
            for (int i = 0; i < Pips.Count; i++)
            {
                bool used = i < n;
                Pips[i].gameObject.SetActive(used);
                if (!used) continue;
                var rt = (RectTransform)Pips[i].transform;
                rt.anchoredPosition = new Vector2(x0 + i * (w + PipGap), 0f);
                rt.sizeDelta = new Vector2(w, PipH);
            }
        }

        // ---- helpers (QuickBar.NewRect / QuickBar.Text) ----------------------------------------------------------------

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        private static Image Fill(Transform parent, string name, Sprite sprite, Vector2 inset)
        {
            RectTransform rt = NewRect(name, parent);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = inset;
            rt.offsetMax = -inset;
            Image img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;
            return img;
        }

        private static TextMeshProUGUI Text(Transform parent, float size, TextAlignmentOptions align, Color color, Vector2 inset)
        {
            RectTransform rt = NewRect("text", parent);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = inset;
            rt.offsetMax = -inset;
            TextMeshProUGUI t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            // Never a bare TMP text: copy the HUD's own font and material (QuickBar.cs:121).
            if (_sample != null) { t.font = _sample.font; t.fontSharedMaterial = _sample.fontSharedMaterial; }
            t.fontSize = size;
            t.alignment = align;
            t.color = color;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            return t;
        }
    }
}
