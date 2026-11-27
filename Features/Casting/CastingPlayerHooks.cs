using System;
using HarmonyLib;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Casting
{
    /// <summary>
    /// Local-player hooks: spell-key polling (Player.Update) and hotbar suppression (Player.UseHotbarItem).
    /// Cooldowns, learned runes and aett levels are server-owned (DESIGN.md §7b): Core keeps the mirror and copies
    /// the levels into vanilla Skills, so there is nothing to tick, load or save here.
    /// </summary>
    [HarmonyPatch]
    public static class CastingPlayerHooks
    {
        /// <summary>True only while the LOCAL player's Player.Update body runs. The hotbar suppression keys
        /// off this so HotkeyBar's gamepad "JoyHotbarUse" and touch double-tap callers stay untouched.</summary>
        private static bool _inLocalUpdate;

        // ---- Player.Update -----------------------------------------------------------------------------

        [HarmonyPatch(typeof(Player), nameof(Player.Update))]
        [HarmonyPrefix]
        private static void Player_Update_Prefix(Player __instance)
        {
            if (__instance == null || __instance != Player.m_localPlayer) return;
            _inLocalUpdate = true;
        }

        [HarmonyPatch(typeof(Player), nameof(Player.Update))]
        [HarmonyPostfix]
        private static void Player_Update_Postfix(Player __instance)
        {
            _inLocalUpdate = false;
            if (__instance == null || __instance != Player.m_localPlayer) return;
            try
            {
                CastInput.Poll(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: casting update failed: " + ex);
            }
        }

        /// <summary>Clears the flag even if vanilla's Update throws.</summary>
        [HarmonyPatch(typeof(Player), nameof(Player.Update))]
        [HarmonyFinalizer]
        private static Exception Player_Update_Finalizer(Exception __exception)
        {
            _inLocalUpdate = false;
            return __exception;
        }

        // ---- Hotbar suppression (DESIGN.md §2, §9.21) -------------------------------------------------

        /// <summary>
        /// Player.Update fires UseHotbarItem(i) on plain Hotbar{i} with no modifier check (1.0.21 Player.cs:1003).
        /// Skip hotbar slot i (1..4) only while spell slot i's own shortcut is pressed and a spellbook is
        /// equipped, and ONLY for the call from the local player's own Update: HotkeyBar.Update (gamepad
        /// JoyHotbarUse) and HotkeyBar.ElementClicked (touch) also call it.
        /// </summary>
        [HarmonyPatch(typeof(Player), nameof(Player.UseHotbarItem))]
        [HarmonyPrefix]
        private static bool Player_UseHotbarItem_Prefix(Player __instance, int index)
        {
            try
            {
                if (!_inLocalUpdate || __instance != Player.m_localPlayer) return true;
                if (!CastInput.SlotShortcutHeld(index)) return true;
                return ItemRunes.EquippedSpellbook(__instance) == null;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: hotbar suppression check failed: " + ex);
                return true;
            }
        }

        // ---- Legacy save data -------------------------------------------------------------------------

        /// <summary>Drops the pre-authority cooldown key (RunicIds.PlayerCooldowns) from the character file:
        /// nothing reads it any more, the server's record holds the cooldowns.</summary>
        [HarmonyPatch(typeof(Player), nameof(Player.Load))]
        [HarmonyPostfix]
        private static void Player_Load_Postfix(Player __instance)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer || __instance.m_customData == null) return;
                __instance.m_customData.Remove(RunicIds.PlayerCooldowns);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: removing the legacy cooldown key failed: " + ex);
            }
        }
    }
}
