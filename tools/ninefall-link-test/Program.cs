// Offline test of Runic's Ninefall link (DESIGN.md §4d). No game: it loads Runic.dll and the game's managed DLLs, and calls
// NinefallCompat.Link on stub types and, when given, on the real Ninefall.Core.dll.
//   S1 a stub whose ApiVersion is 2: refused, nothing bound, exactly one warning naming version 2      (claim D4d.4)
//   S2 a stub with no ApiVersion field: refused with one warning
//   S3 no API type at all: refused with one warning
//   S4 a stub whose ApiVersion is 1 (control): bound, and the delegates answer the stub's values
//   R1 the real Ninefall.Core: bound, no warning                                                        (D4d.2/3 inputs)
//   R2 every vanilla biome: Ninefall's tier equals Runic's vanilla number (so step 2 of TierOf changes no vanilla biome)
//   R3 every other single-bit biome id Ninefall knows: reported with its tier (read from Ninefall, never hard-coded)
//   R4 every "prefab=tier" pair in NinefallApi.BossPrefabs(): BossTierByHash gives that tier
// Usage: NinefallLinkTest.exe <libs-Tools dir> [<Ninefall.Core.dll>]   (tests the mod's own bin\Runic.dll)
// Exit: 0 PASS, 1 FAIL, 4 NOT ASSESSED (no Ninefall.Core.dll given: S1-S4 only), 2 could not run.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using SysConsole = System.Console;
using Wub_Runic;
using Wub_Runic.Core;

namespace NinefallStubV2 { public static class NinefallApi { public const int ApiVersion = 2; public static int RealmTier(Heightmap.Biome b) => 5; public static int BossTierByHash(int h) => 5; } }
namespace NinefallStubNoVersion { public static class NinefallApi { public static int RealmTier(Heightmap.Biome b) => 5; public static int BossTierByHash(int h) => 5; } }
namespace NinefallStubV1 { public static class NinefallApi { public const int ApiVersion = 1; public static int RealmTier(Heightmap.Biome b) => (int)b == 2 ? 6 : 0; public static int BossTierByHash(int h) => h == 42 ? 3 : 0; } }

namespace NinefallLinkTest
{
    internal static class Program
    {
        static int pass, fail, notAssessed;
        static readonly List<string> warnings = new List<string>();

        static void Check(bool ok, string name, string detail)
        {
            if (ok) pass++; else fail++;
            SysConsole.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}: {detail}");
        }

