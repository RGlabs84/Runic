using System;

namespace Wub_Runic.Core
{
    /// <summary>
    /// One self-contained feature folder (Features/&lt;Name&gt;/). Plugin.Awake finds every non-abstract
    /// implementation by reflection, calls <see cref="Init"/> inside its own try/catch, then patches each of
    /// <see cref="PatchTypes"/> one at a time. A feature never edits Plugin.cs and never references another
    /// feature's types: shared state goes through Core only.
    ///
    /// Must have a public parameterless constructor.
    /// </summary>
    public interface IRunicFeature
    {
        /// <summary>Short name for log lines, e.g. "Casting".</summary>
        string Name { get; }

        /// <summary>[HarmonyPatch] classes to apply with Harmony.PatchAll(Type). Patch methods must sit
        /// directly on these types (PatchAll(Type) does not recurse into nested types).</summary>
        Type[] PatchTypes { get; }

        /// <summary>Bind config, add registry stages (RunicRegistry.AddItemStage/AddSceneStage), register
        /// spells (SpellRegistry.Register). Runs once, in Plugin.Awake: ObjectDB/ZNetScene are NOT up yet.</summary>
        void Init();
    }
}
