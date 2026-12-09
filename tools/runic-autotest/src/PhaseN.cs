// Phase N (0.3.0): the Ninefall link (DESIGN.md §4d). Runs in every autotest; what it checks depends on whether
// Ninefall.Core.dll is in the profile (run-autotest.ps1 -ExtraPlugins <path to Ninefall.Core.dll>).
//   Without Ninefall:  N0 NinefallCompat.Installed is false and every answer is 0; vanilla tiers unchanged     (D4d.1)
//   With Ninefall:     N1 Installed and linked, with no link warning in the log
//                      N2 every vanilla biome: TierOf gives its vanilla number
//                      N3 every other single-bit biome id Ninefall answers for: TierOf gives Ninefall's tier       (D4d.2)
//                      N4 every "prefab=tier" pair in NinefallApi.BossPrefabs(): BossDrops.BossTier gives that tier
//                      N5 a kill of each of those bosses that exists as a prefab: one set of its tier's tablets    (D4d.3)
//                         (a boss not built yet stays NOT ASSESSED)
//                         Only kill drops that appear during the kill are counted or removed. OnDeath also sets the
//                         boss's vanilla defeat key in the test world; that world is the autotest's own.
//   Both:              N6 a stub type whose ApiVersion is 2 is refused, nothing bound                               (D4d.4)
//                      N7 a stub bound into NinefallCompat: TierOf and BossTier reach it for ids only the stub knows
//                         (proves the fallback paths, which Ninefall's own data may not reach)        (D4d.2/3 wiring)
//                      N8 with the stub still bound, the synced "Ninefall Link" off: both answer as without Ninefall
//                         (this single-player client is the server, so it may set the synced value), then back on (D4d.6)
// Partner ids and boss names are read from Ninefall at run time and never written into results (Runic is public).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Features.World;

namespace NinefallStubV1ForAutotest
{
    public static class NinefallApi
    {
        public const int ApiVersion = 1;
        public const int PartnerBit = 1 << 20;
        public static int RealmTier(Heightmap.Biome b) => (int)b == PartnerBit ? 6 : 0;
        public static int BossTierByHash(int h) => h == 42 ? 3 : 0;
    }
}

namespace NinefallStubV2ForAutotest
{
    public static class NinefallApi
    {
        public const int ApiVersion = 2;
        public static int RealmTier(Heightmap.Biome b) => 5;
        public static int BossTierByHash(int h) => 5;
    }
}

namespace RunicAutoTest
{
    public partial class AutoTest
    {
        static readonly Dictionary<Heightmap.Biome, int> NVanilla = new Dictionary<Heightmap.Biome, int>
        {
            { Heightmap.Biome.Meadows, 1 }, { Heightmap.Biome.BlackForest, 2 }, { Heightmap.Biome.Swamp, 3 }, { Heightmap.Biome.Mountain, 4 },
            { Heightmap.Biome.Plains, 5 }, { Heightmap.Biome.Mistlands, 6 }, { Heightmap.Biome.AshLands, 7 }, { Heightmap.Biome.DeepNorth, 8 },
        };

        static int NBossTier(int prefabHash)
        {
            return BossDrops.BossTier(prefabHash);
        }

