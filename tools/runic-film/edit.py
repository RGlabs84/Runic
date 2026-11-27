#!/usr/bin/env python3
"""The cut: edit_plan.py on beats.json's grid, the takes from a film run, cards, captions and the music levelled for the web.

  python3 edit.py <take dir> [out.mp4] [--dummy]
      <take dir>   a film run (its clips/<id>.mp4 + clips/<id>.events.json), or a dummy take (dummy_take.py)
      out.mp4      default ../../media/hype/Runic-hype-draft1.mp4 (a dummy cut defaults to <take dir>/dummy-cut.mp4)
Run it through the RAM gate:  ~/valheim-testbed/heavy.sh 4G runic-edit python3 tools/runic-film/edit.py <take dir>

Steps (work files in <take dir>/edit/):
  1. every segment rendered to exactly its frame count (1920x1080, 60 fps): a clip window placed by its sync, a card, black;
     fades through black, the title's flash and push
  2. the segments joined (concat, stream copy: they share every encoder parameter)
  3. the music: the opening (track 0-24 s) crossfaded into the battle section, offset so the two beat grids continue
     each other; faded out at the end; two-pass loudnorm to -14 LUFS integrated, -1.5 dBTP
  4. the captions overlaid with alpha fades, the music muxed, the final encode (x264 crf 17, AAC 256k)
  5. timing.tsv: every segment's video and track times, the clip window used and how it was placed; checks that the title's
     first frame is the track's 243.06 s within one frame, and that every clip window lies inside its clip
FACTS traps honoured: filter expressions in single quotes with plain commas; no % in drawtext; every caption picture rebuilt.
"""
import json, os, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
MOD = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
import edit_plan as P  # noqa: E402

FPS, W, H = 60, 1920, 1080
X264 = ["-c:v", "libx264", "-preset", "medium", "-crf", "12", "-pix_fmt", "yuv420p", "-r", str(FPS),
        "-video_track_timescale", "15360", "-x264-params", "keyint=60:min-keyint=60:scenecut=0"]

def run(cmd, **kw):
    r = subprocess.run(cmd, capture_output=True, text=True, **kw)
    if r.returncode != 0:
        sys.stderr.write("FAILED: " + " ".join(cmd) + "\n" + r.stderr[-3000:] + "\n")
        raise SystemExit(1)
    return r

def probe_dur(path):
    r = run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "default=nw=1:nk=1", path])
    return float(r.stdout.strip())

class Grid:
    def __init__(self):
        b = json.load(open(os.path.join(HERE, "beats.json")))
        self.beat = b["beat"]
        self.a0 = b["A"]["phase"]
        self.b0 = b["B"]["phase"]
        # B beat 0 plays at video beat B_SHIFT: track = video + offset during the battle.
        self.offset = self.b0 - (self.a0 + P.B_SHIFT * self.beat)
        self.title_v = P.TITLE_TRACK - self.offset

    def v(self, b):
        if b == "TITLE":
            return self.title_v
        return 0.0 if b == 0 else self.a0 + b * self.beat

    def frame(self, b):
        return int(round(self.v(b) * FPS))

    def track(self, v):
        """The music's track time heard at video time v (the B section after the crossfade)."""
        return v if v < P.XFADE[0] else v + self.offset

def place(seg, g, take, dur_s, dummy):
    """The clip window [in, in + dur] for a shot segment, from its sync list."""
    ev_path = os.path.join(take, "clips", seg["id"] + ".events.json")
    events = json.load(open(ev_path))["events"] if os.path.exists(ev_path) else []
    # On the frame grid: the event's clip frame plays on the output frame nearest the beat, counted from the segment's
    # first (rounded) frame, so rounding never adds up (one frame = 16.7 ms).
    f0 = g.frame(seg["b0"])
    for s in seg.get("sync", []):
        fat = g.frame(s["at"])
        if "event" in s:
            hit = [e for e in events if e["name"] == s["event"]]
            if not hit:
                continue
            fe = int(hit[0]["frame"])
            how = f'event {s["event"]} (clip frame {fe}) at beat {s["at"]}'
        else:
            fe = int(round(s["clip"] * FPS))
            how = f'clip {s["clip"]:.2f} s at beat {s["at"]}'
        return (fe - (fat - f0)) / FPS, how
    return None, "no sync matched"

