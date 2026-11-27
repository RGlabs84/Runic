using System;
using System.Collections.Generic;
using HarmonyLib;
using Splatform;
using UnityEngine;

namespace Wub_Runic.Core.Authority
{
    /// <summary>
    /// Who sent a client-to-server message, as the SERVER sees it. Built from the CONNECTION the packet arrived on
    /// (the ZNetPeer captured when its ZRpc handlers were registered), never from the payload.
    /// </summary>
    public sealed class RunicSender
    {
        /// <summary>The peer's session id (ZNetPeer.m_uid), or ZNet.GetUID() for the host's own player.</summary>
        public long Uid;
        /// <summary>True for this process's own player (single player / listen host).</summary>
        public bool IsLocal;
        /// <summary>The connection's peer; null when <see cref="IsLocal"/>.</summary>
        public ZNetPeer Peer;
        /// <summary>The character's ZDOID (ZNetPeer.m_characterID; the local player's ZDO for the host). None right after a join.</summary>
        public ZDOID CharacterId = ZDOID.None;
        /// <summary>The character ZDO (equipment, position, dead flag). Null until it has synced.</summary>
        public ZDO Character;
        /// <summary>The socket's raw host name (SteamID or "Steam_..."/"Xbox_..."), the id adminlist.txt is matched against.</summary>
        public string HostName;
        /// <summary>Normalised platform id ("Steam_7656..."), from the socket: the client can't forge it.</summary>
        public string PlatformId;
        /// <summary>The server's own verdict: ZNet.IsAdmin(socket host name). Always true for the host's own player.</summary>
        public bool IsAdmin;
        /// <summary>s_playerID from the character ZDO (PLAYER-IDENTITY-FACTS.md). 0 until the ZDO has arrived.</summary>
        public long PlayerId;
        public string Name;

        /// <summary>Record key "&lt;platformId&gt;:&lt;playerId&gt;", or null while the character is not known yet.</summary>
        public string Key => !string.IsNullOrEmpty(PlatformId) && PlayerId != 0L ? PlatformId + ":" + PlayerId : null;

        /// <summary>Where the server believes the player stands (the character ZDO; the live transform for the host).</summary>
        public bool TryGetPosition(out Vector3 position)
        {
            position = Vector3.zero;
            if (IsLocal && Player.m_localPlayer != null)
            {
                position = Player.m_localPlayer.transform.position;
                return true;
            }
            if (Character == null || !Character.IsValid()) return false;
            position = Character.GetPosition();
            return true;
        }

        public override string ToString() => $"{Name ?? "?"} ({Key ?? "unresolved"}, peer {Uid})";
    }

    /// <summary>
    /// Runic's client&lt;-&gt;server transport, on each connection's OWN ZRpc - never routed RPCs. Ported from
    /// TerroritySmellatory (Net/ConnectionPatches.cs + Net/Protocol.cs "THE WIRE"; libs-Tools MASTER_IMPLEMENTATIONS
    /// #31, IMPLEMENTATIONS/TerroritySmellatory.md §3). Why not ZRoutedRpc:
    /// <list type="bullet">
    /// <item>A routed RPC's sender id sits inside the payload, where a modified client can write anyone's id
    /// (ROUTED-RPC-SENDER-AND-COMPANION-LINK-FACTS.md §1). A ZRpc IS its socket: the server captures the ZNetPeer when
    /// it registers the handler, so the connection is the identity.</item>
    /// <item>A routed "Everybody" message is relayed between clients by the server; a client's only ZRpc goes to the
    /// server, so nothing here can be injected into another client except through <see cref="Broadcast"/>, which the
    /// server re-sends itself (size-capped, rate-limited, optionally filtered).</item>
    /// <item>Wonderland's ModEnforcement kicks a non-admin for an unknown ROUTED hash; ZRpc hashes never pass it.
    /// An unregistered ZRpc hash is dropped silently (ZRpc.HandlePackage), so a vanilla peer is never bothered.</item>
    /// <item>Handlers are registered per connection in a ZNet.OnNewConnection postfix (ServerSync's seam), before any
    /// handshake traffic, and again for every connection of every session: nothing goes stale across world joins.</item>
    /// </list>
    /// Direction is enforced by WHERE a name is registered: a to-server name only on the server's client connections,
    /// a to-client name only on a client's server connection. A packet sent the wrong way finds no handler and is
    /// dropped by vanilla. Register from Init (any time works; a late registration is added to live connections).
    /// Messages to this process itself (single player, the listen host's own player) are queued and delivered on the
    /// next frame, so a reply is never synchronous.
    /// </summary>
    [HarmonyPatch]
    public static class RunicRpc
    {
        private enum Kind
        {
            ToServer,
            ToClient,
            Broadcast
        }