        IEnumerator PhaseN()
        {
            int mark = ConsoleMark();
            var wrongVanilla = NVanilla.Where(kv => WorldTiers.TierOf(kv.Key) != kv.Value).Select(kv => $"{kv.Key}={WorldTiers.TierOf(kv.Key)}").ToList();

            if (!NinefallCompat.Installed)
            {
                Check(NinefallCompat.RealmTier(Heightmap.Biome.Meadows) == 0 && NinefallCompat.BossTierByHash(0) == 0 && !NinefallCompat.Linked && wrongVanilla.Count == 0,
                    "N0 without Ninefall: no link, every answer 0, vanilla tiers unchanged",
                    $"linked={NinefallCompat.Linked}; {NVanilla.Count - wrongVanilla.Count} of {NVanilla.Count} vanilla tiers right{(wrongVanilla.Count > 0 ? ": " + string.Join(", ", wrongVanilla) : "")}");
                // This is the without-Ninefall run: N0 is its claim. N1-N5 belong to the run with Ninefall.Core in the profile
                // (run-autotest.ps1 -ExtraPlugins <Ninefall.Core.dll>), reported there; not a skipped check here.
                Result("INFO", "N1-N5 with Ninefall", "this run has no Ninefall.Core: N1-N5 run in the with-Ninefall run (-ExtraPlugins)");
            }
            else
            {
                NinefallCompat.RealmTier(Heightmap.Biome.Meadows);   // the first call links
                var warn = ConsoleSince(mark).Where(l => l.Contains("Runic:") && l.Contains("Ninefall") && !l.Contains("linked to")).ToList();
                Check(NinefallCompat.Linked && warn.Count == 0, "N1 Ninefall installed and linked",
                    $"linked={NinefallCompat.Linked}, {warn.Count} link warning(s){(warn.Count > 0 ? ": " + warn[0] : "")}");

                Check(wrongVanilla.Count == 0, "N2 vanilla biomes keep their vanilla tier",
                    $"{NVanilla.Count - wrongVanilla.Count} of {NVanilla.Count}{(wrongVanilla.Count > 0 ? "; wrong: " + string.Join(", ", wrongVanilla) : "")}");

                int partners = 0, partnerOk = 0;
                for (int bit = 0; bit < 31; bit++)
                {
                    var b = (Heightmap.Biome)(1 << bit);
                    if (NVanilla.ContainsKey(b) || b == Heightmap.Biome.Ocean) continue;
                    int t = NinefallCompat.RealmTier(b);
                    if (t <= 0) continue;
                    partners++;
                    if (WorldTiers.TierOf(b) == t || WastesCompat.IsWastes(b)) partnerOk++;
                }
                if (partners == 0) Result("SKIP", "N3 partner-realm biome tiers", "NOT ASSESSED: Ninefall answers for no non-vanilla biome id");
                else Check(partnerOk == partners, "N3 partner-realm biomes get Ninefall's tier", $"{partnerOk} of {partners} non-vanilla biome ids");

                Type api = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Ninefall.Core.NinefallApi", false)).FirstOrDefault(t => t != null);
                string[] pairs = api?.GetMethod("BossPrefabs", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, null) as string[] ?? new string[0];
                var bosses = new List<(string prefab, int tier)>();
                foreach (string pair in pairs)
                {
                    int eq = pair.LastIndexOf('=');
                    if (eq > 0 && int.TryParse(pair.Substring(eq + 1), out int tier)) bosses.Add((pair.Substring(0, eq), tier));
                }
                if (bosses.Count == 0) Result("SKIP", "N4 Ninefall boss tiers", "NOT ASSESSED: Ninefall names no realm boss yet");
                else
                {
                    int ok = bosses.Count(bp => NBossTier(bp.prefab.GetStableHashCode()) == bp.tier);
                    Check(ok == bosses.Count, "N4 BossTier gives each Ninefall boss its tier", $"{ok} of {bosses.Count} (BossPrefabs)");
                }

                int n = 0;
                foreach (var (prefab, tier) in bosses)
                {
                    n++;
                    GameObject go = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(prefab) : null;
                    if (go == null || go.GetComponent<Character>() == null)
                    {
                        Result("SKIP", $"N5 boss #{n} kill", $"NOT ASSESSED: boss #{n} (tier {tier}) does not exist as a prefab yet");
                        continue;
                    }
                    yield return NKill(n, go, tier);
                }
            }

            bool linked = NinefallCompat.Link(typeof(NinefallStubV2ForAutotest.NinefallApi), out var rt, out var bt);
            Check(!linked && rt == null && bt == null, "N6 a stub with ApiVersion 2 is refused, nothing bound", $"linked={linked}");

            // N7: put the real link aside, bind the V1 stub as a successful link would, go through the real call sites, put it back.
            bool? wasInstalled = NinefallCompat._installed;
            bool wasTried = NinefallCompat._linkTried;
            var wasRt = NinefallCompat._realmTier;
            var wasBt = NinefallCompat._bossTierByHash;
            try
            {
                bool ok1 = NinefallCompat.Link(typeof(NinefallStubV1ForAutotest.NinefallApi), out var srt, out var sbt);
                NinefallCompat._installed = true;
                NinefallCompat._linkTried = true;
                NinefallCompat._realmTier = srt;
                NinefallCompat._bossTierByHash = sbt;
                var partnerBiome = (Heightmap.Biome)NinefallStubV1ForAutotest.NinefallApi.PartnerBit;
                int partner = WastesCompat.IsWastes(partnerBiome) ? -1 : WorldTiers.TierOf(partnerBiome);
                int meadows = WorldTiers.TierOf(Heightmap.Biome.Meadows);
                int viaFallback = NBossTier(42);
                int vanillaBoss = NBossTier("Eikthyr".GetStableHashCode());
                Check(ok1 && (partner == 6 || partner == -1) && meadows == 1 && viaFallback == 3 && vanillaBoss == 1,
                    "N7 TierOf and BossTier reach a linked API",
                    $"stub linked={ok1}; stub partner id -> {(partner == -1 ? "skipped (that id is The Wastes here)" : partner.ToString())} (want 6), Meadows -> {meadows}, " +
                    $"stub-only boss hash -> {viaFallback} (want 3), Eikthyr -> {vanillaBoss}");

                bool wasOn = WorldConfig.NinefallLink.Value;
                try
                {
                    WorldConfig.NinefallLink.Value = false;
                    int offPartner = partner == -1 ? -1 : WorldTiers.TierOf(partnerBiome);
                    int offBoss = NBossTier(42);
                    Check((offPartner == 1 || offPartner == -1) && offBoss == 0 && NBossTier("Eikthyr".GetStableHashCode()) == 1,
                        "N8 Ninefall Link off: the link is ignored",
                        $"stub partner id -> {(offPartner == -1 ? "skipped" : offPartner.ToString())} (want 1), stub-only boss hash -> {offBoss} (want 0)");
                }
                finally { WorldConfig.NinefallLink.Value = wasOn; }
            }
            finally
            {
                NinefallCompat._installed = wasInstalled;
                NinefallCompat._linkTried = wasTried;
                NinefallCompat._realmTier = wasRt;
                NinefallCompat._bossTierByHash = wasBt;
            }
            yield break;
        }