def render_segment(i, seg, g, take, work, dummy, report):
    f0, f1 = g.frame(seg["b0"]), g.frame(seg["b1"])
    n = f1 - f0
    dur = n / FPS
    out = os.path.join(work, f"seg{i:02d}.mp4")
    vf = []
    if seg["src"] == "shot":
        clip = os.path.join(take, "clips", seg["id"] + ".mp4")
        if not os.path.exists(clip):
            report.append((i, seg, f0, f1, "MISSING clip " + clip, None))
            inputs = ["-f", "lavfi", "-i", f"color=c=0x200000:s={W}x{H}:r={FPS}"]
            vf.append(f"drawtext=fontfile=/usr/share/fonts/TTF/DejaVuSans-Bold.ttf:text='MISSING {seg['id']}':fontcolor=white:fontsize=64:x=(w-tw)/2:y=(h-th)/2")
        else:
            cdur = probe_dur(clip)
            t_in, how = place(seg, g, take, dur, dummy)
            if t_in is None:
                t_in, how = max(0.0, (cdur - dur) / 2), "centred (no sync matched)"
            ok = t_in >= -1e-3 and t_in + dur <= cdur + 1e-3
            if not ok:
                how += f"; CLAMPED (wanted {t_in:.3f}-{t_in + dur:.3f} of {cdur:.3f} s)"
                t_in = min(max(0.0, t_in), max(0.0, cdur - dur))
            report.append((i, seg, f0, f1, how, (t_in, t_in + dur, cdur, ok)))
            # a quarter frame early: the seek then lands on the clip frame t_in * 60 exactly (its pts is t_in)
            inputs = ["-ss", f"{max(0.0, t_in - 0.25 / FPS):.5f}", "-i", clip]
            vf.append(f"scale={W}:{H}:flags=lanczos,setsar=1")
            # A gentle shadow lift for the night forest (take 1: 26 of 29 clips under luma 60); highlights, so the glows, stay put.
            # A segment may set "lift" (gamma) itself; 1.0 turns it off.
            g_lift = seg.get("lift", 1.12)
            if g_lift != 1.0:
                vf.append(f"eq=gamma={g_lift:.3f}:saturation=1.04")
    elif seg["src"] == "card":
        path = os.path.join(MOD, seg["file"])
        inputs = ["-loop", "1", "-framerate", str(FPS), "-i", path]
        # contain in 1920x1080, black bars if the aspect differs (the hallmark masters are 1376x768); never altered
        vf.append(f"scale={W}:{H}:force_original_aspect_ratio=decrease:flags=lanczos,pad={W}:{H}:(ow-iw)/2:(oh-ih)/2:black,setsar=1")
        if seg.get("push"):
            z = seg["push"]
            vf.append(f"scale={W*2}:{H*2}:flags=lanczos,zoompan=z='1+{z - 1:.4f}*on/{max(1, n - 1)}':x='iw/2-(iw/zoom/2)':y='ih/2-(ih/zoom/2)':d=1:s={W}x{H}:fps={FPS}")
        report.append((i, seg, f0, f1, "card " + seg["file"], None))
    else:
        inputs = ["-f", "lavfi", "-i", f"color=c=black:s={W}x{H}:r={FPS}"]
        report.append((i, seg, f0, f1, "black", None))
    vf.append(f"fps={FPS}")
    if seg.get("flash"):
        vf.append(f"eq=brightness='0.55*max(0,1-t/{seg['flash']})':eval=frame")
    if seg.get("fadein"):
        vf.append(f"fade=t=in:st=0:d={seg['fadein']}")
    if seg.get("fadeout"):
        vf.append(f"fade=t=out:st={dur - seg['fadeout']:.4f}:d={seg['fadeout']}")
    vf.append("format=yuv420p")
    run(["ffmpeg", "-v", "error", "-y", *inputs, "-frames:v", str(n), "-vf", ",".join(vf), "-an", *X264, out])
    return out, n

