using System;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;

namespace Wub_Runic.Features.Casting
{
    /// <summary>
    /// The Casting feature: registers the three aett skills, reads Alt+1..4, suppresses the matching hotbar
    /// slot while a spell key is held, and runs the cast pipeline as a REQUEST to the server (DESIGN.md §7b:
    /// the server owns learned runes, aett levels, cooldowns and XP). Feeds the server's XP rules from the
    /// synced config and keeps Core's HUD key labels current. Spells themselves live in the Aett* features.
    /// </summary>
    public sealed class CastingFeature : IRunicFeature
    {
        public string Name => "Casting";

        public Type[] PatchTypes => new[]
        {
            typeof(AettSkillRegistration),
            typeof(CastingPlayerHooks),
            typeof(CastingCommands),
        };

        public void Init()
        {
            CastingConfig.Bind();
            CastingWords.Add();
            AettSkillRegistration.Init();

            // 0.2.0: the spellbook's right-click casts a rune by id through the same pipeline as the slot keys.
            RunicCasting.CastRuneHandler = CastPipeline.TryCastRune;

            // Read on the server from its own (synced) config: the server grants cast and learn XP.
            ServerRules.CastXp = CastingConfig.CastXp;
            ServerRules.LearnXp = rune => rune == null ? 0f : Mathf.Max(0f, CastingConfig.XpPerRuneLearned.Value);
        }
    }

    internal static class CastingConfig
    {
        internal const string KeysSection = "Casting - Keys";
        internal const string GameplaySection = "Casting - Gameplay";

        internal static ConfigEntry<KeyboardShortcut>[] SlotKeys;
        internal static ConfigEntry<float> MaxRange;
        internal static ConfigEntry<float> XpPerCast;
        internal static ConfigEntry<float> XpPerRuneLearned;

        internal static void Bind()
        {
            KeyCode[] numbers = { KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4 };
            // Literal names (config identity, and the README forge checks them: README.src.md {{key Spell Slot 1}}).
            string[] names = { "Spell Slot 1", "Spell Slot 2", "Spell Slot 3", "Spell Slot 4" };
            SlotKeys = new ConfigEntry<KeyboardShortcut>[ItemRunes.LoadoutSlots];
            for (int i = 0; i < SlotKeys.Length; i++)
            {
                SlotKeys[i] = RunicConfig.Local(KeysSection, names[i],
                    new KeyboardShortcut(numbers[i], KeyCode.LeftAlt),
                    "Casts the rune in spellbook slot " + (i + 1) + ". Local only. While this key is pressed with a " +
                    "spellbook equipped, hotbar item " + (i + 1) + " does not fire.");
                SlotKeys[i].SettingChanged += (_, __) => UpdateKeyLabels();
            }
            UpdateKeyLabels();

            MaxRange = RunicConfig.Synced(GameplaySection, "Max Range", 40f,
                "How far (metres) the crosshair aim reaches. Beyond it, spells aim at a point this far ahead.");
            XpPerCast = RunicConfig.Synced(GameplaySection, "XP Per Cast", 1f,
                "Aett skill XP the server grants for a successful cast of a Short-cooldown spell. Medium spells give 2x, Long (ultimates) 4x.");
            XpPerRuneLearned = RunicConfig.Synced(GameplaySection, "XP Per Rune Learned", 5f,
                "Aett skill XP the server grants for learning a rune of that aett (stone or tablet).");
        }

        /// <summary>Writes the bound keys into Core's RunicKeys.SlotLabels for the HUD and spellbook window.</summary>
        internal static void UpdateKeyLabels()
        {
            for (int i = 0; i < SlotKeys.Length && i < RunicKeys.SlotLabels.Length; i++)
                RunicKeys.SlotLabels[i] = CastInput.Describe(SlotKeys[i].Value);
        }

        /// <summary>XP for one cast, scaled by cooldown class so long-cooldown spells are not a dead end.</summary>
        internal static float CastXp(RuneDef rune)
        {
            if (rune == null) return 0f;
            float mult = rune.Cooldown == CooldownClass.Long ? 4f : rune.Cooldown == CooldownClass.Medium ? 2f : 1f;
            return Mathf.Max(0f, XpPerCast.Value) * mult;
        }
    }

    internal static class CastingWords
    {
        internal static readonly string[] SkillNames = { "Freyr's Aett", "Heimdall's Aett", "Tyr's Aett" };

        private static readonly string[] SkillDescriptions =
        {
            "Mastery of Freyr's runes: storm, fire and the gifts of plenty. Raised by casting, learning and bursts of Freyr's runes.",
            "Mastery of Heimdall's runes: ice, hail, wards and need-fire. Raised by casting, learning and bursts of Heimdall's runes.",
            "Mastery of Tyr's runes: marks, kinship, the undertow and the road home. Raised by casting, learning and bursts of Tyr's runes.",
        };

        internal static string SkillDescToken(Aett aett) => RunicIds.SkillToken(aett) + "_desc";

        internal static void Add()
        {
            foreach (Aett aett in new[] { Aett.Freyr, Aett.Heimdall, Aett.Tyr })
            {
                RunicWords.Add(RunicIds.SkillToken(aett), SkillNames[(int)aett]);
                RunicWords.Add(SkillDescToken(aett), SkillDescriptions[(int)aett]);
                // Vanilla builds the skill's display key as "$skill_" + SkillType.ToString().ToLower(), and for a
                // value outside the enum that is just the number (SkillsDialog.Setup, Skills.RaiseSkill).
                RunicWords.Add("skill_" + ((int)AettSkills.For(aett)).ToString(), SkillNames[(int)aett]);
            }

            // Spell names: harmless if an aett feature also adds them (same text from the catalog).
            // 9L: every rune's spell and burst lines too, so every window can show them in the player's language.
            foreach (RuneDef rune in RuneCatalog.All)
            {
                RunicWords.Add(rune.NameToken, rune.SpellName);
                RunicWords.Add(rune.SpellTextToken, rune.SpellText);
                RunicWords.Add(rune.BurstTextToken, rune.BurstText);
            }
            RunicWords.Add("$runic_ui_wastes", "The Wastes");

            RunicWords.Add("$runic_msg_no_book", "Equip a spellbook to cast spells");
            RunicWords.Add("$runic_msg_empty_slot", "No rune in spell slot");
            RunicWords.Add("$runic_msg_not_learned", "You have not learned this rune");
            RunicWords.Add("$runic_msg_skill_low", "needs");
            RunicWords.Add("$runic_msg_cooldown", "is ready in");
            RunicWords.Add("$runic_msg_no_spell", "has no spell yet");
            RunicWords.Add("$runic_msg_cannot_cast", "You can't cast a spell right now");
            RunicWords.Add("$runic_msg_fizzled", "fizzles");
        }
    }
}
