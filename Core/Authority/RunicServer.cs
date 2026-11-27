using System;
using System.Collections.Generic;
using UnityEngine;

namespace Wub_Runic.Core.Authority
{
    /// <summary>
    /// The server half of DESIGN.md §7b: request handlers, the per-player records (via <see cref="RunicStore"/>),
    /// server-side death penalty and state pushes. Runs on whatever machine IsServer(): dedicated, listen host or
    /// single player. Features use <see cref="RunicAuthority"/>, not this class.
    /// </summary>
    internal static class RunicServer
    {
        // ---- wire names (also registered on clients so the server can address them) ----
        internal const string Hello = "Runic_Auth_Hello";
        internal const string Cast = "Runic_Auth_Cast";
        internal const string Void = "Runic_Auth_Void";
        internal const string CancelRefund = "Runic_Auth_Cancel";
        internal const string Learn = "Runic_Auth_Learn";
        internal const string Inscribe = "Runic_Auth_Inscribe";
        internal const string Xp = "Runic_Auth_Xp";
        internal const string State = "Runic_Auth_State";
        internal const string CastReply = "Runic_Auth_CastReply";
        internal const string LearnReply = "Runic_Auth_LearnReply";
        internal const string InscribeReply = "Runic_Auth_InscribeReply";

        internal const int Protocol = 1;

        private const float MinCastInterval = 0.2f;   // real seconds between cast requests from one player
        private const float MaxXpPerReport = 5f;      // one report's amount per aett is clamped to this

        private sealed class PendingCast
        {
            public string RuneId;
            public Aett Aett;
            public double ApprovedAt;
            public double PrevEnd;
            public float Xp;
        }

        /// <summary>Transient per-connection state (not saved).</summary>
        private sealed class Session
        {
            public long Uid;
            public string Key;
            public ZDOID LastDeadCharacter = ZDOID.None;
            public float LastCastReal = -999f;
            public readonly Dictionary<int, PendingCast> Pending = new Dictionary<int, PendingCast>();
            public readonly Dictionary<string, double> CancelUntil = new Dictionary<string, double>();
            /// <summary>Last approved cast time per rune, until a feature consumes it (ConsumeRecentCast) or it is voided.</summary>
            public readonly Dictionary<string, double> LastApproved = new Dictionary<string, double>();
            public readonly Queue<float> LearnTimes = new Queue<float>();
            public readonly float[] XpUsed = new float[3];
            public float XpWindowStart;
            public bool PushDue;
        }

        private static readonly Dictionary<long, Session> Sessions = new Dictionary<long, Session>();
        private static float _nextDeathScan;
        private static float _nextPrune;
        private static float _hardDeathCooldown = -1f;
        private static float _deathLowerFactor = -1f;

        internal static bool Active => ZNet.instance != null && ZNet.instance.IsServer() && RunicStore.Loaded;

        internal static double Now => ZNet.instance != null ? ZNet.instance.GetTimeSeconds() : 0.0;

        // ---------------------------------------------------------------- lifecycle

        internal static void RegisterRpcs()
        {
            RunicRpc.RegisterToServer(Hello, OnHello);
            RunicRpc.RegisterToServer(Cast, OnCast);
            RunicRpc.RegisterToServer(Void, OnVoid);
            RunicRpc.RegisterToServer(CancelRefund, OnCancelRefund);
            RunicRpc.RegisterToServer(Learn, OnLearn);
            RunicRpc.RegisterToServer(Inscribe, OnInscribe);
            RunicRpc.RegisterToServer(Xp, OnXp);
        }

        internal static void OnWorldStart()
        {
            Sessions.Clear();
            _hardDeathCooldown = _deathLowerFactor = -1f;
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
            RunicStore.Load();
        }

        internal static void OnWorldSave()
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
            RunicStore.Save();
        }

        internal static void OnWorldEnd()
        {
            if (ZNet.instance != null && ZNet.instance.IsServer()) RunicStore.Save();
            RunicStore.Unload();
            Sessions.Clear();
        }

        // ---------------------------------------------------------------- per frame

