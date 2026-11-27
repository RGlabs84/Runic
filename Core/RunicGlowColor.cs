using System.Globalization;
using UnityEngine;

namespace Wub_Runic.Core
{
    /// <summary>
    /// 0.2.0: ONE glow colour per player for ALL their inscribed gear (armor, weapons, bows, shields: the charge glow,
    /// the burst flare, the class-set sparks), whatever runes are on it (owner decision 2026-11-27: "no blue head with
    /// red chest and purple pants"). The player picks it in the spellbook. Saved with the character
    /// (<see cref="RunicIds.PlayerGlowColor"/> in Player.m_customData) and published on the player's ZDO
    /// (<see cref="RunicIds.ZdoGlowColor"/>) so every peer draws the wearer's choice, not its own.
    /// Rendering code reads <see cref="For"/>; it never uses an aett colour for gear glow.
    /// </summary>
    public static class RunicGlowColor
    {
        /// <summary>Runic gold, the default until a player picks.</summary>
        public static readonly Color Default = new Color(1f, 0.78f, 0.30f);

        private static readonly int ZdoHash = RunicIds.ZdoGlowColor.GetStableHashCode();
        private const int SetFlag = 0x1000000;

        /// <summary>The 12 spellbook swatches (the picker also takes any hex). Includes the three aett colours.</summary>
        public static readonly Color[] Swatches =
        {
            Default,                                   // Runic gold
            new Color(0.80f, 0.86f, 0.32f),            // Freyr gold-green
            new Color(0.55f, 0.85f, 1.00f),            // Heimdall ice-blue
            new Color(0.95f, 0.25f, 0.30f),            // Tyr crimson
            new Color(1.00f, 1.00f, 1.00f),            // white
            new Color(0.70f, 0.45f, 1.00f),            // violet
            new Color(1.00f, 0.50f, 0.15f),            // ember
            new Color(0.35f, 1.00f, 0.45f),            // green
            new Color(0.20f, 0.55f, 1.00f),            // deep blue
            new Color(1.00f, 0.45f, 0.80f),            // rose
            new Color(0.30f, 0.95f, 0.90f),            // teal
            new Color(0.75f, 0.75f, 0.80f),            // silver
        };

        /// <summary>The colour to draw for this character's gear: the ZDO value (any peer), else the default.</summary>
        public static Color For(Character c)
        {
            ZDO zdo = c != null && c.m_nview != null && c.m_nview.IsValid() ? c.m_nview.GetZDO() : null;
            if (zdo == null) return Default;
            int v = zdo.GetInt(ZdoHash);
            return (v & SetFlag) != 0 ? FromRgb(v & 0xFFFFFF) : Default;
        }

        /// <summary>The local player's saved choice (Default if none).</summary>
        public static Color Saved(Player p)
        {
            if (p?.m_customData != null && p.m_customData.TryGetValue(RunicIds.PlayerGlowColor, out string hex) && TryParseHex(hex, out Color c))
                return c;
            return Default;
        }

        /// <summary>Pick a colour for the local player: saved with the character and published to every peer.</summary>
        public static void Set(Player p, Color c)
        {
            if (p == null || p.m_customData == null) return;
            p.m_customData[RunicIds.PlayerGlowColor] = ColorUtility.ToHtmlStringRGB(c);
            Publish(p);
        }

        /// <summary>Back to the default colour.</summary>
        public static void Reset(Player p)
        {
            if (p?.m_customData == null) return;
            p.m_customData.Remove(RunicIds.PlayerGlowColor);
            Publish(p);
        }

        /// <summary>Owner only: write the saved choice to the player's ZDO (call on spawn / equipment setup; cheap,
        /// writes only on change).</summary>
        public static void Publish(Player p)
        {
            if (p == null || p.m_nview == null || !p.m_nview.IsValid() || !p.m_nview.IsOwner()) return;
            int v = 0;
            if (p.m_customData != null && p.m_customData.TryGetValue(RunicIds.PlayerGlowColor, out string hex) && TryParseHex(hex, out Color c))
                v = SetFlag | ToRgb(c);
            ZDO zdo = p.m_nview.GetZDO();
            if (zdo.GetInt(ZdoHash) != v) zdo.Set(ZdoHash, v);   // DESIGN §9 18: write 0, never RemoveInt
        }

        public static bool TryParseHex(string hex, out Color c)
        {
            c = Default;
            if (string.IsNullOrEmpty(hex)) return false;
            hex = hex.Trim().TrimStart('#');
            if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)) return false;
            c = FromRgb(rgb);
            return true;
        }

        private static int ToRgb(Color c)
            => (Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255) << 16) | (Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255) << 8)
               | Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255);

        private static Color FromRgb(int rgb)
            => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
    }

    /// <summary>
    /// 0.2.0: cast a rune directly (the spellbook's right-click, DESIGN.md §2b) through the same pipeline and server
    /// check as the slot keys. UI must not reference Casting (FEATURES.md rule 1), so Casting registers the handler
    /// in its Init and UI calls <see cref="TryCastRune"/>. The server checks learned / tier / cooldown / book
    /// equipped and does NOT require the rune to be in a slot, so no protocol change.
    /// </summary>
    public static class RunicCasting
    {
        /// <summary>Set by Casting: (player, runeId) → true if a cast request was sent.</summary>
        public static System.Func<Player, string, bool> CastRuneHandler;

        public static bool TryCastRune(Player player, string runeId)
            => CastRuneHandler != null && player != null && !string.IsNullOrEmpty(runeId) && CastRuneHandler(player, runeId);
    }
}
