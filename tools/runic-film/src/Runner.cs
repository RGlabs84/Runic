// One take: the stage, the hero (class set, arsenal, place), the foes, the camera rig, the vegetation on the camera's path
// cleared, a settle with the camera already in place (so the shadows and LODs round it are ready), then N frames captured
// frame-exactly while the cues run on the capture clock, slow motion as Game.m_timeScale (the camera keeps its own clock).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Features.UI;

namespace RunicFilm
{
    public partial class Film
    {
        static ShotList activeList;

        IEnumerator RunShot(ShotList list, ShotDef shot)
        {
            activeList = list;
            Player p = Player.m_localPlayer;
            Log($"==== shot {shot.Id} (draft {shot.Draft}): {shot.Note}");
            yield return EnsureStage(list, shot.Stage);
            StageDef sdef = list.Stages[shot.Stage];
            ApplyLight(sdef, shot.Day, shot.Env);
            if (shot.Station && station == null && shot.Stage == "station") yield return EnsureStation();

            // ---- the hero
            p.SetGhostMode(true);
            Controls(false);
            HideHero(false);
            SpellbookWindow.Close();
            Cmd("runic_resetcd me");
            Dress(list, shot.Class);
            Arm(shot.Weapon, shot.Shield);
            PutHero(cur.World(shot.Hero), cur.Dir(shot.Face));
            yield return Sec(0.6f);
            if (shot.StoneRevoke && !string.IsNullOrEmpty(shot.Stone))
            {
                Cmd("runic_revoke me " + shot.Stone);
                yield return WaitFor(() => !Wub_Runic.Core.Authority.RunicMirror.Learned.Contains(shot.Stone), 8f);
            }
            EnsureStone(shot);

            // ---- the foes and the camera
            SweepArena();
            int spotCleared = ClearShotSpot(shot);   // the spot first, then the foes and the camera
            yield return Sec(0.6f);                  // the clutter patches rebuild without the circle
            SpawnFoes(shot);
            Rig = new CamRig(shot.Cam, shot.Dur, shot.CamSmooth, cur, Foe);
            ShotT = 0f;
            int cleared = ClearCameraPath(shot);
            if (cleared > 0) Log($"{shot.Id}: cleared {cleared} trees/rocks/bushes on the camera's path and line of sight");
            if (!string.IsNullOrEmpty(shot.Precharge)) yield return Precharge(shot);
            PutHero(cur.World(shot.Hero), cur.Dir(shot.Face));
            if (shot.HideHero) HideHero(true);
            Rig.Eval(0f);
            Vector3 hp0 = Player.m_localPlayer.transform.position;
            Log($"{shot.Id}: camera at t=0 is {V(Rig.Pos - hp0)} from the hero, looking at {V(Rig.Look - hp0)}");
            Rig = new CamRig(shot.Cam, shot.Dur, shot.CamSmooth, cur, Foe);

            // ---- settle: the camera already in place, real time
            float settleEnd = Time.realtimeSinceStartup + shot.Settle;
            int f0 = 0;
            while (Time.realtimeSinceStartup < settleEnd)
            {
                HideOverlays(f0++);
                KeepHeroFresh();
                yield return null;
            }
            if (shot.Fight) p.SetGhostMode(false);
            foreach (var (c, d) in foes.Zip(foeDefs, (c, d) => (c, d)))
                if (d.Awake == 0f) Wake(c);

            // ---- the take
            int w = Screen.width, h = Screen.height;
            string path = Path.Combine(ClipDir, shot.Id + ".mp4");
            try { File.Delete(path); File.Delete(path + ".ffmpeg.log"); } catch { }
            rec = new Recorder(path, w, h);
            if (!rec.Start()) { rec = null; Status(shot.Id, "FAIL", 0, "ffmpeg did not start"); yield return AfterShot(); yield break; }
            events.Clear();
            pendingSlow.Clear();
            var slowWin = new List<(int from, int to, float scale)>();
            foreach (SlowMo s in shot.Slow.Where(s => string.IsNullOrEmpty(s.On)))
                slowWin.Add(((int)(s.T * 60f), (int)((s.T + s.Len) * 60f), s.Scale));
            var woken = new HashSet<int>();
            int N = Mathf.Max(1, Mathf.RoundToInt(shot.Dur * 60f));
            int nextCue = 0;
            float wall0 = Time.realtimeSinceStartup;
            Time.captureFramerate = 60;
            for (recFrame = 0; recFrame < N; recFrame++)
            {
                ShotT = recFrame / 60f;
                while (nextCue < shot.Cues.Count && shot.Cues[nextCue].T <= ShotT + 1e-4f)
                {
                    Cue c = shot.Cues[nextCue++];
                    StartCoroutine(Flat(RunCue(list, shot, c), $"{shot.Id} cue {c.Do} {c.Rune}"));
                }
                for (int i = 0; i < foeDefs.Count; i++)
                    if (foeDefs[i].Awake > 0f && ShotT >= foeDefs[i].Awake && woken.Add(i)) Wake(Foe(i));
                // Slow motion triggered by an event (e.g. the burst): from that frame + delay, for len video seconds.
                foreach (string ev in pendingSlow)
                    foreach (SlowMo s in shot.Slow.Where(s => !string.IsNullOrEmpty(s.On) && (ev == s.On || ev.StartsWith(s.On + ":"))))
                    {
                        int from = recFrame + (int)(s.Delay * 60f);
                        if (!slowWin.Any(x => x.from <= from && from < x.to)) slowWin.Add((from, from + (int)(s.Len * 60f), s.Scale));
                    }
                pendingSlow.Clear();
                Game.m_timeScale = TimeScaleAt(recFrame, slowWin);
                KeepHeroFresh();
                HideOverlays(recFrame);
                yield return new WaitForEndOfFrame();
                rec.Grab();
                if (rec.Error != null) break;
            }
            int frames = rec.Frames;
            recFrame = -1;
            Time.captureFramerate = 0;
            Game.m_timeScale = 1f;
            float wall = Time.realtimeSinceStartup - wall0;
            string err = rec.Error;
            bool ok = rec.Finish();
            rec = null;
            WriteEvents(shot, frames, w, h);
            Status(shot.Id, ok && frames == N ? "OK" : "FAIL", frames,
                $"{w}x{h}, {frames}/{N} frames in {wall:0.0} s wall; events {string.Join(" ", events.Select(e => e.Value + "@" + e.Key))}" +
                (err != null ? "; write error " + err : "") + (ok ? "" : "; ffmpeg failed (see " + Path.GetFileName(path) + ".ffmpeg.log)"));
            yield return AfterShot();
        }

