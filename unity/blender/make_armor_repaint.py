#!/usr/bin/env python3
# make_armor_repaint.py - the class repaint of the vanilla chest/legs BODY textures (_ChestTex/_LegsTex), step 3.
#
#   python3 unity/blender/make_armor_repaint.py            (system python 3 + numpy + Pillow)
#
# What the game shows of a chest/legs armour is mostly a texture on the player's body (VisEquipment copies the item's
# m_armorMaterial _ChestTex/_LegsTex; Custom/Player blends skin -> chest -> legs by alpha in the body UV0: see
# armor_base_tex.py). Features/Items/ArmorLook.cs already reads that texture back through a RenderTexture and
# multiplies a class tint. This script designs the richer per-class repaint as MASKS + a RECIPE the runtime applies to
# the texture it already reads back, so no vanilla pixels are shipped:
#
#   mask (our data, body-UV space, the base texture's size): R = recolour weight (cloth/leather, 0 on metal and skin),
#   G = leather (darker class shade), B = rune-trim band along real hems (garment ends while the body continues),
#   A = added coverage (sleeves painted over arms the base leaves bare; chest masks only).
#   recipe (armor_materials.json "body_repaint"): per class cloth/leather/trim colours, the luminance-keeping recolour,
#   the trim pattern, the sleeve fabric (our cloth_d) and its tiling.
#
# Outputs: out/armor/repaint/masks/<Class>_T<t>_<chest|legs>_mask.png (ship), out/armor/repaint/preview/... (the
# repainted textures for the Blender previews ONLY: derived from vanilla pixels, never ship), repaint.json.

import json
import os

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
TEX = os.path.join(HERE, "_ref", "tex")
OUT = os.path.join(HERE, "out", "armor", "repaint")
SIZE = 256

# THE CLASS PALETTE lives in armor_materials.json "class_palette" (one hand-edited block per class: cloth, leather, trim,
# accent, fur, hue, glyph, tint). This script, make_armor_materials.py and the game (via repaint.json "runtime" and
# armor_materials.json) all read it, so a class colour change is: edit that block, run this script and
# make_armor_materials.py, rebuild the DLL. The masks do not depend on it (labels are colour-free). Defaults = the approved
# 2026-11-17 values, used only when the block is missing.
DEFAULT_PALETTE = {
    "Mage": dict(cloth=(0.21, 0.20, 0.38), leather=(0.16, 0.13, 0.22), trim=(0.58, 0.52, 0.86), hue=0.70, fur=(0.62, 0.60, 0.74)),
    "SpellSword": dict(cloth=(0.13, 0.25, 0.22), leather=(0.12, 0.17, 0.15), trim=(0.42, 0.74, 0.62), hue=0.46,
                       fur=(0.55, 0.66, 0.62)),
    "Paladin": dict(cloth=(0.80, 0.74, 0.60), leather=(0.42, 0.25, 0.12), trim=(0.90, 0.68, 0.25), hue=0.11,
                    accent=(0.50, 0.09, 0.11), fur=(0.86, 0.82, 0.72)),   # heraldic: ivory tabard, gold trim, crimson band
}


def load_palette():
    try:
        pal = json.load(open(os.path.join(HERE, "armor_materials.json"))).get("class_palette")
    except (OSError, ValueError):
        pal = None
    out = {}
    for cls, d in DEFAULT_PALETTE.items():
        e = dict(d)
        if pal and cls in pal:
            e.update({k: (tuple(v) if isinstance(v, list) else v) for k, v in pal[cls].items()
                      if k in ("cloth", "leather", "trim", "accent", "hue", "fur")})
        out[cls] = e
    return out