        internal static void Tick()
        {
            if (!Active) return;
            double now = Now;
            float real = Time.realtimeSinceStartup;
            float window = RunicConfig.CastVoidWindow.Value;

            foreach (Session s in Sessions.Values)
            {
                if (s.Pending.Count == 0) continue;
                List<int> done = null;
                foreach (var kv in s.Pending)
                    if (now - kv.Value.ApprovedAt > window) (done ??= new List<int>()).Add(kv.Key);
                if (done == null) continue;
                RunicRecord rec = RunicStore.Get(s.Key);
                foreach (int seq in done)
                {
                    PendingCast p = s.Pending[seq];
                    s.Pending.Remove(seq);
                    if (rec != null && p.Xp > 0f && RaiseXp(rec, p.Aett, p.Xp)) s.PushDue = true;
                    if (rec != null) { RunicStore.MarkDirty(); s.PushDue = true; }
                }
            }

            if (real >= _nextDeathScan)
            {
                _nextDeathScan = real + 0.5f;
                ScanDeaths();
            }
            if (real >= _nextPrune)
            {
                _nextPrune = real + 5f;
                Prune();
            }

            foreach (Session s in Sessions.Values)
            {
                if (!s.PushDue) continue;
                s.PushDue = false;
                PushState(s.Uid, RunicStore.Get(s.Key));
            }
        }

        // ---------------------------------------------------------------- identity helpers

        private static Session SessionFor(RunicSender who)
        {
            if (!Sessions.TryGetValue(who.Uid, out Session s))
            {
                s = new Session { Uid = who.Uid, XpWindowStart = Time.realtimeSinceStartup };
                Sessions[who.Uid] = s;
            }
            if (who.Key != null) s.Key = who.Key;
            return s;
        }

        private static RunicRecord RecordFor(RunicSender who, out Session session)
        {
            session = null;
            if (!Active || who == null || who.Key == null) return null;
            session = SessionFor(who);
            return RunicStore.GetOrCreate(who.Key, who.Name);
        }

        private static void Prune()
        {
            ZNet net = ZNet.instance;
            if (net == null) return;
            List<long> gone = null;
            foreach (long uid in Sessions.Keys)
                if (uid != ZNet.GetUID() && net.GetPeer(uid) == null) (gone ??= new List<long>()).Add(uid);
            if (gone != null) foreach (long uid in gone) Sessions.Remove(uid);
        }

        // ---------------------------------------------------------------- state push

        internal static void PushState(long uid, RunicRecord rec)
        {
            if (rec == null) return;
            double now = Now;
            var pkg = new ZPackage();
            pkg.Write(Protocol);
            pkg.Write(rec.Learned.Count);
            foreach (string id in rec.Learned) pkg.Write(id);
            for (int i = 0; i < 3; i++)
            {
                pkg.Write(rec.Level[i]);
                pkg.Write(rec.Accum[i]);
            }
            var cds = new List<KeyValuePair<string, float>>();
            foreach (var kv in rec.CooldownEnd)
            {
                float left = (float)(kv.Value - now);
                if (left > 0.05f) cds.Add(new KeyValuePair<string, float>(kv.Key, left));
            }
            pkg.Write(cds.Count);
            foreach (var kv in cds)
            {
                pkg.Write(kv.Key);
                pkg.Write(kv.Value);
            }
            RunicRpc.SendToClient(uid, State, pkg);
        }

        /// <summary>Pushes now to every connected session (and the host) whose record key matches, so a reply sent after
        /// this (World's stone result, a learn reply) never arrives before the new state.</summary>
        internal static void PushKey(string key)
        {
            RunicRecord rec = RunicStore.Get(key);
            if (rec == null) return;
            foreach (Session s in Sessions.Values)
            {
                if (s.Key != key) continue;
                s.PushDue = false;
                PushState(s.Uid, rec);
            }
        }

        // ---------------------------------------------------------------- handlers

        private static void OnHello(RunicSender who, ZPackage pkg)
        {
            RunicRecord rec = RecordFor(who, out Session s);
            if (rec == null) return;   // character not known yet: the client repeats Hello until it gets a state
            RunicConfig.LogDebug($"Runic: hello from {who}.");
            PushState(who.Uid, rec);
        }

        private static void OnCast(RunicSender who, ZPackage pkg)
        {
            int seq = pkg.ReadInt();
            string runeId = pkg.ReadString();
            var v = new CastVerdict { Seq = seq, RuneId = runeId };
            RunicRecord rec = RecordFor(who, out Session s);
            Decide(who, rec, s, v);
            if (v.Approved) RunicConfig.LogDebug($"Runic: approved {runeId} for {who}, cooldown {v.Cooldown:0.#}s.");
            var reply = new ZPackage();
            reply.Write(v.Seq);
            reply.Write(v.RuneId ?? "");
            reply.Write(v.Approved);
            reply.Write(v.Reason ?? "");
            reply.Write(v.SkillFactor);
            reply.Write(v.Cooldown);
            reply.Write(v.Level);
            RunicRpc.SendToClient(who.Uid, CastReply, reply);
        }

