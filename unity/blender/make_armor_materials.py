#!/usr/bin/env python3
# make_armor_materials.py - writes unity/blender/armor_materials.json: how every Runic armour piece is textured in game
# (step 3), the single source the Blender previews and the integration both read.
#
#   python3 unity/blender/make_armor_materials.py           (after make_armor_textures.py and make_armor_repaint.py)

import json
import os

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
TEXDIR = os.path.join(HERE, "out", "armor", "textures")
UV_METRES = 0.5

# The class palette: armor_materials.json "class_palette" is the ONE hand-edited place (see make_armor_repaint.py); it is read
# back and re-written by this script. Defaults = the approved 2026-11-17 values.
DEFAULT_GLYPH = {"Mage": [0.55, 0.45, 1.0], "SpellSword": [0.25, 1.0, 0.72], "Paladin": [1.0, 0.76, 0.32]}
DEFAULT_TINT = {"Mage": [0.78, 0.82, 1.0], "SpellSword": [0.82, 1.0, 0.9], "Paladin": [1.0, 0.93, 0.76]}


def _palette():
    try:
        return json.load(open(os.path.join(HERE, "armor_materials.json"))).get("class_palette") or {}
    except (OSError, ValueError):
        return {}


_PAL = _palette()
CLASS_GLYPH = {c: _PAL.get(c, {}).get("glyph", g) for c, g in DEFAULT_GLYPH.items()}
GLYPH_INTENSITY = 2.6
TIER_CRYSTAL = {1: ([0.95, 0.62, 0.25], 1.3), 2: ([0.70, 0.86, 1.0], 1.6), 3: ([1.0, 0.38, 0.08], 3.0),
                4: ([0.45, 0.85, 1.0], 3.0)}
TINT_FOR = {c: _PAL.get(c, {}).get("tint", t) for c, t in DEFAULT_TINT.items()}  # ArmorSets.TintFor (fallback look, icons)

# per slot: textures, tiling (metres per tile on our UV0), tint per tier (_Color), metal / gloss
SLOT_SPECS = {
    "Metal": dict(tile=0.5, metallic=1.0, gloss=0.4, metal_gloss=0.45, gloss_t={1: 0.35, 2: 0.42, 3: 0.50, 4: 0.55},
                  tint={1: [1, 1, 1], 2: [1, 1, 1], 3: [1, 1, 1], 4: [1, 1, 1]}),
    "Leather": dict(tile=0.4, metallic=0.0, gloss=0.25, tint={1: [1.0, 1.0, 1.0], 2: [0.86, 0.80, 0.76], 3: [0.42, 0.40, 0.40], 4: [0.70, 0.72, 0.78]}),
    "Fur": dict(tile=0.25, metallic=0.0, gloss=0.08, tint={1: [0.75, 0.58, 0.40], 2: [1.0, 1.0, 1.0], 3: [0.34, 0.31, 0.29], 4: [1.0, 1.0, 1.05]}),
    "Mail": dict(tile=0.08, metallic=1.0, gloss=0.45, metal_gloss=0.55, tint={1: [0.95, 0.75, 0.50], 2: [1.0, 1.0, 1.0], 3: [0.45, 0.45, 0.50], 4: [0.86, 0.93, 1.0]}),
    "Gilt": dict(tile=0.3, metallic=1.0, gloss=0.6, metal_gloss=0.7, tint={t: [1, 1, 1] for t in (1, 2, 3, 4)}),
    "Bone": dict(tile=0.2, metallic=0.0, gloss=0.35, tint={t: [1, 1, 1] for t in (1, 2, 3, 4)}),
    "Wood": dict(tile=0.4, metallic=0.0, gloss=0.15, tint={t: [1, 1, 1] for t in (1, 2, 3, 4)}),
}
TEXSET = {"Metal": "metal_t{tier}", "Leather": "leather", "Fur": "fur", "Mail": "mail", "Gilt": "gilt", "Bone": "bone",
          "Wood": "wood"}


def tex(name):
    p = os.path.join(TEXDIR, name + ".png")
    return {"file": "out/armor/textures/" + name + ".png", "size": list(Image.open(p).size)} if os.path.exists(p) else None


