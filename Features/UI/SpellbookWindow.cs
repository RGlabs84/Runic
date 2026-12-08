using System.Collections.Generic;
using System.Linq;
using SharedUI;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Vfx;

namespace Wub_Runic.Features.UI
{
    /// <summary>
    /// The spellbook (DESIGN.md §2b, 0.2.0): the 36 runes in three aett columns (ordered by tier, up to 12 each), each shown
    /// as not learned / learned but locked by skill / ready, the 4 loadout slots, and the glow colour row.
    ///
    /// USABLE WITHOUT THE INVENTORY. Alt+B opens it anywhere (with the inventory open it closes that first). While it is
    /// open the book keeps the cursor free and visible itself on every frame (<see cref="EnforceCursor"/>, run after
    /// GameCamera.UpdateMouseCapture and again from LateUpdate) and keeps movement, attacks and look blocked
    /// (StoreGui + TakeInput patches in UIFeature). Esc or Alt+B closes it. The attack buttons are reset while it is open
    /// and when it closes, so the click that opens or closes it never swings: PlayerController only keeps its "was
    /// pressed" edge while it takes input.
    ///
    /// EQUIPPING. Hover a rune and press 1-4; drag a rune onto a slot; left-click a rune for the first empty slot (all full:
    /// it is only selected); right-click a slot to clear it; right-click a ready rune to close the book and cast it
    /// (<see cref="RunicCasting.TryCastRune"/>). Clicks act on mouse UP, so a button the player still holds is never seen
    /// by the game after the book closes.
    ///
    /// The window is laid out with absolute rects (no GUILayout), so a click can change state at once without the
    /// layout / repaint control-count mismatch, and the rune list scrolls by whole rows (mouse wheel) when the screen is too
    /// short for 12. The loadout is written to the equipped book's m_customData via ItemRunes.
    /// </summary>
    internal static class SpellbookWindow
    {
        internal static bool IsOpen { get; private set; }
        internal static int ClosedFrame { get; private set; } = -10;

        private const string HexControl = "runic_hex";
        private const int RowsPerColumn = 12;

        private static Rect _rect;
        private static string _detailRune;
        private static string _hoverRune;                 // set while drawing, read from Update (hover + 1-4)
        private static string _dragRune;                  // a left button went down on this rune
        private static Vector2 _dragFrom;
        private static bool _dragging;
        private static int _scrollRow;
        private static string _hex = "";
        private static string _hexShownFor = "";
        private static bool _hexFocused;                  // the hex box has the keyboard (read from OnGUI, used from Update)
        private static GUIStyle _cell, _cellOn, _header, _detail, _ghost, _resetStyle;
        private static GUIStyle _themeButton;   // the GiltFrameTheme.Button our styles were derived from
        private static float _rowH;

        // Per-frame rune hit rects (filled while laying out; used by the input pass and the draw pass).
        private struct Hit { public Rect Rect; public RuneDef Rune; }
        private static readonly List<Hit> RuneHits = new List<Hit>();
        private static readonly Rect[] SlotRects = new Rect[ItemRunes.LoadoutSlots];
        private static readonly Rect[] SwatchRects = new Rect[12];
        private static Rect _resetRect, _hexRect, _colsRect;
        private static readonly List<RuneDef>[] Columns = { new List<RuneDef>(), new List<RuneDef>(), new List<RuneDef>() };
        private static int _columnsFrame = -1;

        private static readonly string[] AettOrder = { "Freyr", "Heimdall", "Tyr" };

        private static string L(string token) => Localization.instance.Localize(token);

        // ---- open / close ------------------------------------------------------------------------------------

        internal static void Open()
        {
            IsOpen = true;
            _detailRune = null;
            _hoverRune = null;
            _dragRune = null;
            _dragging = false;
            _scrollRow = 0;
            _hexShownFor = null;   // reload the hex box from the saved colour
            ReleaseGameButtons();
            EnforceCursor();
        }

        /// <summary>True when the hex box's text focus must be dropped at the next OnGUI. GUIUtility is IMGUI state: it may
        /// only be touched inside OnGUI. Setting keyboardControl from Update crashed the headless 1.0.31 dedicated server
        /// natively ("Illegal instruction", integration smoke 2026-11-27), because Tick called Close every frame there.</summary>
        private static bool _dropFocus;