        private static void Decide(RunicSender who, RunicRecord rec, Session s, CastVerdict v)
        {
            if (rec == null) { v.Reason = RefuseReason.NotReady; return; }
            float real = Time.realtimeSinceStartup;
            if (real - s.LastCastReal < MinCastInterval) { v.Reason = RefuseReason.Busy; return; }
            s.LastCastReal = real;

            RuneDef rune = RuneCatalog.Get(v.RuneId);
            if (rune == null) { v.Reason = RefuseReason.UnknownRune; return; }
            int level = Mathf.FloorToInt(rec.Level[(int)rune.Aett] + 0.001f);
            v.Level = level;
            v.SkillFactor = Mathf.Clamp01(level / 100f);
            ISpell spell = SpellRegistry.Get(rune.Id);
            if (spell == null) { v.Reason = RefuseReason.NoSpell; return; }
            if (!rec.IsLearned(rune.Id)) { v.Reason = RefuseReason.NotLearned; return; }
            if (level < AettSkills.RequiredLevel(rune.Tier)) { v.Reason = RefuseReason.SkillLow; return; }

            ZDO character = who.Character;
            if (character != null && character.IsValid())
            {
                if (character.GetBool(ZDOVars.s_dead)) { v.Reason = RefuseReason.Dead; return; }
                if (character.GetInt(ZDOVars.s_trinketItem) != RunicHash.Of(RunicIds.Spellbook)) { v.Reason = RefuseReason.NoBook; return; }
            }

            double now = Now;
            double prevEnd = rec.CooldownEnd.TryGetValue(rune.Id, out double end) ? end : 0.0;
            if (prevEnd - now > 0.05)
            {
                v.Reason = RefuseReason.Cooldown;
                v.Cooldown = (float)(prevEnd - now);
                return;
            }

            float cooldown = Mathf.Max(0f, spell.BaseCooldown * RunicConfig.CooldownMultiplier.Value
                                           * ClassBonuses.CooldownMultiplier(ClassBonuses.WornFromZdo(character)));
            if (cooldown > 0f) rec.CooldownEnd[rune.Id] = now + cooldown;
            else rec.CooldownEnd.Remove(rune.Id);
            RunicStore.MarkDirty();

            s.Pending[v.Seq] = new PendingCast
            {
                RuneId = rune.Id, Aett = rune.Aett, ApprovedAt = now, PrevEnd = Math.Min(prevEnd, now),
                Xp = ServerRules.SafeCastXp(rune)
            };
            s.LastApproved[rune.Id] = now;
            if (ServerRules.TryGetCancel(rune.Id, out _, out float windowSeconds)) s.CancelUntil[rune.Id] = now + windowSeconds;
            else s.CancelUntil.Remove(rune.Id);

            v.Approved = true;
            v.Cooldown = cooldown;
        }

        /// <summary>SERVER: true once per approved cast of this rune within the last withinSeconds (then forgotten), so a
        /// spell's follow-up request (e.g. Wunjo's cleanse fan-out) is tied to a real, server-approved cast: one cast,
        /// one follow-up, no spam from a modified client.</summary>
        internal static bool ConsumeRecentCast(long peerUid, string runeId, float withinSeconds)
        {
            if (runeId == null || !Sessions.TryGetValue(peerUid, out Session s)) return false;
            if (!s.LastApproved.TryGetValue(runeId, out double at)) return false;
            s.LastApproved.Remove(runeId);
            return Now - at <= Math.Max(0f, withinSeconds);
        }

        private static void OnVoid(RunicSender who, ZPackage pkg)
        {
            int seq = pkg.ReadInt();
            RunicRecord rec = RecordFor(who, out Session s);
            if (rec == null || !s.Pending.TryGetValue(seq, out PendingCast p)) return;
            s.Pending.Remove(seq);
            if (Now - p.ApprovedAt > RunicConfig.CastVoidWindow.Value) return;
            if (p.PrevEnd > Now) rec.CooldownEnd[p.RuneId] = p.PrevEnd;
            else rec.CooldownEnd.Remove(p.RuneId);
            s.CancelUntil.Remove(p.RuneId);
            s.LastApproved.Remove(p.RuneId);   // a voided cast never authorises a follow-up request
            RunicStore.MarkDirty();
            s.PushDue = true;
            RunicConfig.LogDebug($"Runic: {who} voided cast #{seq} ({p.RuneId}); cooldown refunded, no XP.");
        }