        private sealed class Entry
        {
            public string Name;
            public Kind Kind;
            public Action<RunicSender, ZPackage> ServerHandler;
            public Action<ZPackage> ClientHandler;
            public Func<RunicSender, ZPackage, bool> RelayFilter;
        }

        private sealed class Budget
        {
            public float Tokens = BroadcastBurst;
            public float Last = Time.realtimeSinceStartup;
        }

        /// <summary>One relayed broadcast is at most this big (a cosmetic message is tens of bytes).</summary>
        public const int MaxBroadcastBytes = 4096;
        /// <summary>Broadcasts the server relays per client per second (sustained) ...</summary>
        private const float BroadcastPerSecond = 20f;
        /// <summary>... and in one burst. The server multiplies each relay by the player count, so it is capped.</summary>
        private const float BroadcastBurst = 40f;

        private static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>();
        private static readonly Queue<Action> LocalQueue = new Queue<Action>();
        private static readonly Dictionary<long, Budget> Budgets = new Dictionary<long, Budget>();

        // ---------------------------------------------------------------- registration

        /// <summary>A client-to-server request. The handler runs on the server only, with the sender resolved from the
        /// connection (or the host's own player, next frame).</summary>
        public static void RegisterToServer(string name, Action<RunicSender, ZPackage> handler)
        {
            if (string.IsNullOrEmpty(name) || handler == null) return;
            Add(new Entry { Name = name, Kind = Kind.ToServer, ServerHandler = handler });
        }

        /// <summary>A server-to-client message (a reply or a push). A client accepts it only on its server connection.</summary>
        public static void RegisterToClient(string name, Action<ZPackage> handler)
        {
            if (string.IsNullOrEmpty(name) || handler == null) return;
            Add(new Entry { Name = name, Kind = Kind.ToClient, ClientHandler = handler });
        }

        /// <summary>
        /// A server-relayed broadcast (cosmetic effects). <paramref name="handler"/> runs on every machine with a
        /// player that receives it, the sender's own included (next frame). <paramref name="relayFilter"/> runs on the
        /// SERVER for each copy a client sends up, with that client's identity; return false to drop it (validate,
        /// range-check). Server-originated broadcasts skip the filter.
        /// </summary>
        public static void RegisterBroadcast(string name, Action<ZPackage> handler, Func<RunicSender, ZPackage, bool> relayFilter = null)
        {
            if (string.IsNullOrEmpty(name) || handler == null) return;
            Add(new Entry { Name = name, Kind = Kind.Broadcast, ClientHandler = handler, RelayFilter = relayFilter });
        }

        private static void Add(Entry e)
        {
            Entries[e.Name] = e;
            // Late registration while connections already exist (normal registrations happen in Init, before any world).
            ZNet net = ZNet.instance;
            if (net == null) return;
            bool server = net.IsServer();
            foreach (ZNetPeer peer in net.GetPeers())
            {
                try { Attach(peer, e, server); }
                catch (Exception ex) { Plugin.Log.LogWarning($"Runic: late registration of {e.Name} on a connection failed: {ex.Message}"); }
            }
        }

        /// <summary>
        /// Every new connection's own ZRpc: the server side of a client's connection, or a client's connection to its
        /// server. Runs the moment a socket becomes a peer, before any handshake traffic - TerroritySmellatory's
        /// ZNetOnNewConnectionPatch, generalised over the registered names.
        /// </summary>
        [HarmonyPatch(typeof(ZNet), "OnNewConnection")]
        [HarmonyPostfix]
        private static void ZNet_OnNewConnection_Postfix(ZNet __instance, ZNetPeer peer)
        {
            if (peer?.m_rpc == null || __instance == null) return;
            bool server = __instance.IsServer();
            foreach (Entry e in Entries.Values)
            {
                try { Attach(peer, e, server); }
                catch (Exception ex) { Plugin.Log.LogError($"Runic: Feature Lost - message {e.Name} on a new connection. Reason: {ex}"); }
            }
        }

        private static void Attach(ZNetPeer peer, Entry e, bool server)
        {
            if (peer?.m_rpc == null) return;
            string name = e.Name;   // the closure looks the entry up by name, so a re-registration takes effect
            if (server)
            {
                // The peer is captured, not looked up: the packet arrived on THIS connection, which is its identity.
                if (e.Kind == Kind.ToServer) peer.m_rpc.Register<ZPackage>(name, (rpc, pkg) => OnFromClient(name, peer, pkg));
                else if (e.Kind == Kind.Broadcast) peer.m_rpc.Register<ZPackage>(name, (rpc, pkg) => OnRelay(name, peer, pkg));
            }
            else if (e.Kind == Kind.ToClient || e.Kind == Kind.Broadcast)
            {
                peer.m_rpc.Register<ZPackage>(name, (rpc, pkg) => OnFromServer(name, pkg));
            }
        }

