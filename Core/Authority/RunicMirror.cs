using System;
using System.Collections.Generic;
using UnityEngine;

namespace Wub_Runic.Core.Authority
{
    /// <summary>
    /// The client half of DESIGN.md §7b: the local player's mirror of the server's record, and the request plumbing
    /// (sequence numbers, callbacks, timeouts). Runs on every machine that has a local player, the host included
    /// (the host talks to its own server through the same messages, delivered next frame).
    /// </summary>
    internal static class RunicMirror
    {
        private const float ReplyTimeout = 6f;
        private const float HelloRetry = 3f;
        private const float XpFlushInterval = 2f;

        // ---- mirrored state ----
        internal static bool HasState;
        internal static readonly HashSet<string> Learned = new HashSet<string>();
        internal static readonly float[] Level = new float[3];
        internal static readonly float[] Accum = new float[3];
        /// <summary>Cooldown end per rune in Time.time (scaled game time, pauses with single player like world time).</summary>
        private static readonly Dictionary<string, float> CooldownEnd = new Dictionary<string, float>();

        // ---- requests ----
        private sealed class Pending
        {
            public float SentAt;
            public string RuneId;
            public Action<CastVerdict> Cast;
            public Action<LearnVerdict> Learn;
            public Action<InscribeVerdict> Inscribe;
        }

        private static readonly Dictionary<int, Pending> Waiting = new Dictionary<int, Pending>();
        private static int _seq;
        private static float _lastHello = -999f;
        private static Player _helloFor;
        private static readonly float[] XpQueue = new float[3];
        private static float _nextXpFlush;

        internal static event Action StateChanged;

        internal static void RegisterRpcs()
        {
            RunicRpc.RegisterToClient(RunicServer.State, OnState);
            RunicRpc.RegisterToClient(RunicServer.CastReply, OnCastReply);
            RunicRpc.RegisterToClient(RunicServer.LearnReply, OnLearnReply);
            RunicRpc.RegisterToClient(RunicServer.InscribeReply, OnInscribeReply);
        }

        internal static void Reset()
        {
            HasState = false;
            Learned.Clear();
            for (int i = 0; i < 3; i++) { Level[i] = 0f; Accum[i] = 0f; XpQueue[i] = 0f; }
            CooldownEnd.Clear();
            Waiting.Clear();
            _helloFor = null;
            _lastHello = -999f;
        }

        // ---------------------------------------------------------------- reads

        internal static float CooldownLeft(string runeId)
        {
            if (runeId == null || !CooldownEnd.TryGetValue(runeId, out float end)) return 0f;
            float left = end - Time.time;
            return left > 0f ? left : 0f;
        }

        internal static void SetCooldownLocal(string runeId, float seconds)
        {
            if (runeId == null) return;
            if (seconds > 0f) CooldownEnd[runeId] = Time.time + seconds;
            else CooldownEnd.Remove(runeId);
        }

        // ---------------------------------------------------------------- per frame

        internal static void Tick()
        {
            if (ZNet.instance == null) return;
            Player me = Player.m_localPlayer;
            if (me != null && (_helloFor != me || !HasState) && Time.realtimeSinceStartup - _lastHello > HelloRetry)
                SendHello(me);

            if (Waiting.Count > 0)
            {
                List<int> late = null;
                foreach (var kv in Waiting)
                    if (Time.realtimeSinceStartup - kv.Value.SentAt > ReplyTimeout) (late ??= new List<int>()).Add(kv.Key);
                if (late != null)
                    foreach (int seq in late)
                    {
                        Pending p = Waiting[seq];
                        Waiting.Remove(seq);
                        Fail(p, seq, RefuseReason.Timeout);
                    }
            }

            if (Time.realtimeSinceStartup >= _nextXpFlush)
            {
                _nextXpFlush = Time.realtimeSinceStartup + XpFlushInterval;
                FlushXp();
            }
        }

        internal static void SendHello(Player me)
        {
            _helloFor = me;
            _lastHello = Time.realtimeSinceStartup;
            var pkg = new ZPackage();
            pkg.Write(RunicServer.Protocol);
            RunicRpc.SendToServer(RunicServer.Hello, pkg);
        }

        // ---------------------------------------------------------------- requests

