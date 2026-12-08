using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using Wub_Runic.Core;

namespace Wub_Runic
{
    [BepInPlugin(Guid, Name, RunicBuild.Version)]
    public class Plugin : BaseUnityPlugin
    {
        // Same GUID as the paused Runic project: one mod identity, redesigned (DESIGN.md).
        public const string Guid = "wubarrk.Runic";
        public const string Name = "Runic";

        internal static Plugin Instance;
        internal static ManualLogSource Log;

        private readonly Harmony _harmony = new Harmony(Guid);

        /// <summary>Core patch classes. Feature patches come from each IRunicFeature.PatchTypes.</summary>
        private static readonly Type[] CorePatchTypes =
        {
            typeof(RunicRegistry),
            typeof(RunicWords),
        };

        internal static readonly List<IRunicFeature> Features = new List<IRunicFeature>();

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            RunicConfig.Init(Config);
            // Any config change - including ServerSync applying the server's values on connect - re-runs the
            // registration pass so baked values (status effects, projectiles, items) follow it.
            Config.SettingChanged += (_, __) => RunicRegistry.MarkDirty();

            var patchTypes = new List<Type>(CorePatchTypes);
            patchTypes.AddRange(LoadFeatures());
            ApplyPatches(patchTypes);
            RunicWords.Setup();   // 9L: the features' English is in; load the languages, log them, write the template

            Log.LogInfo($"{Name} {RunicBuild.Version} loaded ({Features.Count} features: {string.Join(", ", Features.Select(f => f.Name))}).");
        }

        /// <summary>
        /// Finds every IRunicFeature in this assembly, initialises each inside its own try/catch, and
        /// collects its patch types. A feature that fails to Init is dropped whole (no half-patched feature).
        /// </summary>
        private static List<Type> LoadFeatures()
        {
            var patchTypes = new List<Type>();
            Type[] types;
            try
            {
                types = typeof(Plugin).Assembly.GetTypes();
            }
            catch (System.Reflection.ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t != null).ToArray();
            }

            foreach (Type t in types.Where(t => typeof(IRunicFeature).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface)
                                    .OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                try
                {
                    var feature = (IRunicFeature)Activator.CreateInstance(t);
                    feature.Init();
                    Features.Add(feature);
                    if (feature.PatchTypes != null) patchTypes.AddRange(feature.PatchTypes);
                }
                catch (Exception ex)
                {
                    Log.LogError($"{Name}: Feature Lost - {t.Name} failed to initialise and is disabled. Reason: {ex}");
                }
            }
            return patchTypes;
        }

        /// <summary>One class at a time, each in its own try/catch, so a vanilla method that moves in a
        /// Valheim update costs one feature instead of the whole mod.</summary>
        private void ApplyPatches(List<Type> patchTypes)
        {
            int failed = 0;
            foreach (Type patchType in patchTypes)
            {
                try
                {
                    _harmony.PatchAll(patchType);
                }
                catch (Exception ex)
                {
                    failed++;
                    Log.LogError($"{Name}: Feature Lost - {patchType.Name}. Related features are disabled. Reason: {ex}");
                }
            }

            if (failed > 0)
                Log.LogWarning($"{Name}: {patchTypes.Count - failed}/{patchTypes.Count} patch groups applied, {failed} failed.");
        }

        private void Update()
        {
            try { RunicRegistry.ProcessDirty(); }
            catch (Exception ex) { Log.LogError("Runic: re-registration after a config change failed: " + ex); }
        }

        private void OnDestroy()
        {
            _harmony.UnpatchSelf();
        }
    }
}
