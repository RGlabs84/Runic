#!/usr/bin/env python3
# compose_armor_final.py - lays render_armor_final.py's cells out into the step-3 final-look sheets.
#
#   python3 unity/blender/compose_armor_final.py         (system python + Pillow)
#
# unity/previews/armor/final/: lineup_<Class>.png, helmets_grid.png, t4_closeups.png, dusk_T4.png

import os
import sys

from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from compose_armor_previews import BG, CLASS_SUB, CLASSES, DIM, FG, TIER_NAME, font, manifest, wrap  # noqa: E402

OUT = os.path.join(os.path.dirname(HERE), "previews", "armor", "final")
CELLS = os.path.join(OUT, "_cells")
NOTE = ("Step 3 final look. Our pieces: generated tiling textures per slot (metal by tier: bronze / iron / black metal / "
        "frost-steel, leather, fur, mail, gilt, bone, wood), glyph ramp in the class colour, crystals in the tier glow. "
        "Base layer: the vanilla chest/legs body textures with the class repaint (cloth and leather recoloured, metal "
        "kept, rune-trim hems, sleeves where the arms were bare) and the vanilla extra meshes recoloured the same way. "
        "Blender cannot show the game's bloom, fog, wetness/snow or day-night light; textures are point-filtered in game.")


def lineup(cls):
    cw, ch, th = 400, 714, 120
    W, H = 4 * cw, th + 2 * ch + 50
    im = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(im)
    d.text((20, 14), f"{cls}: final look by tier (front 3/4 over back 3/4)", font=font(28, True), fill=FG)
    for k, line in enumerate(wrap(NOTE, 210)[:3]):
        d.text((20, 52 + 17 * k), line, font=font(13), fill=DIM)
    man = manifest()
    for t in range(1, 5):
        x = (t - 1) * cw
        d.text((x + 12, th - 18), TIER_NAME[t], font=font(16, True), fill=FG)
        for r, v in enumerate(("front", "back")):
            p = os.path.join(CELLS, f"final_{cls}_T{t}_{v}.png")
            if os.path.exists(p):
                im.paste(Image.open(p).convert("RGB").resize((cw, ch), Image.LANCZOS), (x, th + r * ch))
        kit = man.get("_kits", {}).get(f"{cls}_T{t}", {})
        d.text((x + 12, th + 2 * ch + 6), f"kit {kit.get('tris', '?')} tris; base:", font=font(12), fill=DIM)
        d.text((x + 12, th + 2 * ch + 24), " + ".join(kit.get("base_donors", [])), font=font(11), fill=DIM)
    im.save(os.path.join(OUT, f"lineup_{cls}.png"))


def helmets():
    cw = 420
    lw, th = 200, 110
    im = Image.new("RGB", (lw + 4 * cw, th + 3 * (cw + 30)), BG)
    d = ImageDraw.Draw(im)
    d.text((20, 14), "Runic class helmets: final look (textured)", font=font(28, True), fill=FG)
    d.text((20, 54), "Generated tiling textures per slot, point-filtered in game; glyph ramp in the class colour, crystals "
                     "in the tier glow. Approved shapes (step 2): Mage B/B/B/A, SpellSword T1-T4, Paladin B x4.",
           font=font(14), fill=DIM)
    man = manifest()
    for t in range(1, 5):
        d.text((lw + (t - 1) * cw + 12, th - 22), TIER_NAME[t], font=font(16, True), fill=FG)
    for r, cls in enumerate(CLASSES):
        y = th + r * (cw + 30)
        d.text((16, y + cw // 2 - 20), cls, font=font(24, True), fill=FG)
        for t in range(1, 5):
            p = os.path.join(CELLS, f"fhelm_{cls}_T{t}.png")
            if os.path.exists(p):
                im.paste(Image.open(p).convert("RGB").resize((cw, cw), Image.LANCZOS), (lw + (t - 1) * cw, y))
            e = man.get(f"{cls}_T{t}_helmet", {})
            d.text((lw + (t - 1) * cw + 10, y + cw + 4), f"{e.get('tris', '?')} tris  " + " / ".join(e.get("slots", [])),
                   font=font(12), fill=DIM)
    im.save(os.path.join(OUT, "helmets_grid.png"))


def closeups():
    cw = 600
    th = 90
    im = Image.new("RGB", (2 * cw, th + 3 * (cw + 34)), BG)
    d = ImageDraw.Draw(im)
    d.text((20, 14), "T4 helmets close up (front 3/4, side)", font=font(28, True), fill=FG)
    d.text((20, 54), "Mage: frost spire crown (A). SpellSword: blade-crested frost-steel helm. Paladin: great-winged mask "
                     "helm (B). Full T4 kit worn; base layer repainted.", font=font(14), fill=DIM)
    for r, cls in enumerate(CLASSES):
        for c, v in enumerate(("front", "side")):
            p = os.path.join(CELLS, f"fclose_{cls}_T4_{v}.png")
            if os.path.exists(p):
                im.paste(Image.open(p).convert("RGB").resize((cw, cw), Image.LANCZOS), (c * cw, th + r * (cw + 34)))
        d.text((12, th + r * (cw + 34) + cw + 6), f"{cls} T4", font=font(16, True), fill=FG)
    im.save(os.path.join(OUT, "t4_closeups.png"))


def dusk():
    p = os.path.join(CELLS, "fdusk_T4.png")
    if not os.path.exists(p):
        return
    src = Image.open(p).convert("RGB")
    im = Image.new("RGB", (src.size[0], src.size[1] + 70), BG)
    im.paste(src, (0, 70))
    d = ImageDraw.Draw(im)
    d.text((20, 12), "Deep North (T4) at dusk: Mage | SpellSword | Paladin", font=font(28, True), fill=FG)
    d.text((20, 46), "Warm low key, cool rim; Eevee + a fog-glow glare pass stands in for the game's bloom. Glyphs glow "
                     "in the class colours, crystals in the T4 ice glow.", font=font(14), fill=DIM)
    im.save(os.path.join(OUT, "dusk_T4.png"))


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    for c in CLASSES:
        lineup(c)
    helmets()
    closeups()
    dusk()
    print("wrote", sorted(f for f in os.listdir(OUT) if f.endswith(".png")))