        private static int NextSeq() => ++_seq == 0 ? ++_seq : _seq;

        internal static void RequestCast(string runeId, Action<CastVerdict> onReply)
        {
            int seq = NextSeq();
            if (!InWorld())
            {
                Invoke(onReply, new CastVerdict { Seq = seq, RuneId = runeId, Reason = RefuseReason.Offline });
                return;
            }
            Waiting[seq] = new Pending { SentAt = Time.realtimeSinceStartup, RuneId = runeId, Cast = onReply };
            var pkg = new ZPackage();
            pkg.Write(seq);
            pkg.Write(runeId ?? "");
            RunicRpc.SendToServer(RunicServer.Cast, pkg);
        }

        internal static void VoidCast(int seq)
        {
            if (!InWorld()) return;
            var pkg = new ZPackage();
            pkg.Write(seq);
            RunicRpc.SendToServer(RunicServer.Void, pkg);
        }

        internal static void RequestCancelRefund(string runeId)
        {
            if (!InWorld() || runeId == null) return;
            var pkg = new ZPackage();
            pkg.Write(runeId);
            RunicRpc.SendToServer(RunicServer.CancelRefund, pkg);
        }

        internal static void RequestLearn(string runeId, Action<LearnVerdict> onReply)
        {
            int seq = NextSeq();
            if (!InWorld())
            {
                Invoke(onReply, new LearnVerdict { RuneId = runeId, Outcome = LearnOutcome.Timeout });
                return;
            }
            Waiting[seq] = new Pending { SentAt = Time.realtimeSinceStartup, RuneId = runeId, Learn = onReply };
            var pkg = new ZPackage();
            pkg.Write(seq);
            pkg.Write(runeId ?? "");
            RunicRpc.SendToServer(RunicServer.Learn, pkg);
        }

        internal static void RequestInscribe(string runeId, Action<InscribeVerdict> onReply)
        {
            int seq = NextSeq();
            if (!InWorld())
            {
                Invoke(onReply, new InscribeVerdict { RuneId = runeId, Reason = RefuseReason.Offline });
                return;
            }
            Waiting[seq] = new Pending { SentAt = Time.realtimeSinceStartup, RuneId = runeId, Inscribe = onReply };
            var pkg = new ZPackage();
            pkg.Write(seq);
            pkg.Write(runeId ?? "");
            RunicRpc.SendToServer(RunicServer.Inscribe, pkg);
        }

        internal static void QueueXp(Aett aett, float amount)
        {
            if (amount <= 0f || float.IsNaN(amount)) return;
            XpQueue[(int)aett] += amount;
        }

        private static void FlushXp()
        {
            if (!InWorld()) return;
            int n = 0;
            for (int i = 0; i < 3; i++) if (XpQueue[i] > 0f) n++;
            if (n == 0) return;
            var pkg = new ZPackage();
            pkg.Write(n);
            for (int i = 0; i < 3; i++)
            {
                if (XpQueue[i] <= 0f) continue;
                pkg.Write(i);
                pkg.Write(XpQueue[i]);
                XpQueue[i] = 0f;
            }
            RunicRpc.SendToServer(RunicServer.Xp, pkg);
        }

        private static bool InWorld() => RunicRpc.CanReachServer;

        // ---------------------------------------------------------------- replies