        /// <summary>A new ZNet is a new session: nothing queued in the last world may arrive in this one.</summary>
        [HarmonyPatch(typeof(ZNet), "Awake")]
        [HarmonyPostfix]
        private static void ZNet_Awake_Postfix()
        {
            LocalQueue.Clear();
            Budgets.Clear();
        }

        // ---------------------------------------------------------------- sending

        /// <summary>True when a message to the server can go somewhere: this process is the server, or its server
        /// connection is up.</summary>
        public static bool CanReachServer
        {
            get
            {
                ZNet net = ZNet.instance;
                if (net == null) return false;
                if (net.IsServer()) return true;
                ZNetPeer server = net.GetServerPeer();
                return server?.m_rpc != null;
            }
        }

        /// <summary>Client (or host) to server. Returns false when not in a world / not connected.</summary>
        public static bool SendToServer(string name, ZPackage pkg)
        {
            ZNet net = ZNet.instance;
            if (net == null || pkg == null || name == null) return false;
            if (net.IsServer())
            {
                if (!Entries.TryGetValue(name, out Entry e) || e.Kind != Kind.ToServer) return false;
                // Read as the wire would deliver it: a fresh package over the bytes, positioned at 0 (TS OnLocalRequest).
                byte[] bytes = pkg.GetArray();
                LocalQueue.Enqueue(() => DispatchLocalServer(name, new ZPackage(bytes)));
                return true;
            }
            ZNetPeer server = net.GetServerPeer();
            if (server?.m_rpc == null) return false;
            server.m_rpc.Invoke(name, pkg);
            return true;
        }

        /// <summary>Server to one client (peer uid; ZNet.GetUID() reaches the host's own player, next frame).</summary>
        public static bool SendToClient(long peerUid, string name, ZPackage pkg)
        {
            ZNet net = ZNet.instance;
            if (net == null || !net.IsServer() || pkg == null || name == null) return false;
            if (peerUid == ZNet.GetUID())
            {
                if (!Entries.TryGetValue(name, out Entry e) || e.Kind == Kind.ToServer) return false;
                byte[] bytes = pkg.GetArray();
                LocalQueue.Enqueue(() => DispatchLocalClient(name, new ZPackage(bytes)));
                return true;
            }
            ZNetPeer peer = net.GetPeer(peerUid);
            if (peer?.m_rpc == null) return false;
            peer.m_rpc.Invoke(name, pkg);
            return true;
        }

        /// <summary>
        /// Every player sees it. From a client: up to the server, which relays it to every other player in the world
        /// (and the host's own player); the sender's own copy is delivered locally next frame. From the server / host:
        /// to every player in the world, plus the host's own player. With no world (main menu) it is delivered
        /// locally. Returns false when <paramref name="name"/> is not a registered broadcast: draw locally yourself.
        /// </summary>
        public static bool Broadcast(string name, ZPackage pkg)
        {
            if (name == null || pkg == null || !Entries.TryGetValue(name, out Entry e) || e.Kind != Kind.Broadcast) return false;
            byte[] bytes = pkg.GetArray();
            if (bytes.Length > MaxBroadcastBytes)
            {
                Warn($"broadcast {name} is {bytes.Length} bytes, over the {MaxBroadcastBytes}-byte cap; not sent");
                return false;
            }
            ZNet net = ZNet.instance;
            if (net != null)
            {
                if (net.IsServer()) RelayToPeers(name, bytes, null);
                else
                {
                    ZNetPeer server = net.GetServerPeer();
                    server?.m_rpc?.Invoke(name, new ZPackage(bytes));
                }
                if (IsDedicated(net)) return true;   // no player here to show it to
            }
            LocalQueue.Enqueue(() => DispatchLocalClient(name, new ZPackage(bytes)));
            return true;
        }

        /// <summary>Delivers queued local messages. Called every frame by the authority ticker.</summary>
        internal static void PumpLocal()
        {
            int n = LocalQueue.Count;   // messages queued while pumping wait for the next frame
            while (n-- > 0 && LocalQueue.Count > 0)
            {
                Action a = LocalQueue.Dequeue();
                try { a(); }
                catch (Exception ex) { Plugin.Log.LogError("Runic: a local authority message failed: " + ex); }
            }
        }

