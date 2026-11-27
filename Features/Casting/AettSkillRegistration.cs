using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;

namespace Wub_Runic.Features.Casting
{
    /// <summary>
    /// Registers the three aett skills (Freyr's, Heimdall's, Tyr's Aett). Port of WingsoftheValkyrie's
    /// FlyingSkill + FlyingSkillCommands, without reflection (the publicizer exposes Skills' privates):
    ///  - a SkillDef per aett added to every Skills instance in Skills.Awake (m_skills is per character);
    ///  - the MANDATORY Skills.IsSkillValid postfix: vanilla is Enum.IsDefined, so without it Skills.Load
    ///    silently drops every saved aett level;
    ///  - raiseskill / resetskill on an aett skill ("raiseskill FreyrsAett 10") are forwarded to Core's server-side
    ///    runic_setskill (the server owns aett levels, DESIGN.md §7b); the local vanilla entry is never edited here.
    ///    Tab completion offers the skill keys.
    /// Init calls AettSkills.MarkRegistered() once the SkillDefs exist: until then Core reads every aett skill as 0.
    /// Death penalty: the SERVER applies vanilla's skill-loss rule to the aett skills (DESIGN.md §7b). Vanilla
    /// Skills.OnDeath also lowers the local copy in m_skillData; the server's next push overwrites it.
    /// </summary>
    [HarmonyPatch]
    public static class AettSkillRegistration
    {
        private static readonly Aett[] AllAetts = { Aett.Freyr, Aett.Heimdall, Aett.Tyr };

        /// <summary>Vanilla item whose icon each skill borrows (1.0.21 prefab names).</summary>
        private static readonly string[] IconDonorItems = { "StaffLightning", "StaffIceShards", "StaffShield" };

        /// <summary>Fallback vanilla skill icons while ObjectDB has no items (main menu preview).</summary>
        private static readonly Skills.SkillType[] IconDonorSkills =
            { Skills.SkillType.ElementalMagic, Skills.SkillType.ElementalMagic, Skills.SkillType.BloodMagic };

        private static readonly Skills.SkillDef[] Defs = new Skills.SkillDef[3];
        private static readonly bool[] IconFromItem = new bool[3];
        private static bool _available;
        private static bool _tabOptionsAdded;

        internal static void Init()
        {
            foreach (Aett aett in AllAetts)
            {
                Skills.SkillType type = AettSkills.For(aett);
                // A hash inside vanilla's enum range would silently share a save slot with a real skill.
                if ((int)type <= (int)Skills.SkillType.All || Enum.IsDefined(typeof(Skills.SkillType), type))
                    throw new InvalidOperationException($"aett skill {RunicIds.SkillKey[(int)aett]} hashes to {(int)type}, inside vanilla's skill range");

                Defs[(int)aett] = new Skills.SkillDef
                {
                    m_skill = type,
                    m_description = CastingWords.SkillDescToken(aett),
                    m_increseStep = 1f, // vanilla's spelling
                };
            }
            _available = true;
            AettSkills.MarkRegistered(); // Core gates every aett read/raise on this (null-SkillDef guard)
            Plugin.Log.LogInfo($"Runic: aett skills registered as {(int)AettSkills.For(Aett.Freyr)}, " +
                               $"{(int)AettSkills.For(Aett.Heimdall)}, {(int)AettSkills.For(Aett.Tyr)}.");
        }

        /// <summary>Accepts the one-word key ("FreyrsAett"), case-insensitive, or the skill number.</summary>
        internal static bool TryParse(string name, out Aett aett)
        {
            aett = Aett.Freyr;
            if (!_available || string.IsNullOrEmpty(name)) return false;
            foreach (Aett a in AllAetts)
            {
                if (string.Equals(name, RunicIds.SkillKey[(int)a], StringComparison.OrdinalIgnoreCase)
                    || name == ((int)AettSkills.For(a)).ToString())
                {
                    aett = a;
                    return true;
                }
            }
            return false;
        }

        // ---- Skills.Awake: per-character SkillDef ------------------------------------------------------