PALETTE = load_palette()
CLASS_COLOURS = {c: {k: v for k, v in e.items() if k != "fur"} for c, e in PALETTE.items()}   # cloth, leather, trim(, accent), hue
# fix round (2026-11-17, review: "camouflage, not a class"): the vanilla large-scale light/dark is mostly dropped
# (only a soft trace survives), fine grain is kept, so the repaint reads painterly instead of blotchy.
FINE = 0.40            # fine grain kept from the vanilla texture (high-pass, ~2 px)
SOFT = 0.30            # share of the vanilla large-scale light/dark kept as a soft gradient
FUR_TONE = {c: e["fur"] for c, e in PALETTE.items()}
ACCENT_GLOW = {("SpellSword", 4): (0.30, 0.95, 0.75)}     # vanilla orange rune lines -> class glow
FORCE_CLOTH = {("Mage", 3): {2, 3}}                         # body regions painted as cloth whatever the metal map says
FORCE_CLOTH_EXTRA = {("Mage", 3)}                           # extras: every non-metal texel painted as cloth (the checker)
MAJORITY = 4           # class labels smoothed by a (2*4+1)^2 majority vote: no leather/cloth flicker on fine patterns
FORCE_FUR_WHITE = {("SpellSword", 2)}
TABARD = {("Paladin", t) for t in (1, 2, 3, 4)}   # Paladin torso (non-metal) is the ivory tabard at every tier
SLEEVE_COLOUR = {"Paladin": "accent"}              # Paladin sleeves in the crimson accent (ivory reads as skin)
GRAIN_CLAMP = 0.12                                  # fine grain amplitude cap: subtle grain yes, vanilla patterns no   # the Wolf set's white fur is flagged metal by its own map: paint it as fur
STEEL = (0.97, 0.98, 1.00)
BLEND = 0.70          # how much of the class colour replaces the vanilla cloth (the rest keeps its painted detail)
SHADE = (0.5, 1.25)   # luminance-ratio clamp: keeps the vanilla shading without blowing out bright fabric
# Sleeves where the base leaves arms bare (measured: out/armor/base_bare_skin.json). Mage sleeves run to the wrist.
SLEEVES = {"upper": {"Paladin": {1, 2, 4}, "Mage": {1, 4}, "SpellSword": {1}}, "fore": {"Mage": {1, 4}}}


def load_json(name):
    with open(os.path.join(TEX, name)) as f:
        return json.load(f)


def img(name, size=SIZE):
    im = Image.open(os.path.join(TEX, name + ".png")).convert("RGBA")
    if im.size != (size, size):
        im = im.resize((size, size), Image.BILINEAR)
    return np.asarray(im).astype(np.float32) / 255.0   # top-down rows (PIL)


def body_regions():
    """Rasterise the body mesh's triangles in UV space; label each texel by where its triangle sits on the body."""
    p = json.load(open(os.path.join(HERE, "_ref", "Player.json")))
    body = next(m for m in p["meshes"] if m["name"] == "body")
    M = np.array(body["m"])
    V = np.array(body["verts"])
    W = (M @ np.c_[V, np.ones(len(V))].T).T[:, :3]          # Visual space, Unity axes (y up)
    uv = np.array(load_json("body_uv.json")["uv0"])
    lab = np.zeros((SIZE, SIZE), dtype=np.int8)               # 0 none, 1 torso, 2 upper arm, 3 forearm, 4 hand, 5 legs, 6 head, 7 feet
    for sub in body["subs"]:
        for t in sub:
            c = W[list(t)].mean(0)
            ax, y = abs(c[0]), c[1]
            if y > 1.70:
                r = 6
            elif y < 0.12:
                r = 7
            elif ax > 0.55:
                r = 4
            elif ax > 0.395:
                r = 3
            elif ax > 0.17 and y > 1.25:
                r = 2
            elif y < 0.95:
                r = 5
            else:
                r = 1
            P = uv[list(t)] * SIZE
            P[:, 1] = SIZE - P[:, 1]                          # to image rows (top-down)
            x0, y0 = np.floor(P.min(0)).astype(int)
            x1, y1 = np.ceil(P.max(0)).astype(int)
            xs, ys = np.meshgrid(np.arange(max(x0, 0), min(x1 + 1, SIZE)), np.arange(max(y0, 0), min(y1 + 1, SIZE)))
            if xs.size == 0:
                continue
            px, py = xs + 0.5, ys + 0.5
            (ax_, ay_), (bx_, by_), (cx_, cy_) = P
            den = (by_ - cy_) * (ax_ - cx_) + (cx_ - bx_) * (ay_ - cy_)
            if abs(den) < 1e-9:
                continue
            w1 = ((by_ - cy_) * (px - cx_) + (cx_ - bx_) * (py - cy_)) / den
            w2 = ((cy_ - ay_) * (px - cx_) + (ax_ - cx_) * (py - cy_)) / den
            inside = (w1 >= -0.02) & (w2 >= -0.02) & (1 - w1 - w2 >= -0.02)
            lab[ys[inside], xs[inside]] = r
    return lab


