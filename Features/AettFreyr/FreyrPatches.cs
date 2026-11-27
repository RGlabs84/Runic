using HarmonyLib;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Freyr's aett Harmony patches (methods sit directly on this type: PatchAll(Type) does not recurse).
    /// Every postfix is guarded: a throw escaping a postfix would break vanilla for everyone.
    /// (The Wunjo cleanse no longer needs a Game.Start registration: it is a Core RunicRpc message registered once
    /// from Init, FEATURES.md "Authority API".)
    /// </summary>
    [HarmonyPatch]
    internal static class FreyrPatches
    {
        private static bool _fearWarned;

        /// <summary>
        /// Ansuz fear. UpdateAI returns true only when this client owns the creature and its AI ran; the
        /// flee then overrides the movement it chose this frame (owner-only, like every AI change).
        /// Priority.Last ON THE METHOD (MASTER_IMPLEMENTATIONS pattern 35: a class-level HarmonyPriority is ignored,
        /// and postfixes run highest priority first), so this flee is the last word after other AI postfixes such
        /// as ShadowsOfMidgard's Priority.Low one, which would otherwise overwrite it.
        /// </summary>
        [HarmonyPatch(typeof(MonsterAI), nameof(MonsterAI.UpdateAI))]
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void MonsterAI_UpdateAI_Postfix(MonsterAI __instance, float dt, bool __result)
        {
            if (!__result) return;
            try
            {
                AnsuzSpell.DriveFear(__instance, dt);
            }
            catch (System.Exception ex)
            {
                if (_fearWarned) return;
                _fearWarned = true;
                Plugin.Log.LogWarning("Runic: Ansuz fear failed on a creature (stagger still works). Reason: " + ex);
            }
        }
    }
}
