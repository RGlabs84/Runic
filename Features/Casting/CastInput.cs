using System.Globalization;
using System.Text;
using BepInEx.Configuration;
using UnityEngine;

namespace Wub_Runic.Features.Casting
{
    /// <summary>Keyboard spell keys (Alt+1..4 by default). Gamepad bindings are a later job.</summary>
    internal static class CastInput
    {
        internal static void Poll(Player player)
        {
            if (CastingConfig.SlotKeys == null || CastPipeline.RequestInFlight || !AcceptsInput(player)) return;
            for (int i = 0; i < CastingConfig.SlotKeys.Length; i++)
            {
                if (IsDown(CastingConfig.SlotKeys[i].Value))
                {
                    CastPipeline.TryCast(player, i);
                    return; // one cast per frame
                }
            }
        }

        /// <summary>
        /// True while hotbar index <paramref name="hotbarIndex"/> (1-based, as Player.UseHotbarItem takes it) is
        /// the number of a spell slot whose configured shortcut is held right now: exactly its modifiers AND its
        /// main key, i.e. what makes that spell key fire. Alt+5..8, and digits whose slot was rebound to another
        /// key or modifier, leave the hotbar alone.
        /// </summary>
        internal static bool SlotShortcutHeld(int hotbarIndex)
        {
            ConfigEntry<KeyboardShortcut>[] keys = CastingConfig.SlotKeys;
            if (keys == null || hotbarIndex < 1 || hotbarIndex > keys.Length) return false;
            return IsHeld(keys[hotbarIndex - 1].Value);
        }

        /// <summary>
        /// Vanilla's own gameplay-input gate, Player.TakeInput (chat, console, menus, inventory, map, text input,
        /// dead, cutscene, teleporting), called directly as BarrkUI HallOfArms/Engine/QuickSlots.cs does (the
        /// publicizer exposes it), plus the radial menu, which TakeInput does not cover.
        /// </summary>
        internal static bool AcceptsInput(Player player)
        {
            if (player == null || !player.TakeInput()) return false;
            return !Hud.InRadial();
        }

        // ---- shortcut tests ---------------------------------------------------------------------------
        // Port of ALICE Hotkeys.IsDownExact ("SERVER SIDE ONLY/ALICE/Hotkeys.cs"). BepInEx's KeyboardShortcut
        // IsDown/IsPressed (5.4, ModifierKeyTest) fail while ANY other keyboard key is held, so Alt+1 would never
        // cast while walking (W held). Here: the main key, exactly the configured Shift/Ctrl/Alt (either side),
        // and any other configured modifier held; unrelated keys don't matter.

        internal static bool IsDown(KeyboardShortcut shortcut)
            => shortcut.MainKey != KeyCode.None && Input.GetKeyDown(shortcut.MainKey) && ModifiersMatch(shortcut);

        internal static bool IsHeld(KeyboardShortcut shortcut)
            => shortcut.MainKey != KeyCode.None && Input.GetKey(shortcut.MainKey) && ModifiersMatch(shortcut);

        private static bool ModifiersMatch(KeyboardShortcut shortcut)
        {
            bool wantShift = false, wantCtrl = false, wantAlt = false;
            foreach (KeyCode modifier in shortcut.Modifiers)
            {
                switch (modifier)
                {
                    case KeyCode.LeftShift: case KeyCode.RightShift: wantShift = true; break;
                    case KeyCode.LeftControl: case KeyCode.RightControl: wantCtrl = true; break;
                    case KeyCode.LeftAlt: case KeyCode.RightAlt: wantAlt = true; break;
                    default:
                        if (!Input.GetKey(modifier)) return false;
                        break;
                }
            }
            return Held(KeyCode.LeftShift, KeyCode.RightShift) == wantShift
                   && Held(KeyCode.LeftControl, KeyCode.RightControl) == wantCtrl
                   && Held(KeyCode.LeftAlt, KeyCode.RightAlt) == wantAlt;
        }

        private static bool Held(KeyCode a, KeyCode b) => Input.GetKey(a) || Input.GetKey(b);

        /// <summary>"Alt+1" as a player reads it, modifiers first. Port of ALICE Hotkeys.Describe, with digit keys
        /// shortened (KeyCode.Alpha1 -> "1", Keypad1 -> "Num1") so the defaults match Core RunicKeys.</summary>
        internal static string Describe(KeyboardShortcut shortcut)
        {
            if (shortcut.MainKey == KeyCode.None) return "";
            var sb = new StringBuilder();
            foreach (KeyCode modifier in shortcut.Modifiers)
            {
                switch (modifier)
                {
                    case KeyCode.LeftShift: case KeyCode.RightShift: sb.Append("Shift+"); break;
                    case KeyCode.LeftControl: case KeyCode.RightControl: sb.Append("Ctrl+"); break;
                    case KeyCode.LeftAlt: case KeyCode.RightAlt: sb.Append("Alt+"); break;
                    default: sb.Append(KeyName(modifier)).Append('+'); break;
                }
            }
            return sb.Append(KeyName(shortcut.MainKey)).ToString();
        }

        private static string KeyName(KeyCode key)
        {
            if (key >= KeyCode.Alpha0 && key <= KeyCode.Alpha9)
                return ((int)(key - KeyCode.Alpha0)).ToString(CultureInfo.InvariantCulture);
            if (key >= KeyCode.Keypad0 && key <= KeyCode.Keypad9)
                return "Num" + ((int)(key - KeyCode.Keypad0)).ToString(CultureInfo.InvariantCulture);
            return key.ToString();
        }
    }
}
