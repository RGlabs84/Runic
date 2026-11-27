#!/usr/bin/env python3
"""Look at the footage before and after the edit (FACTS "Review every shot before the edit", MASTER lesson 52).

  python3 review.py clips <take dir>          per clip: a 10-frame grid (0-90 %) with numbered tiles -> <take>/review/<id>.jpg,
                                              and its mean luma (ffmpeg signalstats YAVG, 0-255) -> <take>/review/luma.tsv
  python3 review.py timeline <video> [s]      a frame every s seconds (default 2) -> <video>.timeline-NN.jpg, numbered tiles
  python3 review.py contact <video> <timing.tsv> [out.jpg]
                                              one frame per segment (its middle), labelled -> the contact sheet
Luma guide (FACTS): under ~60 reads murky (night 0.8 in VALtima: 46), 90-130 is a readable day. A dark Runic night shot
may sit lower on purpose; judge it by its grid. Labels are plain numbers and ids (FACTS: no % in drawtext).
"""
import glob, json, os, subprocess, sys

FONT = "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf"

def run(cmd):
    return subprocess.run(cmd, check=True, capture_output=True, text=True)

def duration(path):
    return float(run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "default=nw=1:nk=1", path]).stdout)

def frame_at(video, t, out, label):
    run(["ffmpeg", "-v", "error", "-y", "-ss", f"{t:.3f}", "-i", video, "-frames:v", "1", "-vf",
         f"scale=640:360,drawtext=fontfile={FONT}:text='{label}':x=10:y=10:fontsize=26:fontcolor=white:box=1:boxcolor=black@0.6",
         out])

def tile(frames, out, cols):
    rows = (len(frames) + cols - 1) // cols
    inputs = sum((["-i", f] for f in frames), [])
    n = len(frames)
    pads = "".join(f"[{i}:v]" for i in range(n))
    layout = "|".join(f"{(i % cols) * 640}_{(i // cols) * 360}" for i in range(n))
    run(["ffmpeg", "-v", "error", "-y", *inputs, "-filter_complex", f"{pads}xstack=inputs={n}:layout={layout}:fill=black",
         "-frames:v", "1", "-q:v", "3", out])
    for f in frames:
        os.remove(f)

def mean_luma(path):
    r = subprocess.run(["ffmpeg", "-v", "info", "-hide_banner", "-i", path, "-vf", "scale=320:180,signalstats,metadata=print:key=lavfi.signalstats.YAVG",
                        "-f", "null", "-"], capture_output=True, text=True)
    vals = [float(l.split("=")[1]) for l in r.stderr.splitlines() if "lavfi.signalstats.YAVG=" in l]
    return (sum(vals) / len(vals), min(vals), max(vals)) if vals else (0, 0, 0)

def clips(take):
    out = os.path.join(take, "review")
    os.makedirs(out, exist_ok=True)
    rows = ["shot\tseconds\tluma_mean\tluma_min\tluma_max\tevents"]
    for clip in sorted(glob.glob(os.path.join(take, "clips", "*.mp4"))):
        sid = os.path.basename(clip)[:-4]
        d = duration(clip)
        fr = []
        for k in range(10):
            f = os.path.join(out, f".{sid}-{k}.png")
            frame_at(clip, d * k / 10, f, f"{sid}  {k * 10}  t {d * k / 10:.2f}")
            fr.append(f)
        tile(fr, os.path.join(out, sid + ".jpg"), 5)
        m, lo, hi = mean_luma(clip)
        ev = os.path.join(take, "clips", sid + ".events.json")
        evs = " ".join(f"{e['name']}@{e['t']:.2f}" for e in json.load(open(ev))["events"]) if os.path.exists(ev) else ""
        rows.append(f"{sid}\t{d:.2f}\t{m:.1f}\t{lo:.1f}\t{hi:.1f}\t{evs}")
        print(f"{sid:<6} {d:5.2f} s  luma {m:5.1f} ({lo:.0f}-{hi:.0f})  {'MURKY? ' if m < 60 else ''}{evs}", flush=True)
    with open(os.path.join(out, "luma.tsv"), "w") as f:
        f.write("\n".join(rows) + "\n")
    print("grids in", out)

def timeline(video, step=2.0):
    d = duration(video)
    times = [t for t in [i * step for i in range(int(d / step) + 1)] if t < d - 0.05]
    base = os.path.splitext(video)[0]
    for page in range(0, len(times), 20):
        fr = []
        for t in times[page:page + 20]:
            f = f"{base}.tl-{t:07.2f}.png"
            frame_at(video, t, f, f"{t:.1f} s")
            fr.append(f)
        out = f"{base}.timeline-{page // 20 + 1:02d}.jpg"
        tile(fr, out, 4)
        print(out)

def contact(video, timing, out=None):
    rows = [l.rstrip("\n").split("\t") for l in open(timing)][1:]
    out = out or os.path.splitext(video)[0] + "-contact.jpg"
    fr = []
    for r in rows:
        v0, v1 = float(r[6]), float(r[7])
        f = os.path.join(os.path.dirname(out), f".contact-{int(r[0]):02d}.png")
        frame_at(video, (v0 + v1) / 2, f, f"{r[1].replace('.png', '').replace('.jpg', '')}  {v0:.1f} s")
        fr.append(f)
    tile(fr, out, 6)
    print(out)

if __name__ == "__main__":
    a = sys.argv[1:]
    if not a or a[0] not in ("clips", "timeline", "contact"):
        print(__doc__); raise SystemExit(2)
    if a[0] == "clips": clips(os.path.abspath(a[1]))
    elif a[0] == "timeline": timeline(os.path.abspath(a[1]), float(a[2]) if len(a) > 2 else 2.0)
    else: contact(os.path.abspath(a[1]), os.path.abspath(a[2]), os.path.abspath(a[3]) if len(a) > 3 else None)
