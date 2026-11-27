using System;
using System.Reflection;
using BepInEx.Bootstrap;
using UnityEngine;

namespace Wub_Runic.Core
{
    /// <summary>
    /// Soft link to MonkeyMagicMan's The Wastes (DESIGN.md §4c, approved 2026-11-27). Runic never references its
    /// assembly: everything is by plugin GUID, reflection and names, so Runic runs unchanged without it and stays
    /// Jotunn-free. Sources (read-only clone ~/WubarrkCODING/DesertWastes/TheWastes): Plugin.PluginGUID,
    /// WastesBiome.Is(Heightmap.Biome) (resolves the EWD biome id, 1024 in tests), HeatSystem.ResistName (the
    /// status effect its mead grants), HeatSystem.SandstormEnv / WeatherTweaks (the sandstorm environment name).
    /// </summary>
    public static class WastesCompat
    {
        public const string PluginGuid = "com.monkeymagicman.thewastes";

        /// <summary>The Wastes' heat-resistance marker effect (what Nordanvindr Mead grants). Apply by hash with
        /// SpellKit.ApplyStatus: ObjectDB knows it on every machine that runs The Wastes.</summary>
        public const string HeatResistEffect = "TheWastes_HeatResist";
        public static readonly int HeatResistHash = HeatResistEffect.GetStableHashCode();

        /// <summary>The Wastes' sandstorm environment (EnvSetup.m_name).</summary>
        public const string SandstormEnv = "Wastes_Sandstorm";

        private static bool? _installed;
        private static Func<Heightmap.Biome, bool> _is;
        private static bool _isResolved;

        /// <summary>True when The Wastes is loaded in this process. Cached after the first answer that comes after
        /// the chainloader has finished (Runic's own Awake runs during chainloading, so ask later, not in Awake).</summary>
        public static bool Installed
        {
            get
            {
                if (_installed.HasValue) return _installed.Value;
                bool v = Chainloader.PluginInfos != null && Chainloader.PluginInfos.ContainsKey(PluginGuid);
                // Only cache once the world exists: by then every plugin has loaded.
                if (ZNet.instance != null || ObjectDB.instance != null) _installed = v;
                return v;
            }
        }

        /// <summary>Is this biome The Wastes? False when The Wastes is not installed or its id is not resolved yet.</summary>
        public static bool IsWastes(Heightmap.Biome biome)
        {
            if (!Installed) return false;
            if (!_isResolved)
            {
                _isResolved = true;
                try
                {
                    Type t = Type.GetType("TheWastes.WastesBiome, TheWastes", false);
                    MethodInfo m = t?.GetMethod("Is", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Heightmap.Biome) }, null);
                    if (m != null) _is = (Func<Heightmap.Biome, bool>)Delegate.CreateDelegate(typeof(Func<Heightmap.Biome, bool>), m);
                    else Plugin.Log.LogWarning("Runic: The Wastes is loaded but TheWastes.WastesBiome.Is was not found; Wastes spots are not recognised.");
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("Runic: could not link to The Wastes' biome check: " + ex.Message);
                }
            }
            try { return _is != null && _is(biome); }
            catch { return false; }
        }

        /// <summary>Is this world point in The Wastes?</summary>
        public static bool IsWastesAt(Vector3 point)
        {
            if (!Installed || WorldGenerator.instance == null) return false;
            return IsWastes(WorldGenerator.instance.GetBiome(point));
        }

        /// <summary>The local client's current environment is the Wastes sandstorm.</summary>
        public static bool IsSandstorm()
        {
            EnvSetup env = EnvMan.instance != null ? EnvMan.instance.GetCurrentEnvironment() : null;
            return env != null && env.m_name == SandstormEnv;
        }

        /// <summary>Daytime in the Wastes at this point (Sunforge Brand's +50%).</summary>
        public static bool IsWastesDay(Vector3 point)
            => IsWastesAt(point) && EnvMan.instance != null && EnvMan.IsDay();
    }
}