def build_music(g, total_s, work):
    """Opening (track 0 -> XFADE end) + battle section from the crossfade on, levelled to -14 LUFS (two passes)."""
    music = os.path.join(MOD, "media", "hype", "music", "for-the-king.ogg")
    xs, xd = P.XFADE
    b_start = xs + g.offset                      # the track time B starts at (video XFADE start)
    b_len = total_s - xs
    graph = (f"[0:a]atrim=0:{xs + xd:.4f},asetpts=PTS-STARTPTS,afade=t=out:st={xs:.4f}:d={xd:.4f}[a];"
             f"[1:a]atrim={b_start:.4f}:{b_start + b_len:.4f},asetpts=PTS-STARTPTS,afade=t=in:st=0:d={xd:.4f},"
             f"afade=t=out:st={b_len - P.END_FADE:.4f}:d={P.END_FADE},adelay={int(round(xs * 1000))}:all=1[b];"
             f"[a][b]amix=inputs=2:normalize=0:duration=longest,atrim=0:{total_s:.4f}[m]")
    raw = os.path.join(work, "music-raw.wav")
    run(["ffmpeg", "-v", "error", "-y", "-i", music, "-i", music, "-filter_complex", graph, "-map", "[m]", "-ar", "48000", raw])
    r = run(["ffmpeg", "-v", "info", "-hide_banner", "-i", raw, "-af", "loudnorm=I=-14:TP=-1.5:LRA=11:print_format=json", "-f", "null", "-"])
    js = r.stderr[r.stderr.rfind("{"):r.stderr.rfind("}") + 1]
    m = json.loads(js)
    out = os.path.join(work, "music.wav")
    ln = (f"loudnorm=I=-14:TP=-1.5:LRA=11:measured_I={m['input_i']}:measured_TP={m['input_tp']}:measured_LRA={m['input_lra']}:"
          f"measured_thresh={m['input_thresh']}:offset={m['target_offset']}:linear=true:print_format=summary")
    run(["ffmpeg", "-v", "error", "-y", "-i", raw, "-af", ln, "-ar", "48000", out])
    return out, b_start, m

