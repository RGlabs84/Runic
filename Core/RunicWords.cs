using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using HarmonyLib;

namespace Wub_Runic.Core
{
    /// <summary>
    /// Every $runic_ token in the player's game language (9L, libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md; the no-Jotunn
    /// shape of Njord's Core/NjordLocalization.cs). Features call <see cref="Add"/> with the English from Init; a postfix on
    /// Localization.SetupLanguage writes the words into Valheim's own dictionary after every language change, English first
    /// and the language on top, so a key a language lacks stays English. Item m_name/m_description must be $tokens: they
    /// double as recipe/stack identity.
    ///
    /// Where a word comes from (later wins, key by key):
    ///   1. English, from the code (<see cref="Add"/>): always there, so a token never shows as "[runic_...]".
    ///   2. Translations/&lt;Language&gt;/runic.json, embedded in the DLL (Translations/English/runic.json is the translators' source).
    ///   3. BepInEx/config/Runic/Translations/&lt;Language&gt;/*.json on the player's machine: fix a word or add a language with no
    ///      rebuild. A broken file is a warning and is skipped; a key the code does not know is never shown.
    /// Config names and descriptions, the console and the log stay English (9L rule 6).
    /// </summary>
    [HarmonyPatch]
    public static class RunicWords
    {
        public const string ResourcePrefix = "Runic.Translations.";
        public const string TemplateFile = "TEMPLATE-English.json";
        public static string OverrideDir => Path.Combine(Paths.ConfigPath, "Runic", "Translations");

        /// <summary>The English source, as the features added it (token without '$').</summary>
        internal static readonly Dictionary<string, string> English = new Dictionary<string, string>();

        /// <summary>Every language's words (built-in plus overrides), English excluded unless an override file names it.</summary>
        internal static readonly Dictionary<string, Dictionary<string, string>> Languages = new Dictionary<string, Dictionary<string, string>>();

        /// <summary>The language last set up (Valheim's own name, e.g. "German").</summary>
        internal static string Language { get; private set; } = "English";

        private static readonly AccessTools.FieldRef<global::Localization, Dictionary<string, string>> Translations =
            AccessTools.FieldRefAccess<global::Localization, Dictionary<string, string>>("m_translations");

        private static bool _loaded;
        private static int _templateCount = -1;

        /// <summary>Token with or without the leading '$', e.g. Add("$runic_spellbook", "Runic Spellbook").</summary>
        public static void Add(string token, string english)
        {
            if (string.IsNullOrEmpty(token)) return;
            string key = token.TrimStart('$');
            English[key] = english;
            // Late additions (after the language was set up) still show up, in the player's language.
            global::Localization loc = global::Localization.m_instance;
            if (loc != null) loc.AddWord(key, Word(key));
        }

        /// <summary>The word for a key in the current language, else its English.</summary>
        internal static string Word(string key)
        {
            if (Language != "English" && Languages.TryGetValue(Language, out var lang) && lang.TryGetValue(key, out string w)) return w;
            if (Languages.TryGetValue("English", out var en) && en.TryGetValue(key, out string e)) return e;   // an English override
            return English.TryGetValue(key, out string s) ? s : key;
        }

        /// <summary>From Plugin.Awake after the features have added their words: loads the built-in and override files,
        /// logs what loaded, and writes the template. Harmless on a headless server (no Localization is touched).</summary>
        internal static void Setup()
        {
            Load();
            var parts = new List<string> { $"English {English.Count}" };
            foreach (var kv in Languages) parts.Add($"{kv.Key} {CountKnown(kv.Value)}");
            Plugin.Log.LogInfo($"Localization: {Languages.Count + (Languages.ContainsKey("English") ? 0 : 1)} languages ({string.Join(", ", parts)}) of {English.Count} tokens.");
            WriteTemplateIfChanged();
            // Localization may have been built before the patch was applied (9L, "A mod without Jotunn"): set it up now.
            global::Localization loc = global::Localization.m_instance;
            if (loc != null) SetupLanguage_Postfix(loc, loc.GetSelectedLanguage());
        }

