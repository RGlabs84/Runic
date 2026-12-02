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

        // Parameter name matches HearthShare's own (Roll(Container template, Vector3 position)).
        private static void Roll_Prefix(Vector3 position) => ChestLoot.BeginRollAt(position);

        private static Exception Roll_Finalizer(Exception __exception)
        {
            ChestLoot.EndRollAt();
            return __exception;
        }
    }
}