        private static void OnState(ZPackage pkg)
        {
            int proto = pkg.ReadInt();
            if (proto != RunicServer.Protocol)
            {
                Plugin.Log.LogWarning($"Runic: the server speaks authority protocol {proto}, this client {RunicServer.Protocol}; state ignored.");
                return;
            }
            var learned = new HashSet<string>();
            int n = pkg.ReadInt();
            for (int i = 0; i < n; i++)
            {
                string id = pkg.ReadString();
                if (RuneCatalog.Get(id) != null) learned.Add(id);
            }
            var level = new float[3];
            var accum = new float[3];
            for (int i = 0; i < 3; i++)
            {
                level[i] = pkg.ReadSingle();
                accum[i] = pkg.ReadSingle();
            }
            var cds = new Dictionary<string, float>();
            int c = pkg.ReadInt();
            for (int i = 0; i < c; i++)
            {
                string id = pkg.ReadString();
                float left = pkg.ReadSingle();
                if (RuneCatalog.Get(id) != null && left > 0f) cds[id] = left;
            }

            bool first = !HasState;
            var newlyLearned = new List<string>();
            foreach (string id in learned) if (!Learned.Contains(id)) newlyLearned.Add(id);
            var levelUps = new List<int>();
            for (int i = 0; i < 3; i++)
                if (Mathf.Floor(level[i]) > Mathf.Floor(Level[i])) levelUps.Add(i);

            Learned.Clear();
            foreach (string id in learned) Learned.Add(id);
            Array.Copy(level, Level, 3);
            Array.Copy(accum, Accum, 3);
            CooldownEnd.Clear();
            foreach (var kv in cds) CooldownEnd[kv.Key] = Time.time + kv.Value;
            HasState = true;

            Player me = Player.m_localPlayer;
            AettSkills.ApplyMirrorToVanilla(me);
            if (!first && me != null)
            {
                foreach (int i in levelUps) AnnounceLevelUp(me, (Aett)i);
                foreach (string id in newlyLearned) PlayerRunes.RaiseLearned(me, RuneCatalog.Get(id));
            }
            try { StateChanged?.Invoke(); }
            catch (Exception ex) { Plugin.Log.LogError("Runic: a StateChanged handler threw: " + ex); }
        }

        /// <summary>The vanilla level-up toast (Skills.RaiseSkill's message), shown when the SERVER levels us up.</summary>
        private static void AnnounceLevelUp(Player me, Aett aett)
        {
            int lvl = Mathf.FloorToInt(Level[(int)aett]);
            Skills.SkillType type = AettSkills.For(aett);
            Sprite icon = null;
            Skills skills = me.GetSkills();
            if (AettSkills.Registered && skills != null)
            {
                Skills.SkillDef def = skills.GetSkillDef(type);
                icon = def?.m_icon;
            }
            me.Message(MessageHud.MessageType.TopLeft, "$msg_skillup $skill_" + ((int)type).ToString() + ": " + lvl, 0, icon);
        }

        private static void OnCastReply(ZPackage pkg)
        {
            var v = new CastVerdict
            {
                Seq = pkg.ReadInt(),
                RuneId = pkg.ReadString(),
                Approved = pkg.ReadBool(),
                Reason = pkg.ReadString(),
                SkillFactor = pkg.ReadSingle(),
                Cooldown = pkg.ReadSingle(),
                Level = pkg.ReadInt(),
            };
            if (v.Approved || v.Reason == RefuseReason.Cooldown) SetCooldownLocal(v.RuneId, v.Cooldown);
            if (!Waiting.TryGetValue(v.Seq, out Pending p)) return;   // timed out already
            Waiting.Remove(v.Seq);
            Invoke(p.Cast, v);
        }

        private static void OnLearnReply(ZPackage pkg)
        {
            int seq = pkg.ReadInt();
            var v = new LearnVerdict { RuneId = pkg.ReadString(), Outcome = (LearnOutcome)pkg.ReadInt() };
            if (!Waiting.TryGetValue(seq, out Pending p)) return;
            Waiting.Remove(seq);
            Invoke(p.Learn, v);
        }

        private static void OnInscribeReply(ZPackage pkg)
        {
            int seq = pkg.ReadInt();
            var v = new InscribeVerdict { RuneId = pkg.ReadString(), Approved = pkg.ReadBool(), Reason = pkg.ReadString() };
            if (!Waiting.TryGetValue(seq, out Pending p)) return;
            Waiting.Remove(seq);
            Invoke(p.Inscribe, v);
        }

        private static void Fail(Pending p, int seq, string reason)
        {
            if (p.Cast != null) Invoke(p.Cast, new CastVerdict { Seq = seq, RuneId = p.RuneId, Reason = reason });
            if (p.Learn != null) Invoke(p.Learn, new LearnVerdict { RuneId = p.RuneId, Outcome = LearnOutcome.Timeout });
            if (p.Inscribe != null) Invoke(p.Inscribe, new InscribeVerdict { RuneId = p.RuneId, Reason = reason });
        }

        private static void Invoke<T>(Action<T> cb, T arg)
        {
            if (cb == null) return;
            try { cb(arg); }
            catch (Exception ex) { Plugin.Log.LogError("Runic: an authority reply callback threw: " + ex); }
        }
    }
}
