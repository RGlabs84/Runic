using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace Wub_Runic.Core.Authority
{
    /// <summary>One player's (one character's) Runic progression, owned by the server (DESIGN.md §7b).</summary>
    public sealed class RunicRecord
    {
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("learned")] public List<string> Learned = new List<string>();
        /// <summary>Aett skill level 0..100 per <see cref="Aett"/> (vanilla Skill.m_level).</summary>
        [JsonProperty("level")] public float[] Level = new float[3];
        /// <summary>XP toward the next level per aett (vanilla Skill.m_accumulator).</summary>
        [JsonProperty("accum")] public float[] Accum = new float[3];
        /// <summary>Cooldown end per rune, in world time (ZNet.GetTimeSeconds).</summary>
        [JsonProperty("cooldowns")] public Dictionary<string, double> CooldownEnd = new Dictionary<string, double>();
        /// <summary>World time of the last death (vanilla's soft-death window). Negative = never.</summary>
        [JsonProperty("lastDeath")] public double LastDeath = -1e9;

        public bool IsLearned(string runeId) => runeId != null && Learned.Contains(runeId);

        internal void Sanitise()
        {
            if (Name == null) Name = "";
            if (Learned == null) Learned = new List<string>();
            Learned.RemoveAll(id => RuneCatalog.Get(id) == null);
            var seen = new HashSet<string>();
            Learned.RemoveAll(id => !seen.Add(id));
            if (Level == null || Level.Length != 3) Level = Resize(Level);
            if (Accum == null || Accum.Length != 3) Accum = Resize(Accum);
            for (int i = 0; i < 3; i++)
            {
                Level[i] = Mathf.Clamp(float.IsNaN(Level[i]) ? 0f : Level[i], 0f, 100f);
                Accum[i] = Mathf.Max(0f, float.IsNaN(Accum[i]) ? 0f : Accum[i]);
            }
            if (CooldownEnd == null) CooldownEnd = new Dictionary<string, double>();
            foreach (string k in new List<string>(CooldownEnd.Keys))
                if (RuneCatalog.Get(k) == null) CooldownEnd.Remove(k);
        }

        private static float[] Resize(float[] a)
        {
            var r = new float[3];
            if (a != null) Array.Copy(a, r, Math.Min(3, a.Length));
            return r;
        }
    }

    /// <summary>
    /// The server's records, persisted as JSON beside the world: &lt;worlds_local&gt;/&lt;world&gt;.runic.json.
    /// Never "_main.*" and never a world-save extension (VALHEIM-1.0-SAVE-SYSTEM-FACTS.md naming traps), and outside the
    /// world folder, so vanilla's backup/rename plumbing never deletes it. Written atomically (temp file then replace)
    /// on every world save and on shutdown; read once when the server's ZNet wakes. A file that fails to parse is moved
    /// aside (never overwritten) and the server starts empty, logging an error.
    /// Cloud-stored worlds still keep this file in the LOCAL worlds folder of the machine that hosts them.
    /// </summary>
    public static class RunicStore
    {
        private sealed class FileModel
        {
            [JsonProperty("version")] public int Version = 1;
            [JsonProperty("world")] public string World = "";
            [JsonProperty("players")] public Dictionary<string, RunicRecord> Players = new Dictionary<string, RunicRecord>();
        }

        private static readonly Dictionary<string, RunicRecord> Records = new Dictionary<string, RunicRecord>();
        private static string _path;
        private static bool _dirty;

        public static bool Loaded { get; private set; }

        public static IEnumerable<KeyValuePair<string, RunicRecord>> All => Records;

        public static RunicRecord Get(string key) => key != null && Records.TryGetValue(key, out RunicRecord r) ? r : null;

        public static RunicRecord GetOrCreate(string key, string name)
        {
            if (key == null) return null;
            if (!Records.TryGetValue(key, out RunicRecord r))
            {
                r = new RunicRecord { Name = name ?? "" };
                Records[key] = r;
                _dirty = true;
            }
            else if (!string.IsNullOrEmpty(name) && name != r.Name)
            {
                r.Name = name;
                _dirty = true;
            }
            return r;
        }

        public static void MarkDirty() => _dirty = true;

        internal static string PathFor(string worldName)
        {
            string root = SaveSystem.GetWorldsSaveRootPath(FileHelpers.FileSource.Local);
            return Path.Combine(root, worldName + ".runic.json");
        }

        internal static void Load()
        {
            Records.Clear();
            Loaded = false;
            _dirty = false;
            global::World world = ZNet.World;
            if (world == null || string.IsNullOrEmpty(world.m_name))
            {
                Plugin.Log.LogWarning("Runic: the server has no world name; Runic progression will not be saved this session.");
                _path = null;
                return;
            }
            _path = PathFor(world.m_name);
            string tmp = _path + ".tmp";
            string source = File.Exists(_path) ? _path : File.Exists(tmp) ? tmp : null;   // a crash mid-replace leaves only .tmp
            if (source != null)
            {
                try
                {
                    FileModel model = JsonConvert.DeserializeObject<FileModel>(File.ReadAllText(source));
                    if (model?.Players != null)
                    {
                        foreach (var kv in model.Players)
                        {
                            if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;
                            kv.Value.Sanitise();
                            Records[kv.Key] = kv.Value;
                        }
                    }
                    Plugin.Log.LogInfo($"Runic: loaded {Records.Count} player record(s) from {source}.");
                }
                catch (Exception ex)
                {
                    Records.Clear();
                    string aside = source + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    try { File.Move(source, aside); }
                    catch (Exception moveEx) { Plugin.Log.LogError("Runic: could not move the unreadable file aside: " + moveEx.Message); }
                    Plugin.Log.LogError($"Runic: {source} could not be read and was moved to {aside}. Every player's runes and aett " +
                                        $"skills start EMPTY this session; restore the file by hand to recover them. Reason: {ex.Message}");
                }
            }
            else
            {
                Plugin.Log.LogInfo($"Runic: no saved progression for world '{world.m_name}' yet ({_path}).");
            }
            Loaded = true;
        }

        /// <summary>Writes the file if anything changed (or <paramref name="force"/>). Main thread only.</summary>
        internal static void Save(bool force = false)
        {
            if (!Loaded || _path == null || (!_dirty && !force)) return;
            try
            {
                var model = new FileModel { World = ZNet.World != null ? ZNet.World.m_name : "" };
                foreach (var kv in Records) model.Players[kv.Key] = kv.Value;
                string json = JsonConvert.SerializeObject(model, Formatting.Indented);

                string dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string tmp = _path + ".tmp";
                File.WriteAllText(tmp, json);
                if (File.Exists(_path))
                {
                    try { File.Replace(tmp, _path, null); }
                    catch (Exception)
                    {
                        File.Copy(tmp, _path, true);   // filesystems without an atomic replace
                        File.Delete(tmp);
                    }
                }
                else
                {
                    File.Move(tmp, _path);
                }
                _dirty = false;
                RunicConfig.LogDebug($"Runic: saved {Records.Count} player record(s) to {_path}.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Runic: saving progression to {_path} failed (kept in memory, retried at the next world save): {ex}");
            }
        }

        internal static void Unload()
        {
            Records.Clear();
            Loaded = false;
            _dirty = false;
            _path = null;
        }
    }
}