def dilate(m, r):
    out = m.copy()
    for _ in range(r):
        out = out | np.roll(out, 1, 0) | np.roll(out, -1, 0) | np.roll(out, 1, 1) | np.roll(out, -1, 1)
    return out


def blur_n(a, n):
    out = a.copy()
    for _ in range(n):
        out = (out + np.roll(out, 1, 0) + np.roll(out, -1, 0) + np.roll(out, 1, 1) + np.roll(out, -1, 1)) / 5
    return out


def paint(rgb, garment, metal, cls, tier, force=None, islands=None, cloth_only=None):
    """The shared class repaint of a vanilla texture (body _ChestTex/_LegsTex or an extra mesh's _MainTex).
    islands: an int map of the mesh's UV islands (extras): each island takes ONE class (its majority), so a garment
    piece reads as one material. Returns (out rgb, flags dict of bool masks)."""
    h, s, v = hsv(rgb)
    if (cls, tier) in FORCE_FUR_WHITE:
        metal = metal & ~((s < 0.18) & (v > 0.62))
    L = rgb @ np.array([0.299, 0.587, 0.114], np.float32)
    low = blur_n(L, 14)
    fine = L - blur_n(L, 2)
    cc = CLASS_COLOURS[cls]
    accent = np.zeros(L.shape, bool)
    if (cls, tier) in ACCENT_GLOW:
        accent = garment & (h > 8) & (h < 50) & (s > 0.45) & (v > 0.42)
    m = metal & ~accent
    if force is not None and force is not True:
        m = m & ~force
    fur = garment & ~m & ~accent & (s < 0.18) & (v > 0.62)
    leather = garment & ~m & ~fur & ~accent & (h > 12) & (h < 48) & (s > 0.32)
    cloth = garment & ~m & ~fur & ~leather & ~accent
    if force is True:
        cloth, leather, fur = cloth | leather | fur, leather & False, fur & False
    else:
        # majority vote over the three paintable classes, so a fine vanilla pattern (Padded squares, Carapace chitin,
        # the Ashlands checker) becomes one consistent region instead of alternating colours
        paintable = cloth | leather | fur
        votes = [blur_n(x.astype(np.float32), MAJORITY * 2) for x in (cloth, leather, fur)]
        win = np.argmax(np.stack(votes, -1), -1)
        cloth, leather, fur = paintable & (win == 0), paintable & (win == 1), paintable & (win == 2)
        if islands is not None:
            for i in np.unique(islands[islands >= 0]):
                sel = (islands == i) & paintable
                if not sel.any():
                    continue
                k = int(np.argmax([(cloth & sel).sum(), (leather & sel).sum(), (fur & sel).sum()]))
                cloth = np.where(sel, k == 0, cloth)
                leather = np.where(sel, k == 1, leather)
                fur = np.where(sel, k == 2, fur)
    base = garment & ~m
    ref = float(np.median(low[base])) if base.any() else 0.4
    ref = max(ref, 0.05)
    if cloth_only is not None:
        cloth = cloth | ((leather | fur) & cloth_only)
        leather = leather & ~cloth_only
        fur = fur & ~cloth_only
    grain = np.clip(fine / ref, -GRAIN_CLAMP / FINE, GRAIN_CLAMP / FINE)
    shade = np.clip(1.0 + SOFT * (low / ref - 1.0) + FINE * grain, 0.55, 1.3)[..., None]
    out = rgb.copy()
    out = np.where(cloth[..., None], np.array(cc["cloth"]) * shade, out)
    out = np.where(leather[..., None], np.array(cc["leather"]) * shade, out)
    out = np.where(fur[..., None], np.array(FUR_TONE[cls]) * shade, out)
    if accent.any():
        out = np.where(accent[..., None], np.array(ACCENT_GLOW[(cls, tier)]) * np.clip(shade, 0.85, 1.15), out)
    # pastel metal (e.g. the Flametal hex mail's pink/blue cast): neutral, flattened steel; bronze and gold stay
    warm_metal = (h > 15) & (h < 60) & (s > 0.35)          # bronze / gold: keep
    pastel = garment & m & ~warm_metal                     # any tinted steel (Flametal mail's pink/blue): neutral steel
    Lf = blur_n(L, 6) + 0.10 * fine                    # fully flattened (no hex), a little grain
    out = np.where(pastel[..., None], Lf[..., None] * np.array(STEEL), out)
    return np.clip(out, 0, 1), {"cloth": cloth, "leather": leather, "fur": fur, "accent": accent, "pastel": pastel,
                                "base": base}


