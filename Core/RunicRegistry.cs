using System;
using System.Collections.Generic;
using HarmonyLib;

namespace Wub_Runic.Core
{
    /// <summary>
    /// The re-entrant registration spine. ObjectDB.Awake, ObjectDB.CopyOtherDB and ZNetScene.Awake all call
    /// <see cref="TryRegister"/>, with no assumption about which fires first or how many times. Same shape as
    /// YggdrasilsReckoning's YggRegistry (and KeeperStone / FarmPrefabManager / WingsFactory before it); the
    /// cloning rules themselves live in <see cref="PrefabCloner"/>.
    ///
    /// THE CENTRAL RULE: re-entrant, not once-only (libs-Tools/IMPLEMENTATIONS/Runic.md §3).
    ///   - CREATING an object is gated on "does it already exist" and happens once.
    ///   - Every config-derived VALUE is re-applied on every pass. ServerSync's values arrive in the connect
    ///     handshake, AFTER every registration hook has already run (CopyOtherDB has exactly one caller,
    ///     FejdStartup.SetupObjectDB — the main menu; the in-game ObjectDB/ZNetScene Awakes run at scene load,
    ///     before the handshake — review 2026-11-17). So any config change, including ServerSync applying the
    ///     server's values, marks the registry dirty and <see cref="ProcessDirty"/> re-runs a full pass on the
    ///     next frame. That pass is what carries the server's numbers.
    ///   - Donor-transform reads the DONOR's value, never the clone's, or every pass compounds it.
    ///
    /// Feature code adds stages with <see cref="AddItemStage"/> / <see cref="AddSceneStage"/> (from its
    /// own static Init, called in Plugin.Awake) instead of this file growing a hard-coded list.
    /// </summary>
    [HarmonyPatch]
    public static class RunicRegistry
    {
        private struct Stage
        {
            public string Name;
            public Action Run;
        }

        // Order matters within each list: status effects before the items that reference them, items
        // before the recipes that consume them.
        private static readonly List<Stage> ItemStages = new List<Stage>();
        private static readonly List<Stage> SceneStages = new List<Stage>();

        /// <summary>A stage that needs a populated ObjectDB (items, status effects, recipes).</summary>
        public static void AddItemStage(string name, Action run) => ItemStages.Add(new Stage { Name = name, Run = run });

        /// <summary>A stage that needs ZNetScene (world objects, pieces, projectiles, the Hammer).</summary>
        public static void AddSceneStage(string name, Action run) => SceneStages.Add(new Stage { Name = name, Run = run });

        private static bool _dirty;

        /// <summary>A config value changed (locally or by ServerSync): re-run a pass next frame. Debounced, since
        /// ServerSync applies dozens of entries at once on connect.</summary>
        public static void MarkDirty() => _dirty = true;

        /// <summary>Called every frame by the plugin.</summary>
        public static void ProcessDirty()
        {
            if (!_dirty) return;
            _dirty = false;
            if (ObjectDB.instance == null && ZNetScene.instance == null) return;
            Guarded("config changed");
        }

        public static void TryRegister(string phase)
        {
            // FejdStartup's first ObjectDB.Awake runs against an EMPTY item list. Return without latching
            // anything: an "already done" flag here would suppress the populated pass that follows.
            if (PrefabCloner.IsObjectDbReady())
            {
                foreach (Stage stage in ItemStages)
                    Run(phase, stage);
            }
            else
            {
                RunicConfig.LogDebug($"{phase}: ObjectDB not populated yet, item stages deferred.");
            }

            if (ZNetScene.instance == null)
            {
                RunicConfig.LogDebug($"{phase}: ZNetScene not up yet, scene stages deferred.");
                return;
            }

            // Every item clone must also be in ZNetScene.m_namedPrefabs, or a dropped item can't be resolved
            // from its hash and a dedicated server DELETES its ZDO permanently.
            Run(phase, new Stage
            {
                Name = "item prefabs -> ZNetScene",
                Run = () =>
                {
                    foreach (var clone in PrefabCloner.AllClones)
                        PrefabCloner.RegisterInZNetScene(clone);
                }
            });

            foreach (Stage stage in SceneStages)
                Run(phase, stage);
        }

        // Each stage is guarded on its own so one failing stage can't take the others down on every pass.
        private static void Run(string phase, Stage stage)
        {
            try
            {
                stage.Run();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Runic: Feature Lost - {stage.Name} ({phase}). That content will be missing this session. Reason: {ex}");
            }
        }

        // Postfixes: vanilla's hash registers must already be built before we append and call
        // UpdateRegisters, or the rebuild that follows wipes our entries. A throw escaping a postfix would
        // abort the rest of the vanilla chain for every other mod, hence the outer try/catch.

        [HarmonyPatch(typeof(ObjectDB), "Awake")]
        [HarmonyPostfix]
        private static void ObjectDB_Awake_Postfix() => Guarded("ObjectDB.Awake");

        [HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.CopyOtherDB))]
        [HarmonyPostfix]
        private static void ObjectDB_CopyOtherDB_Postfix() => Guarded("ObjectDB.CopyOtherDB");

        [HarmonyPatch(typeof(ZNetScene), "Awake")]
        [HarmonyPostfix]
        private static void ZNetScene_Awake_Postfix() => Guarded("ZNetScene.Awake");

        private static void Guarded(string phase)
        {
            try
            {
                TryRegister(phase);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Runic: Feature Lost - registration ({phase}). Runic content may be missing this session. Reason: {ex}");
            }
        }
    }
}
