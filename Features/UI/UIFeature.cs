using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.UI
{
    /// <summary>
    /// The spellbook window (gilt-frame IMGUI, DESIGN.md §2) and the HUD spell bar (uGUI under hudroot, ported from
    /// BarrkUI QuickBar - see SpellBar). Read-only over Core:
    /// learned runes (PlayerRunes), loadout (ItemRunes), cooldowns (SpellCooldowns), skills (AettSkills),
    /// Runic Charge (player ZDO). The only state it writes is the equipped book's loadout.
    /// </summary>
    public sealed class UIFeature : IRunicFeature
    {
        public string Name => "UI";
        public Type[] PatchTypes => new[] { typeof(StoreGuiVisiblePatch), typeof(PlayerControllerInputPatch), typeof(HudAwakeSpellBarPatch), typeof(GameCameraMouseCapturePatch) };

        internal static ConfigEntry<KeyboardShortcut> BookKey;
        internal static ConfigEntry<bool> ShowSpellBar;
        internal static ConfigEntry<float> BarOffsetX;
        internal static ConfigEntry<float> BarOffsetY;
        internal static ConfigEntry<float> UiScale;

        public void Init()
        {
            BookKey = RunicConfig.Local("UI - Client", "Spellbook Key", new KeyboardShortcut(KeyCode.B, KeyCode.LeftAlt),
                "Opens the spellbook window anywhere (a Runic Spellbook must be equipped in the trinket slot). With the inventory open it closes that first.");
            ShowSpellBar = RunicConfig.Local("UI - Client", "Show Spell Bar", true,
                "Show the 4-slot spell bar while a spellbook is equipped.");
            // Canvas units (the HUD canvas is 1920x1080 at any 16:9 resolution), from the bottom-centre of the screen to
            // the bar's bottom-centre. New keys: the old "Spell Bar X/Y" screen fractions put the bar on the stamina bar.
            BarOffsetX = RunicConfig.Local("UI - Client", "Spell Bar Offset X", 0f,
                "Spell bar position: canvas units right of the screen's bottom-centre (the HUD canvas is 1920 wide). " +
                "Easier: open the inventory and drag the bar; it is saved here. Right-click it there to reset. " +
                "If you move the bar with VikingOS's layout editor (F10) instead, leave this at 0.");
            BarOffsetY = RunicConfig.Local("UI - Client", "Spell Bar Offset Y", SpellBar.DefaultOffsetY,
                "Spell bar position: canvas units up from the bottom of the screen to the bar's lower edge (the HUD canvas is " +
                "1080 tall). The default clears the stamina/eitr bars, the action progress bar and the mount panel.");
            UiScale = RunicConfig.Local("UI - Client", "UI Scale", 1f,
                "Scale for the spellbook window and spell bar.");
            BarOffsetX.SettingChanged += (_, __) => SpellBar.ApplyPlacement();
            BarOffsetY.SettingChanged += (_, __) => SpellBar.ApplyPlacement();
            UiScale.SettingChanged += (_, __) => SpellBar.ApplyPlacement();

            // The book's key label for the spellbook footer and anything else that names it (RunicKeys, Core).
            RunicKeys.BookLabel = KeyLabel(BookKey.Value);
            BookKey.SettingChanged += (_, __) => RunicKeys.BookLabel = KeyLabel(BookKey.Value);

            Words.Register();

            // No UI at all on a headless machine (dedicated server): IMGUI calls there crash natively (see SpellbookWindow._dropFocus).
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Plugin.Log.LogInfo("Runic UI: headless, no spellbook window or spell bar.");
                return;
            }

            var host = new GameObject("Runic_UIHost");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.hideFlags = HideFlags.HideAndDontSave;
            host.AddComponent<RunicUIHost>();
        }

        /// <summary>Aett identity colours (DESIGN.md §4): gold/green, ice-blue/white, crimson/iron.</summary>
        internal static Color AettColor(Aett aett)
        {
            switch (aett)
            {
                case Aett.Freyr: return new Color(0.86f, 0.80f, 0.36f, 1f);
                case Aett.Heimdall: return new Color(0.66f, 0.86f, 1.00f, 1f);
                default: return new Color(0.86f, 0.28f, 0.22f, 1f);
            }
        }

        internal static string AettName(Aett aett) => Localization.instance.Localize(RunicIds.SkillToken(aett));

        /// <summary>"Alt+B" from a shortcut: modifiers short and deduplicated (Left/Right Alt both read "Alt"), digits
        /// bare. Same idea as BarrkUI QuickBar.Short (QuickBar.cs:98), in the "Alt+1" form DESIGN.md §2 uses.</summary>
        internal static string KeyLabel(KeyboardShortcut k)
        {
            if (k.MainKey == KeyCode.None) return "";
            var parts = new List<string>();
            foreach (KeyCode m in k.Modifiers)
            {
                string n = ModifierName(m);
                if (!parts.Contains(n)) parts.Add(n);
            }
            parts.Add(MainKeyName(k.MainKey));
            return string.Join("+", parts);
        }

        private static string ModifierName(KeyCode m)
        {
            switch (m)
            {
                case KeyCode.LeftAlt: case KeyCode.RightAlt: case KeyCode.AltGr: return "Alt";
                case KeyCode.LeftControl: case KeyCode.RightControl: return "Ctrl";
                case KeyCode.LeftShift: case KeyCode.RightShift: return "Shift";
                case KeyCode.LeftCommand: case KeyCode.RightCommand: return "Cmd";
                default: return MainKeyName(m);
            }
        }

        private static string MainKeyName(KeyCode k)
        {
            if (k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9) return ((int)(k - KeyCode.Alpha0)).ToString();
            if (k >= KeyCode.Keypad0 && k <= KeyCode.Keypad9) return "Num" + (int)(k - KeyCode.Keypad0);
            return k.ToString();
        }
    }

    /// <summary>Drives the window and bar. Input tokens/toggles from Update, the window from OnGUI
    /// (UIFocus gotcha 3: Update runs before OnGUI, so a toggle raised mid-draw is a frame late), the HUD bar's
    /// refresh from LateUpdate (BarrkUI QuickBar.LateUpdate).</summary>
    internal sealed class RunicUIHost : MonoBehaviour
    {
        private float _barErrorUntil;

        private void Update()
        {
            try { SpellbookWindow.Tick(); }
            catch (Exception ex) { Plugin.Log.LogError("Runic UI: spellbook tick failed: " + ex); SpellbookWindow.Close(); }
        }

        private void LateUpdate()
        {
            SpellbookWindow.EnforceCursor();   // again after every other LateUpdate that might have re-locked it
            if (Time.unscaledTime < _barErrorUntil) return;
            try { SpellBar.LateUpdate(); }
            catch (Exception ex)
            {
                // Back off rather than log every frame.
                _barErrorUntil = Time.unscaledTime + 10f;
                Plugin.Log.LogError("Runic UI: spell bar refresh failed: " + ex);
            }
        }

        private void OnGUI()
        {
            try { SpellBar.OnGUI(); }
            catch (Exception ex) { Plugin.Log.LogError("Runic UI: spell bar drag failed: " + ex); }
            try
            {
                SpellbookWindow.OnGUI();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic UI: draw failed: " + ex);
                SpellbookWindow.Close();
            }
        }
    }

    /// <summary>Builds the spell bar under the HUD's root as the HUD wakes (BarrkUI QuickBar.Hud_Awake_Postfix).</summary>
    [HarmonyPatch(typeof(Hud), "Awake")]
    internal static class HudAwakeSpellBarPatch
    {
        private static void Postfix(Hud __instance)
        {
            try { SpellBar.Build(__instance); }
            catch (Exception ex) { Plugin.Log.LogWarning("Runic UI: could not build the spell bar (non-fatal). " + ex.Message); }
        }
    }

    /// <summary>
    /// Makes the open spellbook count as an open shop, so vanilla's own StoreGui.IsVisible checks stop
    /// movement, mouse look and attacks, free the cursor, and keep Esc from opening the pause menu
    /// (TerroritySmellatory / Njord Harbourmaster trick). Visible for one extra frame after closing, as
    /// vanilla's StoreGui is, so the Esc that closes the book doesn't also pop the menu.
    /// </summary>
    [HarmonyPatch(typeof(StoreGui), nameof(StoreGui.IsVisible))]
    internal static class StoreGuiVisiblePatch
    {
        private static void Postfix(ref bool __result)
        {
            if (SpellbookWindow.IsOpen || Time.frameCount - SpellbookWindow.ClosedFrame <= 1) __result = true;
        }
    }

    /// <summary>
    /// The store trick doesn't stop keyboard movement: PlayerController.TakeInput only checks StoreGui while a
    /// gamepad is active, and Jump isn't gated (review 2026-11-17). Block it outright while the book is open.
    /// </summary>
    [HarmonyPatch(typeof(PlayerController), "TakeInput")]
    internal static class PlayerControllerInputPatch
    {
        private static void Postfix(ref bool __result)
        {
            // Also the frame after it closes (StoreGui.IsVisible stays true that long): the click that closed it must not swing.
            if (SpellbookWindow.IsOpen || Time.frameCount - SpellbookWindow.ClosedFrame <= 1) __result = false;
        }
    }

    /// <summary>
    /// GameCamera.UpdateMouseCapture locks and hides the cursor unless a window it knows by name is open (1.0.31
    /// GameCamera.cs 185-206). The open book counts as a shop (StoreGuiVisiblePatch), which already lands in its "free the
    /// cursor" branch, but the book does not rely on that alone: after vanilla's decision (and any other mod's postfix: ours
    /// runs last) it frees and shows the cursor again whenever it is open.
    /// </summary>
    [HarmonyPatch(typeof(GameCamera), nameof(GameCamera.UpdateMouseCapture))]
    internal static class GameCameraMouseCapturePatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix()
        {
            SpellbookWindow.EnforceCursor();
        }
    }

    internal static class Words
    {
        internal static void Register()
        {
            RunicWords.Add("$runic_ui_book_title", "Runic Spellbook");
            RunicWords.Add("$runic_ui_need_book", "Equip a Runic Spellbook in your trinket slot");
            RunicWords.Add("$runic_ui_slots", "Prepared spells — click or drag a ready rune here, or hover it and press 1-4. Right-click a slot to clear it");
            RunicWords.Add("$runic_ui_slot", "Slot");
            RunicWords.Add("$runic_ui_empty", "empty");
            RunicWords.Add("$runic_ui_bar_move_hint", "Drag to move. Right-click to reset.");
            RunicWords.Add("$runic_ui_bar_held", "Placed by another layout mod (VikingOS: F10).");
            RunicWords.Add("$runic_ui_glow", "Glow colour");
            RunicWords.Add("$runic_ui_reset", "Reset");
            RunicWords.Add("$runic_ui_pick", "Hover a rune and press 1-4, click it, or drag it to a slot. Right-click a ready rune to cast it.");
            RunicWords.Add("$runic_ui_armor_ok", "· armor");
            RunicWords.Add("$runic_ui_cannot_slot", "Learn the rune and reach its skill level to prepare it");
            RunicWords.Add("$runic_ui_cannot_cast", "You can't cast that rune yet");
            RunicWords.Add("$runic_ui_cooldown", "is ready in");
            RunicWords.Add("$runic_ui_skill", "skill");
            RunicWords.Add("$runic_ui_unknown", "not learned");
            RunicWords.Add("$runic_ui_needs", "needs skill");
            RunicWords.Add("$runic_ui_ready", "ready");
            RunicWords.Add("$runic_ui_spell", "Spell");
            RunicWords.Add("$runic_ui_burst", "Inscribed");
            RunicWords.Add("$runic_ui_footer", "Right-click a ready rune to cast it. Cast with {1}. {0} or Esc closes.");
            RunicWords.Add("$runic_ui_charge", "Charge");

            // Fallback English for spell names (RuneDef.NameToken). Spell features may override.
            foreach (RuneDef r in RuneCatalog.All)
                RunicWords.Add(r.NameToken, r.SpellName);
        }
    }
}
