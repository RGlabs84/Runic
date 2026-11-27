#!/usr/bin/env python3
# make_armor_textures.py - generates the Runic armour's own textures (step 3, texture phase), deterministic.
#
#   python3 unity/blender/make_armor_textures.py [out_dir]          (system python 3 + numpy + Pillow)
#
# Default out: unity/blender/out/armor/textures/. Nothing here is copied from the game: every map is generated from
# seeded noise. Vanilla armour atlases were SAMPLED for palette and texel density only (measured 2026-11-17, see
# armor_materials.json "palette_reference").
#
# WHY OUR OWN TEXTURES. Our pieces carry world-scaled UV0 (1 UV = 0.5 m, triplanar per face). Vanilla armour textures
# are per-mesh atlases (BronzeArmor_Chest_meshes_chest_d etc.), so on our UVs they would tile as confetti. These maps
# tile seamlessly by construction (FFT-filtered noise, wrapped Worley) and are sampled by Custom/Creature at
# uv0 * _MainTex_ST (one ST for every map of a material; compiled shader, FORWARDBASE 96__DIRECTIONAL.glsl:53).
#
# STYLE: Valheim-like, low-res and painterly: 128 px tiles (mail 64), posterised value bands, soft brush streaks,
# no photo detail. Texel size ~4-5 mm on the default tiling, the density of the vanilla armour atlases.
#
# OUTPUTS (PNG, sRGB albedo; normals are tangent-space RGB, import as "Normal map" so Unity packs them):
#   metal_t1..t4_d/_n/_m   hammered bronze / iron / black metal / frost-steel; _m: R = metal, A = gloss
#   leather_d/_n, fur_d/_n, mail_d/_n/_m, gilt_d/_n/_m, bone_d/_n, wood_d/_n, cloth_d/_n (body sleeves)
#   glyph_ramp (emission ramp along U: carved floor bright, rim dark), glyph_d (albedo of the cut)
#   crystal_d/_e (faceted gradient; the emission map is the same shape, tinted by _EmissionColor)

import json
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(sys.argv[1]) if len(sys.argv) > 1 else os.path.join(HERE, "out", "armor", "textures")
N = 128


def rng(seed):
    return np.random.default_rng(seed)


def fbm(n, seed, beta=2.0, lo=1.0, aniso=(1.0, 1.0)):
    """Periodic fractal noise in [0,1] by FFT filtering white noise (tiles seamlessly)."""
    w = rng(seed).standard_normal((n, n))
    fy = np.fft.fftfreq(n)[:, None] * n / aniso[1]
    fx = np.fft.fftfreq(n)[None, :] * n / aniso[0]
    f = np.sqrt(fx * fx + fy * fy)
    f[0, 0] = 1.0
    amp = 1.0 / np.maximum(f, lo) ** (beta / 2)
    amp[0, 0] = 0.0
    out = np.real(np.fft.ifft2(np.fft.fft2(w) * amp))
    out -= out.min()
    return out / max(out.max(), 1e-9)


def worley(n, seed, count):
    """Wrapped Worley F1 distance in [0,1] and the cell id (hammer dimples, scales)."""
    pts = rng(seed).random((count, 2))
    yy, xx = np.mgrid[0:n, 0:n] / n
    best = np.full((n, n), 9.0)
    ident = np.zeros((n, n), dtype=int)
    for i, (px, py) in enumerate(pts):
        dx = np.abs(xx - px)
        dy = np.abs(yy - py)
        dx = np.minimum(dx, 1 - dx)
        dy = np.minimum(dy, 1 - dy)
        d = np.sqrt(dx * dx + dy * dy)
        m = d < best
        best[m] = d[m]
        ident[m] = i
    best /= best.max()
    return best, ident


def blur(a, r=1):
    out = a.copy()
    for _ in range(r):
        out = (out + np.roll(out, 1, 0) + np.roll(out, -1, 0) + np.roll(out, 1, 1) + np.roll(out, -1, 1)) / 5
    return out


def posterize(a, levels):
    return blur(np.round(a * (levels - 1)) / (levels - 1), 1)


def normal_from(h, strength):
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * strength
    dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * strength
    nz = np.ones_like(h)
    l = np.sqrt(dx * dx + dy * dy + nz * nz)
    n = np.stack([-dx / l, dy / l, nz / l], -1)
    return ((n * 0.5 + 0.5) * 255).astype(np.uint8)


def mix(a, b, t):
    t = np.clip(t, 0, 1)[..., None] if np.ndim(t) == 2 else t
    return a * (1 - t) + b * t


def col(c, n=N):
    return np.ones((n, n, 3)) * np.array(c)[None, None, :]


def save(name, rgb, alpha=None):
    os.makedirs(OUT, exist_ok=True)
    if rgb.dtype != np.uint8:
        rgb = (np.clip(rgb, 0, 1) * 255 + 0.5).astype(np.uint8)
    if alpha is not None:
        a = (np.clip(alpha, 0, 1) * 255 + 0.5).astype(np.uint8)
        Image.fromarray(np.dstack([rgb, a]), "RGBA").save(os.path.join(OUT, name + ".png"))
    else:
        Image.fromarray(rgb, "RGB").save(os.path.join(OUT, name + ".png"))
    return name


