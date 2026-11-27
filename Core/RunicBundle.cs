using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace Wub_Runic.Core
{
    /// <summary>
    /// The ONE loader of the embedded AssetBundle "runic_assets" (built by unity/build-bundle.sh, embedded by the csproj as
    /// Runic.Bundles.runic_assets). Several features read it (World: the rune stone; Items: the Runic station and its
    /// extensions), and Unity refuses to open the same bundle twice ("another AssetBundle with the same files is already
    /// loaded"), so it lives in Core and is opened exactly once per process.
    ///
    /// Loaded from memory (the bytes are copied, so no stream has to outlive the bundle: the LZ4 LoadFromStream trap
    /// YggdrasilsReckoning's DonorDress.cs records cannot happen). It carries geometry only (meshes, colliders, prefabs
    /// of MeshFilter + MeshRenderer with empty slots + MeshCollider); it loads on a headless dedicated server too.
    /// Any failure is logged once and <see cref="Bundle"/> stays null: every caller has a vanilla fallback.
    /// </summary>
    public static class RunicBundle
    {
        public const string ResourceName = "Runic.Bundles.runic_assets";

        private static bool _tried;
        private static AssetBundle _bundle;

        private static bool IsAlive(UnityEngine.Object o) => !ReferenceEquals(o, null) && o != null;

        /// <summary>The open bundle, or null (not embedded, or it would not open).</summary>
        public static AssetBundle Bundle
        {
            get
            {
                Load();
                return IsAlive(_bundle) ? _bundle : null;
            }
        }

        /// <summary>An asset by name, or null (no bundle, no such asset, or it threw).</summary>
        public static T Get<T>(string name) where T : UnityEngine.Object
        {
            AssetBundle b = Bundle;
            if (b == null) return null;
            try
            {
                return b.LoadAsset<T>(name);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Runic: loading '{name}' from '{ResourceName}' failed. {e.Message}");
                return null;
            }
        }

        /// <summary>Every asset name in the bundle (for diagnostics), or an empty array.</summary>
        public static string[] AssetNames
        {
            get
            {
                AssetBundle b = Bundle;
                try { return b != null ? b.GetAllAssetNames() : new string[0]; }
                catch { return new string[0]; }
            }
        }

        private static void Load()
        {
            if (_tried) return;
            _tried = true;
            try
            {
                byte[] bytes;
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
                {
                    if (s == null)
                    {
                        Plugin.Log.LogInfo($"Runic: no embedded '{ResourceName}' - the rune stone and the Runic station use vanilla meshes.");
                        return;
                    }
                    bytes = new byte[s.Length];
                    int read = 0;
                    while (read < bytes.Length)
                    {
                        int n = s.Read(bytes, read, bytes.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read != bytes.Length) throw new IOException($"read {read} of {bytes.Length} bytes");
                }

                _bundle = AssetBundle.LoadFromMemory(bytes);
                if (_bundle == null)
                {
                    Plugin.Log.LogWarning($"Runic: '{ResourceName}' ({bytes.Length / 1024} KB) did not open as an AssetBundle (built with a different Unity?) - the rune stone and the Runic station use vanilla meshes.");
                    return;
                }
                RunicConfig.LogDebug($"Core: bundle '{ResourceName}' opened ({bytes.Length / 1024} KB): [{string.Join(", ", _bundle.GetAllAssetNames())}].");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Runic: loading '{ResourceName}' failed - the rune stone and the Runic station use vanilla meshes. {e}");
                _bundle = null;
            }
        }
    }
}
