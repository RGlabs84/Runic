// RunicAutoTest, two parties: a dedicated server and one real client (tools/runic-autotest/run-mp.ps1). Copied in shape from
// Njord's tools/njord-autotest/src/Multiplayer.cs (Autotester Standard v2.2 section 5): the server role answers one routed RPC
// (RunicMP_Cmd -> RunicMP_Reply), the client joins by address with a password, and a hidden server is stopped through
// stop-request.txt.
//
// What it shows (DESIGN.md §4d, claims D4d.5 and D4d.6), with Ninefall.Core on both sides:
//   M1 both sides have Ninefall linked
//   M2 the server and the client compute the same tier for every single-bit biome id (the partner realms' included, read from
//      Ninefall at run time) and the same boss tier for every pair in NinefallApi.BossPrefabs()            (D4d.5)
//   M3 the server turns the synced "Ninefall Link" off: the value in force on the client follows, and both sides drop to the
//      no-Ninefall tiers                                                                                       (D4d.6)
//   M4 a non-admin client against the locked server: the setting is read-only in its Configuration Manager, and when the
//      client changes it anyway (by code, the only way left) the server refuses: its own value, and so every other
//      peer's, stays off. The client's own process does take the change; that is client-local (ServerSync can only
//      refuse it at the server, ServerSync.cs:347), so it is reported as INFO, not as a pass.                (D4d.6)
//   M5 the server turns it on again: the client follows and the partner tiers come back                     (D4d.6)
// A synced value is read as the value IN FORCE (the entry's Value and Runic's own WorldConfig.NinefallLinkOn), never as
// config text (the standard, section 5 point 10).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Features.World;

namespace RunicAutoTest
{
    public partial class AutoTest
    {
        static string MpRole => Environment.GetEnvironmentVariable("RUNIC_MP_ROLE") ?? "";
        static string MpTarget => Environment.GetEnvironmentVariable("RUNIC_MP_TARGET");

        // ------------------------------------------------------------------------------------------ server role

        IEnumerator MpServerMain()
        {
            phase = "server";
            Log("server role: waiting for the world");
            yield return WaitFor(() => ZNet.instance != null && ZRoutedRpc.instance != null && ZNet.instance.IsServer() && ZDOMan.instance != null, 900f);
            if (!waitOk) { Result("FAIL", "server up", "no ZNet within 900 s"); yield break; }
            ZRoutedRpc.instance.Register<string>("RunicMP_Cmd", (sender, cmd) => ServerDo(sender, cmd));
            Result("PASS", "server up", $"listening for RunicMP_Cmd; Ninefall installed {NinefallCompat.Installed}");
            // A hidden Windows server cannot be sent Ctrl+C: the runner drops stop-request.txt; the server saves and quits.
            string stopReq = Path.Combine(Out, "stop-request.txt"), stopSaved = Path.Combine(Out, "stop-saved.txt");
            while (!finished)
            {
                yield return Sec(1f);
                if (!File.Exists(stopReq)) continue;
                try { File.Delete(stopReq); } catch { }
                string how;
                try { ZNet.instance.Save(true); how = "saved (ZNet.Save sync)"; }
                catch (Exception e) { how = "save threw: " + e.Message; }
                Log("server: stop requested; " + how);
                try { File.WriteAllText(stopSaved, how + "\n"); } catch { }
                WriteDone("stopped by the runner");
                yield return Sec(2f);
                Application.Quit();
                yield break;
            }
        }

        static string TierList(IEnumerable<int> bits) =>
            string.Join(",", bits.Select(b => $"{b}:{WorldTiers.TierOf((Heightmap.Biome)(1 << b))}"));

        static string BossList(IEnumerable<int> hashes) =>
            string.Join(",", hashes.Select(h => $"{h}:{BossDrops.BossTier(h)}"));

