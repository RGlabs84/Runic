using UnityEngine;

namespace Wub_Runic.Core.Vfx
{
    /// <summary>How runes move on an inscribed item. Each rune has its own motion (DESIGN.md §3 visuals).</summary>
    public enum BladeStyle
    {
        Drip,     // bleed off the steel and fall away (world space, gravity)
        Swirl,    // orbit round the blade's long axis (local space, orbital velocity)
        FlyOff,   // stream off the steel, hard, mostly through a swing (world space, rate over distance)
        Rise,     // float upward like embers (world space, negative gravity)
        Crackle,  // short-lived jittery bursts along the steel (noise + burst intervals)
        Pulse     // waves of runes pushed outward from the blade at intervals
    }

    /// <summary>Aett colours and per-rune visual identity, shared by UI, inscriptions and spells.</summary>
    public static class RuneVisuals
    {
        /// <summary>Primary aett colours (DESIGN.md §4): gold/green, ice-blue/white, crimson/iron.
        /// Kept moderate: the rune material is ADDITIVE, so values near 1 bloom to white quickly.</summary>
        public static Color Primary(Aett aett)
        {
            switch (aett)
            {
                case Aett.Freyr: return new Color(0.78f, 0.66f, 0.20f);
                case Aett.Heimdall: return new Color(0.40f, 0.66f, 0.95f);
                default: return new Color(0.80f, 0.16f, 0.12f);
            }
        }

        /// <summary>Secondary aett colours: green / white / iron-grey, blended in as charge rises.</summary>
        public static Color Secondary(Aett aett)
        {
            switch (aett)
            {
                case Aett.Freyr: return new Color(0.30f, 0.70f, 0.22f);
                case Aett.Heimdall: return new Color(0.80f, 0.86f, 0.92f);
                default: return new Color(0.46f, 0.42f, 0.40f);
            }
        }

        public static Color Primary(string runeId) => Primary(RuneCatalog.Get(runeId)?.Aett ?? Aett.Freyr);

        /// <summary>Each rune's motion on an inscribed item, chosen from its meaning.</summary>
        public static BladeStyle StyleOf(string runeId)
        {
            switch (runeId)
            {
                // Freyr's aett
                case "Thurisaz": return BladeStyle.Crackle;   // lightning
                case "Fehu": return BladeStyle.Rise;          // plenty, warmth
                case "Kenaz": return BladeStyle.Rise;         // torch embers
                case "Uruz": return BladeStyle.FlyOff;        // the charge
                case "Raidho": return BladeStyle.FlyOff;      // the road
                case "Ansuz": return BladeStyle.Pulse;        // the shout
                case "Gebo": return BladeStyle.Swirl;         // the exchange
                case "Wunjo": return BladeStyle.Rise;         // joy
                // Heimdall's aett
                case "Isa": return BladeStyle.Drip;           // meltwater off ice
                case "Eihwaz": return BladeStyle.Swirl;       // the yew's bark wrapping
                case "Nauthiz": return BladeStyle.Rise;       // need-fire
                case "Hagalaz": return BladeStyle.Drip;       // falling hail
                case "Jera": return BladeStyle.Swirl;         // the turning year
                case "Perthro": return BladeStyle.Crackle;    // the cast lot
                case "Algiz": return BladeStyle.Swirl;        // the ward
                case "Sowilo": return BladeStyle.Pulse;       // the sun
                // Tyr's aett
                case "Tiwaz": return BladeStyle.FlyOff;       // the spear
                case "Berkano": return BladeStyle.Rise;       // growth
                case "Laguz": return BladeStyle.Drip;         // water
                case "Ehwaz": return BladeStyle.FlyOff;       // the horse
                case "Mannaz": return BladeStyle.Pulse;       // the kin's cry
                case "Ingwaz": return BladeStyle.Pulse;       // the seed's pulse
                case "Dagaz": return BladeStyle.Crackle;      // the flash of dawn
                case "Othala": return BladeStyle.Swirl;       // the homestead's circle
                default: return BladeStyle.Drip;
            }
        }

        /// <summary>True when there's no GPU (dedicated server, -nographics). Never build visuals there.</summary>
        public static bool Headless =>
            SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;
    }
}