        private static int CountKnown(Dictionary<string, string> words)
        {
            int n = 0;
            foreach (string k in words.Keys) if (English.ContainsKey(k)) n++;
            return n;
        }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try { LoadEmbedded(); }
            catch (Exception e) { Plugin.Log.LogWarning("Runic: built-in translations not loaded (English stays): " + e.Message); }
            try { LoadOverrides(); }
            catch (Exception e) { Plugin.Log.LogWarning("Runic: translation overrides not loaded: " + e.Message); }
        }

        private static void LoadEmbedded()
        {
            Assembly asm = typeof(RunicWords).Assembly;
            foreach (string name in asm.GetManifestResourceNames())
            {
                if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.Ordinal)) continue;
                string lang = name.Substring(ResourcePrefix.Length, name.Length - ResourcePrefix.Length - ".json".Length);
                if (lang == "English") continue;   // the English file mirrors the code (tools/check_translations.py); the code is the source
                try
                {
                    using (Stream s = asm.GetManifestResourceStream(name))
                    using (var r = new StreamReader(s, Encoding.UTF8))
                        Merge(lang, r.ReadToEnd(), "built-in " + lang);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"Runic: built-in {lang} translation skipped: {e.Message}");
                }
            }
        }

        private static void LoadOverrides()
        {
            string root = OverrideDir;
            if (!Directory.Exists(root)) return;
            foreach (string dir in Directory.GetDirectories(root))
            {
                string lang = Path.GetFileName(dir);
                foreach (string file in Directory.GetFiles(dir, "*.json"))
                {
                    try
                    {
                        int unknown = Merge(lang, File.ReadAllText(file, Encoding.UTF8), file);
                        Plugin.Log.LogInfo($"Runic: translation override loaded: {lang}/{Path.GetFileName(file)}" +
                                           (unknown > 0 ? $" ({unknown} key(s) Runic does not use, ignored)" : ""));
                    }
                    catch (Exception e)
                    {
                        Plugin.Log.LogWarning($"Runic: translation override {file} skipped: {e.Message}");
                    }
                }
            }
        }

        /// <summary>Adds a file's words to a language. Returns how many of its keys Runic does not use (they are kept,
        /// harmless, and never shown: only keys the code added are written into the game).</summary>
        private static int Merge(string lang, string json, string source)
        {
            if (string.IsNullOrEmpty(lang) || !char.IsUpper(lang[0]))
            {
                Plugin.Log.LogWarning($"Runic: {source}: '{lang}' is not a Valheim language name (e.g. German, Portuguese_Brazilian); skipped.");
                return 0;
            }
            Dictionary<string, string> parsed = FlatJson.Parse(json);
            if (!Languages.TryGetValue(lang, out var words)) Languages[lang] = words = new Dictionary<string, string>();
            int unknown = 0;
            foreach (var kv in parsed)
            {
                string key = kv.Key.TrimStart('$');
                if (string.IsNullOrEmpty(kv.Value)) continue;   // empty = "not translated yet": English shows
                if (!English.ContainsKey(key)) unknown++;
                words[key] = kv.Value;
            }
            return unknown;
        }

        /// <summary>The current English next to the overrides, for anyone writing a translation. It sits at the folder's top
        /// level, where nothing is loaded from, and is rewritten only when the English grew or changed.</summary>
        internal static void WriteTemplateIfChanged()
        {
            if (English.Count == _templateCount) return;
            _templateCount = English.Count;
            try
            {
                var sorted = new SortedDictionary<string, string>(English, StringComparer.Ordinal);
                string text = FlatJson.Write(sorted);
                string path = Path.Combine(OverrideDir, TemplateFile);
                if (File.Exists(path) && File.ReadAllText(path, Encoding.UTF8) == text) return;
                Directory.CreateDirectory(OverrideDir);
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Runic: translation template not written (non-fatal): " + e.Message);
            }
        }

        [HarmonyPatch(typeof(global::Localization), nameof(global::Localization.SetupLanguage))]
        [HarmonyPostfix]
        private static void SetupLanguage_Postfix(global::Localization __instance, string language)
        {
            try
            {
                Load();
                Language = string.IsNullOrEmpty(language) ? "English" : language;
                Dictionary<string, string> map = Translations(__instance);
                foreach (string key in English.Keys) map[key] = Word(key);
                // Localize keeps an LRU cache of what it already translated: flush it, or a language change keeps old words.
                object cache = AccessTools.Field(typeof(global::Localization), "m_cache")?.GetValue(__instance);
                cache?.GetType().GetMethod("EvictAll")?.Invoke(cache, null);
                WriteTemplateIfChanged();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: localization injection failed (names may show raw $tokens). Reason: " + ex);
            }
        }

        /// <summary>Words some features add when the world loads (after Awake): keep the template whole for translators.</summary>
        [HarmonyPatch(typeof(ZNet), nameof(ZNet.Start))]
        [HarmonyPostfix]
        private static void ZNetStart_Postfix()
        {
            try
            {
                int before = _templateCount;
                WriteTemplateIfChanged();
                if (before >= 0 && _templateCount != before)
                    Plugin.Log.LogInfo($"Runic: localization now holds {English.Count} tokens (was {before} at load).");
            }
            catch { }
        }
    }

    /// <summary>
    /// A JSON object of string values, nothing more: what a translation file is. Copied from Njord's Core/NjordLocalization.cs
    /// (FlatJson, 9L recipe "A mod without Jotunn"). Anything else (a nested object, a number, a trailing comma) is an error,
    /// and the file is skipped with a warning.
    /// </summary>
    public static class FlatJson
    {
        public static Dictionary<string, string> Parse(string json)
        {
            var result = new Dictionary<string, string>();
            int i = 0;
            if (json == null) throw new FormatException("empty file");
            if (json.Length > 0 && json[0] == '﻿') i++;   // a BOM is tolerated here; check_translations refuses it in the repo

            Skip(json, ref i);
            Expect(json, ref i, '{');
            Skip(json, ref i);
            if (Peek(json, i) == '}') { i++; return End(json, i, result); }

            while (true)
            {
                Skip(json, ref i);
                string key = ReadString(json, ref i);
                Skip(json, ref i);
                Expect(json, ref i, ':');
                Skip(json, ref i);
                string value = ReadString(json, ref i);
                result[key] = value;
                Skip(json, ref i);
                char c = Peek(json, i);
                if (c == ',') { i++; continue; }
                if (c == '}') { i++; return End(json, i, result); }
                throw new FormatException($"',' or '}}' expected at character {i}");
            }
        }

        private static Dictionary<string, string> End(string json, int i, Dictionary<string, string> result)
        {
            Skip(json, ref i);
            if (i < json.Length) throw new FormatException($"text after the closing '}}' at character {i}");
            return result;
        }

        private static char Peek(string s, int i) => i < s.Length ? s[i] : '\0';

        private static void Skip(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static void Expect(string s, ref int i, char c)
        {
            if (Peek(s, i) != c) throw new FormatException($"'{c}' expected at character {i}");
            i++;
        }

        private static string ReadString(string s, ref int i)
        {
            Expect(s, ref i, '"');
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException("a string never ends");
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) throw new FormatException("a string never ends");
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("a \\u escape is cut short");
                        sb.Append((char)int.Parse(s.Substring(i, 4), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw new FormatException($"unknown escape \\{e} at character {i - 1}");
                }
            }
        }

        public static string Write(IDictionary<string, string> words)
        {
            var sb = new StringBuilder("{\n");
            int n = 0;
            foreach (var kv in words)
            {
                sb.Append("  ").Append(Quote(kv.Key)).Append(": ").Append(Quote(kv.Value));
                sb.Append(++n < words.Count ? ",\n" : "\n");
            }
            return sb.Append("}\n").ToString();
        }

        private static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