def material(slot, cls, tier):
    if slot == "Glyph":
        c = CLASS_GLYPH[cls]
        return {"albedo": "glyph_d", "normal": None, "metal_mask": None, "ST": [1, 1], "color": [1, 1, 1],
                "metallic": 0.0, "glossiness": 0.3, "emission_map": "glyph_ramp",
                "emission_color": [round(v * GLYPH_INTENSITY, 3) for v in c],
                "note": "UV0.x of glyph faces = depth in the cut (0.92 lit floor, 0.30 walls); ST must stay (1,1)"}
    if slot == "Crystal":
        c, k = TIER_CRYSTAL[tier]
        return {"albedo": "crystal_d", "normal": None, "metal_mask": None, "ST": [round(UV_METRES / 0.15, 3)] * 2,
                "color": c, "metallic": 0.0, "glossiness": 0.85, "emission_map": "crystal_e",
                "emission_color": [round(v * k, 3) for v in c]}
    sp = SLOT_SPECS[slot]
    base = TEXSET[slot].format(tier=tier)
    st = round(UV_METRES / sp["tile"], 4)
    return {"albedo": base + "_d", "normal": base + "_n",
            "metal_mask": (base + "_m") if os.path.exists(os.path.join(TEXDIR, base + "_m.png")) else None,
            "ST": [st, st], "metres_per_tile": sp["tile"], "color": sp["tint"][tier], "metallic": sp["metallic"],
            "glossiness": sp.get("gloss_t", {}).get(tier, sp["gloss"]),
            "metal_gloss": sp.get("gloss_t", {}).get(tier, sp.get("metal_gloss", sp["gloss"])),
            "emission_map": "black (no glow: Custom/Creature always adds _EmissionMap * _EmissionColor)",
            "emission_color": [0, 0, 0]}


def class_palette():
    """The hand-edited class palette block, completed with the defaults (glyph, tint here; the repaint colours from
    make_armor_repaint.PALETTE, which reads the same block)."""
    import make_armor_repaint as R
    out = {"_about": "THE place to change a class colour: cloth / leather / trim / accent / fur (body + extras repaint, sRGB "
                     "0-1 as painted), hue (hsv_fallback only), glyph (the Glyph slot's emission colour, x 2.6), tint "
                     "(ArmorSets.TintFor: icons and the tinted fallback). Then run make_armor_repaint.py and "
                     "make_armor_materials.py and rebuild the DLL; no code change."}
    for c in ("Mage", "SpellSword", "Paladin"):
        e = {k: (list(v) if isinstance(v, tuple) else v) for k, v in R.PALETTE[c].items()}
        e["glyph"] = CLASS_GLYPH[c]
        e["tint"] = TINT_FOR[c]
        if c in _PAL and "_note" in _PAL[c]:
            e["_note"] = _PAL[c]["_note"]
        out[c] = e
    return out