        private static void OnCancelRefund(RunicSender who, ZPackage pkg)
        {
            string runeId = pkg.ReadString();
            RunicRecord rec = RecordFor(who, out Session s);
            if (rec == null) return;
            s.PushDue = true;   // accepted or not, re-sync the client's mirror
            double now = Now;
            if (!s.CancelUntil.TryGetValue(runeId, out double until) || now > until) return;
            s.CancelUntil.Remove(runeId);
            if (!ServerRules.TryGetCancel(runeId, out float cancelSeconds, out _)) return;
            if (!rec.CooldownEnd.TryGetValue(runeId, out double end)) return;
            float cancel = cancelSeconds * RunicConfig.CooldownMultiplier.Value
                           * ClassBonuses.CooldownMultiplier(ClassBonuses.WornFromZdo(who.Character));
            double left = end - now;
            double next = Math.Max(0.1, left > 0 ? Math.Min(left, cancel) : cancel);
            rec.CooldownEnd[runeId] = now + next;
            RunicStore.MarkDirty();
            RunicConfig.LogDebug($"Runic: {who} cancelled {runeId}; cooldown now {next:0.#}s.");
        }

        private static void OnLearn(RunicSender who, ZPackage pkg)
        {
            int seq = pkg.ReadInt();
            string runeId = pkg.ReadString();
            RunicRecord rec = RecordFor(who, out Session s);
            LearnOutcome outcome;
            if (rec == null) outcome = LearnOutcome.NotReady;
            else
            {
                float real = Time.realtimeSinceStartup;
                while (s.LearnTimes.Count > 0 && real - s.LearnTimes.Peek() > 60f) s.LearnTimes.Dequeue();
                if (s.LearnTimes.Count >= RunicConfig.TabletLearnsPerMinute.Value)
                {
                    outcome = LearnOutcome.RateLimited;
                    Plugin.Log.LogWarning($"Runic: tablet learn of {runeId} by {who} refused (rate limit).");
                }
                else
                {
                    s.LearnTimes.Enqueue(real);
                    outcome = LearnInto(rec, who.Key, runeId, "tablet", who.ToString());
                    if (outcome == LearnOutcome.AlreadyKnown) Plugin.Log.LogInfo($"Runic: {who} used a tablet of {runeId}, already known.");
                }
            }
            var reply = new ZPackage();
            reply.Write(seq);
            reply.Write(runeId ?? "");
            reply.Write((int)outcome);
            RunicRpc.SendToClient(who.Uid, LearnReply, reply);
        }

        /// <summary>Shared by tablets, rune stones (World, server side) and admins.</summary>
        internal static LearnOutcome LearnInto(RunicRecord rec, string key, string runeId, string source, string who)
        {
            RuneDef rune = RuneCatalog.Get(runeId);
            if (rune == null) return LearnOutcome.UnknownRune;
            if (rec.IsLearned(rune.Id)) return LearnOutcome.AlreadyKnown;
            rec.Learned.Add(rune.Id);
            float xp = ServerRules.SafeLearnXp(rune);
            if (xp > 0f) RaiseXp(rec, rune.Aett, xp);
            RunicStore.MarkDirty();
            PushKey(key);
            Plugin.Log.LogInfo($"Runic: {who} learned {rune.Id} ({source}).");
            return LearnOutcome.Learned;
        }

        private static void OnInscribe(RunicSender who, ZPackage pkg)
        {
            int seq = pkg.ReadInt();
            string runeId = pkg.ReadString();
            RunicRecord rec = RecordFor(who, out _);
            var v = new InscribeVerdict { RuneId = runeId };
            if (rec == null) v.Reason = RefuseReason.NotReady;
            else if (RuneCatalog.Get(runeId) == null) v.Reason = RefuseReason.UnknownRune;
            else if (!rec.IsLearned(runeId)) v.Reason = RefuseReason.NotLearned;
            else if (!who.TryGetPosition(out Vector3 at) || !StationNear(at, RunicConfig.InscribeStationRange.Value)) v.Reason = RefuseReason.NoStation;
            else v.Approved = true;
            RunicConfig.LogDebug($"Runic: inscribe {runeId} by {who}: {(v.Approved ? "approved" : v.Reason)}.");
            var reply = new ZPackage();
            reply.Write(seq);
            reply.Write(runeId ?? "");
            reply.Write(v.Approved);
            reply.Write(v.Reason ?? "");
            RunicRpc.SendToClient(who.Uid, InscribeReply, reply);
        }

