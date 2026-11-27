using System.Collections.Generic;

namespace Wub_Runic.Core
{
    /// <summary>
    /// Cached stable hashes. <c>GetStableHashCode()</c> walks the whole string every call and is hit on
    /// hot paths (every hit, every VFX frame), while a name's hash never changes.
    ///
    /// Populated lazily rather than in a static constructor: static init runs at plugin load, and
    /// <c>GetStableHashCode</c> is a Valheim extension method, so touching it that early is an
    /// unnecessary dependency on assembly load order.
    /// </summary>
    public static class RunicHash
    {
        private static readonly Dictionary<string, int> Cache = new Dictionary<string, int>();

        public static int Of(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;

            if (Cache.TryGetValue(name, out int hash)) return hash;

            hash = name.GetStableHashCode();
            Cache[name] = hash;
            return hash;
        }
    }
}