def hsv(rgb):
    mx, mn = rgb.max(-1), rgb.min(-1)
    v = mx
    s = np.where(mx > 1e-6, (mx - mn) / np.maximum(mx, 1e-6), 0)
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    d = np.maximum(mx - mn, 1e-6)
    h = np.where(mx == r, ((g - b) / d) % 6, np.where(mx == g, (b - r) / d + 2, (r - g) / d + 4)) * 60
    return h, s, v


def repaint(cls, tier, part, item, mats, items, regions, cloth_tile):
    """Returns (mask RGBA float, preview RGBA float) for one body texture, or (None, None)."""
    m = mats.get(items.get(item, {}).get("armorMaterial") or "", {}).get("tex", {})
    key = "_ChestTex" if part == "chest" else "_LegsTex"
    mkey = "_ChestMetal" if part == "chest" else "_LegsMetal"
    tname = m.get(key)
    if not tname or tname == "player_armor_none":
        base = np.zeros((SIZE, SIZE, 4), np.float32)
    else:
        base = img(tname)
    a = base[..., 3]
    rgb = base[..., :3]
    h, s, v = hsv(rgb)
    if m.get(mkey) and os.path.exists(os.path.join(TEX, m[mkey] + ".png")):
        metal = img(m[mkey])[..., 0] > 0.5
    else:
        metal = (s < 0.16) & (v > 0.42) & (v < 0.62)      # mid grey only: white is fur/cloth, not metal
    garment = a > 0.5
    force = None
    if (cls, tier) in FORCE_CLOTH:
        force = np.isin(regions, list(FORCE_CLOTH[(cls, tier)])) & garment
    cloth_only = (regions == 1) if (cls, tier) in TABARD and part == "chest" else None
    painted, fl = paint(rgb, garment, metal, cls, tier, force, cloth_only=cloth_only)
    leather = fl["leather"]
    recolour = fl["cloth"] | fl["leather"] | fl["fur"] | fl["accent"]
    # sleeves (chest only): paint the arm texels the base leaves bare
    add = np.zeros((SIZE, SIZE), bool)
    if part == "chest":
        if tier in SLEEVES["upper"].get(cls, set()):
            add |= (regions == 2) & ~garment
        if tier in SLEEVES["fore"].get(cls, set()):
            add |= (regions == 3) & ~garment
    cov = garment | add
    body_px = regions > 0
    # trim band: garment texels within 2 px of body texels the garment does not cover (a real hem, not a UV seam)
    hem = cov & dilate(body_px & ~cov, 2)
    cc = CLASS_COLOURS[cls]
    out = painted
    grain = None
    if add.any():
        # clean sleeves: one cloth colour with fine grain only, bled 2 px into the UV gutter so filtering never
        # pulls skin into the edge (the "smears")
        grain = 1.0 + 0.10 * (cloth_tile - blur_n(cloth_tile, 2)) / 0.1
        sc = cc["accent"] if SLEEVE_COLOUR.get(cls) == "accent" else cc["cloth"]
        sl = np.array(sc) * np.clip(grain, 0.85, 1.15)[..., None]
        add_g = add | (dilate(add, 2) & (regions == 0))
        out = np.where(add_g[..., None], sl, out)
        add = add_g
    # hem: a gold (trim) band with a darker stitched outer pixel; the Paladin adds a crimson band inside it
    outside = body_px & ~cov
    edge = hem & dilate(outside, 1)
    out = np.where(hem[..., None], np.array(cc["trim"]), out)
    out = np.where(edge[..., None], np.array(cc["trim"]) * 0.55, out)
    band2 = None
    if "accent" in cc:
        band2 = cov & dilate(outside, 4) & ~hem
        out = np.where(band2[..., None], np.array(cc["accent"]), out)
        hem = hem | band2
    alpha = np.where(add, 1.0, a)
    preview = np.dstack([np.clip(out, 0, 1), alpha])
    hem0 = hem & ~band2 if "accent" in cc else hem
    overlay = np.where(band2 if "accent" in cc else np.zeros_like(hem), 3, np.where(edge, 2, np.where(hem0, 1, 0)))
    sleeve_grain = np.where(add, np.clip(grain, 0.85, 1.15), 0.0) if add.any() else np.zeros(add.shape, np.float32)
    mask = label_mask(fl, overlay, sleeve_grain)
    return mask, preview, {"base_texture": tname, "metal_map": m.get(mkey), "garment_px": int(garment.sum()),
                           "recoloured_px": int(recolour.sum()), "metal_px": int((garment & metal).sum()),
                           "trim_px": int(hem.sum()), "sleeve_px": int(add.sum())}