        internal static void Close()
        {
            // Idempotent: Tick calls this every frame while there is no player (main menu); an already closed book
            // touches nothing.
            if (!IsOpen) return;
            ClosedFrame = Time.frameCount;
            IsOpen = false;
            _dragRune = null;
            _dragging = false;
            _hoverRune = null;
            _hexFocused = false;
            _dropFocus = true;   // done in OnGUI, never here
            ReleaseGameButtons();
        }

        /// <summary>The attack / secondary attack / block buttons forgotten as if released, so a click that opened or closed the
        /// book (or a button still held through the close) never starts a swing or a block.</summary>
        private static void ReleaseGameButtons()
        {
            foreach (string b in new[] { "Attack", "SecondaryAttack", "Block", "JoyAttack", "JoySecondaryAttack", "JoyBlock", "Use" })
                ZInput.ResetButtonStatus(b);
        }

        /// <summary>The cursor free and visible. Run after GameCamera.UpdateMouseCapture (the Harmony postfix in UIFeature) and
        /// from LateUpdate: vanilla's own branch already frees it while StoreGui.IsVisible (patched on), but a mod that
        /// re-locks it in between must not trap the player in the book. A gamepad-only session can't use the book, so the
        /// mouse is simply requested.</summary>
        internal static void EnforceCursor()
        {
            if (!IsOpen) return;
            ZCursor.LockState = CursorLockMode.None;
            ZCursor.Show();
            if (!Cursor.visible && ZInput.IsMouseActive()) Cursor.visible = true;
        }

        private static bool InventoryOpen()
            => InventoryGui.instance != null && InventoryGui.instance.m_animator != null && InventoryGui.instance.m_animator.GetBool("visible");

        // ---- Update ------------------------------------------------------------------------------------------

        /// <summary>From Update. Toggle, Esc, hover + 1-4, and auto-close when the book or the player goes away.</summary>
        internal static void Tick()
        {
            Player player = Player.m_localPlayer;
            if (player == null || player.IsDead() || ZNet.instance == null)
            {
                Close();
                return;
            }

            ItemDrop.ItemData book = ItemRunes.EquippedSpellbook(player);
            if (IsOpen && book == null)
            {
                Close();
                return;
            }

            if (IsOpen)
            {
                ReleaseGameButtons();
                if (ZInput.GetKeyDown(KeyCode.Escape)) { Close(); return; }
                // Tab opened the inventory over the book (vanilla reads it whatever we block): the inventory wins.
                if (InventoryOpen()) { Close(); return; }
            }

            if (UIFeature.BookKey.Value.IsDown())
            {
                if (IsOpen) { Close(); return; }

                // Don't open over chat, console, the map, the pause menu or another shop. The inventory is fine: it is closed
                // for the book (0.2.0).
                if (Chat.instance != null && Chat.instance.HasFocus()) return;
                if (Console.IsVisible() || Minimap.IsOpen() || Menu.IsVisible()) return;
                if (StoreGui.instance != null && StoreGui.instance.m_rootPanel != null && StoreGui.instance.m_rootPanel.activeSelf) return;
                if (TextInput.IsVisible()) return;

                if (book == null)
                {
                    player.Message(MessageHud.MessageType.Center, "$runic_ui_need_book");
                    return;
                }
                if (InventoryOpen()) InventoryGui.instance.Hide();
                Open();
                return;
            }

            if (IsOpen) HoverSlotKeys(player, book);
        }

        /// <summary>Hover a rune and press 1-4: it goes in that slot. Not while the hex box has the keyboard.</summary>
        private static void HoverSlotKeys(Player player, ItemDrop.ItemData book)
        {
            if (_hoverRune == null || _hexFocused) return;
            if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) return;
            for (int i = 0; i < ItemRunes.LoadoutSlots; i++)
            {
                if (!Input.GetKeyDown(KeyCode.Alpha1 + i) && !Input.GetKeyDown(KeyCode.Keypad1 + i)) continue;
                RuneDef r = RuneCatalog.Get(_hoverRune);
                if (r != null) Equip(player, book, r, i);
                return;
            }
        }

        // ---- equip / cast actions ----------------------------------------------------------------------------

        private static bool IsReady(Player player, RuneDef r) => PlayerRunes.GetLearned(player).Contains(r.Id) && AettSkills.CanUse(player, r);

        private static void Equip(Player player, ItemDrop.ItemData book, RuneDef r, int slot)
        {
            _detailRune = r.Id;
            if (!IsReady(player, r))
            {
                player.Message(MessageHud.MessageType.Center, "$runic_ui_cannot_slot");
                return;
            }
            ItemRunes.SetLoadoutSlot(book, slot, r.Id);   // a rune sits in at most one slot: the old one empties
        }