# ------------------------------------------------------------------------------------------------ metals by tier

METALS = {
    1: dict(name="bronze", base=(0.66, 0.42, 0.20), light=(0.86, 0.62, 0.34), dark=(0.30, 0.17, 0.08),
            stain=(0.30, 0.44, 0.32), stain_amt=0.16, gloss=0.55, dimples=30, rough=0.9),
    2: dict(name="iron", base=(0.52, 0.52, 0.53), light=(0.74, 0.75, 0.77), dark=(0.20, 0.20, 0.22),
            stain=(0.46, 0.27, 0.14), stain_amt=0.10, gloss=0.50, dimples=36, rough=0.7),
    3: dict(name="blackmetal", base=(0.15, 0.145, 0.155), light=(0.34, 0.35, 0.40), dark=(0.05, 0.05, 0.06),
            stain=(0.50, 0.14, 0.05), stain_amt=0.05, gloss=0.68, dimples=22, rough=0.35),
    4: dict(name="froststeel", base=(0.60, 0.66, 0.72), light=(0.90, 0.94, 0.98), dark=(0.30, 0.38, 0.50),
            stain=(0.92, 0.96, 1.00), stain_amt=0.22, gloss=0.72, dimples=20, rough=0.25),
}


def metal(tier):
    p = METALS[tier]
    dim, cell = worley(N, 100 + tier, p["dimples"])
    hammered = 1 - dim ** 0.7                      # dome per hammer blow
    large = fbm(N, 200 + tier, beta=3.0)
    fine = fbm(N, 300 + tier, beta=1.4)
    streak = fbm(N, 400 + tier, beta=2.4, aniso=(6.0, 1.0))
    h = 0.55 * hammered + 0.25 * large + p["rough"] * 0.12 * fine
    shade = posterize(np.clip(0.35 + 0.65 * (0.6 * hammered + 0.4 * large) + 0.15 * (streak - 0.5), 0, 1), 7)
    rgb = mix(col(p["dark"]), col(p["base"]), np.clip(shade * 1.6, 0, 1))
    rgb = mix(rgb, col(p["light"]), np.clip((shade - 0.62) * 2.2, 0, 1))
    stain = np.clip((fbm(N, 500 + tier, beta=2.6) - (1 - p["stain_amt"])) * 6, 0, 1)
    rgb = mix(rgb, col(p["stain"]), posterize(stain, 4) * (0.8 if tier != 4 else 0.6))
    # scratches: a few thin bright strokes
    r = rng(600 + tier)
    yy, xx = np.mgrid[0:N, 0:N]
    for _ in range(9):
        x0, y0 = r.random(2) * N
        ang = r.random() * np.pi
        length = 10 + r.random() * 24
        d = np.abs((xx - x0) * np.sin(ang) - (yy - y0) * np.cos(ang))
        t = (xx - x0) * np.cos(ang) + (yy - y0) * np.sin(ang)
        m = (d < 0.7) & (np.abs(t) < length / 2)
        rgb[m] = rgb[m] * 0.5 + np.array(p["light"]) * 0.5
        h[m] -= 0.05
    gloss = np.clip(p["gloss"] + 0.15 * (shade - 0.5) - 0.25 * stain, 0.05, 0.95)
    nm = normal_from(blur(h, 1), 3.2)
    out = [save(f"metal_t{tier}_d", rgb), save(f"metal_t{tier}_n", nm)]
    m_rgb = np.dstack([np.clip(1 - stain * 0.8, 0, 1), np.zeros((N, N)), np.zeros((N, N))])
    out.append(save(f"metal_t{tier}_m", m_rgb, alpha=gloss))
    return out


def leather():
    grain = fbm(N, 700, beta=1.2)
    large = fbm(N, 701, beta=3.0)
    pores, _ = worley(N, 702, 90)
    h = 0.5 * grain + 0.3 * large + 0.2 * (1 - pores)
    v = posterize(np.clip(0.45 + 0.5 * (large - 0.5) + 0.25 * (grain - 0.5), 0, 1), 6)
    rgb = mix(col((0.20, 0.12, 0.07)), col((0.52, 0.34, 0.20)), v)
    wear = np.clip((fbm(N, 703, beta=2.2) - 0.72) * 5, 0, 1)
    rgb = mix(rgb, col((0.62, 0.45, 0.30)), wear * 0.6)
    return [save("leather_d", rgb), save("leather_n", normal_from(h, 2.0))]


def fur():
    strands = fbm(N, 710, beta=1.6, aniso=(1.0, 9.0))
    clumps = fbm(N, 711, beta=2.8)
    h = 0.7 * strands + 0.3 * clumps
    v = posterize(np.clip(0.3 + 0.7 * h, 0, 1), 6)
    rgb = mix(col((0.42, 0.38, 0.33)), col((0.95, 0.92, 0.86)), v)
    return [save("fur_d", rgb), save("fur_n", normal_from(h, 4.0))]


