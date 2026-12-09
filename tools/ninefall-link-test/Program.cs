// Offline test of Runic's Ninefall link (DESIGN.md §4d). No game: it loads Runic.dll and the game's managed DLLs, and calls
// NinefallCompat.Link on stub types and, when given, on the real Ninefall.Core.dll.
//   S1 a stub whose ApiVersion is 2: refused, nothing bound, exactly one warning naming version 2      (claim D4d.4)
//   S2 a stub with no ApiVersion field: refused with one warning
//   S3 no API type at all: refused with one warning
//   S4 a stub whose ApiVersion is 1 (control): bound, and the delegates answer the stub's values
//   W1 with the V1 stub bound into NinefallCompat: WorldTiers.TierOf gives the stub's tier for a non-vanilla id, and
//      still the vanilla number for a vanilla biome the stub does not know                                 (D4d.2 wiring)
//   W2 likewise BossDrops.BossTier: a hash only the stub knows gets the stub's tier (the fallback is reached), and a
//      vanilla boss keeps the vanilla table's tier                                                         (D4d.3 wiring)
//   W3 the synced "Ninefall Link" entry (a real BepInEx ConfigEntry in a throwaway config folder) off: TierOf and BossTier
//      answer as without Ninefall; on again: the stub's answers come back at once, with nothing reloaded           (D4d.6)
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
namespace NinefallStubV1 { public static class NinefallApi { public const int ApiVersion = 1; public const int PartnerBit = 1 << 20; public static int RealmTier(Heightmap.Biome b) => (int)b == PartnerBit ? 6 : 0; public static int BossTierByHash(int h) => h == 42 ? 3 : 0; } }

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
                // The game's own Managed folder last: libs-Tools does not carry every Unity module (SharedInternalsModule).
                string managed = Environment.GetEnvironmentVariable("VALHEIM_MANAGED") ?? @"C:\Program Files (x86)\Steam\steamapps\common\Valheim\valheim_Data\Managed";
                foreach (string dir in new[] { libs, runicDir, args.Length > 1 ? Path.GetDirectoryName(Path.GetFullPath(args[1])) : null, managed })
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
            Check(ok && warnings.Count == 0 && rt != null && bt != null && rt((Heightmap.Biome)NinefallStubV1.NinefallApi.PartnerBit) == 6 && rt(Heightmap.Biome.Meadows) == 0 && bt(42) == 3 && bt(7) == 0,
                "S4 ApiVersion 1 stub links (control)", $"linked={ok}, warnings={warnings.Count}");

            RunWiring(rt, bt);

            if (args.Length < 2)
            {
                notAssessed++;
                SysConsole.WriteLine("SKIP  R1-R4: no Ninefall.Core.dll given (NOT ASSESSED)");
            }
            else RunReal(args[1]);

            SysConsole.WriteLine($"VERDICT: {(fail > 0 ? "FAIL" : notAssessed > 0 ? "NOT ASSESSED" : "PASS")}  ({pass} pass of {pass + fail} checks run, {notAssessed} not assessed)");
            return fail > 0 ? 1 : notAssessed > 0 ? 4 : 0;
        }

        /// <summary>W1/W2: bind the V1 stub straight into NinefallCompat (as a successful link would) and go through the real
        /// call sites. The Wastes is not installed here, and WastesCompat is told so.</summary>
        static void RunWiring(Func<Heightmap.Biome, int> rt, Func<int, int> bt)
        {
            WastesCompat._installed = false;   // not installed here; set so BepInEx's Chainloader (which needs a game) is not touched
            NinefallCompat._installed = true;
            NinefallCompat._linkTried = true;
            NinefallCompat._realmTier = rt;
            NinefallCompat._bossTierByHash = bt;
            try
            {
                int partner = Wub_Runic.Features.World.WorldTiers.TierOf((Heightmap.Biome)NinefallStubV1.NinefallApi.PartnerBit);
                int meadows = Wub_Runic.Features.World.WorldTiers.TierOf(Heightmap.Biome.Meadows);
                int mistlands = Wub_Runic.Features.World.WorldTiers.TierOf(Heightmap.Biome.Mistlands);
                Check(partner == 6 && meadows == 1 && mistlands == 6, "W1 TierOf reaches Ninefall's tier",
                    $"stub partner id -> {partner} (want 6; 1 without the link), Meadows -> {meadows}, Mistlands -> {mistlands}");

                int viaFallback = Wub_Runic.Features.World.BossDrops.BossTier(42);
                int unknown = Wub_Runic.Features.World.BossDrops.BossTier(7);
                int vanilla = Wub_Runic.Features.World.BossDrops.BossTier("Eikthyr".GetStableHashCode());
                Check(viaFallback == 3 && unknown == 0 && vanilla == 1, "W2 BossTier reaches Ninefall's boss tier",
                    $"stub-only hash -> {viaFallback} (want 3; 0 without the fallback), unknown -> {unknown}, Eikthyr -> {vanilla}");

                RunSwitch();
            }
            finally
            {
                WastesCompat._installed = null;
                NinefallCompat._installed = null;
                NinefallCompat._linkTried = false;
                NinefallCompat._realmTier = null;
                NinefallCompat._bossTierByHash = null;
            }
        }

        /// <summary>W3: bind a real "Ninefall Link" entry (BepInEx's paths pointed at a throwaway folder first, because
        /// ConfigFile's static setup needs them) and flip it. The stub is still bound by RunWiring.</summary>
        static void RunSwitch()
        {
            string root = Path.Combine(Path.GetTempPath(), "runic-linktest-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "BepInEx", "config"));
                typeof(BepInEx.Paths).GetMethod("SetExecutablePath", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { Path.Combine(root, "game.exe"), Path.Combine(root, "BepInEx"), null, null });
                var cfg = new BepInEx.Configuration.ConfigFile(Path.Combine(root, "BepInEx", "config", "linktest.cfg"), false);
                Wub_Runic.Features.World.WorldConfig.NinefallLink = cfg.Bind("World - Compatibility", "Ninefall Link", true, "test");
                var partner = (Heightmap.Biome)NinefallStubV1.NinefallApi.PartnerBit;
                int onTier = Wub_Runic.Features.World.WorldTiers.TierOf(partner), onBoss = Wub_Runic.Features.World.BossDrops.BossTier(42);
                Wub_Runic.Features.World.WorldConfig.NinefallLink.Value = false;
                int offTier = Wub_Runic.Features.World.WorldTiers.TierOf(partner), offBoss = Wub_Runic.Features.World.BossDrops.BossTier(42);
                int offEik = Wub_Runic.Features.World.BossDrops.BossTier("Eikthyr".GetStableHashCode());
                Wub_Runic.Features.World.WorldConfig.NinefallLink.Value = true;
                int backTier = Wub_Runic.Features.World.WorldTiers.TierOf(partner), backBoss = Wub_Runic.Features.World.BossDrops.BossTier(42);
                Check(onTier == 6 && onBoss == 3 && offTier == 1 && offBoss == 0 && offEik == 1 && backTier == 6 && backBoss == 3,
                    "W3 Ninefall Link off ignores the link, on restores it",
                    $"on: tier {onTier}, boss {onBoss}; off: tier {offTier} (want 1), boss {offBoss} (want 0), Eikthyr {offEik}; on again: tier {backTier}, boss {backBoss}");
            }
            catch (Exception ex)
            {
                notAssessed++;
                SysConsole.WriteLine("SKIP  W3: could not bind a config entry outside the game (NOT ASSESSED): " + ex.GetBaseException().Message);
            }
            finally
            {
                Wub_Runic.Features.World.WorldConfig.NinefallLink = null;
                try { Directory.Delete(root, true); } catch { }
            }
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
            // Since Ninefall main 63656c8 a partner id gets a tier only when the game gave that partner biome an id (Expand World
            // Data and the partner installed); with neither, Ninefall answers for none, and R3 has nothing to judge.
            if (partners == 0) { notAssessed++; SysConsole.WriteLine("SKIP  R3: Ninefall answers for no non-vanilla biome id (no partner biome registered here) (NOT ASSESSED)"); }
            else Check(bad == 0, "R3 partner biome ids get a tier from Ninefall", $"{partners} non-vanilla biome ids answered, {bad} outside 1-8");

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