        /// <summary>Left-click: the first empty slot; all four full (or already slotted): the rune is only selected.</summary>
        private static void ClickRune(Player player, ItemDrop.ItemData book, RuneDef r)
        {
            _detailRune = r.Id;
            if (!IsReady(player, r))
            {
                player.Message(MessageHud.MessageType.Center, "$runic_ui_cannot_slot");
                return;
            }
            string[] loadout = ItemRunes.GetLoadout(book);
            if (System.Array.IndexOf(loadout, r.Id) >= 0) return;
            for (int i = 0; i < loadout.Length; i++)
                if (string.IsNullOrEmpty(loadout[i])) { ItemRunes.SetLoadoutSlot(book, i, r.Id); return; }
        }

        /// <summary>Right-click a ready rune: close the book and cast it at the crosshair through the normal pipeline. A rune
        /// that can't be cast yet says why and leaves the book open.</summary>
        private static void CastRune(Player player, RuneDef r)
        {
            _detailRune = r.Id;
            if (!IsReady(player, r))
            {
                player.Message(MessageHud.MessageType.Center, "$runic_ui_cannot_cast");
                return;
            }
            float left = SpellCooldowns.Get(r.Id);
            if (left > 0f)
            {
                player.Message(MessageHud.MessageType.Center, r.NameToken + " $runic_ui_cooldown " + Mathf.CeilToInt(left) + "s");
                return;
            }
            Close();
            RunicCasting.TryCastRune(player, r.Id);
        }

        // ---- OnGUI -------------------------------------------------------------------------------------------

        internal static void OnGUI()
        {
            if (_dropFocus)
            {
                _dropFocus = false;
                GUIUtility.keyboardControl = 0;   // the hex box's text focus, dropped by Close
            }
            if (!IsOpen) return;
            Player player = Player.m_localPlayer;
            ItemDrop.ItemData book = ItemRunes.EquippedSpellbook(player);
            if (player == null || book == null) return;

            ThemeOptions theme = ThemeOptions.Default;
            theme.Frame = FrameStyle.Runic;
            theme.Scale = UIFeature.UiScale.Value;
            GiltFrameTheme.EnsureBuilt(theme);
            EnsureStyles();
            RefreshColumns();

            float w = Mathf.Min(GiltFrameTheme.S(980f), Screen.width - 40f);
            float h = Mathf.Min(GiltFrameTheme.S(920f), Screen.height - 40f);
            if (_rect.width != w || _rect.height != h)
                _rect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);

            Rect body = GiltFrameTheme.Body(_rect);
            Event e = Event.current;
            bool repaint = e.type == EventType.Repaint;

            if (repaint) GiltFrameTheme.DrawWindow(_rect, L("$runic_ui_book_title"));
            string[] loadout = ItemRunes.GetLoadout(book);
            HashSet<string> learned = PlayerRunes.GetLearned(player);

            LayoutAll(body, out Rect slotsHeader, out Rect glowRow, out Rect detailRect, out int visibleRows, out int maxRows);
            if (_scrollRow > maxRows - visibleRows) _scrollRow = Mathf.Max(0, maxRows - visibleRows);

            if (!repaint) HandleInput(e, player, book, visibleRows, maxRows);
            if (repaint) _hoverRune = HitRune(e.mousePosition, out _)?.Id;
            HandleGlowInput(e, player);