def cloth():
    n = N
    yy, xx = np.mgrid[0:n, 0:n]
    weave = (np.sin(xx * np.pi / 2) * np.sin(yy * np.pi / 2)) * 0.5 + 0.5
    large = fbm(n, 720, beta=3.0)
    v = np.clip(0.55 + 0.25 * (large - 0.5) + 0.12 * (weave - 0.5), 0, 1)
    rgb = col((v.mean(),) * 3) * 0 + np.dstack([v, v, v])
    return [save("cloth_d", posterize(v, 8)[..., None] * np.ones(3)), save("cloth_n", normal_from(0.4 * weave + 0.6 * large, 1.6))]


def mail():
    n = 64
    yy, xx = np.mgrid[0:n, 0:n] / n
    rings = np.zeros((n, n))
    period = 1 / 8
    for oy in (0.0, period / 2):
        for ox in (0.0, period / 2):
            if (oy == 0) != (ox == 0):
                continue
            cx = ((xx - ox) % period) - period / 2
            cy = ((yy - oy) % period) - period / 2
            d = np.sqrt(cx * cx + cy * cy) / (period / 2)
            rings = np.maximum(rings, np.clip(1 - np.abs(d - 0.62) / 0.22, 0, 1))
    v = 0.25 + 0.65 * rings
    rgb = np.dstack([v * 0.95, v * 0.95, v])
    gloss = 0.35 + 0.4 * rings
    return [save("mail_d", rgb), save("mail_n", normal_from(rings, 2.5)),
            save("mail_m", np.dstack([rings, np.zeros((n, n)), np.zeros((n, n))]), alpha=gloss)]


def gilt():
    dim, _ = worley(N, 730, 40)
    large = fbm(N, 731, beta=2.8)
    h = 0.6 * (1 - dim ** 0.7) + 0.4 * large
    v = posterize(np.clip(0.3 + 0.7 * h, 0, 1), 7)
    rgb = mix(col((0.42, 0.26, 0.07)), col((0.90, 0.68, 0.28)), v)
    rgb = mix(rgb, col((1.0, 0.88, 0.55)), np.clip((v - 0.8) * 4, 0, 1))
    return [save("gilt_d", rgb), save("gilt_n", normal_from(h, 2.6)),
            save("gilt_m", np.dstack([np.ones((N, N)), np.zeros((N, N)), np.zeros((N, N))]), alpha=0.55 + 0.3 * v)]


def bone():
    grain = fbm(N, 740, beta=2.0, aniso=(1.0, 5.0))
    cracks, _ = worley(N, 741, 14)
    crack = np.clip(1 - np.abs(cracks - 0.5) * 30, 0, 1) * 0
    edges = np.clip(1 - (np.abs(np.gradient(cracks)[0]) + np.abs(np.gradient(cracks)[1])) * 60, 0, 1)
    v = posterize(np.clip(0.55 + 0.35 * (grain - 0.5), 0, 1), 6) * (0.75 + 0.25 * edges)
    rgb = mix(col((0.48, 0.42, 0.32)), col((0.92, 0.88, 0.76)), v)
    return [save("bone_d", rgb), save("bone_n", normal_from(0.6 * grain + 0.4 * edges, 1.8))]


def wood():
    bark = fbm(N, 750, beta=1.8, aniso=(1.0, 10.0))
    knots = fbm(N, 751, beta=3.2)
    h = 0.75 * bark + 0.25 * knots
    v = posterize(np.clip(0.2 + 0.8 * h, 0, 1), 6)
    rgb = mix(col((0.16, 0.11, 0.07)), col((0.52, 0.38, 0.24)), v)
    return [save("wood_d", rgb), save("wood_n", normal_from(h, 3.5))]


def glyph():
    w, hgt = 64, 4
    x = np.linspace(0, 1, w)
    # dark rim (x < 0.35: walls of the cut), rising to the glowing floor (x > 0.75)
    ramp = np.clip((x - 0.30) / 0.45, 0, 1) ** 1.4
    e = np.tile(ramp[None, :, None], (hgt, 1, 3))
    a = np.tile((0.10 + 0.10 * ramp)[None, :, None], (hgt, 1, 3))
    return [save("glyph_ramp", e), save("glyph_d", a)]


def crystal():
    n = 64
    yy, xx = np.mgrid[0:n, 0:n] / n
    fac, _ = worley(n, 760, 9)
    v = posterize(np.clip(0.35 + 0.65 * (1 - fac), 0, 1), 5)
    d = np.dstack([0.55 + 0.45 * v] * 3)
    e = np.dstack([0.25 + 0.75 * v ** 1.5] * 3)
    return [save("crystal_d", d), save("crystal_e", e)]


def main():
    made = []
    for t in (1, 2, 3, 4):
        made += metal(t)
    made += leather() + fur() + cloth() + mail() + gilt() + bone() + wood() + glyph() + crystal()
    sizes = {m: Image.open(os.path.join(OUT, m + ".png")).size for m in made}
    json.dump(sizes, open(os.path.join(OUT, "_sizes.json"), "w"), indent=1)
    print(f"[tex] {len(made)} textures in {OUT}")


if __name__ == "__main__":
    main()
