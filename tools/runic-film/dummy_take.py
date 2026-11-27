#!/usr/bin/env python3
"""A placeholder take for testing the edit offline (no game): one solid-colour clip per shot in shots.json, its length and
events taken from the shot's cues, a full-white 3-frame flash at every event the edit syncs on. Then, after edit.py --dummy,
`verify` finds the flashes in the cut and checks each one landed on its planned beat, and checks the music's hard stop
(the loudness drop) against the title's first frame.

  python3 dummy_take.py make <dir>      placeholder clips in <dir>/clips/
  python3 dummy_take.py verify <dir>    reads <dir>/dummy-cut.mp4 and <dir>/edit/timing.tsv
"""
import json, os, subprocess, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
FPS = 60
COL = {"forest": "0x1e3a2a", "station": "0x4a3a1a", "battle": "0x3a4a22", "swamp": "0x22303a"}
FLASHED = ("cast:", "burst", "read", "book")

def events_for(shot):
    ev = []
    for c in shot.get("cues", []):
        t = c["t"]
        if c["do"] == "cast":
            ev += [(t, "try:" + c["rune"]), (t + 1 / FPS, f"verdict:{c['rune']}:ok"), (t + 2 / FPS, "cast:" + c["rune"])]
        elif c["do"] in ("attack", "read", "book", "block", "unblock", "wake"):
            ev.append((t, c["do"]))
        elif c["do"] == "slot":
            ev.append((t, "slot:" + c.get("rune", "")))
    if shot.get("precharge") == "melee":
        first = min((t for t, n in ev if n == "attack"), default=0.5)
        ev += [(first + 0.35, "burst:x"), (first + 0.35, "burst")]
    if shot.get("precharge") == "block":
        blk = min((t for t, n in ev if n == "block"), default=0.9)
        ev += [(blk + 1.0, "burst:x"), (blk + 1.0, "burst-block")]
    ev.sort()
    return [{"frame": int(round(t * FPS)), "t": round(int(round(t * FPS)) / FPS, 6), "name": n} for t, n in ev]

def make(d):
    shots = json.load(open(os.path.join(HERE, "shots.json")))["shots"]
    clips = os.path.join(d, "clips")
    os.makedirs(clips, exist_ok=True)
    for s in shots:
        ev = events_for(s)
        n = int(round(s["dur"] * FPS))
        flashes = [e for e in ev if e["name"].startswith(FLASHED)]
        vf = [f"drawtext=fontfile=/usr/share/fonts/TTF/DejaVuSans-Bold.ttf:text='{s['id']}':fontcolor=white:fontsize=120:x=(w-tw)/2:y=h/3",
              "drawtext=fontfile=/usr/share/fonts/TTF/DejaVuSans.ttf:text='" + s["note"][:60].replace("'", "").replace(":", " ").replace(",", " ").replace("%", "") +
              "':fontcolor=0xdddddd:fontsize=28:x=(w-tw)/2:y=h/3+150",
              # a bar sweeping left to right across the clip: where in the clip a frame is
              f"drawbox=x='w*t/{s['dur']}':y=h-40:w=12:h=40:color=yellow:t=fill"]
        for e in flashes:
            vf.append(f"drawbox=x=0:y=0:w=iw:h=ih:color=white:t=fill:enable='between(n,{e['frame']},{e['frame'] + 2})'")
        out = os.path.join(clips, s["id"] + ".mp4")
        subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", f"color=c={COL.get(s['stage'], 'gray')}:s=1280x720:r={FPS}",
                        "-frames:v", str(n), "-vf", ",".join(vf), "-c:v", "libx264", "-preset", "veryfast", "-crf", "20",
                        "-pix_fmt", "yuv420p", out], check=True)
        json.dump({"shot": s["id"], "fps": FPS, "frames": n, "width": 1280, "height": 720, "dummy": True, "events": ev},
                  open(os.path.join(clips, s["id"] + ".events.json"), "w"), indent=1)
    print(f"{len(shots)} placeholder clips in {clips}")

def luma_per_frame(path):
    r = subprocess.run(["ffmpeg", "-v", "error", "-i", path, "-vf", "scale=64:36,format=gray", "-f", "rawvideo", "-"],
                       check=True, capture_output=True).stdout
    return np.frombuffer(r, dtype=np.uint8).reshape(-1, 64 * 36).mean(axis=1)