        IEnumerator NKill(int n, GameObject prefab, int tier)
        {
            Player p = Player.m_localPlayer;
            var expected = new HashSet<string>(RuneCatalog.All.Where(r => r.Tier == tier && !r.WastesOnly).Select(r => RunicIds.Tablet(r.Id)));
            Vector3 at = p.transform.position + p.transform.forward * 12f + Vector3.up;
            var before = new HashSet<int>(UnityEngine.Object.FindObjectsByType<ItemDrop>(FindObjectsSortMode.None).Where(d => d != null).Select(d => d.GetInstanceID()));
            GameObject boss = Instantiate(prefab, at, Quaternion.identity);
            yield return new WaitForSeconds(1f);
            Character ch = boss != null ? boss.GetComponent<Character>() : null;
            if (ch == null) { Result("FAIL", $"N5 boss #{n} kill", "the spawned boss has no Character"); yield break; }
            ch.OnDeath();
            yield return new WaitForSeconds(2f);
            var dropped = UnityEngine.Object.FindObjectsByType<ItemDrop>(FindObjectsSortMode.None)
                .Where(d => d != null && !before.Contains(d.GetInstanceID()) && Vector3.Distance(d.transform.position, at) < 15f)
                .ToList();
            var names = dropped.Select(d => Utils.GetPrefabName(d.gameObject)).Where(nm => nm.StartsWith("Runic_Tablet_", StringComparison.Ordinal)).ToList();
            int right = names.Count(expected.Contains);
            Check(expected.Count > 0 && right == expected.Count && names.Count == expected.Count, $"N5 boss #{n} kill drops tier {tier}'s set",
                $"{right} of {expected.Count} expected tablets, {names.Count} tablets in all");
            foreach (ItemDrop d in dropped)
                if (d != null && d.m_nview != null && d.m_nview.IsValid()) d.m_nview.Destroy();
            if (boss != null) { ZNetView v = boss.GetComponent<ZNetView>(); if (v != null && v.IsValid()) v.Destroy(); }
        }
    }
}
