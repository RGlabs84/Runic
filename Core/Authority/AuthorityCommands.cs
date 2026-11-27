using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;

namespace Wub_Runic.Core.Authority
{
    /// <summary>
    /// Admin console commands that act on the SERVER's records (libs-Tools/CONSOLE-COMMAND-ROUTING-FACTS.md):
    ///   runic_grant &lt;player|me&gt; &lt;RuneId|all&gt;      runic_revoke &lt;player|me&gt; &lt;RuneId|all&gt;
    ///   runic_setskill &lt;player|me&gt; &lt;FreyrsAett|HeimdallsAett|TyrsAett|all&gt; &lt;0-100&gt;
    ///   runic_resetcd &lt;player|me&gt;                  runic_who [player]
    /// A command runs where it is typed. On a client it is forwarded with ZNet.RemoteCommand; the server's
    /// RPC_RemoteCommand checks adminlist.txt (or Server devcommands' permissions) before running it, and the answer
    /// comes back through ZNet.RemotePrint. On the server (listen host, single player) it runs directly: the host owns
    /// the world. Not cheat-gated: IsCheatsEnabled is false for every client of a dedicated server.
    /// &lt;player&gt; matches a connected player's name (case-insensitive, unique prefix allowed) or a saved record's name;
    /// "me" is the admin's own character.
    /// </summary>
    [HarmonyPatch]
    public static class AuthorityCommands
    {
        /// <summary>The admin connection whose remote command is running (null: typed on this machine).</summary>
        private static ZRpc _caller;
        private static bool _registered;

        internal static void Register()
        {
            if (_registered) return;
            _registered = true;
            // Plain registration writes a static dictionary: works headless and before any Terminal exists.
            new Terminal.ConsoleCommand("runic_grant", "<player|me> <RuneId|all> - teach runes (server record, admin)", Run,
                optionsFetcher: RuneOptions);
            new Terminal.ConsoleCommand("runic_revoke", "<player|me> <RuneId|all> - forget runes (server record, admin)", Run,
                optionsFetcher: RuneOptions);
            new Terminal.ConsoleCommand("runic_setskill", "<player|me> <FreyrsAett|HeimdallsAett|TyrsAett|all> <0-100> - set an aett skill (admin)", Run,
                optionsFetcher: () => new List<string>(RunicIds.SkillKey) { "all" });
            new Terminal.ConsoleCommand("runic_resetcd", "<player|me> - clear every spell cooldown (admin)", Run);
            new Terminal.ConsoleCommand("runic_who", "[player] - show Runic records (admin)", Run);
        }

        private static List<string> RuneOptions()
        {
            var list = new List<string> { "all" };
            list.AddRange(RuneCatalog.All.Select(r => r.Id));
            return list;
        }

        // ---------------------------------------------------------------- capture the remote admin

        [HarmonyPatch(typeof(ZNet), "InternalCommand")]
        [HarmonyPrefix]
        private static void ZNet_InternalCommand_Prefix(ZRpc rpc) => _caller = rpc;

        [HarmonyPatch(typeof(ZNet), "InternalCommand")]
        [HarmonyFinalizer]
        private static Exception ZNet_InternalCommand_Finalizer(Exception __exception)
        {
            _caller = null;
            return __exception;
        }

        // ---------------------------------------------------------------- dispatch

        private static void Run(Terminal.ConsoleEventArgs args)
        {
            ZNet net = ZNet.instance;
            if (net == null)
            {
                args.Context.AddString("Runic: load into a world first.");
                return;
            }
            if (!net.IsServer())
            {
                net.RemoteCommand(args.FullLine);
                args.Context.AddString("Runic: sent to the server. The answer prints here if you are an admin.");
                return;
            }

            ZRpc caller = _caller;
            Action<string> say = line =>
            {
                if (caller != null) net.RemotePrint(caller, line);
                else args.Context.AddString(line);
            };
            if (!RunicServer.Active)
            {
                say("Runic: the server's progression store is not loaded.");
                return;
            }
            try
            {
                Execute(args.Args, caller, say);
            }
            catch (Exception ex)
            {
                say("Runic: command failed: " + ex.Message);
                Plugin.Log.LogError("Runic: admin command failed: " + ex);
            }
        }