def verify(d):
    import edit_plan as P
    from edit import Grid
    g = Grid()
    cut = os.path.join(d, "dummy-cut.mp4")
    y = luma_per_frame(cut)
    starts = [i for i in range(len(y)) if y[i] > 200 and (i == 0 or y[i - 1] <= 200)]
    # the planned flashes: every segment whose clip was placed by an event lands that event on its "at" beat
    timing = [l.rstrip("\n").split("\t") for l in open(os.path.join(d, "edit", "timing.tsv"))][1:]
    want = []
    for row in timing:
        src, placed = row[1], row[-1]
        seg = next(s for s in P.SEGMENTS if s.get("id") == src) if src.startswith("S") else None
        if seg and placed.startswith("event "):
            ev_name = placed.split()[1]
            at = next(s["at"] for s in seg["sync"] if s.get("event") == ev_name)
            want.append((src, ev_name, at, g.v(at)))
    print(f"{len(starts)} flashes found in the cut; {len(want)} event-synced segments planned")
    worst, misses = 0.0, []
    for src, ev_name, at, tv in want:
        near = min(starts, key=lambda f: abs(f / FPS - tv)) if starts else None
        err = (near / FPS - tv) if near is not None else 99
        worst = max(worst, abs(err))
        if abs(err) > 1.0 / FPS + 1e-6:
            misses.append(f"{src} {ev_name}: wanted {tv:.3f} s (beat {at}), nearest flash {near / FPS if near else -1:.3f} s")
        print(f"  {src:<6} {ev_name:<16} beat {at!s:<7} video {tv:7.3f} s  flash {near / FPS:7.3f} s  ({err * 1000:+.1f} ms)")
    # the hard stop: the cut's own audio round the title, cross-correlated with the source track round 243.06 s; the lag
    # is how far the music in the cut is from where the edit says it is (want: within one frame)
    sr = 8000
    def mono(path, start=None, dur=None):
        cmd = ["ffmpeg", "-v", "error"] + (["-ss", f"{start:.4f}", "-t", f"{dur:.4f}"] if start is not None else []) + \
              ["-i", path, "-ac", "1", "-ar", str(sr), "-f", "f32le", "-"]
        return np.frombuffer(subprocess.run(cmd, check=True, capture_output=True).stdout, dtype=np.float32)
    title_row = next(r for r in timing if r[1] == "title.png")
    tv = int(title_row[4]) / FPS
    track = tv + g.offset
    music = os.path.join(HERE, "..", "..", "media", "hype", "music", "for-the-king.ogg")
    src = mono(music, P.TITLE_TRACK - 1.0, 2.0)
    cutw = mono(cut, tv - 1.0, 2.0)
    m = min(len(src), len(cutw))
    src, cutw = src[:m] - src[:m].mean(), cutw[:m] - cutw[:m].mean()
    lags = range(-int(0.2 * sr), int(0.2 * sr) + 1)
    c = [np.dot(src[max(0, -l):m - max(0, l)], cutw[max(0, l):m - max(0, -l)]) for l in lags]
    lag = lags[int(np.argmax(c))] / sr
    print(f"title: first frame {title_row[4]} = video {tv:.3f} s = track {track:.4f} s (target {P.TITLE_TRACK}); "
          f"the cut's audio there matches the track at {P.TITLE_TRACK} s with a lag of {lag * 1000:+.1f} ms")
    lufs = subprocess.run(["ffmpeg", "-hide_banner", "-i", cut, "-af", "ebur128=peak=true", "-f", "null", "-"], capture_output=True, text=True).stderr
    summary = lufs[lufs.rfind("Integrated loudness"):]
    il = [l.strip() for l in summary.splitlines() if l.strip().startswith(("I:", "Peak:"))]
    print("loudness of the cut: " + "; ".join(il))
    ok = not misses and abs(track - P.TITLE_TRACK) <= 1.0 / FPS and abs(lag) <= 1.0 / FPS
    for m in misses:
        print("  MISS " + m)
    print(f"worst flash error {worst * 1000:.1f} ms; VERDICT {'PASS' if ok else 'FAIL'}")
    raise SystemExit(0 if ok else 1)

if __name__ == "__main__":
    if len(sys.argv) < 3 or sys.argv[1] not in ("make", "verify"):
        print(__doc__); raise SystemExit(2)
    (make if sys.argv[1] == "make" else verify)(os.path.abspath(sys.argv[2]))