        [HarmonyPatch(typeof(Skills), nameof(Skills.Awake))]
        [HarmonyPostfix]
        private static void Skills_Awake_Postfix(Skills __instance)
        {
            try
            {
                if (!_available || __instance == null || __instance.m_skills == null) return;
                foreach (Aett aett in AllAetts)
                {
                    Skills.SkillDef def = Defs[(int)aett];
                    ResolveIcon(aett, def, __instance.m_skills);

                    bool present = false;
                    foreach (Skills.SkillDef existing in __instance.m_skills)
                    {
                        if (existing != null && existing.m_skill == def.m_skill) { present = true; break; }
                    }
                    if (!present) __instance.m_skills.Add(def);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: adding aett skills to a character failed: " + ex);
            }
        }

        private static void ResolveIcon(Aett aett, Skills.SkillDef def, List<Skills.SkillDef> vanillaDefs)
        {
            int i = (int)aett;
            if (IconFromItem[i]) return;

            GameObject donor = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(IconDonorItems[i]) : null;
            Sprite icon = donor != null ? donor.GetComponent<ItemDrop>()?.m_itemData?.GetIcon() : null;
            if (icon != null)
            {
                def.m_icon = icon;
                IconFromItem[i] = true;
                return;
            }

            if (def.m_icon != null) return;
            foreach (Skills.SkillDef v in vanillaDefs)
            {
                if (v != null && v.m_skill == IconDonorSkills[i] && v.m_icon != null)
                {
                    def.m_icon = v.m_icon;
                    return;
                }
            }
        }

        // ---- Skills.IsSkillValid: MANDATORY or saved levels are dropped on load -------------------------

        [HarmonyPatch(typeof(Skills), nameof(Skills.IsSkillValid))]
        [HarmonyPostfix]
        private static void Skills_IsSkillValid_Postfix(Skills.SkillType type, ref bool __result)
        {
            if (__result || !_available) return;
            if (AettSkills.IsAettSkill(type)) __result = true;
        }

        // ---- raiseskill / resetskill: forwarded to the server's record --------------------------------
        // Both vanilla commands are isCheat + onlyServer, so they only ever run on the machine that owns the
        // record (single player, listen host). The server's level is the base; Core's runic_setskill writes it,
        // logs it and pushes the state (Core/Authority/AuthorityCommands.cs).

        [HarmonyPatch(typeof(Skills), nameof(Skills.CheatRaiseSkill))]
        [HarmonyPrefix]
        private static bool Skills_CheatRaiseSkill_Prefix(string name, float value)
        {
            if (!TryParse(name, out Aett aett)) return true; // not ours: vanilla answers
            SetOnServer(aett, ServerBaseLevel(aett) + value);
            return false;
        }

        /// <summary>"raiseskill all N" only walks vanilla's enum; forward ours too.</summary>
        [HarmonyPatch(typeof(Skills), nameof(Skills.CheatRaiseSkill))]
        [HarmonyPostfix]
        private static void Skills_CheatRaiseSkill_Postfix(string name, float value)
        {
            if (!_available || name == null || name.ToLowerInvariant() != "all") return;
            foreach (Aett aett in AllAetts) SetOnServer(aett, ServerBaseLevel(aett) + value);
        }

        [HarmonyPatch(typeof(Skills), nameof(Skills.CheatResetSkill))]
        [HarmonyPrefix]
        private static bool Skills_CheatResetSkill_Prefix(string name)
        {
            if (!TryParse(name, out Aett aett)) return true;
            SetOnServer(aett, 0f);
            return false;
        }

        [HarmonyPatch(typeof(Skills), nameof(Skills.CheatResetSkill))]
        [HarmonyPostfix]
        private static void Skills_CheatResetSkill_Postfix(string name)
        {
            if (!_available || name == null || name.ToLowerInvariant() != "all") return;
            foreach (Aett aett in AllAetts) SetOnServer(aett, 0f);
        }

        /// <summary>The server record's level for the local player (the host's own uid), else the mirror.</summary>
        private static float ServerBaseLevel(Aett aett)
        {
            if (RunicAuthority.IsServerReady && ZNet.instance != null)
            {
                int level = RunicAuthority.ServerLevel(ZNet.GetUID(), aett);
                if (level >= 0) return level;
            }
            return AettSkills.Level(Player.m_localPlayer, aett);
        }

        private static void SetOnServer(Aett aett, float level)
        {
            string line = "runic_setskill me " + RunicIds.SkillKey[(int)aett] + " "
                          + Mathf.Clamp(level, 0f, 100f).ToString("0.##", CultureInfo.InvariantCulture);
            Terminal terminal = global::Console.instance;
            if (terminal == null)
            {
                Plugin.Log.LogWarning("Runic: no console to forward '" + line + "' to; use runic_setskill.");
                return;
            }
            terminal.TryRunCommand(line);
        }

        /// <summary>Offers the skill keys in raiseskill/resetskill tab completion. InitTerminal's postfix also
        /// fires on the early-return calls, hence the latch.</summary>
        [HarmonyPatch(typeof(Terminal), nameof(Terminal.InitTerminal))]
        [HarmonyPostfix]
        private static void Terminal_InitTerminal_Postfix()
        {
            if (_tabOptionsAdded || !_available) return;
            _tabOptionsAdded = true;
            AddTabOptions("raiseskill");
            AddTabOptions("resetskill");
        }

        private static void AddTabOptions(string commandName)
        {
            try
            {
                if (!Terminal.commands.TryGetValue(commandName, out Terminal.ConsoleCommand command) || command == null) return;
                Terminal.ConsoleOptionsFetcher inner = command.m_tabOptionsFetcher;
                command.m_tabOptionsFetcher = () =>
                {
                    List<string> options = inner != null ? inner() : null;
                    if (options == null) options = new List<string>();
                    foreach (string key in RunicIds.SkillKey)
                        if (!options.Contains(key)) options.Add(key);
                    return options;
                };
                command.m_tabOptions = null; // drop any cached list
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Runic: could not extend '{commandName}' tab completion: {ex.Message}");
            }
        }
    }
}