            if (repaint)
            {
                LabelFit(slotsHeader, L("$runic_ui_slots"), _header);
                DrawSlots(e, loadout);
                DrawColumns(e, player, learned, loadout, visibleRows, maxRows);
            }
            DrawGlowRow(player, repaint);
            if (repaint)
            {
                DrawDetail(detailRect);
                DrawGhost(e);

                // Real bound keys: the book key as UI wrote it to RunicKeys, the slot keys as Casting wrote them.
                GUI.Label(GiltFrameTheme.FooterLine(_rect),
                    L("$runic_ui_footer")
                        .Replace("{0}", RunicKeys.BookLabel)
                        .Replace("{1}", string.Join(", ", RunicKeys.SlotLabels)),
                    GiltFrameTheme.Footer);
            }
        }

        private static GUIStyle _fitStyle;

        /// <summary>9L trap 8 for IMGUI: a one-line label that its language makes longer than its rect is drawn smaller, down
        /// to 10 px, instead of running past the frame (Russian ran past the slots line, 2026-12-08 phase T).</summary>
        private static void LabelFit(Rect rect, string text, GUIStyle style)
        {
            var content = new GUIContent(text);
            if (style.CalcSize(content).x <= rect.width) { GUI.Label(rect, content, style); return; }
            if (_fitStyle == null || _fitStyle.font != style.font) _fitStyle = new GUIStyle(style);
            _fitStyle.normal.textColor = style.normal.textColor;
            _fitStyle.richText = style.richText;
            _fitStyle.alignment = style.alignment;
            int size = style.fontSize > 0 ? style.fontSize : 14;
            _fitStyle.fontSize = size;
            while (_fitStyle.fontSize > 10 && _fitStyle.CalcSize(content).x > rect.width) _fitStyle.fontSize--;
            GUI.Label(rect, content, _fitStyle);
        }

        // ---- layout (pure: the same rects for every event) ----------------------------------------------------

        private static void LayoutAll(Rect body, out Rect slotsHeader, out Rect glowRow, out Rect detail, out int visibleRows, out int maxRows)
        {
            float gap = GiltFrameTheme.S(8f);
            float y = body.y;
            slotsHeader = new Rect(body.x, y, body.width, GiltFrameTheme.S(26f));
            y += slotsHeader.height;

            float slotH = GiltFrameTheme.S(66f);
            float slotW = (body.width - (ItemRunes.LoadoutSlots - 1) * gap) / ItemRunes.LoadoutSlots;
            for (int i = 0; i < ItemRunes.LoadoutSlots; i++)
                SlotRects[i] = new Rect(body.x + i * (slotW + gap), y, slotW, slotH);
            y += slotH + gap;

            float detailH = GiltFrameTheme.S(96f), glowH = GiltFrameTheme.S(40f);
            detail = new Rect(body.x, body.yMax - detailH, body.width, detailH);
            glowRow = new Rect(body.x, detail.y - gap - glowH, body.width, glowH);
            _colsRect = new Rect(body.x, y, body.width, Mathf.Max(GiltFrameTheme.S(120f), glowRow.y - gap - y));

            // Rune rows: whole rows only, so nothing is ever half cut off and no clip group is needed.
            float rowStep = _rowH + GiltFrameTheme.S(2f);
            float listH = _colsRect.height - GiltFrameTheme.S(30f);
            visibleRows = Mathf.Max(1, Mathf.FloorToInt(listH / rowStep));
            maxRows = 0;
            foreach (List<RuneDef> col in Columns) maxRows = Mathf.Max(maxRows, col.Count);
            if (visibleRows > maxRows) visibleRows = maxRows;

            // Hit rects for the rows on screen.
            RuneHits.Clear();
            float colGap = gap;
            float barW = maxRows > visibleRows ? GiltFrameTheme.S(8f) : 0f;
            float colW = (_colsRect.width - barW - 2f * colGap) / 3f;
            for (int c = 0; c < 3; c++)
            {
                float x = _colsRect.x + c * (colW + colGap);
                List<RuneDef> col = Columns[c];
                for (int i = 0; i < visibleRows; i++)
                {
                    int idx = _scrollRow + i;
                    if (idx >= col.Count) break;
                    RuneHits.Add(new Hit { Rect = new Rect(x, _colsRect.y + GiltFrameTheme.S(30f) + i * rowStep, colW, _rowH), Rune = col[idx] });
                }
            }
            _colW = colW;
            _barW = barW;
            LayoutGlow(glowRow);
        }

        private static float _colW, _barW;
        private static Rect _glowLabel, _glowPreview;

        /// <summary>The glow colour row: label, the 12 swatches, a preview of the current colour, the hex box, Reset.</summary>
        private static void LayoutGlow(Rect row)
        {
            float size = GiltFrameTheme.S(26f), gap = GiltFrameTheme.S(4f);
            float x = row.x;
            float cy = row.y + (row.height - size) * 0.5f;
            _glowLabel = new Rect(x, row.y, GiltFrameTheme.S(120f), row.height);
            x += _glowLabel.width;
            for (int i = 0; i < SwatchRects.Length; i++)
            {
                SwatchRects[i] = new Rect(x, cy, size, size);
                x += size + gap;
            }
            x += GiltFrameTheme.S(10f);
            _glowPreview = new Rect(x, cy, size, size);
            x += size + GiltFrameTheme.S(8f);
            _hexRect = new Rect(x, cy - GiltFrameTheme.S(2f), GiltFrameTheme.S(100f), size + GiltFrameTheme.S(4f));
            x += _hexRect.width + GiltFrameTheme.S(8f);
            _resetRect = new Rect(x, cy - GiltFrameTheme.S(2f), GiltFrameTheme.S(80f), size + GiltFrameTheme.S(4f));
        }

        private static RuneDef HitRune(Vector2 m, out Rect rect)
        {
            foreach (Hit h in RuneHits)
                if (h.Rect.Contains(m)) { rect = h.Rect; return h.Rune; }
            rect = default;
            return null;
        }

        private static int SlotAt(Vector2 m)
        {
            for (int i = 0; i < SlotRects.Length; i++)
                if (SlotRects[i].Contains(m)) return i;
            return -1;
        }

        private static void RefreshColumns()
        {
            if (_columnsFrame == Time.frameCount) return;
            _columnsFrame = Time.frameCount;
            for (int c = 0; c < 3; c++)
            {
                Columns[c].Clear();
                // OfAett already hides a Wastes spell when The Wastes is not installed.
                Columns[c].AddRange(RuneCatalog.OfAett((Aett)c).OrderBy(x => x.Tier).ThenBy(x => System.Array.IndexOf(RuneCatalog.All, x)));
            }
        }

        // ---- input -------------------------------------------------------------------------------------------

        private static void HandleInput(Event e, Player player, ItemDrop.ItemData book, int visibleRows, int maxRows)
        {
            Vector2 m = e.mousePosition;
            switch (e.type)
            {
                case EventType.ScrollWheel:
                    if (_colsRect.Contains(m) && maxRows > visibleRows)
                    {
                        _scrollRow = Mathf.Clamp(_scrollRow + (e.delta.y > 0f ? 1 : -1), 0, maxRows - visibleRows);
                        e.Use();
                    }
                    break;

                case EventType.MouseDown:
                    if (e.button != 0) break;
                    // Anything pressed outside the hex box takes the keyboard back from it.
                    if (!_hexRect.Contains(m)) GUIUtility.keyboardControl = 0;
                    RuneDef pressed = HitRune(m, out _);
                    if (pressed != null)
                    {
                        _dragRune = pressed.Id;
                        _dragFrom = m;
                        _dragging = false;
                        _detailRune = pressed.Id;
                        e.Use();
                    }
                    else
                    {
                        int s = SlotAt(m);
                        string[] loadout = ItemRunes.GetLoadout(book);
                        if (s >= 0 && !string.IsNullOrEmpty(loadout[s])) { _detailRune = loadout[s]; e.Use(); }
                    }
                    break;

                case EventType.MouseDrag:
                    if (_dragRune != null && !_dragging && (m - _dragFrom).sqrMagnitude > GiltFrameTheme.S(6f) * GiltFrameTheme.S(6f))
                        _dragging = true;
                    if (_dragRune != null) e.Use();
                    break;

                case EventType.MouseUp:
                    if (e.button == 0 && _dragRune != null)
                    {
                        RuneDef r = RuneCatalog.Get(_dragRune);
                        bool wasDrag = _dragging;
                        _dragRune = null;
                        _dragging = false;
                        if (r != null)
                        {
                            if (wasDrag)
                            {
                                int slot = SlotAt(m);
                                if (slot >= 0) Equip(player, book, r, slot);
                            }
                            else if (HitRune(m, out _) == r) ClickRune(player, book, r);
                        }
                        e.Use();
                    }
                    else if (e.button == 1)
                    {
                        int slot = SlotAt(m);
                        if (slot >= 0)
                        {
                            ItemRunes.SetLoadoutSlot(book, slot, "");   // right-click a slot clears it
                            e.Use();
                            break;
                        }
                        RuneDef over = HitRune(m, out _);
                        if (over != null)
                        {
                            CastRune(player, over);
                            e.Use();
                        }
                    }
                    break;
            }
        }

        // ---- drawing -----------------------------------------------------------------------------------------

        private static Color Dim(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

        /// <summary>The rune's glyph from Core's atlas (cell = RuneGlyphs.IndexOf, 6x6; the texture is uploaded bottom-up).</summary>
        private static void DrawGlyph(Rect r, string runeId, Color tint)
        {
            int i = RuneGlyphs.IndexOf(runeId);
            if (i < 0) return;
            Texture2D atlas = RuneMaterials.Atlas;
            if (atlas == null) return;
            int col = i % RuneRaster.Columns, row = i / RuneRaster.Columns;
            float cw = 1f / RuneRaster.Columns, ch = 1f / RuneRaster.Rows;
            Color prev = GUI.color;
            GUI.color = tint;
            GUI.DrawTextureWithTexCoords(r, atlas, new Rect(col * cw, 1f - (row + 1) * ch, cw, ch));
            GUI.color = prev;
        }

        private static void DrawSlots(Event e, string[] loadout)
        {
            for (int i = 0; i < ItemRunes.LoadoutSlots; i++)
            {
                Rect r = SlotRects[i];
                RuneDef rune = RuneCatalog.Get(loadout[i]);
                bool drop = _dragging && r.Contains(e.mousePosition);
                string name = rune != null ? L(rune.NameToken) : "";
                string text = $"<color={GiltFrameTheme.HexMuted}>{RunicKeys.Slot(i)}</color>\n" + (rune != null
                    ? $"<color={Hex(UIFeature.AettColor(rune.Aett))}><b>{rune.Label}</b></color>\n{name}"
                    : $"<color={GiltFrameTheme.HexMuted}>{L("$runic_ui_empty")}</color>");
                GUIStyle style = drop || (rune != null && rune.Id == _detailRune) ? _cellOn : _cell;
                style.Draw(r, new GUIContent(text), r.Contains(e.mousePosition), false, false, false);
                if (rune != null)
                {
                    float g = r.height - GiltFrameTheme.S(14f);
                    DrawGlyph(new Rect(r.x + GiltFrameTheme.S(8f), r.y + (r.height - g) * 0.5f, g, g), rune.Id, UIFeature.AettColor(rune.Aett));
                }
            }
        }

        private static void DrawColumns(Event e, Player player, HashSet<string> learned, string[] loadout, int visibleRows, int maxRows)
        {
            for (int c = 0; c < 3; c++)
            {
                Aett aett = (Aett)c;
                float x = _colsRect.x + c * (_colW + GiltFrameTheme.S(8f));
                int level = AettSkills.Level(player, aett);
                GUI.Label(new Rect(x, _colsRect.y, _colW, GiltFrameTheme.S(28f)),
                    $"<color={Hex(UIFeature.AettColor(aett))}>{UIFeature.AettName(aett)}</color>  " +
                    $"<color={GiltFrameTheme.HexMuted}>{L("$runic_ui_skill")} {level}</color>", _header);
            }

            foreach (Hit h in RuneHits)
                DrawRuneRow(e, player, h.Rect, h.Rune, learned.Contains(h.Rune.Id), loadout);

            if (maxRows > visibleRows)
            {
                // A thin track + thumb at the right edge: the list scrolls by whole rows with the mouse wheel.
                float top = _colsRect.y + GiltFrameTheme.S(30f);
                float trackH = visibleRows * (_rowH + GiltFrameTheme.S(2f));
                Rect track = new Rect(_colsRect.xMax - _barW + GiltFrameTheme.S(2f), top, GiltFrameTheme.S(4f), trackH);
                GiltFrameTheme.DrawFill(track, new Color(0f, 0f, 0f, 0.4f));
                float thumbH = Mathf.Max(GiltFrameTheme.S(18f), trackH * visibleRows / maxRows);
                float t = maxRows - visibleRows > 0 ? _scrollRow / (float)(maxRows - visibleRows) : 0f;
                GiltFrameTheme.DrawFill(new Rect(track.x, track.y + (trackH - thumbH) * t, track.width, thumbH), GiltFrameTheme.Metal(0.8f));
            }
        }

        private static void DrawRuneRow(Event e, Player player, Rect row, RuneDef r, bool isLearned, string[] loadout)
        {
            bool canUse = isLearned && AettSkills.CanUse(player, r);
            int slot = System.Array.IndexOf(loadout, r.Id);

            string state;
            if (!isLearned) state = $"<color={GiltFrameTheme.HexMuted}>{L("$runic_ui_unknown")}</color>";
            else if (!canUse) state = $"<color={GiltFrameTheme.HexLocked}>{L("$runic_ui_needs")} {AettSkills.RequiredLevel(r.Tier)}</color>";
            else if (slot >= 0) state = $"<color={GiltFrameTheme.HexOpen}>{RunicKeys.Slot(slot)}</color>";
            else state = $"<color={GiltFrameTheme.HexOpen}>{L("$runic_ui_ready")}</color>";

            // Line 1: the rune (a bind-rune shows its two parents, "Thurisaz+Fehu"). Line 2: its spell and where it stands.
            string name = isLearned ? L(r.NameToken) : "???";
            string label = $"<b>{r.Label}</b>  <color={GiltFrameTheme.HexMuted}>T{r.Tier}</color>\n{name}  {state}";

            bool dragged = _dragging && _dragRune == r.Id;
            GUIStyle style = r.Id == _detailRune ? _cellOn : _cell;
            style.Draw(row, new GUIContent(label), row.Contains(e.mousePosition) && !_dragging, false, false, false);

            float g = row.height - GiltFrameTheme.S(8f);
            Color ink = canUse ? UIFeature.AettColor(r.Aett) : Dim(UIFeature.AettColor(r.Aett), isLearned ? 0.55f : 0.3f);
            if (dragged) ink.a = 0.5f;
            DrawGlyph(new Rect(row.x + GiltFrameTheme.S(6f), row.y + (row.height - g) * 0.5f, g, g), r.Id, ink);
        }

        private static void DrawDetail(Rect rect)
        {
            RuneDef r = RuneCatalog.Get(_detailRune);
            if (r == null)
            {
                GUI.Label(rect, $"<color={GiltFrameTheme.HexMuted}>{L("$runic_ui_pick")}</color>", _detail);
                return;
            }
            GiltFrameTheme.DrawRule(new Rect(rect.x, rect.y - GiltFrameTheme.S(2f), rect.width, 1f));
            string cd = r.Cooldown == CooldownClass.Short ? "S" : r.Cooldown == CooldownClass.Medium ? "M" : "L";
            string biome = L(r.BiomeToken);
            string extra = (r.ArmorOk ? "  " + L("$runic_ui_armor_ok") : "");
            GUI.Label(rect,
                $"<color={Hex(UIFeature.AettColor(r.Aett))}><b>{r.Label}</b></color> — {L(r.NameToken)}  " +
                $"<color={GiltFrameTheme.HexMuted}>T{r.Tier} · {biome} · {cd}{extra}</color>\n" +
                $"{L("$runic_ui_spell")}: {L(r.SpellTextToken)}\n" +
                $"{L("$runic_ui_burst")}: {L(r.BurstTextToken)}",
                _detail);
        }

        private static void DrawGhost(Event e)
        {
            if (!_dragging) return;
            RuneDef r = RuneCatalog.Get(_dragRune);
            if (r == null) return;
            Vector2 m = e.mousePosition;
            float w = GiltFrameTheme.S(190f), h = GiltFrameTheme.S(34f);
            var rect = new Rect(m.x + GiltFrameTheme.S(12f), m.y + GiltFrameTheme.S(8f), w, h);
            _ghost.Draw(rect, new GUIContent($"<color={Hex(UIFeature.AettColor(r.Aett))}><b>{r.Label}</b></color>"), false, false, false, false);
            DrawGlyph(new Rect(rect.x + GiltFrameTheme.S(4f), rect.y + GiltFrameTheme.S(3f), h - GiltFrameTheme.S(6f), h - GiltFrameTheme.S(6f)),
                r.Id, UIFeature.AettColor(r.Aett));
        }

        // ---- glow colour row (DESIGN.md §3c) ----------------------------------------------------------------

        private static void HandleGlowInput(Event e, Player player)
        {
            if (e.type != EventType.MouseUp || e.button != 0 || _dragRune != null && _dragging) return;
            Vector2 m = e.mousePosition;
            for (int i = 0; i < SwatchRects.Length; i++)
                if (SwatchRects[i].Contains(m))
                {
                    RunicGlowColor.Set(player, RunicGlowColor.Swatches[i]);
                    _hexShownFor = null;
                    GUIUtility.keyboardControl = 0;
                    e.Use();
                    return;
                }
            if (_resetRect.Contains(m))
            {
                RunicGlowColor.Reset(player);
                _hexShownFor = null;
                GUIUtility.keyboardControl = 0;
                e.Use();
            }
        }

        private static void DrawGlowRow(Player player, bool repaint)
        {
            float s = GiltFrameTheme.S(1f);
            Color current = RunicGlowColor.Saved(player);
            // Keep the box in step with the saved colour unless the player is typing in it.
            string saved = ColorUtility.ToHtmlStringRGB(current);
            bool typing = GUI.GetNameOfFocusedControl() == HexControl;
            _hexFocused = typing;
            if (!typing && _hexShownFor != saved) { _hex = saved; _hexShownFor = saved; }

            if (repaint)
            {
                GUI.Label(_glowLabel, L("$runic_ui_glow"), _header);
                for (int i = 0; i < SwatchRects.Length; i++)
                {
                    Color c = RunicGlowColor.Swatches[i];
                    GiltFrameTheme.DrawFill(SwatchRects[i], c);
                    bool on = ColorUtility.ToHtmlStringRGB(c) == saved;
                    GiltFrameTheme.DrawOutline(SwatchRects[i], on ? GiltFrameTheme.GoldBright : new Color(0f, 0f, 0f, 0.7f), on ? 2f * s : 1f * s);
                }
                GiltFrameTheme.DrawFill(_glowPreview, current);
                GiltFrameTheme.DrawOutline(_glowPreview, GiltFrameTheme.Metal(0.9f), 1f * s);
                // 9L trap 8: the word is as long as its language makes it ("Zurücksetzen" ran past a fixed 80 px), so the button
                // grows to fit it; the click test reads the same rect.
                var resetText = new GUIContent(L("$runic_ui_reset"));
                _resetRect.width = Mathf.Max(GiltFrameTheme.S(80f), _resetStyle.CalcSize(resetText).x + GiltFrameTheme.S(16f));
                _resetStyle.Draw(_resetRect, resetText, _resetRect.Contains(Event.current.mousePosition), false, false, false);
            }

            // The hex box: any valid #RRGGBB applies at once (RunicGlowColor.Set saves it with the character and publishes it
            // to every peer).
            GUI.SetNextControlName(HexControl);
            string typed = GUI.TextField(_hexRect, _hex, 7, GiltFrameTheme.Field);
            if (typed != _hex)
            {
                _hex = typed;
                if (RunicGlowColor.TryParseHex(typed, out Color parsed) && ColorUtility.ToHtmlStringRGB(parsed) != saved)
                {
                    RunicGlowColor.Set(player, parsed);
                    _hexShownFor = ColorUtility.ToHtmlStringRGB(parsed);
                }
            }
        }

        // ---- styles ------------------------------------------------------------------------------------------

        private static void EnsureStyles()
        {
            // Rebuild whenever the theme rebuilds (pattern 33, MASTER_IMPLEMENTATIONS; TerroritySmellatory
            // UI/TerritoryPanel.cs EnsureStyles): EnsureBuilt makes a NEW Button instance on every rebuild, which
            // catches a scale, font, colour or frame change - a font-size key missed all but the first.
            if (_cell != null && ReferenceEquals(_themeButton, GiltFrameTheme.Button)) return;
            _themeButton = GiltFrameTheme.Button;

            _cell = new GUIStyle(GiltFrameTheme.Button)
            {
                alignment = TextAnchor.MiddleLeft, richText = true, wordWrap = false, clipping = TextClipping.Clip,
                padding = new RectOffset(Mathf.RoundToInt(GiltFrameTheme.S(44f)), Mathf.RoundToInt(GiltFrameTheme.S(6f)),
                    Mathf.RoundToInt(GiltFrameTheme.S(2f)), Mathf.RoundToInt(GiltFrameTheme.S(2f))),
                margin = new RectOffset(0, 0, 0, 0),
            };
            _cellOn = new GUIStyle(_cell);
            _cellOn.normal = _cellOn.active;
            _cellOn.hover = _cellOn.active;
            _cellOn.fontStyle = FontStyle.Bold;
            _header = new GUIStyle(GiltFrameTheme.Header) { richText = true, alignment = TextAnchor.MiddleLeft };
            _detail = new GUIStyle(GiltFrameTheme.Value) { richText = true, wordWrap = true, alignment = TextAnchor.UpperLeft };
            _ghost = new GUIStyle(_cellOn)
            {
                padding = new RectOffset(Mathf.RoundToInt(GiltFrameTheme.S(34f)), Mathf.RoundToInt(GiltFrameTheme.S(6f)), 0, 0),
            };
            _resetStyle = new GUIStyle(GiltFrameTheme.Button) { alignment = TextAnchor.MiddleCenter, margin = new RectOffset(0, 0, 0, 0) };

            _rowH = Mathf.Max(GiltFrameTheme.S(38f), Mathf.Ceil(_cell.CalcHeight(new GUIContent("Ag\nAg"), 300f)));
        }

        internal static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);
    }
}