def creature_hsv(rgb, hue, sat, val):
    """Custom/Creature's albedo HSV adjust (compiled FORWARDBASE frag, from the _Hue/_Saturation/_Value lines):
    h, s, v from rgb (h in 0..1); h += _Hue; s += _Saturation; v += _Value; rgb = v * lerp(1, hue2rgb(h), s)."""
    h, s, v = hsv(rgb)
    h = h / 360.0 + hue
    s = s + sat
    v = v + val
    k = np.stack([h + 1.0, h + 2.0 / 3.0, h + 1.0 / 3.0], -1)
    p = np.clip(np.abs((k % 1.0) * 6.0 - 3.0) - 1.0, 0, 1)
    return np.clip(v[..., None] * (1.0 + s[..., None] * (p - 1.0)), 0, 1)


def extras_params(cls, texname):
    """_Hue/_Saturation/_Value that turn a vanilla extra's dominant colour toward the class hue (metal/neutral pixels
    have little saturation and stay neutral)."""
    p = os.path.join(TEX, texname + ".png")
    a = np.asarray(Image.open(p).convert("RGBA")).astype(np.float32) / 255
    rgb = a[..., :3][a[..., 3] > 0.5] if (a[..., 3] > 0.5).any() else a[..., :3].reshape(-1, 3)
    h, s, v = hsv(rgb[None, ...])
    h, s, v = h[0] / 360.0, s[0], v[0]
    w = (np.clip(s - 0.18, 0, 1) > 0).astype(np.float32) * (v > 0.12)   # saturated AREA, not brightness: the
    # dominant fabric moves to the class hue, thin bright accents (rune lines) just follow it
    if w.sum() < 1e-3:
        return {"_Hue": 0.0, "_Saturation": 0.0, "_Value": 0.0, "dominant_hue": None}
    ang = np.angle((w * np.exp(2j * np.pi * h)).sum()) / (2 * np.pi) % 1.0
    mean_s = float((w * s).sum() / w.sum())
    target = CLASS_COLOURS[cls]["hue"]
    dh = (target - ang + 0.5) % 1.0 - 0.5
    ds = float(np.clip(0.42 - mean_s, -0.25, 0.10)) * 0.6
    return {"_Hue": round(float(dh), 4), "_Saturation": round(ds, 4), "_Value": -0.02,
            "dominant_hue": round(float(ang), 3), "mean_saturation": round(mean_s, 3)}