        private static readonly List<ZDO> NearBuffer = new List<ZDO>();
        private static readonly HashSet<ZoneSystem.SectorIndex> Visited = new HashSet<ZoneSystem.SectorIndex>();

        /// <summary>A Runic station ZDO within range, from the server's own ZDO table (pieces are not instantiated on
        /// a dedicated server). Scans the player's zone and its 8 neighbours with vanilla's own per-sector query.</summary>
        internal static bool StationNear(Vector3 at, float range)
        {
            ZDOMan man = ZDOMan.instance;
            if (man == null) return false;
            int station = RunicHash.Of(RunicIds.Station);
            Vector2s zone = ZoneSystem.GetZone(at);
            NearBuffer.Clear();
            Visited.Clear();
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                man.FindObjects(new Vector2s(zone.x + dx, zone.y + dy), NearBuffer, Visited);
            float r2 = range * range;
            bool found = false;
            foreach (ZDO z in NearBuffer)
            {
                if (z == null || z.GetPrefab() != station) continue;
                if ((z.GetPosition() - at).sqrMagnitude <= r2) { found = true; break; }
            }
            NearBuffer.Clear();
            return found;
        }

        private static void OnXp(RunicSender who, ZPackage pkg)
        {
            int n = pkg.ReadInt();
            RunicRecord rec = RecordFor(who, out Session s);
            if (rec == null || n <= 0 || n > 3) return;
            float real = Time.realtimeSinceStartup;
            if (real - s.XpWindowStart > 60f)
            {
                s.XpWindowStart = real;
                for (int i = 0; i < 3; i++) s.XpUsed[i] = 0f;
            }
            float cap = RunicConfig.ReportedXpPerMinute.Value;
            bool changed = false;
            for (int i = 0; i < n; i++)
            {
                int aett = pkg.ReadInt();
                float amount = pkg.ReadSingle();
                if (aett < 0 || aett > 2 || float.IsNaN(amount) || amount <= 0f) continue;
                amount = Mathf.Min(amount, MaxXpPerReport, cap - s.XpUsed[aett]);
                if (amount <= 0f) continue;
                s.XpUsed[aett] += amount;
                RaiseXp(rec, (Aett)aett, amount);
                changed = true;
            }
            if (!changed) return;
            RunicStore.MarkDirty();
            s.PushDue = true;
        }

        // ---------------------------------------------------------------- skills

        /// <summary>Vanilla Skills.Skill.Raise, verbatim in effect: m_increseStep 1 (the aett SkillDefs use 1) x factor x
        /// Game.m_skillGainRate (the world modifier) into the accumulator; at most one level per call; the
        /// accumulator resets on level-up. Returns true on a level-up.</summary>
        internal static bool RaiseXp(RunicRecord rec, Aett aett, float factor)
        {
            if (!AettSkills.Registered) return false;   // same rule as the client: no raise before the skills exist
            int i = (int)aett;
            if (rec.Level[i] >= 100f) return false;
            rec.Accum[i] += 1f * factor * Game.m_skillGainRate;
            float need = Mathf.Pow(Mathf.Floor(rec.Level[i] + 1f), 1.5f) * 0.5f + 0.5f;
            if (rec.Accum[i] < need) return false;
            rec.Level[i] = Mathf.Clamp(rec.Level[i] + 1f, 0f, 100f);
            rec.Accum[i] = 0f;
            return true;
        }

        // ---------------------------------------------------------------- death

        private static void ScanDeaths()
        {
            ZNet net = ZNet.instance;
            if (net == null || ZDOMan.instance == null) return;
            foreach (ZNetPeer peer in net.GetPeers())
            {
                if (peer == null || peer.m_characterID.IsNone()) continue;
                ZDO zdo = ZDOMan.instance.GetZDO(peer.m_characterID);
                if (zdo == null || !zdo.GetBool(ZDOVars.s_dead)) continue;
                if (Sessions.TryGetValue(peer.m_uid, out Session known) && known.LastDeadCharacter == peer.m_characterID) continue;
                OnDeath(RunicRpc.ResolvePeer(peer), peer.m_characterID);
            }
            Player local = Player.m_localPlayer;
            if (local != null && local.m_nview != null && local.m_nview.GetZDO() != null && local.IsDead())
            {
                ZDOID id = local.GetZDOID();
                if (!(Sessions.TryGetValue(ZNet.GetUID(), out Session me) && me.LastDeadCharacter == id))
                    OnDeath(RunicRpc.ResolveLocal(), id);
            }
        }

