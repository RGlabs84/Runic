using System;
using System.Reflection;
using BepInEx.Bootstrap;

namespace Wub_Runic.Core
{
    /// <summary>
    /// Soft link to Ninefall's read-only API (DESIGN.md §4d), shaped like <see cref="WastesCompat"/>. Runic never references
    /// Ninefall's assembly: everything goes by plugin GUID, reflection and delegates, so Runic runs unchanged without it and stays
    /// Jotunn-free. Ninefall answers from static data, so the server and every client get the same answer with nothing sent.
    /// Every call answers 0 when Ninefall is absent, not linked, a different API version, or on any error: Runic then behaves
    /// as it does without Ninefall.
    /// </summary>
    public static class NinefallCompat
    {
        public const string PluginGuid = "wubarrk.ninefall.core";

        /// <summary>The NinefallApi.ApiVersion this file was written for. The version goes up only when a signature changes,
        /// so this is the only version this file can call safely.</summary>
        public const int SupportedApi = 1;

        internal const string ApiTypeName = "Ninefall.Core.NinefallApi, Ninefall.Core";

        private static bool? _installed;
        private static bool _linkTried;
        private static Func<Heightmap.Biome, int> _realmTier;
        private static Func<int, int> _bossTierByHash;

        /// <summary>True when Ninefall is loaded in this process. Cached after the first answer that comes once the world
        /// exists (the same rule as <see cref="WastesCompat.Installed"/>: Runic's Awake runs during chainloading).</summary>
        public static bool Installed
        {
            get
            {
                if (_installed.HasValue) return _installed.Value;
                bool v = Chainloader.PluginInfos != null && Chainloader.PluginInfos.ContainsKey(PluginGuid);
                if (ZNet.instance != null || ObjectDB.instance != null) _installed = v;
                return v;
            }
        }

        /// <summary>True once both API methods are bound.</summary>
        public static bool Linked => _realmTier != null && _bossTierByHash != null;

        /// <summary>Ninefall's progression tier for a biome (a partner realm's own biome id included); 0 when Ninefall is not
        /// installed, not linked, or does not know the biome.</summary>
        public static int RealmTier(Heightmap.Biome biome)
        {
            if (!Installed) return 0;
            EnsureLinked();
            try { return _realmTier != null ? _realmTier(biome) : 0; }
            catch { return 0; }
        }

        /// <summary>The tier of a Ninefall realm boss by prefab hash (ZDO.GetPrefab()); 0 likewise.</summary>
        public static int BossTierByHash(int prefabHash)
        {
            if (!Installed) return 0;
            EnsureLinked();
            try { return _bossTierByHash != null ? _bossTierByHash(prefabHash) : 0; }
            catch { return 0; }
        }

        private static void EnsureLinked()
        {
            if (_linkTried) return;
            // Only once the world exists (the same rule as Installed): by then every plugin has loaded and has its instance,
            // so a miss is real. Before that, answer 0 and try again on a later call.
            if (ZNet.instance == null && ObjectDB.instance == null) return;
            _linkTried = true;
            if (Link(FindApiType(), out _realmTier, out _bossTierByHash))
                Plugin.Log.LogInfo($"Runic: linked to Ninefall's API v{SupportedApi} (realm tiers and realm bosses).");
        }

        /// <summary>The API type by assembly-qualified name, else from the loaded plugin's own assembly (BepInEx loads plugins
        /// from their files, and a by-name lookup does not always see those).</summary>
        private static Type FindApiType()
        {
            try
            {
                Type t = Type.GetType(ApiTypeName, false);
                if (t != null) return t;
                if (Chainloader.PluginInfos != null && Chainloader.PluginInfos.TryGetValue(PluginGuid, out BepInEx.PluginInfo info) && info.Instance != null)
                    return info.Instance.GetType().Assembly.GetType("Ninefall.Core.NinefallApi", false);
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Binds the two API methods of <paramref name="api"/> to delegates, after checking its ApiVersion. Logs one warning and
        /// binds nothing when the type is missing, the version is not <see cref="SupportedApi"/>, or a method is missing.
        /// Returns true when both are bound. Internal so the autotest can run the version guard against a stub type.
        /// </summary>
        internal static bool Link(Type api, out Func<Heightmap.Biome, int> realmTier, out Func<int, int> bossTierByHash)
        {
            realmTier = null;
            bossTierByHash = null;
            try
            {
                if (api == null)
                {
                    Plugin.Log.LogWarning("Runic: Ninefall is loaded but its API type was not found; partner realms and Ninefall bosses keep the vanilla rules.");
                    return false;
                }
                FieldInfo vf = api.GetField("ApiVersion", BindingFlags.Public | BindingFlags.Static);
                object raw = vf != null && vf.IsLiteral ? vf.GetRawConstantValue() : null;
                if (!(raw is int version) || version != SupportedApi)
                {
                    Plugin.Log.LogWarning($"Runic: Ninefall API version {(raw ?? "missing")} is not the supported version {SupportedApi}; the Ninefall link is off.");
                    return false;
                }
                const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
                MethodInfo rt = api.GetMethod("RealmTier", flags, null, new[] { typeof(Heightmap.Biome) }, null);
                MethodInfo bt = api.GetMethod("BossTierByHash", flags, null, new[] { typeof(int) }, null);
                if (rt == null || bt == null || rt.ReturnType != typeof(int) || bt.ReturnType != typeof(int))
                {
                    Plugin.Log.LogWarning("Runic: Ninefall's API is missing RealmTier or BossTierByHash; the Ninefall link is off.");
                    return false;
                }
                realmTier = (Func<Heightmap.Biome, int>)Delegate.CreateDelegate(typeof(Func<Heightmap.Biome, int>), rt);
                bossTierByHash = (Func<int, int>)Delegate.CreateDelegate(typeof(Func<int, int>), bt);
                return true;
            }
            catch (Exception ex)
            {
                realmTier = null;
                bossTierByHash = null;
                Plugin.Log.LogWarning("Runic: could not link to Ninefall's API: " + ex.Message);
                return false;
            }
        }
    }
}