TIER_OF = {}   # extra texture name -> tier (set in main, for the per-tier accent rule)


ISLANDS = {}   # extra texture name -> int island map (set in main)


def uv_islands(meshes, shape):
    """Rasterise UV islands (connected triangles: shared vertex index) of the given meshes into an int map."""
    hgt, wid = shape
    out = np.full((hgt, wid), -1, dtype=np.int32)
    base = 0
    for uv, tris in meshes:
        n = len(uv)
        parent = list(range(n))

        def find(x):
            while parent[x] != x:
                parent[x] = parent[parent[x]]
                x = parent[x]
            return x
        for t in tris:
            a, b, c = find(t[0]), find(t[1]), find(t[2])
            parent[b] = a
            parent[find(c)] = a
        U = np.array(uv)
        for t in tris:
            P = U[list(t)] * [wid, hgt]
            P[:, 1] = hgt - P[:, 1]
            x0, y0 = np.floor(P.min(0)).astype(int)
            x1, y1 = np.ceil(P.max(0)).astype(int)
            xs, ys = np.meshgrid(np.arange(max(x0, 0), min(x1 + 1, wid)), np.arange(max(y0, 0), min(y1 + 1, hgt)))
            if xs.size == 0:
                continue
            px, py = xs + 0.5, ys + 0.5
            (ax_, ay_), (bx_, by_), (cx_, cy_) = P
            den = (by_ - cy_) * (ax_ - cx_) + (cx_ - bx_) * (ay_ - cy_)
            if abs(den) < 1e-12:
                continue
            w1 = ((by_ - cy_) * (px - cx_) + (cx_ - bx_) * (py - cy_)) / den
            w2 = ((cy_ - ay_) * (px - cx_) + (ax_ - cx_) * (py - cy_)) / den
            inside = (w1 >= -0.05) & (w2 >= -0.05) & (1 - w1 - w2 >= -0.05)
            out[ys[inside], xs[inside]] = base + find(t[0])
        base += n
    return out


def recolour_extra(cls, texname, metalname):
    """The same recolour as the body, for a vanilla extra mesh's own texture (Custom/Creature _MainTex): cloth and
    leather toward the class colours with their shading kept, metal (its _MetallicGlossMap R, or the low-saturation
    bright heuristic) untouched. Returns (mask RGBA: R recolour, G leather, B 0, A 1; preview RGBA)."""
    a = np.asarray(Image.open(os.path.join(TEX, texname + ".png")).convert("RGBA")).astype(np.float32) / 255
    rgb = a[..., :3]
    h, s_, v = hsv(rgb)
    mp = os.path.join(TEX, (metalname or "") + ".png")
    if metalname and os.path.exists(mp):
        mm = np.asarray(Image.open(mp).convert("RGBA").resize(rgb.shape[1::-1])).astype(np.float32)[..., 0] / 255
        metal = mm > 0.5
    else:
        metal = (s_ < 0.16) & (v > 0.42) & (v < 0.62)
    garment = v > 0.04
    t = TIER_OF.get(texname, 0)
    isl = ISLANDS.get(texname)
    if isl is not None and isl.shape != rgb.shape[:2]:
        isl = None
    out, fl = paint(rgb, garment, metal, cls, t, True if (cls, t) in FORCE_CLOTH_EXTRA else None, isl)
    recolour = fl["cloth"] | fl["leather"] | fl["fur"] | fl["accent"]
    mask = label_mask(fl, np.zeros(rgb.shape[:2], np.int32), np.zeros(rgb.shape[:2], np.float32))
    return mask, np.dstack([out, a[..., 3]]), {"recoloured_px": int(recolour.sum()), "metal_px": int(metal.sum()),
                                               "accent_glow_px": int(fl["accent"].sum()), "metal_map": metalname}


