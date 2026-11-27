#!/usr/bin/env python3
# apply_armor_repaint.py - the class repaint rebuilt FROM THE MASKS (format v2), exactly as the game does it at runtime
# (Features/Items/ArmorRepaint.cs is a line-by-line port of apply_body / apply_extra below). It proves the masks carry every
# decision of make_armor_repaint.py: the result must equal the approved previews (out/armor/repaint/preview, extras_preview)
# up to 8-bit rounding.
#
#   python3 unity/blender/apply_armor_repaint.py [out_dir]       (system python 3 + numpy + Pillow; reads _ref/tex)
#
# Writes <out_dir>/preview/<Class>_T<t>_<part>.png and <out_dir>/extras_preview/<Class>_<tex>.png (+ _emit.png), then
# prints the max / mean difference against the approved previews. Default out_dir: out/armor/repaint/from_masks.
# Derived from vanilla pixels: never ship the output.

import json
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
TEX = os.path.join(HERE, "_ref", "tex")
REP = os.path.join(HERE, "out", "armor", "repaint")


def blur_n(a, n):
    out = a.copy()
    for _ in range(n):
        out = (out + np.roll(out, 1, 0) + np.roll(out, -1, 0) + np.roll(out, 1, 1) + np.roll(out, -1, 1)) / 5
    return out


def load_src(name, size):
    """The vanilla texture at the mask's size. The runtime reads it back at its native size and, where that differs,
    resamples it the way PIL's BILINEAR resize does (premultiplied RGBA)."""
    im = Image.open(os.path.join(TEX, name + ".png")).convert("RGBA")
    if im.size != (size, size):
        im = im.resize((size, size), Image.BILINEAR)
    return np.asarray(im).astype(np.float32) / 255.0


def decode(mask):
    m = mask.astype(np.int32)
    return m[..., 0] // 32, m[..., 1] // 64, m[..., 2] > 127, m[..., 3]


def recolour(rgb, label, base, k, cls, tier):
    L = rgb @ np.array([0.299, 0.587, 0.114], np.float32)
    low = blur_n(L, k["blur_low"])
    fine = L - blur_n(L, k["blur_fine"])
    ref = float(np.median(low[base])) if base.any() else k["ref_default"]
    ref = max(ref, k["ref_floor"])
    gc = k["grain_clamp"] / k["fine"]
    grain = np.clip(fine / ref, -gc, gc)
    shade = np.clip(1.0 + k["soft"] * (low / ref - 1.0) + k["fine"] * grain, *k["shade_clamp"])[..., None]
    cc = k["class_colours"][cls]
    out = rgb.copy()
    out = np.where((label == 1)[..., None], np.array(cc["cloth"]) * shade, out)
    out = np.where((label == 2)[..., None], np.array(cc["leather"]) * shade, out)
    out = np.where((label == 3)[..., None], np.array(k["fur_tone"][cls]) * shade, out)
    glow = k["accent_glow"].get(f"{cls}_T{tier}")
    if glow is not None:
        out = np.where((label == 4)[..., None], np.array(glow) * np.clip(shade, *k["accent_shade"]), out)
    Lf = blur_n(L, k["blur_steel"]) + k["steel_grain"] * fine
    out = np.where((label == 5)[..., None], Lf[..., None] * np.array(k["steel"]), out)
    return np.clip(out, 0, 1)


def apply_body(cls, tier, part, src_name, k):
    mask = np.asarray(Image.open(os.path.join(REP, "masks", f"{cls}_T{tier}_{part}_mask.png")).convert("RGBA"))
    size = mask.shape[0]
    src = load_src(src_name, size) if src_name else np.zeros((size, size, 4), np.float32)
    label, overlay, base, sleeve = decode(mask)
    out = recolour(src[..., :3], label, base, k, cls, tier)
    cc = k["class_colours"][cls]
    sc = cc[k["sleeve_colour"].get(cls, "cloth")]
    sl = sleeve > 0
    out = np.where(sl[..., None], np.array(sc) * (sleeve / 200.0)[..., None], out)
    out = np.where((overlay == 1)[..., None], np.array(cc["trim"]), out)
    out = np.where((overlay == 2)[..., None], np.array(cc["trim"]) * k["edge_factor"], out)
    if "accent" in cc:
        out = np.where((overlay == 3)[..., None], np.array(cc["accent"]), out)
    alpha = np.where(sl, 1.0, src[..., 3])
    return np.dstack([np.clip(out, 0, 1), alpha])


def apply_extra(cls, tier, tex_name, k):
    mask = np.asarray(Image.open(os.path.join(REP, "masks", f"extra_{cls}_{tex_name}_mask.png")).convert("RGBA"))
    src = load_src(tex_name, mask.shape[0])
    label, _, base, _ = decode(mask)
    out = recolour(src[..., :3], label, base, k, cls, tier)
    glow = k["accent_glow"].get(f"{cls}_T{tier}")
    emit = (label == 4)[..., None] * np.array(glow) if glow is not None and (label == 4).any() else None
    return np.dstack([out, src[..., 3]]), emit


def save(path, arr):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    Image.fromarray((np.clip(arr, 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA").save(path)


def compare(a_path, b_path):
    a = np.asarray(Image.open(a_path).convert("RGBA")).astype(int)
    b = np.asarray(Image.open(b_path).convert("RGBA")).astype(int)
    d = np.abs(a - b)
    return int(d.max()), float(d.mean()), int((d.max(-1) > 2).sum())


def main():
    out_dir = sys.argv[1] if len(sys.argv) > 1 else os.path.join(REP, "from_masks")
    rep = json.load(open(os.path.join(REP, "repaint.json")))
    k = rep["runtime"]
    rows = []
    for key, info in rep.items():
        if not isinstance(info, dict) or "base_texture" not in info:
            continue
        cls, t, part = key.split("_")
        tier = int(t[1:])
        img = apply_body(cls, tier, part, info["base_texture"] if info["base_texture"] != "player_armor_none" else None, k)
        p = os.path.join(out_dir, "preview", f"{key}.png")
        save(p, img)
        rows.append((key,) + compare(p, os.path.join(REP, "preview", f"{key}.png")))
    done = set()
    for key, info in rep["extras"].items():
        cls, item, _ = key.split("|")
        tex = info["texture"]
        if (cls, tex) in done:
            continue
        done.add((cls, tex))
        tier = next(int(k2.split("_")[1][1:]) for k2, v in rep.items()
                    if isinstance(v, dict) and v.get("item") in (item,) and k2.startswith(cls))
        img, emit = apply_extra(cls, tier, tex, k)
        p = os.path.join(out_dir, "extras_preview", f"{cls}_{tex}.png")
        save(p, img)
        rows.append((f"extra {cls} {tex}",) + compare(p, os.path.join(REP, "extras_preview", f"{cls}_{tex}.png")))
        if emit is not None:
            ep = os.path.join(out_dir, "extras_preview", f"{cls}_{tex}_emit.png")
            save(ep, np.dstack([emit, np.ones(emit.shape[:2])]))
            rows.append((f"emit {cls} {tex}",) + compare(ep, os.path.join(REP, "extras_preview", f"{cls}_{tex}_emit.png")))
    worst = 0
    for r in rows:
        print(f"[from_masks] {r[0]:45s} max {r[1]:3d}  mean {r[2]:.4f}  texels off by > 2: {r[3]}")
        worst = max(worst, r[1])
    print(f"[from_masks] {len(rows)} images, worst max difference {worst} / 255 (8-bit rounding of the sleeve grain allows 1)")


if __name__ == "__main__":
    main()
