using System;
using HarmonyLib;
using UnityEngine;

namespace Wub_Runic.Core.Authority
{
    /// <summary>
    /// Boots the server-authority layer (DESIGN.md §7b). Lives in Core, but implements IRunicFeature so Plugin's
    /// reflection loader picks it up without Plugin.cs changes; its full name sorts before every Features.* type,
    /// so it initialises first.
    /// </summary>
    public sealed class AuthorityFeature : IRunicFeature
    {
        public string Name => "Authority";

        public Type[] PatchTypes => new[]
        {
            typeof(RunicRpc),
            typeof(AuthorityHooks),
            typeof(AuthorityCommands),
        };

        public void Init()
        {
            RunicServer.RegisterRpcs();
            RunicMirror.RegisterRpcs();
            Vfx.RuneFx.EnsureRegistered();   // its broadcast rides RunicRpc's per-connection registration
            AuthorityCommands.Register();
            AddWords();

            if (Plugin.Instance != null && Plugin.Instance.gameObject.GetComponent<AuthorityTicker>() == null)
                Plugin.Instance.gameObject.AddComponent<AuthorityTicker>();
        }

        private static void AddWords()
        {
            RunicWords.Add("$runic_refuse_" + RefuseReason.NotReady, "The runes are still waking. Try again in a moment");
            RunicWords.Add("$runic_refuse_" + RefuseReason.Timeout, "The runes did not answer (no reply from the server)");
            RunicWords.Add("$runic_refuse_" + RefuseReason.Offline, "Not in a world");
            RunicWords.Add("$runic_refuse_" + RefuseReason.UnknownRune, "Unknown rune");
            RunicWords.Add("$runic_refuse_" + RefuseReason.NoSpell, "This rune has no spell yet");
            RunicWords.Add("$runic_refuse_" + RefuseReason.NotLearned, "You have not learned this rune");
            RunicWords.Add("$runic_refuse_" + RefuseReason.SkillLow, "Your aett skill is too low for this rune");
            RunicWords.Add("$runic_refuse_" + RefuseReason.Cooldown, "This rune is not ready yet");
            RunicWords.Add("$runic_refuse_" + RefuseReason.NoBook, "Equip a spellbook to cast spells");
            RunicWords.Add("$runic_refuse_" + RefuseReason.Dead, "You are dead");
            RunicWords.Add("$runic_refuse_" + RefuseReason.Busy, "Too fast");
            RunicWords.Add("$runic_refuse_" + RefuseReason.RateLimited, "Too many at once. Wait a moment");
            RunicWords.Add("$runic_refuse_" + RefuseReason.AlreadyKnown, "You already know this rune");
            RunicWords.Add("$runic_refuse_" + RefuseReason.NoStation, "You need to stand at a Runic station");
        }
    }

    /// <summary>Per-frame pump for the authority layer (lives on the plugin's GameObject).</summary>
    internal sealed class AuthorityTicker : MonoBehaviour
    {
        private void Update()
        {
            try
            {
                RunicRpc.PumpLocal();
                RunicServer.Tick();
                RunicMirror.Tick();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: authority tick failed: " + ex);
            }
        }
    }

    /// <summary>World lifecycle, local-player spawn and the vanilla skill-raise guard.</summary>
    [HarmonyPatch]
    public static class AuthorityHooks
    {
        private static bool _saveHooked;

        internal static void OnWorldSaveStarted()
        {
            try { RunicServer.OnWorldSave(); }
            catch (Exception ex) { Plugin.Log.LogError("Runic: saving progression with the world failed: " + ex); }
        }

        /// <summary>After RunicRpc's own ZNet.Awake postfix or before: order does not matter (no shared state).</summary>
        [HarmonyPatch(typeof(ZNet), "Awake")]
        [HarmonyPostfix]
        private static void ZNet_Awake_Postfix()
        {
            try
            {
                if (!_saveHooked)
                {
                    // ZNet.SaveWorld raises this static Action on the main thread before it snapshots (also from
                    // Shutdown(save: true)). Hooked here, not at plugin Awake, so ZNet's statics initialise in-game.
                    ZNet.WorldSaveStarted += OnWorldSaveStarted;
                    _saveHooked = true;
                }
                RunicMirror.Reset();
                RunicServer.OnWorldStart();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: Feature Lost - loading Runic progression. Reason: " + ex);
            }
        }

        /// <summary>Last chance to write the file (a quit without a world save). Prefix: ZNet.World and the peers are
        /// still there.</summary>
        [HarmonyPatch(typeof(ZNet), "OnDestroy")]
        [HarmonyPrefix]
        private static void ZNet_OnDestroy_Prefix()
        {
            try
            {
                RunicServer.OnWorldEnd();
                RunicMirror.Reset();
                RunicRpc.ClearLocal();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: saving Runic progression on shutdown failed: " + ex);
            }
        }

        /// <summary>Game.SpawnPlayer: SetLocalPlayer, LoadPlayerData (Skills.Load), SetCharacterID, then OnSpawned. Say
        /// hello now (the ticker repeats it until the state arrives) and put the mirrored levels back over the
        /// character file's copy.</summary>
        [HarmonyPatch(typeof(Player), nameof(Player.OnSpawned))]
        [HarmonyPostfix]
        private static void Player_OnSpawned_Postfix(Player __instance)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer) return;
                RunicMirror.SendHello(__instance);
                if (RunicMirror.HasState) AettSkills.ApplyMirrorToVanilla(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: authority hello on spawn failed: " + ex);
            }
        }

        /// <summary>
        /// The server owns aett XP. Vanilla raises (an attack/projectile whose m_skill is an aett skill, the old
        /// AettSkills.Raise path) never touch the local Skills; the local player's become capped XP reports. Before the
        /// aett SkillDefs are registered this is a plain no-op: Skills.GetSkill would add an entry with a NULL SkillDef,
        /// and Skills.Save then throws on it, losing the character save (review finding).
        /// </summary>
        [HarmonyPatch(typeof(Skills), nameof(Skills.RaiseSkill))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Skills_RaiseSkill_Prefix(Skills __instance, Skills.SkillType skillType, float factor)
        {
            try
            {
                if (!AettSkills.IsAettSkill(skillType)) return true;
                if (AettSkills.Registered && __instance != null && __instance.m_player != null
                    && __instance.m_player == Player.m_localPlayer)
                    RunicMirror.QueueXp(AettSkills.AettOf(skillType), factor);
                return false;
            }
            catch (Exception)
            {
                return !AettSkills.IsAettSkill(skillType);
            }
        }

        /// <summary>Any vanilla read of an aett skill (GetSkillFactor, GetRandomSkillFactor on a hit) goes through the private
        /// Skills.GetSkill, which ADDS a Skill to m_skillData. With no SkillDef registered that entry has a null m_info and
        /// breaks Skills.Save. Hand back a detached zero skill instead.</summary>
        [HarmonyPatch(typeof(Skills), "GetSkill")]
        [HarmonyPrefix]
        private static bool Skills_GetSkill_Prefix(Skills __instance, Skills.SkillType skillType, ref Skills.Skill __result)
        {
            if (!AettSkills.IsAettSkill(skillType)) return true;
            if (AettSkills.Registered && __instance.GetSkillDef(skillType) != null) return true;
            __result = new Skills.Skill(new Skills.SkillDef { m_skill = skillType });
            return false;
        }
    }
}
