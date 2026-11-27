using System.Collections.Generic;
using UnityEngine;

namespace Wub_Runic.Core
{
    /// <summary>
    /// 0.2.0: screen rects shared between features that must not reference each other (FEATURES.md rule 1): the Inscribe
    /// panel (Inscriptions) and the HUD spell bar (UI) each publish where they are drawn and read the other's, so they can
    /// stay out of each other's way. IMGUI screen coordinates (x, y down). Replaces the hidden-GameObject mailbox the
    /// gear-ui pass used as a stopgap. Keys in use: "InscribePanel", "SpellBar".
    /// </summary>
    public static class RunicUiLayout
    {
        private static readonly Dictionary<string, Rect> Rects = new Dictionary<string, Rect>();

        /// <summary>Publish this key's rect, or withdraw it when <paramref name="valid"/> is false.</summary>
        public static void Publish(string key, bool valid, Rect r)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (valid) Rects[key] = r;
            else Rects.Remove(key);
        }

        public static bool TryRead(string key, out Rect r)
        {
            r = default;
            return !string.IsNullOrEmpty(key) && Rects.TryGetValue(key, out r);
        }
    }
}