        private static void Execute(string[] a, ZRpc caller, Action<string> say)
        {
            string cmd = a[0].ToLowerInvariant();
            if (cmd == "runic_who" && a.Length < 2)
            {
                foreach (RunicSender who in RunicServer.Online())
                    say(Describe(who.Key, who.Name));
                say($"Runic: {RunicStore.All.Count()} saved record(s).");
                return;
            }
            if (a.Length < 2) { say("Runic: usage: " + cmd + " <player|me> ..."); return; }

            if (!FindTarget(a[1], caller, out string key, out string name, say)) return;
            RunicRecord rec = RunicStore.Get(key) ?? RunicStore.GetOrCreate(key, name);
            string who2 = $"{name} ({key})";
            ZNetPeer callerPeer = caller != null ? ZNet.instance.GetPeer(caller) : null;
            string admin = callerPeer != null ? callerPeer.m_playerName + " (" + RunicRpc.NormalisePlatformId(callerPeer.m_socket?.GetHostName()) + ")" : "host";

            switch (cmd)
            {
                case "runic_grant":
                case "runic_revoke":
                {
                    if (a.Length < 3) { say($"Runic: usage: {cmd} <player|me> <RuneId|all>"); return; }
                    IEnumerable<RuneDef> runes = a[2].Equals("all", StringComparison.OrdinalIgnoreCase)
                        ? RuneCatalog.All
                        : RuneCatalog.All.Where(r => string.Equals(r.Id, a[2], StringComparison.OrdinalIgnoreCase));
                    int n = 0, total = 0;
                    foreach (RuneDef r in runes)
                    {
                        total++;
                        if (cmd == "runic_grant") { if (RunicServer.LearnInto(rec, key, r.Id, "admin " + admin, who2) == LearnOutcome.Learned) n++; }
                        else if (RunicServer.Forget(rec, key, r.Id)) n++;
                    }
                    if (total == 0) { say($"Runic: unknown rune '{a[2]}'."); return; }
                    say($"Runic: {(cmd == "runic_grant" ? "taught" : "removed")} {n} rune(s) for {who2}.");
                    Plugin.Log.LogInfo($"Runic: admin {admin}: {string.Join(" ", a)} -> {n} changed.");
                    return;
                }
                case "runic_setskill":
                {
                    if (a.Length < 4 || !float.TryParse(a[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float level))
                    {
                        say("Runic: usage: runic_setskill <player|me> <FreyrsAett|HeimdallsAett|TyrsAett|all> <0-100>");
                        return;
                    }
                    var aetts = new List<Aett>();
                    for (int i = 0; i < 3; i++)
                        if (a[2].Equals("all", StringComparison.OrdinalIgnoreCase) || a[2].Equals(RunicIds.SkillKey[i], StringComparison.OrdinalIgnoreCase))
                            aetts.Add((Aett)i);
                    if (aetts.Count == 0) { say($"Runic: unknown skill '{a[2]}'."); return; }
                    foreach (Aett aett in aetts) RunicServer.SetLevel(rec, key, aett, level);
                    say($"Runic: {who2}: {string.Join(", ", aetts.Select(x => RunicIds.SkillKey[(int)x]))} = {level:0.#}.");
                    Plugin.Log.LogInfo($"Runic: admin {admin}: {string.Join(" ", a)}.");
                    return;
                }
                case "runic_resetcd":
                    RunicServer.ResetCooldowns(rec, key);
                    say($"Runic: cleared every cooldown for {who2}.");
                    Plugin.Log.LogInfo($"Runic: admin {admin}: {string.Join(" ", a)}.");
                    return;
                case "runic_who":
                    say(Describe(key, name));
                    return;
            }
        }

        private static string Describe(string key, string name)
        {
            RunicRecord rec = RunicStore.Get(key);
            if (rec == null) return $"Runic: {name} ({key ?? "unresolved"}): no record yet.";
            double now = RunicServer.Now;
            var cds = rec.CooldownEnd.Where(kv => kv.Value - now > 0.05)
                         .Select(kv => $"{kv.Key} {(kv.Value - now).ToString("0", CultureInfo.InvariantCulture)}s");
            return $"Runic: {name} ({key}): learned {rec.Learned.Count} [{string.Join(",", rec.Learned)}]; " +
                   $"skills F {rec.Level[0]:0.#} H {rec.Level[1]:0.#} T {rec.Level[2]:0.#}; cooldowns [{string.Join(", ", cds)}]";
        }

        /// <summary>"me" = the admin's own character; else a connected player by name (exact, then unique prefix), then a
        /// saved record by name (offline players).</summary>
        private static bool FindTarget(string query, ZRpc caller, out string key, out string name, Action<string> say)
        {
            key = name = null;
            List<RunicSender> online = RunicServer.Online();
            if (query.Equals("me", StringComparison.OrdinalIgnoreCase))
            {
                RunicSender me = caller == null
                    ? online.FirstOrDefault(o => o.IsLocal)
                    : online.FirstOrDefault(o => o.Peer != null && o.Peer.m_rpc == caller);
                if (me == null || me.Key == null) { say("Runic: 'me' needs your character in the world."); return false; }
                key = me.Key;
                name = me.Name;
                return true;
            }

            List<RunicSender> hits = online.Where(o => o.Key != null && string.Equals(o.Name, query, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 0)
                hits = online.Where(o => o.Key != null && o.Name != null && o.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 1) { key = hits[0].Key; name = hits[0].Name; return true; }
            if (hits.Count > 1) { say($"Runic: '{query}' matches {hits.Count} players: {string.Join(", ", hits.Select(h => h.Name))}."); return false; }

            var saved = RunicStore.All.Where(kv => string.Equals(kv.Value.Name, query, StringComparison.OrdinalIgnoreCase)).ToList();
            if (saved.Count == 1) { key = saved[0].Key; name = saved[0].Value.Name; return true; }
            if (saved.Count > 1) { say($"Runic: '{query}' matches {saved.Count} saved records; ask them to log in."); return false; }
            say($"Runic: no player or saved record named '{query}'.");
            return false;
        }
    }
}