# MASK FORMAT v2 (2026-11-18, for the runtime: Features/Items/ArmorRepaint.cs reproduces the previews from these exactly).
# One RGBA8 PNG per texture, in the texture's own UV space (body: 256 px, extras: the vanilla texture's size). Every texel's
# decision of the recipe above is recorded, so the runtime only recomputes the luminance terms (L, low, fine, ref) from the
# vanilla pixels it reads back, and never needs the metal maps, body regions, UV islands or majority vote:
#   R = label * 32: 0 keep the vanilla pixel, 1 cloth, 2 leather, 3 fur, 4 accent glow line, 5 pastel metal -> flat steel
#   G = overlay * 64 (painted over the label, body only): 0 none, 1 trim (hem), 2 trim edge (trim * 0.55), 3 accent band
#   B = 255 where the texel counts for ref = median(low) ("base": garment and not metal), else 0
#   A = sleeve: round(grain * 200) where the sleeve paint goes (alpha forced to 1; colour = sleeve colour * grain), else 0
MASK_FORMAT = {"version": 2, "R": "label*32: 0 keep, 1 cloth, 2 leather, 3 fur, 4 accent, 5 pastel->steel",
               "G": "overlay*64: 0 none, 1 trim, 2 trim edge (x0.55), 3 accent band", "B": "255 = base texel for ref",
               "A": "sleeve grain*200 (0 = no sleeve)"}


def label_mask(fl, overlay, sleeve_grain):
    lab = np.zeros(fl["cloth"].shape, np.int32)
    for i, k in enumerate(("cloth", "leather", "fur", "accent", "pastel"), start=1):
        lab = np.where(fl[k], i, lab)
    r = lab * 32
    g = overlay.astype(np.int32) * 64
    b = np.where(fl["base"], 255, 0)
    a = np.where(sleeve_grain > 0, np.round(sleeve_grain * 200), 0).astype(np.int32)
    return np.dstack([r, g, b, a]).astype(np.uint8)


def save_mask(path, m):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    Image.fromarray(m, "RGBA").save(path)