        /// <summary>Vanilla Player.OnDeath: with the DeathSkillsReset world key every skill is cleared; otherwise a HARD
        /// death (more than Player.m_hardDeathCooldown since the last one) lowers each skill by
        /// level x m_DeathLowerFactor x Game.m_skillReductionRate and zeroes the accumulator; any death restarts the
        /// soft-death clock.</summary>
        private static void OnDeath(RunicSender who, ZDOID character)
        {
            RunicRecord rec = RecordFor(who, out Session s);
            if (rec == null) return;   // not resolvable yet: the next scan tries again
            s.LastDeadCharacter = character;
            double now = Now;
            ReadDeathRules();
            bool reset = ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.DeathSkillsReset);
            bool hard = now - rec.LastDeath > HardDeathCooldown;
            if (reset)
            {
                for (int i = 0; i < 3; i++) { rec.Level[i] = 0f; rec.Accum[i] = 0f; }
            }
            else if (hard)
            {
                float factor = DeathLowerFactor * Game.m_skillReductionRate;
                for (int i = 0; i < 3; i++)
                {
                    rec.Level[i] = Mathf.Max(0f, rec.Level[i] - rec.Level[i] * factor);
                    rec.Accum[i] = 0f;
                }
            }
            rec.LastDeath = now;
            RunicStore.MarkDirty();
            s.PushDue = true;
            Plugin.Log.LogInfo($"Runic: {who} died ({(reset ? "skills reset" : hard ? "aett skills lowered" : "soft death, no loss")}).");
        }

        /// <summary>Reads the soft-death window and lowering factor from the live Player prefab (its Inspector values
        /// override the field defaults). Falls back to 600 s / 0.25 without caching while the prefab is missing.</summary>
        private static void ReadDeathRules()
        {
            if (_hardDeathCooldown >= 0f) return;
            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("Player") : null;
            Player p = prefab != null ? prefab.GetComponent<Player>() : null;
            Skills sk = prefab != null ? prefab.GetComponent<Skills>() : null;
            if (p != null && sk != null)
            {
                _hardDeathCooldown = p.m_hardDeathCooldown;
                _deathLowerFactor = sk.m_DeathLowerFactor;
            }
        }

        private static float HardDeathCooldown => _hardDeathCooldown >= 0f ? _hardDeathCooldown : 600f;
        private static float DeathLowerFactor => _deathLowerFactor >= 0f ? _deathLowerFactor : 0.25f;

        // ---------------------------------------------------------------- server API (RunicAuthority + admin)

        internal static RunicRecord RecordForUid(long uid, out string key)
        {
            key = null;
            if (!Active) return null;
            RunicSender who = RunicRpc.ResolveUid(uid);
            if (who == null || who.Key == null) return null;
            key = who.Key;
            SessionFor(who);
            return RunicStore.GetOrCreate(who.Key, who.Name);
        }

        internal static void SetLevel(RunicRecord rec, string key, Aett aett, float level)
        {
            rec.Level[(int)aett] = Mathf.Clamp(level, 0f, 100f);
            rec.Accum[(int)aett] = 0f;
            RunicStore.MarkDirty();
            PushKey(key);
        }

        internal static bool Forget(RunicRecord rec, string key, string runeId)
        {
            if (!rec.Learned.Remove(runeId)) return false;
            RunicStore.MarkDirty();
            PushKey(key);
            return true;
        }

        internal static void ResetCooldowns(RunicRecord rec, string key)
        {
            rec.CooldownEnd.Clear();
            foreach (Session s in Sessions.Values)
                if (s.Key == key) { s.Pending.Clear(); s.CancelUntil.Clear(); }
            RunicStore.MarkDirty();
            PushKey(key);
        }

        /// <summary>Connected players' keys (for admin name lookups), including the host's own player.</summary>
        internal static List<RunicSender> Online()
        {
            var list = new List<RunicSender>();
            ZNet net = ZNet.instance;
            if (net == null || !net.IsServer()) return list;
            if (Player.m_localPlayer != null) list.Add(RunicRpc.ResolveLocal());
            foreach (ZNetPeer peer in net.GetPeers())
            {
                RunicSender who = RunicRpc.ResolvePeer(peer);
                if (who != null) list.Add(who);
            }
            foreach (RunicSender who in list)
                if (who.Key != null) SessionFor(who);
            return list;
        }
    }
}
