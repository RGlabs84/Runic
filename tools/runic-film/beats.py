#!/usr/bin/env python3
"""Measures the music's beat grid and writes beats.json (the edit cuts on it).

Spectral-flux onsets (2048/256 STFT, log magnitude), a comb search over 120-160 BPM for the tempo, then for each section the
grid phase that puts the most onset energy on the beats. Sections: A = the opening (track 0-30 s), B = the battle and the
title hit (track 186-246 s). Also lists the strongest onsets in B (the phrase hits).

For "For the King" (Alexandr Zhelanov): 140.0 BPM (one beat 0.42857 s). MUSIC-PLAN.md's first estimate (143.6 BPM) does not
fit: its own heavy hits (197.64 ... 238.79) fall every 12 beats at 140 BPM, and the hard stop 243.06 s is the 123rd beat
after 190.35 s.
Usage: python3 beats.py [music.ogg]   (default ../../media/hype/music/for-the-king.ogg)
"""
import json, os, subprocess, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
MUSIC = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "..", "..", "media", "hype", "music", "for-the-king.ogg")
SR, N, HOP = 22050, 2048, 256

def decode(path):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", path, "-ac", "1", "-ar", str(SR), "-f", "f32le", "-"],
                         check=True, capture_output=True).stdout
    return np.frombuffer(raw, dtype=np.float32)

def flux(x, t0, t1):
    s = x[int(t0 * SR):int(t1 * SR)]
    frames = (len(s) - N) // HOP
    idx = np.arange(N)[None, :] + HOP * np.arange(frames)[:, None]
    mag = np.log1p(100 * np.abs(np.fft.rfft(s[idx] * np.hanning(N), axis=1)))
    o = np.concatenate([[0], np.maximum(np.diff(mag, axis=0), 0).sum(axis=1)])
    o = np.maximum(o - np.convolve(o, np.ones(43) / 43, mode="same"), 0)   # local mean removed
    t = t0 + (np.arange(len(o)) * HOP + N / 2) / SR
    return t, o

def strength(t, o, times):
    fps = SR / HOP
    i = np.clip(np.round((times - t[0]) * fps).astype(int), 0, len(o) - 1)
    # the best of the frame and its neighbours: onset peaks are a frame wide
    return np.maximum(np.maximum(o[i], o[np.clip(i - 1, 0, len(o) - 1)]), o[np.clip(i + 1, 0, len(o) - 1)]).mean()

def tempo(t, o):
    best = (0, 0)
    for bpm in np.arange(120, 160, 0.05):
        P = 60 / bpm
        sc = max(strength(t, o, np.arange(t[0] + ph, t[-1], P)) for ph in np.linspace(0, P, 24, endpoint=False))
        best = max(best, (sc, bpm))
    return best[1]

def phase(t, o, P, t0, t1):
    phs = np.linspace(0, P, 400, endpoint=False)
    sc = [strength(t, o, np.arange(t0 + ph, t1, P)) for ph in phs]
    return t0 + phs[int(np.argmax(sc))]

def main():
    x = decode(MUSIC)
    tB, oB = flux(x, 186, 246)
    bpm = round(tempo(tB, oB), 2)
    P = 60 / bpm
    tA, oA = flux(x, 0, 30)
    a0 = phase(tA, oA, P, 0, 30)
    b0 = phase(tB, oB, P, 186, 246)
    # The phrase hits: the strongest onset peaks in B. The B grid is re-anchored on them (they sit ~35 ms before the
    # average beat phase), because the cuts that matter land on the hits.
    pk = sorted(((oB[i], tB[i]) for i in range(1, len(oB) - 1) if oB[i] > oB[i - 1] and oB[i] >= oB[i + 1]), reverse=True)[:24]
    hits = sorted(round(float(tt), 3) for _, tt in pk)
    on_grid = [h for h in hits if abs(((h - b0) / P) - round((h - b0) / P)) < 0.25]
    off = float(np.median([((h - b0) / P - round((h - b0) / P)) * P for h in on_grid])) if on_grid else 0.0
    b0 += off
    # anchor B's index 0 near 190.35 s (MUSIC-PLAN's grid origin) so the beat numbers in edit_plan.py read the same
    b0 = b0 + round((190.35 - b0) / P) * P
    out = {"music": os.path.relpath(MUSIC, HERE), "bpm": bpm, "beat": P,
           "A": {"phase": round(a0 - (a0 // P) * P, 4)}, "B": {"phase": round(b0, 4)},
           "hits": hits, "hit_beats": [round((h - b0) / P, 2) for h in hits],
           "title_hit": {"track": 243.06, "beat_B": round((243.06 - b0) / P, 2)}}
    with open(os.path.join(HERE, "beats.json"), "w") as f:
        json.dump(out, f, indent=1)
    print(json.dumps({k: out[k] for k in ("bpm", "beat", "A", "B", "title_hit")}))
    print("strongest B onsets (track s, B beat):", ", ".join(f"{h} ({b})" for h, b in zip(out["hits"], out["hit_beats"])))

if __name__ == "__main__":
    main()