def save(path, arr):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    Image.fromarray((np.clip(arr, 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA").save(path)


def main():
    mats = load_json("armor_materials.json")
    items = load_json("item_armor_materials.json")
    kits = json.load(open(os.path.join(HERE, "armor_attach.json")))["_kits"]
    regions = body_regions()
    ct = os.path.join(HERE, "out", "armor", "textures", "cloth_d.png")
    cloth = np.asarray(Image.open(ct).convert("L").resize((64, 64))).astype(np.float32) / 255
    cloth_tile = np.tile(cloth, (SIZE // 64, SIZE // 64))
    report = {"regions_px": {k: int((regions == v).sum()) for k, v in
                             (("torso", 1), ("upper_arm", 2), ("forearm", 3), ("hand", 4), ("legs", 5), ("head", 6), ("feet", 7))}}
    for cls in ("Mage", "SpellSword", "Paladin"):
        for t in (1, 2, 3, 4):
            chest, legs = kits[f"{cls}_T{t}"]["base_donors"]
            for part, item in (("chest", chest), ("legs", legs)):
                mask, prev, info = repaint(cls, t, part, item, mats, items, regions, cloth_tile)
                save_mask(os.path.join(OUT, "masks", f"{cls}_T{t}_{part}_mask.png"), mask)
                save(os.path.join(OUT, "preview", f"{cls}_T{t}_{part}.png"), prev)
                info["item"] = item
                report[f"{cls}_T{t}_{part}"] = info
                print(f"[repaint] {cls:10s} T{t} {part:5s} {item:28s} garment {info['garment_px']:6d} recolour "
                      f"{info['recoloured_px']:6d} metal {info['metal_px']:5d} trim {info['trim_px']:5d} sleeves {info['sleeve_px']:5d}")
    # the vanilla extra meshes: per class, the Custom/Creature HSV floats + baked previews
    extras = json.load(open(os.path.join(TEX, "donor_extras.json")))
    report["extras"] = {}
    # UV islands per extra texture, from every donor mesh drawn with it (triangles from _ref/<item>.json)
    by_tex = {}
    for item, recs in extras.items():
        try:
            ref = json.load(open(os.path.join(HERE, "_ref", item + ".json")))
        except OSError:
            continue
        tris_by_mesh = {m["name"]: [t for sub in m["subs"] for t in sub] for m in ref["meshes"]}
        for r in recs:
            mats_ = r.get("materials", [])
            tn = mats_[0]["tex"].get("_MainTex") if mats_ else None
            if tn and r.get("mesh") in tris_by_mesh and r.get("uv0"):
                by_tex.setdefault(tn, []).append((r["uv0"], tris_by_mesh[r["mesh"]]))
    for tn, meshes in by_tex.items():
        shp = Image.open(os.path.join(TEX, tn + ".png")).size[::-1]
        ISLANDS[tn] = uv_islands(meshes, shp)
    for cls in ("Mage", "SpellSword", "Paladin"):
        for t in (1, 2, 3, 4):
            for item in kits[f"{cls}_T{t}"]["base_donors"]:
                for r in extras.get(item, []):
                    mats_ = r.get("materials", [])
                    tn = mats_[0]["tex"].get("_MainTex") if mats_ else None
                    if not tn:
                        continue
                    prm = extras_params(cls, tn)
                    TIER_OF[tn] = t
                    metal_name = mats_[0]["tex"].get("_MetallicGlossMap")
                    mask, prev, info = recolour_extra(cls, tn, metal_name)
                    save_mask(os.path.join(OUT, "masks", f"extra_{cls}_{tn}_mask.png"), mask)
                    save(os.path.join(OUT, "extras_preview", f"{cls}_{tn}.png"), prev)
                    if info["accent_glow_px"]:
                        glow = np.array(ACCENT_GLOW[(cls, t)])
                        em = (mask[..., 0:1] == 4 * 32) * glow
                        save(os.path.join(OUT, "extras_preview", f"{cls}_{tn}_emit.png"), np.dstack([em, np.ones(em.shape[:2])]))
                    report["extras"][f"{cls}|{item}|{r['mesh']}"] = dict(
                        info, texture=tn, material=mats_[0]["name"], mask=f"masks/extra_{cls}_{tn}_mask.png",
                        hsv_fallback={k: v for k, v in prm.items() if k.startswith("_")})
    report["mask_format"] = MASK_FORMAT
    report["runtime"] = {
        "about": "constants of the recipe, read by Features/Items/ArmorRepaint.cs (embedded as Runic.Data.armor_repaint.json)",
        "size": SIZE, "fine": FINE, "soft": SOFT, "grain_clamp": GRAIN_CLAMP, "shade_clamp": [0.55, 1.3],
        "blur_low": 14, "blur_fine": 2, "blur_steel": 6, "steel_grain": 0.10, "steel": STEEL, "accent_shade": [0.85, 1.15],
        "edge_factor": 0.55, "ref_floor": 0.05, "ref_default": 0.4,
        "class_colours": CLASS_COLOURS, "fur_tone": FUR_TONE, "sleeve_colour": SLEEVE_COLOUR,
        "accent_glow": {f"{c}_T{t}": v for (c, t), v in ACCENT_GLOW.items()},
        "accent_emission_strength": 2.0,
        "accent_emission_note": "render_armor_final.py draws the extras' glow as the sRGB image mask * accent_glow at strength 2: "
                                "_EmissionMap = the accent mask, _EmissionColor = linear(accent_glow) * 2"}
    json.dump(report, open(os.path.join(OUT, "repaint.json"), "w"), indent=1)
    Image.fromarray((regions * 36).astype(np.uint8)).save(os.path.join(OUT, "body_regions.png"))


if __name__ == "__main__":
    main()