        internal static void ClearLocal() => LocalQueue.Clear();

        // ---------------------------------------------------------------- receiving

        /// <summary>Server: a request that arrived on a client's own connection.</summary>
        private static void OnFromClient(string name, ZNetPeer peer, ZPackage pkg)
        {
            try
            {
                ZNet net = ZNet.instance;
                if (net == null || !net.IsServer() || pkg == null || peer == null || !peer.IsReady()) return;
                if (!Entries.TryGetValue(name, out Entry e) || e.Kind != Kind.ToServer) return;
                RunicSender who = ResolvePeer(peer);
                if (who == null) return;
                try { e.ServerHandler(who, pkg); }
                catch (Exception ex) { Plugin.Log.LogError($"Runic: server handler {name} failed for {who}: {ex}"); }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Runic: handling {name} failed: {ex}");
            }
        }

        /// <summary>Client: a message on the server connection (the only connection a client has).</summary>
        private static void OnFromServer(string name, ZPackage pkg)
        {
            try
            {
                // A server never takes a server-to-client message from anybody (TS TerritoryClient.OnSnapshot); the
                // handler is only registered on a client's server connection anyway.
                if (ZNet.instance == null || ZNet.instance.IsServer() || pkg == null) return;
                if (!Entries.TryGetValue(name, out Entry e) || e.ClientHandler == null || e.Kind == Kind.ToServer) return;
                e.ClientHandler(pkg);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Runic: handling {name} failed: {ex}");
            }
        }