def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    dummy = "--dummy" in sys.argv
    if not args:
        print(__doc__)
        raise SystemExit(2)
    take = os.path.abspath(args[0])
    out = os.path.abspath(args[1]) if len(args) > 1 else (
        os.path.join(take, "dummy-cut.mp4") if dummy else os.path.join(MOD, "media", "hype", "Runic-hype-draft1.mp4"))
    work = os.path.join(take, "edit")
    os.makedirs(work, exist_ok=True)
    g = Grid()
    run([sys.executable, os.path.join(HERE, "captions.py")])

    segs = P.SEGMENTS
    for a, b in zip(segs, segs[1:]):
        assert a["b1"] == b["b0"], f"gap or overlap between {a.get('id', a.get('file'))} and {b.get('id', b.get('file'))}"
    report, parts, frames = [], [], 0
    for i, seg in enumerate(segs):
        path, n = render_segment(i, seg, g, take, work, dummy, report)
        parts.append(path)
        frames += n
        print(f"  segment {i:2d} {seg.get('id', os.path.basename(seg.get('file', 'black'))):<34} {n:4d} frames", flush=True)
    total_s = frames / FPS
    lst = os.path.join(work, "concat.txt")
    with open(lst, "w") as f:
        f.writelines(f"file '{p}'\n" for p in parts)
    joined = os.path.join(work, "joined.mp4")
    run(["ffmpeg", "-v", "error", "-y", "-f", "concat", "-safe", "0", "-i", lst, "-c", "copy", joined])

    music, b_start, loud = build_music(g, total_s, work)

    cap_dir = os.path.join(MOD, "media", "hype", "cards", "captions")
    inputs, chain, last = ["-i", joined, "-i", music], [], "0:v"
    for k, (lines, style, b0, b1) in enumerate(P.CAPTIONS):
        a, b = g.v(b0), g.v(b1)
        inputs += ["-loop", "1", "-framerate", str(FPS), "-t", f"{b:.4f}", "-i", os.path.join(cap_dir, f"cap-{k:02d}.png")]
        idx = 2 + k
        chain.append(f"[{idx}:v]format=rgba,fade=t=in:st={a:.4f}:d=0.3:alpha=1,fade=t=out:st={b - 0.3:.4f}:d=0.3:alpha=1[c{k}]")
        chain.append(f"[{last}][c{k}]overlay=0:0:eof_action=pass:enable='between(t,{a:.4f},{b:.4f})'[v{k}]")
        last = f"v{k}"
    chain.append(f"[{last}]format=yuv420p[vout]")
    os.makedirs(os.path.dirname(out), exist_ok=True)
    run(["ffmpeg", "-v", "error", "-y", *inputs, "-filter_complex", ";".join(chain), "-map", "[vout]", "-map", "1:a",
         "-c:v", "libx264", "-preset", "slow", "-crf", "17", "-pix_fmt", "yuv420p", "-r", str(FPS),
         "-c:a", "aac", "-b:a", "256k", "-movflags", "+faststart", "-t", f"{total_s:.4f}", out])

    # ---- timing report and checks
    lines = ["seg\tsource\tbeat0\tbeat1\tframe0\tframe1\tvideo0\tvideo1\ttrack0\tclip_in\tclip_out\tclip_len\tplaced"]
    bad = []
    for i, seg, f0, f1, how, win in report:
        v0 = f0 / FPS
        src = seg.get("id", os.path.basename(seg.get("file", "black")))
        cin = cout = clen = ""
        if win:
            cin, cout, clen = f"{win[0]:.3f}", f"{win[1]:.3f}", f"{win[2]:.3f}"
            if not win[3]:
                bad.append(f"{src}: clip window outside the clip ({how})")
        if "MISSING" in how:
            bad.append(f"{src}: {how}")
        lines.append(f"{i}\t{src}\t{seg['b0']}\t{seg['b1']}\t{f0}\t{f1}\t{v0:.3f}\t{f1 / FPS:.3f}\t{g.track(v0):.3f}\t{cin}\t{cout}\t{clen}\t{how}")
    title = next(r for r in report if r[1]["b0"] == "TITLE")
    title_v = title[2] / FPS
    title_track = title_v + g.offset
    d = title_track - P.TITLE_TRACK
    check = f"title: first frame {title[2]} = video {title_v:.4f} s = track {title_track:.4f} s (target {P.TITLE_TRACK}, off by {d * 1000:+.1f} ms)"
    if abs(d) > 1.0 / FPS:
        bad.append(check + " - MORE THAN ONE FRAME")
    with open(os.path.join(work, "timing.tsv"), "w") as f:
        f.write("\n".join(lines) + "\n")
    print(f"\n{out}\n  {frames} frames = {total_s:.3f} s; B offset {g.offset:.4f} s (video -> track); music B from track {b_start:.3f} s")
    print(f"  music before levelling: {loud['input_i']} LUFS, {loud['input_tp']} dBTP -> target -14 LUFS / -1.5 dBTP")
    print("  " + check)
    print(f"  timing table: {os.path.join(work, 'timing.tsv')}")
    for b in bad:
        print("  PROBLEM: " + b)
    print("  VERDICT: " + ("PASS" if not bad else f"{len(bad)} PROBLEM(S)"))
    raise SystemExit(0 if not bad else 1)

if __name__ == "__main__":
    main()