        static int Main(string[] args)
        {
            if (args.Length < 1 || !Directory.Exists(args[0])) { SysConsole.WriteLine("usage: NinefallLinkTest.exe <libs-Tools dir> [<Ninefall.Core.dll>]"); return 2; }
            string libs = args[0];
            // Runic.dll from the mod's own bin folder (this exe sits in tools/ninefall-link-test/bin); it must not be touched before
            // the resolver below is in place, so Main itself names no Runic type.
            string runicDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "bin"));
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
            {
                string file = new AssemblyName(e.Name).Name + ".dll";
                foreach (string dir in new[] { libs, runicDir, args.Length > 1 ? Path.GetDirectoryName(Path.GetFullPath(args[1])) : null })
                    if (dir != null && File.Exists(Path.Combine(dir, file))) return Assembly.LoadFrom(Path.Combine(dir, file));
                return null;
            };
            try { return Run(args); }
            catch (Exception ex) { SysConsole.WriteLine("could not run: " + ex); return 2; }
        }

        static int Run(string[] args)
        {
            var log = new ManualLogSource("Runic");
            log.LogEvent += (_, e) => { if (e.Level == LogLevel.Warning) warnings.Add(e.Data?.ToString() ?? ""); };
            Plugin.Log = log;

            bool ok = NinefallCompat.Link(typeof(NinefallStubV2.NinefallApi), out var rt, out var bt);
            Check(!ok && rt == null && bt == null && warnings.Count == 1 && warnings[0].Contains("version 2"),
                "S1 ApiVersion 2 is refused", $"linked={ok}, bound={(rt != null) || (bt != null)}, warnings={warnings.Count}: {string.Join(" / ", warnings)}");

            warnings.Clear();
            ok = NinefallCompat.Link(typeof(NinefallStubNoVersion.NinefallApi), out rt, out bt);
            Check(!ok && rt == null && bt == null && warnings.Count == 1, "S2 no ApiVersion is refused", $"linked={ok}, warnings={warnings.Count}: {string.Join(" / ", warnings)}");

            warnings.Clear();
            ok = NinefallCompat.Link(null, out rt, out bt);
            Check(!ok && rt == null && bt == null && warnings.Count == 1, "S3 no API type is refused", $"linked={ok}, warnings={warnings.Count}");

            warnings.Clear();
            ok = NinefallCompat.Link(typeof(NinefallStubV1.NinefallApi), out rt, out bt);
            Check(ok && warnings.Count == 0 && rt != null && bt != null && rt((Heightmap.Biome)2) == 6 && rt(Heightmap.Biome.Meadows) == 0 && bt(42) == 3 && bt(7) == 0,
                "S4 ApiVersion 1 stub links (control)", $"linked={ok}, warnings={warnings.Count}");

            if (args.Length < 2)
            {
                notAssessed++;
                SysConsole.WriteLine("SKIP  R1-R4: no Ninefall.Core.dll given (NOT ASSESSED)");
            }
            else RunReal(args[1]);

            SysConsole.WriteLine($"VERDICT: {(fail > 0 ? "FAIL" : notAssessed > 0 ? "NOT ASSESSED" : "PASS")}  ({pass} pass of {pass + fail} checks run, {notAssessed} not assessed)");
            return fail > 0 ? 1 : notAssessed > 0 ? 4 : 0;
        }

        static void RunReal(string dll)
        {
            Assembly asm = Assembly.LoadFrom(Path.GetFullPath(dll));
            Type api = asm.GetType("Ninefall.Core.NinefallApi", false);
            warnings.Clear();
            bool ok = NinefallCompat.Link(api, out var rt, out var bt);
            object ver = api?.GetField("ApiVersion")?.GetRawConstantValue();
            Check(ok && warnings.Count == 0, "R1 the real Ninefall.Core links", $"ApiVersion {ver}, linked={ok}, warnings={warnings.Count}: {string.Join(" / ", warnings)}");
            if (!ok) return;

            var vanilla = new Dictionary<Heightmap.Biome, int>
            {
                { Heightmap.Biome.Meadows, 1 }, { Heightmap.Biome.BlackForest, 2 }, { Heightmap.Biome.Swamp, 3 }, { Heightmap.Biome.Mountain, 4 },
                { Heightmap.Biome.Plains, 5 }, { Heightmap.Biome.Mistlands, 6 }, { Heightmap.Biome.AshLands, 7 }, { Heightmap.Biome.DeepNorth, 8 },
            };
            var wrong = vanilla.Where(kv => { int t = rt(kv.Key); return t != 0 && t != kv.Value; }).Select(kv => $"{kv.Key}={rt(kv.Key)}").ToList();
            Check(wrong.Count == 0, "R2 vanilla biomes keep their vanilla tier", $"{vanilla.Count - wrong.Count} of {vanilla.Count} agree (0 = falls through){(wrong.Count > 0 ? "; differ: " + string.Join(", ", wrong) : "")}");

            int partners = 0, bad = 0;
            for (int bit = 0; bit < 31; bit++)
            {
                var b = (Heightmap.Biome)(1 << bit);
                if (vanilla.ContainsKey(b) || b == Heightmap.Biome.Ocean) continue;
                int t = rt(b);
                if (t == 0) continue;
                partners++;
                if (t < 1 || t > 8) bad++;
            }
            Check(partners > 0 && bad == 0, "R3 partner biome ids get a tier from Ninefall", $"{partners} non-vanilla biome ids answered, {bad} outside 1-8");

            string[] pairs = (string[])api.GetMethod("BossPrefabs").Invoke(null, null);
            int bossOk = 0;
            var bossBad = new List<string>();
            foreach (string pair in pairs)
            {
                int eq = pair.LastIndexOf('=');
                string prefab = pair.Substring(0, eq);
                int tier = int.Parse(pair.Substring(eq + 1));
                int got = bt(prefab.GetStableHashCode());
                if (got == tier) bossOk++; else bossBad.Add($"#{bossOk + bossBad.Count + 1} got {got}, want {tier}");
            }
            if (pairs.Length == 0) { notAssessed++; SysConsole.WriteLine("SKIP  R4: Ninefall names no realm boss yet (NOT ASSESSED)"); }
            else Check(bossBad.Count == 0, "R4 BossTierByHash agrees with BossPrefabs()", $"{bossOk} of {pairs.Length}{(bossBad.Count > 0 ? "; " + string.Join(", ", bossBad) : "")}");
        }
    }
}