def main():
    man = json.load(open(os.path.join(HERE, "armor_attach.json")))
    rep = json.load(open(os.path.join(HERE, "out", "armor", "repaint", "repaint.json")))
    sizes = json.load(open(os.path.join(TEXDIR, "_sizes.json")))
    pieces = {}
    used = {}
    for name, e in sorted(man.items()):
        if name.startswith("_") or "part" not in e:
            continue
        if e["part"].startswith("helmet_") or e["part"].endswith(("_v1", "_v2")):
            continue
        slots = {}
        for s in e["slots"]:
            key = f"{s}_{e['class']}" if s == "Glyph" else f"{s}_t{e['tier']}"
            slots[s] = key
            used[key] = material(s, e["class"], e["tier"])
        pieces[name] = {"fbx": e["fbx"], "class": e["class"], "tier": e["tier"], "part": e["part"], "slots": slots,
                        "submesh_order": e["slots"]}
    out = {
        "version": 1,
        "game": "Valheim 1.0.21 (client bundle c4210710)",
        "status": "final look approved 2026-11-18 (Mage recoloured to midnight blue + silver, owner pick A); wired in game by Features/Items/ArmorSpec.cs, ArmorModels.cs, ArmorRepaint.cs (embedded as Runic.Data.armor_materials.json)",
        "shader": "Custom/Creature",
        "facts": [
            "Vanilla helmet and armour-attachment renderers use Custom/Creature: helmet_bronze_mat, DragonVisor_Mat, "
            "Padded_mat, FenringArmor_mat, BronzeArmorMesh_Mat, FlametalArmor_Mat, DN_armor_*_mat, MageArmor_mat, "
            "carapacearmor_mat (read from the bundle with UnityPy, 2026-11-17).",
            "Custom/Creature inputs: _MainTex (+_MainTex_ST), _Color, _Hue/_Saturation/_Value, _EmissionMap, "
            "_EmissionColor, _MetallicGlossMap, _Metallic, _MetalColor, _UseGlossmap, _Glossiness, _MetalGloss, "
            "_BumpMap, _BumpScale, _TwoSidedNormals, _Cull, _Cutoff, _AddRain, _SnowCover (dump_shader_props).",
            "Every map is sampled at uv0 * _MainTex_ST (compiled FORWARDBASE 96__DIRECTIONAL.glsl line 53): one tiling "
            "per material.",
            "Metal: _MetallicGlossMap.r * _Metallic, .a * _Glossiness (frag line 178); _MetalColor multiplies albedo "
            "on metal (179).",
            "Emission is always added: _EmissionMap.rgb * _EmissionColor (frag line 461), no keyword; _EmissionMap "
            "defaults to white, so non-glowing slots need a black map or _EmissionColor = 0.",
            "Vanilla armour textures are 64-256 px, mostly point-filtered (m_FilterMode 0), DXT/BC compressed.",
            "Normal maps unpack as AG (x = a * r): import ours as Unity 'Normal map' textures.",
        ],
        "how": [
            "Per piece and per submesh slot: clone a vanilla Custom/Creature material (e.g. helmet_bronze_mat from "
            "HelmetBronze/attach, SKINNED-CHARACTER-BUNDLE-FACTS s4: copy the whole material, never Shader.Find), then "
            "set _MainTex/_BumpMap/_MetallicGlossMap/_EmissionMap to the listed textures, SetTextureScale('_MainTex', ST), "
            "_Color = color, _Metallic, _Glossiness, _MetalGloss, _EmissionColor (HDR, linear).",
            "Clear what the donor carried that we do not want (its _EmissionColor, _NoiseGlow, _UseStyles) "
            "(SKINNED-CHARACTER-BUNDLE-FACTS s5).",
            "Submeshes follow the piece's slot order (submesh_order); the FBX material names are the slot names.",
            "Filtering: point, like vanilla armour, for the Valheim pixel look (the previews use the same).",
            "Glyph slots keep ST (1,1): UV0.x of each glyph face carries its depth in the cut (texture phase UV-only "
            "rebuild), sampled by glyph_ramp.",
        ],
        "uv_metres_per_unit": UV_METRES,
        "textures": {n: {"file": f"out/armor/textures/{n}.png", "size": sz,
                         "import": ("normal map" if n.endswith("_n") else ("linear (mask)" if n.endswith("_m") else "sRGB colour")),
                         "filter": "point"} for n, sz in sorted(sizes.items())},
        "materials": used,
        "pieces": pieces,
        "class_palette": class_palette(),
        "class_glyph_colour": CLASS_GLYPH,
        "tier_crystal_glow": {str(k): {"colour": v[0], "intensity": v[1]} for k, v in TIER_CRYSTAL.items()},
        "body_repaint": {
            "what": "class repaint of the vanilla chest/legs body textures (_ChestTex/_LegsTex), applied by "
                    "Features/Items/ArmorLook.cs to the texture it already reads back through a RenderTexture "
                    "(it currently multiplies TintFor).",
            "masks": "out/armor/repaint/masks/<Class>_T<t>_<chest|legs>_mask.png (body-UV space, 256 px) and "
                     "extra_<Class>_<texture>_mask.png (the texture's size), FORMAT v2 (make_armor_repaint.py MASK_FORMAT, "
                     "repaint.json mask_format): R = label*32 (0 keep, 1 cloth, 2 leather, 3 fur, 4 accent, 5 pastel metal -> "
                     "steel), G = overlay*64 (1 trim, 2 trim edge, 3 accent band), B = 255 on base texels (ref), A = sleeve "
                     "grain*200. The runtime (Features/Items/ArmorRepaint.cs = apply_armor_repaint.py) rebuilds the previews "
                     "from them within 1/255. The v1 masks are kept in masks_v1/.",
            "recipe": [
                "Per texel (shared by the body textures and the extras' _MainTex):",
                "L = luminance(src.rgb); low = blur(L, ~6 px); fine = L - blur(L, ~1 px); ref = median(low) over recoloured texels",
                "shade = clamp(1 + 0.30 * (low / ref - 1) + 0.55 * fine / ref, 0.55, 1.3): a soft trace of the vanilla light/dark plus its fine grain; the large blotches are dropped (fix round 2026-11-17)",
                "classes: cloth (R, not G), leather (G: hue 12-48 deg, sat > 0.32), white fur (sat < 0.18, value > 0.62: class fur tone), accent glow lines (SpellSword T4: the vanilla orange rune lines)",
                "rgb = class colour of the texel's class * shade (full replacement, not a blend)",
                "metal keeps the vanilla pixels if bronze/gold-hued (hue 15-60, sat > 0.35); any other metal (e.g. the Flametal mail's pink/blue cast) becomes: flattened neutral steel = (0.4 L + 0.6 blur(L)) * (0.97, 0.98, 1.0)",
                "sleeves (A): cloth * (1 + fine grain of cloth_d), bled 2 px into the UV gutter (clean edges), alpha = 1",
                "hem (B): trim colour, the outer pixel at 0.55; Paladin: a crimson (0.50, 0.09, 0.11) band 2-4 px inside the gold",
                "Mage T3 upper arm and forearm are always painted as cloth (the vanilla checker sleeves)",
                "fine grain is capped at +-0.12 (subtle grain, never the vanilla pattern); class labels are smoothed by a 9x9 majority vote; on extras each UV island takes one class",
                "Paladin: the torso's non-metal is the ivory tabard at every tier; sleeves in the crimson accent; white texels of the SpellSword T2 (Wolf) set are fur even where its metal map says metal",
                "extras: mask B = accent glow texels: give that extra's clone _EmissionMap = mask B, _EmissionColor = the class glow (SpellSword T4)",
            ],
            "class_colours": {k: v for k, v in __import__("make_armor_repaint").CLASS_COLOURS.items()},
            "sleeves": "Paladin T1/T2/T4 and SpellSword T1 upper arms; Mage T1/T4 upper arm and forearm (where the base leaves the arm bare)",
            "per_texture": {k: v for k, v in rep.items() if k not in ("regions_px", "extras", "mask_format", "runtime")},
            "extras_tint": {"note": "kept for reference: today's ArmorSets.Tint multiplies TintFor; the step-3 recipe below "
                                    "replaces it", "TintFor": TINT_FOR},
            "extras": {"note": "the bulky vanilla extra meshes (Custom/Creature _MainTex atlases) get the SAME recolour as "
                               "the body (recipe above, without sleeves/trim), applied to the _MainTex the runtime reads "
                               "back the way ArmorLook already does for the body texture; masks are ours "
                               "(out/armor/repaint/masks/extra_<Class>_<texture>_mask.png: R recolour, G leather). "
                               "hsv_fallback: the cheaper _Hue/_Saturation/_Value material floats (no texture work), "
                               "measured to be WORSE on multi-colour atlases (it rotates every colour by one angle).",
                       "per_mesh": rep.get("extras", {})},
        },
        "palette_reference": {
            "note": "measured on vanilla armour atlases 2026-11-17 (mean RGB of metal-masked / other texels)",
            "bronze_metal": [0.62, 0.39, 0.18], "bronze_mesh_metal": [0.82, 0.53, 0.30], "iron_metal": [0.60, 0.58, 0.57],
            "leather": [0.35, 0.23, 0.13], "flametal_mean": [0.32, 0.29, 0.28], "carapace_mean": [0.23, 0.20, 0.19],
            "dn_heavy_mean": [0.46, 0.42, 0.38], "luminance_sd": "0.1-0.2", "sizes": "64-256 px",
        },
    }
    json.dump(out, open(os.path.join(HERE, "armor_materials.json"), "w"), indent=1)
    print(f"[materials] {len(pieces)} pieces, {len(used)} materials, {len(out['textures'])} textures")


if __name__ == "__main__":
    import sys
    sys.path.insert(0, HERE)
    main()