        /// <summary>Server: a client's broadcast. Capped, rate-limited, filtered, then re-sent by the server itself to
        /// every other player in the world and shown to the host's own player.</summary>
        private static void OnRelay(string name, ZNetPeer origin, ZPackage pkg)
        {
            try
            {
                ZNet net = ZNet.instance;
                if (net == null || !net.IsServer() || pkg == null || origin == null || !origin.IsReady()) return;
                if (!Entries.TryGetValue(name, out Entry e) || e.Kind != Kind.Broadcast) return;
                byte[] bytes = pkg.GetArray();
                if (bytes.Length > MaxBroadcastBytes)
                {
                    Warn($"{origin.m_playerName} sent a {bytes.Length}-byte {name}; dropped (cap {MaxBroadcastBytes})");
                    return;
                }
                if (!Spend(origin.m_uid))
                {
                    Warn($"{origin.m_playerName} sent broadcasts faster than {BroadcastPerSecond:0}/s; extra ones dropped");
                    return;
                }
                if (e.RelayFilter != null)
                {
                    RunicSender who = ResolvePeer(origin);
                    bool pass;
                    try { pass = who != null && e.RelayFilter(who, new ZPackage(bytes)); }
                    catch (Exception) { pass = false; }   // unreadable: never relay garbage
                    if (!pass) return;
                }
                RelayToPeers(name, bytes, origin);
                if (!IsDedicated(net))
                {
                    try { e.ClientHandler(new ZPackage(bytes)); }
                    catch (Exception ex) { Plugin.Log.LogWarning($"Runic: broadcast {name} failed on the host: {ex.Message}"); }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Runic: relaying {name} failed: {ex}");
            }
        }

        /// <summary>To every peer whose character is in the world (TS: push once m_characterID is set), except
        /// <paramref name="except"/>.</summary>
        private static void RelayToPeers(string name, byte[] bytes, ZNetPeer except)
        {
            ZNet net = ZNet.instance;
            if (net == null) return;
            ZPackage copy = null;
            foreach (ZNetPeer peer in net.GetPeers())
            {
                if (peer == null || peer == except || peer.m_rpc == null || !peer.IsReady() || peer.m_characterID.IsNone()) continue;
                copy ??= new ZPackage(bytes);   // ZRpc.Serialize writes GetArray(): one package serves every peer
                try { peer.m_rpc.Invoke(name, copy); }
                catch (Exception ex) { Plugin.Log.LogWarning($"Runic: relaying {name} to {peer.m_playerName} failed: {ex.Message}"); }
            }
        }

        private static void DispatchLocalServer(string name, ZPackage pkg)
        {
            ZNet net = ZNet.instance;
            if (net == null || !net.IsServer()) return;
            if (!Entries.TryGetValue(name, out Entry e) || e.Kind != Kind.ToServer) return;
            RunicSender who = ResolveLocal();
            try { e.ServerHandler(who, pkg); }
            catch (Exception ex) { Plugin.Log.LogError($"Runic: server handler {name} failed for {who}: {ex}"); }
        }

        private static void DispatchLocalClient(string name, ZPackage pkg)
        {
            if (!Entries.TryGetValue(name, out Entry e) || e.ClientHandler == null || e.Kind == Kind.ToServer) return;
            if (e.Kind == Kind.ToClient && ZNet.instance == null) return;   // a reply to a world that has gone
            e.ClientHandler(pkg);
        }

        private static bool Spend(long uid)
        {
            float now = Time.realtimeSinceStartup;
            if (!Budgets.TryGetValue(uid, out Budget b))
            {
                if (Budgets.Count > 512) Budgets.Clear();   // departed peers; a fresh budget is full anyway
                b = new Budget { Last = now };
                Budgets[uid] = b;
            }
            b.Tokens = Mathf.Min(BroadcastBurst, b.Tokens + (now - b.Last) * BroadcastPerSecond);
            b.Last = now;
            if (b.Tokens < 1f) return false;
            b.Tokens -= 1f;
            return true;
        }

        private static bool IsDedicated(ZNet net)
        {
            try { return net != null && net.IsDedicated(); }
            catch (Exception) { return false; }
        }

        // ---------------------------------------------------------------- identity

        /// <summary>The host's own player (single player / listen host). Null-safe on a dedicated server.</summary>
        public static RunicSender ResolveLocal()
        {
            Player p = Player.m_localPlayer;
            var who = new RunicSender { Uid = ZNet.GetUID(), IsLocal = true, IsAdmin = true, PlatformId = LocalPlatformId() };
            who.HostName = who.PlatformId;
            if (p != null)
            {
                who.PlayerId = p.GetPlayerID();
                who.Name = p.GetPlayerName();
                who.Character = p.m_nview != null ? p.m_nview.GetZDO() : null;
                if (who.Character != null) who.CharacterId = who.Character.m_uid;
            }
            return who;
        }

        /// <summary>A connected peer, by its connection. Never trusts anything the client put in a payload.</summary>
        public static RunicSender ResolvePeer(ZNetPeer peer)
        {
            if (peer == null) return null;
            var who = new RunicSender { Uid = peer.m_uid, Peer = peer, Name = peer.m_playerName, CharacterId = peer.m_characterID };
            try { who.HostName = peer.m_socket != null ? peer.m_socket.GetHostName() : null; }
            catch (Exception) { who.HostName = null; }
            who.PlatformId = NormalisePlatformId(who.HostName);
            try { who.IsAdmin = !string.IsNullOrEmpty(who.HostName) && ZNet.instance != null && ZNet.instance.IsAdmin(who.HostName); }
            catch (Exception) { who.IsAdmin = false; }
            if (!peer.m_characterID.IsNone() && ZDOMan.instance != null)
            {
                ZDO zdo = ZDOMan.instance.GetZDO(peer.m_characterID);
                if (zdo != null && zdo.IsValid())
                {
                    who.Character = zdo;
                    who.PlayerId = zdo.GetLong(ZDOVars.s_playerID, 0L);
                    string n = zdo.GetString(ZDOVars.s_playerName, "");
                    if (!string.IsNullOrEmpty(n)) who.Name = n;
                }
            }
            return who;
        }

        /// <summary>By peer uid: a connected peer, or this process's own player when uid == ZNet.GetUID().</summary>
        public static RunicSender ResolveUid(long uid)
        {
            ZNet net = ZNet.instance;
            if (net == null || !net.IsServer()) return null;
            if (uid == ZNet.GetUID()) return ResolveLocal();
            return ResolvePeer(net.GetPeer(uid));
        }

        /// <summary>A Steam socket reports the bare SteamID, PlayFab "Steam_..."; normalise as vanilla's
        /// ZNet.ListContainsId does so one account always gets one key.</summary>
        internal static string NormalisePlatformId(string host)
        {
            if (string.IsNullOrEmpty(host)) return null;
            if (!PlatformUserID.TryParse(host, out PlatformUserID id)) id = new PlatformUserID("Steam", host);
            string s = id.ToString();
            return string.IsNullOrEmpty(s) ? host : s;
        }

        private static string LocalPlatformId()
        {
            try
            {
                var platform = PlatformManager.DistributionPlatform;
                if (platform != null && platform.LocalUser != null)
                {
                    string s = platform.LocalUser.PlatformUserID.ToString();
                    if (!string.IsNullOrEmpty(s)) return s;
                }
            }
            catch (Exception) { }
            return "local";
        }

        // ---------------------------------------------------------------- log

        private static float _lastWarn = -999f;

        private static void Warn(string why)
        {
            float now = Time.realtimeSinceStartup;
            if (now - _lastWarn < 60f) return;
            _lastWarn = now;
            Plugin.Log.LogWarning("Runic: " + why + ".");
        }
    }
}