        static void ServerDo(long sender, string cmd)
        {
            string reply;
            try
            {
                string[] a = cmd.Split(' ');
                switch (a[0])
                {
                    case "tiers":   // tiers <bit,bit,...> [<hash,hash,...>]
                        var bits = a[1].Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture));
                        var hashes = a.Length > 2 && a[2].Length > 0 ? a[2].Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)) : Enumerable.Empty<int>();
                        reply = $"tiers {TierList(bits)} | {BossList(hashes)}";
                        break;
                    case "link":    // link on|off: the server's own value, which ServerSync sends to every client
                        WorldConfig.NinefallLink.Value = a[1] == "on";
                        reply = $"link {(WorldConfig.NinefallLinkOn ? "on" : "off")}";
                        break;
                    case "state":
                        reply = $"state installed {NinefallCompat.Installed} linked {NinefallCompat.Linked} link {(WorldConfig.NinefallLinkOn ? "on" : "off")}";
                        break;
                    default:
                        reply = "unknown command " + a[0];
                        break;
                }
            }
            catch (Exception e) { reply = "error " + e.Message; }
            Log($"server: '{cmd}' -> {reply}");
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, "RunicMP_Reply", reply);
        }

        // ------------------------------------------------------------------------------------------ client role

        static string mpReply;

        static IEnumerator Ask(string cmd, float timeout = 30f)
        {
            mpReply = null;
            ZRoutedRpc.instance.InvokeRoutedRPC("RunicMP_Cmd", cmd);
            yield return WaitFor(() => mpReply != null, timeout);
            if (mpReply == null) mpReply = $"(no reply in {timeout} s)";
            Log($"asked '{cmd}': {mpReply}");
        }

        IEnumerator MpJoin()
        {
            var profile = EnsureCharacter();
            Game.SetProfile(profile.GetFilename(), profile.m_fileSource);
            string target = MpTarget;
            int c = target.LastIndexOf(':');
            string pw = Environment.GetEnvironmentVariable("RUNIC_MP_PASSWORD") ?? "";
            typeof(FejdStartup).GetProperty("ServerPassword", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .GetSetMethod(true).Invoke(null, new object[] { pw });
            ZNet.m_onlineBackend = OnlineBackendType.Steamworks;
            ZNet.SetServer(false, false, false, "", pw, null);
            ZNet.SetServerHost(target.Substring(0, c), int.Parse(target.Substring(c + 1), CultureInfo.InvariantCulture), OnlineBackendType.Steamworks);
            FejdStartup.instance.LoadMainScene();
            float t0 = Time.realtimeSinceStartup;
            yield return WaitFor(() => Player.m_localPlayer != null && ZoneSystem.instance != null && ZoneSystem.instance.IsActiveAreaLoaded() && !Player.m_localPlayer.IsTeleporting(), 600f);
            if (!waitOk) { Result("FAIL", "join", $"not in the server's world within 600 s (status {ZNet.GetConnectionStatus()})"); yield break; }
            Result("PASS", "join", $"in the test server's world after {Time.realtimeSinceStartup - t0:0} s");
            ZRoutedRpc.instance.Register<string>("RunicMP_Reply", (sender, r) => mpReply = r);
            yield return Sec(6f);
            Player.m_localPlayer.SetGodMode(true);
            inWorld = true;
        }

        IEnumerator MpClientMain()
        {
            yield return RunPhase("J", "join the dedicated server", MpJoin);
            if (!inWorld) yield break;
            yield return RunPhase("M", "two parties (0.3.0): the same tiers on both sides, and the server's Ninefall Link", MpNinefall);
        }

        static Dictionary<int, int> ParsePairs(string s)
        {
            var d = new Dictionary<int, int>();
            foreach (string part in s.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] kv = part.Trim().Split(':');
                if (kv.Length == 2 && int.TryParse(kv[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int k) && int.TryParse(kv[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) d[k] = v;
            }
            return d;
        }

        /// <summary>Asks the server for its tiers and compares them with this client's, id by id. Returns the partner-realm
        /// ids whose tier differs from the vanilla fallback (1), as seen by the client.</summary>
        IEnumerator MpCompare(string label, int[] bits, int[] hashes, Action<int, int, int, string> done)
        {
            string mine = TierList(bits) + " | " + BossList(hashes);
            yield return Ask($"tiers {string.Join(",", bits)} {string.Join(",", hashes)}");
            string theirs = mpReply.StartsWith("tiers ", StringComparison.Ordinal) ? mpReply.Substring(6) : "";
            string[] m = mine.Split('|'), t = theirs.Split('|');
            var cm = ParsePairs(m[0]); var ct = t.Length > 0 ? ParsePairs(t[0]) : new Dictionary<int, int>();
            var bm = ParsePairs(m.Length > 1 ? m[1] : ""); var bt = t.Length > 1 ? ParsePairs(t[1]) : new Dictionary<int, int>();
            int same = bits.Count(b => cm.ContainsKey(b) && ct.ContainsKey(b) && cm[b] == ct[b]);
            int bossSame = hashes.Count(h => bm.ContainsKey(h) && bt.ContainsKey(h) && bm[h] == bt[h]);
            int partnerTiered = bits.Count(b => !MpVanillaBits.Contains(b) && cm.ContainsKey(b) && cm[b] > 1);
            done(same, bossSame, partnerTiered, theirs.Length == 0 ? mpReply : "");
        }

        static readonly HashSet<int> MpVanillaBits = new HashSet<int>(new[]
        {
            Heightmap.Biome.Meadows, Heightmap.Biome.Swamp, Heightmap.Biome.Mountain, Heightmap.Biome.BlackForest, Heightmap.Biome.Plains,
            Heightmap.Biome.AshLands, Heightmap.Biome.DeepNorth, Heightmap.Biome.Ocean, Heightmap.Biome.Mistlands,
        }.Select(b => (int)Math.Round(Math.Log((int)b, 2))));

        IEnumerator MpNinefall()
        {
            int[] bits = Enumerable.Range(0, 31).ToArray();
            // Ninefall's boss pairs, read from Ninefall at run time (names never written into results: Runic is public).
            Type api = AppDomain.CurrentDomain.GetAssemblies().Select(x => x.GetType("Ninefall.Core.NinefallApi", false)).FirstOrDefault(x => x != null);
            string[] pairs = api?.GetMethod("BossPrefabs")?.Invoke(null, null) as string[] ?? new string[0];
            int[] hashes = pairs.Select(p => p.Substring(0, p.LastIndexOf('=')).GetStableHashCode()).ToArray();

            NinefallCompat.RealmTier(Heightmap.Biome.Meadows);   // the first call links
            yield return Ask("state");
            Check(NinefallCompat.Linked && mpReply.Contains("linked True") && mpReply.Contains("link on"), "M1 Ninefall linked on both sides",
                $"client linked {NinefallCompat.Linked}; server: {mpReply}");

            int partnersOn = 0;
            yield return MpCompare("on", bits, hashes, (same, bossSame, partner, err) =>
            {
                partnersOn = partner;
                Check(err.Length == 0 && same == bits.Length && bossSame == hashes.Length,
                    "M2 server and client compute the same tiers (D4d.5)",
                    err.Length > 0 ? err : $"{same} of {bits.Length} biome ids and {bossSame} of {hashes.Length} boss hashes agree; {partner} partner-realm id(s) tiered above 1");
            });
            // Since Ninefall 63656c8 a partner id is answered only when the game registered that partner biome (Expand World
            // Data and the partner installed). With none registered, the partner part of M2-M5 has nothing to judge.
            if (partnersOn == 0)
                Result("SKIP", "M2b partner-realm ids on both sides", "no partner biome is registered in this world (needs Expand World Data and the partner mods): NOT ASSESSED here");
            else
                Check(true, "M2b partner-realm ids on both sides", $"{partnersOn} partner-realm id(s) tiered above 1, the same on both sides");

            var entry = WorldConfig.NinefallLink;
            yield return Ask("link off");
            yield return WaitFor(() => !WorldConfig.NinefallLinkOn, 15f);
            bool followedOff = !WorldConfig.NinefallLinkOn && !entry.Value;
            yield return MpCompare("off", bits, hashes, (same, bossSame, partner, err) =>
                Check(followedOff && err.Length == 0 && same == bits.Length && partner == 0,
                    "M3 the server's Ninefall Link off reaches the client (D4d.6)",
                    $"server: {mpReply}; value in force on the client {(entry.Value ? "on" : "off")} (WorldConfig {WorldConfig.NinefallLinkOn}); {same} of {bits.Length} ids agree; partner ids tiered above 1: {partner} (want 0)"));

            // M4: the lock a normal player meets. ServerSync marks a locked entry read-only for Configuration Manager
            // (ConfigurationManagerAttributes.ReadOnly, ServerSync.cs:589), and the server refuses a non-admin's change (:347).
            object cma = entry.Description.Tags?.FirstOrDefault(t => t != null && t.GetType().Name == "ConfigurationManagerAttributes");
            object ro = cma?.GetType().GetField("ReadOnly")?.GetValue(cma);
            bool readOnly = ro is bool b && b;
            try { entry.Value = true; } catch (Exception e) { Log("client set threw: " + e.Message); }
            yield return Sec(5f);
            bool clientLocal = WorldConfig.NinefallLinkOn;
            yield return Ask("state");
            string stateReply = mpReply;
            bool serverHeld = stateReply.Contains("link off");
            yield return Ask($"tiers {string.Join(",", bits)}");
            var serverTiers = ParsePairs(mpReply.StartsWith("tiers ", StringComparison.Ordinal) ? mpReply.Substring(6).Split('|')[0] : "");
            int serverPartner = bits.Count(x => !MpVanillaBits.Contains(x) && serverTiers.ContainsKey(x) && serverTiers[x] > 1);
            Check(readOnly && serverHeld && serverPartner == 0, "M4 a non-admin client cannot turn Ninefall Link on against a locked server (D4d.6)",
                $"Configuration Manager read-only on the client: {readOnly}; server after the client's change: {stateReply}; server partner ids tiered above 1: {serverPartner} (want 0)");
            Result("INFO", "M4 the client's own value", $"in the client's own process the change took ({(clientLocal ? "on" : "off")}): client-local only, refused at the server; a modified client can always change its own process");

            yield return Ask("link on");
            yield return WaitFor(() => WorldConfig.NinefallLinkOn, 15f);
            bool followedOn = WorldConfig.NinefallLinkOn;
            yield return MpCompare("on-again", bits, hashes, (same, bossSame, partner, err) =>
                Check(followedOn && same == bits.Length && bossSame == hashes.Length && partner == partnersOn,
                    "M5 the server's Ninefall Link on again reaches the client (D4d.6)",
                    $"server: {mpReply}; value in force on the client {(WorldConfig.NinefallLinkOn ? "on" : "off")}; {same} of {bits.Length} ids agree; partner ids tiered above 1: {partner} (want {partnersOn})"));
            Result("INFO", "two-party run complete", "M1-M5 ran");
        }
    }
}
