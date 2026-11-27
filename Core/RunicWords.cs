using System.Collections.Generic;
using HarmonyLib;

namespace Wub_Runic.Core
{
    /// <summary>
    /// English text for every $token. Features call <see cref="Add"/> from Init; a postfix on
    /// Localization.SetupLanguage re-adds them after every language change (SetupLanguage clears the
    /// table). Pattern: YggdrasilsReckoning Registration/LocalizationHook.cs. Item m_name/m_description
    /// must be $tokens: they double as recipe/stack identity.
    /// </summary>
    [HarmonyPatch]
    public static class RunicWords
    {
        private static readonly Dictionary<string, string> English = new Dictionary<string, string>();

        /// <summary>Token with or without the leading '$', e.g. Add("$runic_spellbook", "Runic Spellbook").</summary>
        public static void Add(string token, string english)
        {
            if (string.IsNullOrEmpty(token)) return;
            English[token.TrimStart('$')] = english;
            // Late additions (after the language was set up) still show up.
            global::Localization loc = global::Localization.m_instance;
            if (loc != null) loc.AddWord(token.TrimStart('$'), english);
        }

        [HarmonyPatch(typeof(global::Localization), nameof(global::Localization.SetupLanguage))]
        [HarmonyPostfix]
        private static void SetupLanguage_Postfix(global::Localization __instance)
        {
            try
            {
                foreach (var kv in English)
                    __instance.AddWord(kv.Key, kv.Value);
            }
            catch (System.Exception ex)
            {
                Plugin.Log.LogError("Runic: localization injection failed (names may show raw $tokens). Reason: " + ex);
            }
        }
    }
}
