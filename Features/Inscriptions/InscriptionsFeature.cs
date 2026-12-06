using System;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Inscriptions
{
    /// <summary>
    /// Inscriptions (DESIGN.md §3, §3b-3d): the Inscribe panel at the Runic station (cost = vanilla requirements, chests
    /// count when a chest mod is present), Runic Charge from hits/blocks with an inscribed item, the armor charge from hits
    /// TAKEN, the bursts when they fill, the rune effects every peer sees (always in the WEARER's chosen colour, never the
    /// aett's; since 0.2.2 the glow on the item's own surface is off unless the local Item Glow setting is on),
    /// the tooltip and slot badges, and carrying the inscription across forge upgrades (trap 10).
    /// Ported from YggdrasilsReckoning/Runecrafting (Imbues, CombatHooks, ImbueSync, ImbueUi, WeaponDress).
    /// </summary>
    public sealed class InscriptionsFeature : IRunicFeature
    {
        public string Name => "Inscriptions";

        public Type[] PatchTypes => new[]
        {
            typeof(RunicCharge),
            typeof(ArmorCharge),
            typeof(InscriptionSync),
            typeof(InscriptionUi),
            typeof(UpgradeCarry),
        };

        // ---- synced (gameplay) ----
        internal static ConfigEntry<int> ShardCount;
        internal static ConfigEntry<int> MaterialCount;
        internal static readonly ConfigEntry<string>[] TierMaterial = new ConfigEntry<string>[9];
        internal static ConfigEntry<int> ParryChargeHits;
        internal static ConfigEntry<int> ArmorHitsToBurst;
        internal static ConfigEntry<float> ArmorBurstPerUpgrade;
        internal static ConfigEntry<string> WastesMaterial;
        internal static ConfigEntry<float> BurstSkillXp;

        // ---- local (visuals) ----
        internal static ConfigEntry<bool> ItemGlow;
        internal static ConfigEntry<float> GlowIntensity;
        internal static ConfigEntry<bool> RuneParticles;

        /// <summary>
        /// 0.2.2 (owner 2026-12-06): OFF by default. The glow lit and tinted the item's own surface (emission on every
        /// material, a metal tint, vanilla's upgrade sheath recoloured, a point light; on armor the whole piece). Almost no
        /// vanilla item has an emission mask, so that lit the WHOLE model, not a rune on it, and washed the item out. The
        /// same lesson as AwayFromHome's Keeper Stone ("no mask, no glow": an unmasked glow reads as an object made of
        /// light, and dimming it only makes a paler one). Off = an inscribed item looks exactly as it did before it was
        /// inscribed; the runes show as effects around it (rune particles, swing-trail colour, burst spray, set sparks).
        /// </summary>
        internal static bool ItemGlowOn => ItemGlow != null && ItemGlow.Value;

        /// <summary>Runes moving on inscribed hand items (Core RuneBlade). The glow tones down while on.</summary>
        internal static bool RuneParticlesOn => RuneParticles == null || RuneParticles.Value;

        /// <summary>Vanilla material per tier (index 1..8): a biome-typical drop, cheap enough to farm.</summary>
        private static readonly string[] DefaultMaterial =
        {
            "", "Resin", "GreydwarfEye", "Guck", "FreezeGland", "Needle", "Eitr", "CharredBone", "NornThread"
        };

        public void Init()
        {
            const string section = "Inscriptions";
            ShardCount = RunicConfig.Synced(section, "Shard Cost", 3,
                "Rune Shards of the rune's tier spent per inscription.");
            MaterialCount = RunicConfig.Synced(section, "Material Cost", 3,
                "Vanilla biome material spent per inscription (the material is set per tier below).");
            for (int t = 1; t <= 8; t++)
            {
                TierMaterial[t] = RunicConfig.Synced(section, $"Tier {t} Material", DefaultMaterial[t],
                    $"Vanilla item prefab spent to inscribe a tier {t} ({RuneCatalog.TierBiome[t]}) rune. Empty = none.");
            }
            WastesMaterial = RunicConfig.Synced(section, "Wastes Material", "OrichalcumScrap",
                "Vanilla item prefab spent (with the Wastes Rune Shard) to inscribe a Wastes spell. Empty = none.");
            ArmorHitsToBurst = RunicConfig.Synced(RunicConfig.File, section, "Armor Hits To Burst", 5,
                new ConfigDescription("Hits TAKEN while wearing inscribed armor needed to fill the armor charge. When it fills, each different " +
                                      "rune on the worn armor bursts once and the charge resets. Separate from the weapon charge.",
                    new AcceptableValueRange<int>(1, 50)));
            ArmorBurstPerUpgrade = RunicConfig.Synced(RunicConfig.File, section, "Armor Burst Per Upgrade", 0.25f,
                new ConfigDescription("Extra armor-burst strength per upgrade level of the inscribed piece (owner 2026-11-27: keep the base " +
                                      "values, grow with upgrades). 0.25 = +25% per star above quality 1, so quality 4 bursts at x1.75. " +
                                      "Quality 1 is unchanged.", new AcceptableValueRange<float>(0f, 2f)));
            ParryChargeHits = RunicConfig.Synced(section, "Charge Per Parry", 1,
                "Runic Charge gained by a parry (perfect block) with an inscribed shield. A plain block gives 1.");
            BurstSkillXp = RunicConfig.Synced(section, "Burst Skill XP", 0.1f,
                "Aett skill experience gained each time an inscription bursts (a trickle; casting is the main source).");

            ItemGlow = RunicConfig.Local("Inscriptions - Client", "Item Glow", false,
                "Off (default since 0.2.2): an inscribed weapon, shield, bow or armor piece keeps its own look, and its rune shows as " +
                "rune particles, the swing-trail colour, the burst spray and the class-set sparks. On: the old glow, which lights and " +
                "tints the item's own surface (yours and other players'); on most items that washes the whole model out.");
            GlowIntensity = RunicConfig.Local("Inscriptions - Client", "Glow Intensity", 1f,
                "Brightness of the item glow while Item Glow is on. 0 also switches off the burst spray and the class-set sparks. " +
                "The colour is the wearer's own pick in the spellbook.");
            RuneParticles = RunicConfig.Local("Inscriptions - Client", "Rune Particles", true,
                "Runes dripping, swirling or flying off inscribed weapons, shields and bows in hand (yours and other players'). Each rune moves its own way and grows busier as Runic Charge fills.");

            InscriptionWords.Register();

            var host = new GameObject("Runic_InscriptionsHost");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.hideFlags = HideFlags.HideAndDontSave;
            host.AddComponent<InscriptionsHost>();
        }

        /// <summary>Aett colour (DESIGN.md §4): Freyr gold/green, Heimdall ice-blue/white, Tyr crimson/iron.
        /// Same values as the UI feature's spell bar so the glow and the HUD agree.</summary>
        internal static Color AettColor(Aett aett)
        {
            switch (aett)
            {
                case Aett.Freyr: return new Color(0.86f, 0.80f, 0.36f, 1f);
                case Aett.Heimdall: return new Color(0.66f, 0.86f, 1.00f, 1f);
                default: return new Color(0.86f, 0.28f, 0.22f, 1f);
            }
        }

        /// <summary>The second colour of the pair, used for the glow's highlight.</summary>
        internal static Color AettAccent(Aett aett)
        {
            switch (aett)
            {
                case Aett.Freyr: return new Color(0.55f, 0.85f, 0.35f, 1f);   // green
                case Aett.Heimdall: return new Color(0.95f, 0.98f, 1.00f, 1f); // white
                default: return new Color(0.62f, 0.62f, 0.66f, 1f);            // iron
            }
        }

        internal static string AettName(Aett aett) => Localization.instance.Localize(RunicIds.SkillToken(aett));
    }

    /// <summary>Hosts the Inscribe panel: open/close decisions in Update, drawing in OnGUI.</summary>
    internal sealed class InscriptionsHost : MonoBehaviour
    {
        private void Update()
        {
            try { InscribePanel.Tick(); }
            catch (Exception ex) { Plugin.Log.LogError("Runic Inscriptions: panel tick failed: " + ex); InscribePanel.Close(); }
        }

        private void OnGUI()
        {
            try { InscribePanel.OnGUI(); }
            catch (Exception ex) { Plugin.Log.LogError("Runic Inscriptions: panel draw failed: " + ex); InscribePanel.Close(); }
        }
    }
}