        /// <summary>Slow-motion windows, eased over 8 frames at each edge.</summary>
        static float TimeScaleAt(int f, List<(int from, int to, float scale)> wins)
        {
            float scale = 1f;
            foreach (var x in wins)
            {
                if (f < x.from - 8 || f > x.to + 8) continue;
                float k = f < x.from ? (x.from - f) / 8f : f > x.to ? (f - x.to) / 8f : 0f;
                scale = Mathf.Min(scale, Mathf.Lerp(x.scale, 1f, Mathf.Clamp01(k)));
            }
            return scale;
        }

        IEnumerator AfterShot()
        {
            Rig = null;
            Controls(false);
            HideHero(false);
            SpellbookWindow.Close();
            Player p = Player.m_localPlayer;
            if (p != null) p.SetGhostMode(true);
            ClearFoes();
            SweepArena();
            Game.m_enemyDamageRate = 1f;
            // A stone read in the take taught its rune: every rune known again for the next shots.
            Cmd("runic_grant me all");
            yield return Sec(1f);
        }

        /// <summary>The camera's path (sampled at 24 points, with the anchors where they stand now) and its line of sight to
        /// the subject (the first 80 %) cleared of trees, logs, rocks and bushes: no camera through a trunk (FACTS).</summary>
        static int ClearCameraPath(ShotDef shot)
        {
            if (Rig == null) return 0;
            int n = 0;
            Vector3 prev = Vector3.zero;
            for (int i = 0; i <= 24; i++)
            {
                Rig.Eval(shot.Dur * i / 24f);
                Vector3 pos = Rig.Pos, look = Rig.Look;
                if (i > 0) n += ClearCapsule(prev, pos, 1.6f);
                n += ClearCapsule(pos, Vector3.Lerp(pos, look, 0.8f), 0.7f);
                prev = pos;
            }
            Rig = new CamRig(shot.Cam, shot.Dur, shot.CamSmooth, cur, Foe);   // a fresh rig: the samples primed the smoothing
            return n;
        }

        static void WriteEvents(ShotDef shot, int frames, int w, int h)
        {
            var o = new
            {
                shot = shot.Id,
                draft = shot.Draft,
                fps = 60,
                frames,
                width = w,
                height = h,
                stage = shot.Stage,
                cls = shot.Class,
                tier = shot.Class != null && activeList != null && activeList.SetTier.TryGetValue(shot.Class, out int t) ? t : 0,
                events = events.Select(e => new { frame = e.Key, t = e.Key / 60.0, name = e.Value }).ToList(),
            };
            try { File.WriteAllText(Path.Combine(ClipDir, shot.Id + ".events.json"), JsonConvert.SerializeObject(o, Formatting.Indented)); }
            catch (Exception e) { Log("events: " + e.Message); }
        }
    }
}
