using System;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// Soft link to Twigology's HearthShare ("personal loot chests", GUID twiggy.hearthshare), 0.2.1. Runic never references
    /// its assembly: by plugin GUID, reflection and one Harmony prefix/finalizer, so Runic runs unchanged without it
    /// (the <see cref="Core.WastesCompat"/> pattern).
    ///
    /// What HearthShare does (1.0.2, read from its DLL 2026-12-02): on the SERVER, when a player first opens a natural treasure
    /// chest, <c>HearthShare.Plugin.Roll(Container template, Vector3 position)</c> rolls that player's share from
    /// <c>template.m_defaultItems.GetDropListItems()</c>, where template is the chest PREFAB's Container (ZNetScene.GetPrefab of
    /// the chest's ZDO) and position the chest ZDO's position. <see cref="ChestLoot"/> recognises the prefab's table and adds
    /// Runic's tablet and shard rolls, but a prefab has no position, and the position picks the tier (and The Wastes). This
    /// hook lends ChestLoot the position HearthShare passes in, for the duration of that one Roll.
    ///
    /// 0.2.2: the hook also looks up the chest ZDO standing at that position (the template is a prefab and has no ZDO) and
    /// tells ChestLoot when a player built it (<see cref="WorldChests"/>); that share then gets no Runic loot. Whether
    /// HearthShare itself shares a player-built chest is its own business; Runic no longer relies on it.
    ///
    /// If a HearthShare update renames Roll, the hook is not made (a warning says so) and HearthShare's shares carry no Runic
    /// loot; everything else is unchanged.
    /// </summary>
    internal static class HearthShareCompat
    {
        internal const string PluginGuid = "twiggy.hearthshare";
        private static bool _tried;

        /// <summary>Scene stage (every plugin has loaded by then). Patches once per session.</summary>
        internal static void TryHook()
        {
            if (_tried) return;
            if (Chainloader.PluginInfos == null || !Chainloader.PluginInfos.TryGetValue(PluginGuid, out var info)) return;
            _tried = true;
            try
            {
                Type plugin = info.Instance != null ? info.Instance.GetType() : AccessTools.TypeByName("HearthShare.Plugin");
                MethodInfo roll = plugin != null
                    ? AccessTools.Method(plugin, "Roll", new[] { typeof(Container), typeof(Vector3) })
                    : null;
                if (roll == null)
                {
                    Plugin.Log.LogWarning($"Runic: HearthShare {info.Metadata.Version} is loaded but its Roll(Container, Vector3) was not " +
                                          "found; its personal chest shares get no Runic tablets or shards.");
                    return;
                }
                new Harmony("wubarrk.Runic.HearthShare").Patch(roll,
                    prefix: new HarmonyMethod(typeof(HearthShareCompat), nameof(Roll_Prefix)),
                    finalizer: new HarmonyMethod(typeof(HearthShareCompat), nameof(Roll_Finalizer)));
                Plugin.Log.LogInfo($"Runic: HearthShare {info.Metadata.Version} found: each personal chest share includes Runic's " +
                                   "tablet and shard rolls.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Runic: could not link to HearthShare's chest roll: " + ex.Message);
            }
        }

        // "position" matches HearthShare's own parameter name (Roll(Container template, Vector3 position)); the Container is
        // taken by index (__0), so this prefix binds whatever HearthShare calls it.
        private static void Roll_Prefix(Container __0, Vector3 position)
        {
            bool playerBuilt = false;
            try { playerBuilt = WorldChests.IsPlayerBuiltAt(__0, position); }
            catch (Exception ex) { Plugin.Log.LogWarning("Runic: could not check who built a HearthShare chest: " + ex.Message); }
            ChestLoot.BeginRollAt(position, playerBuilt);   // always pushed: the finalizer always pops
        }

        private static Exception Roll_Finalizer(Exception __exception)
        {
            ChestLoot.EndRollAt();
            return __exception;
        }
    }
}
