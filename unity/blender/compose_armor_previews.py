#!/usr/bin/env python3
# compose_armor_previews.py - lays render_armor_previews.py's cells out into the labelled preview sheets.
#
#   python3 unity/blender/compose_armor_previews.py [previews_dir]      (system python with Pillow)
#
# Writes: helmets_grid.png (3 classes x 4 tiers, 3/4 view), helmets_matcap_wire.png (the same, matcap + wireframe),
# lineup_<Class>.png (4 tiers, front 3/4 over back 3/4, on the vanilla body + the tier's vanilla base layer).

import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(sys.argv[1]) if len(sys.argv) > 1 else os.path.join(os.path.dirname(HERE), "previews", "armor")
CELLS = os.path.join(OUT, "_cells")
CLASSES = ["Mage", "SpellSword", "Paladin"]
TIER_NAME = {1: "T1  Black Forest - Swamp", 2: "T2  Mountains - Plains", 3: "T3  Mistlands - Ashlands", 4: "T4  Deep North"}
CLASS_SUB = {"Mage": "light - circlet & hood plates, focus crystals",
             "SpellSword": "medium - the carved blade, half-plate",
             "Paladin": "heavy - great helm, big pauldrons"}
BG = (12, 13, 15)
FG = (226, 222, 214)
DIM = (150, 146, 140)


def font(size, bold=False):
    for p in (f"/usr/share/fonts/TTF/DejaVuSans{'-Bold' if bold else ''}.ttf",
              f"/usr/share/fonts/liberation/LiberationSans-{'Bold' if bold else 'Regular'}.ttf"):
        if os.path.exists(p):
            return ImageFont.truetype(p, size)
    return ImageFont.load_default()


def manifest():
    p = os.path.join(HERE, "armor_attach.json")
    return json.load(open(p)) if os.path.exists(p) else {}


def wrap(text, width):
    words, lines, cur = text.split(), [], ""
    for w in words:
        if len(cur) + len(w) + 1 > width:
            lines.append(cur)
            cur = w
        else:
            cur = (cur + " " + w).strip()
    if cur:
        lines.append(cur)
    return lines


def grid(prefix, name, title, note):
    man = manifest()
    cw = ch = 420
    lw, th, cap = 210, 92, 40
    W, H = lw + 4 * cw, th + 3 * (ch + cap) + 36
    im = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(im)
    d.text((24, 18), title, font=font(30, True), fill=FG)
    for k, line in enumerate(wrap(note, 190)[:2]):
        d.text((24, 52 + 19 * k), line, font=font(15), fill=DIM)
    for t in range(1, 5):
        d.text((lw + (t - 1) * cw + 12, th - 6), TIER_NAME[t], font=font(17, True), fill=FG)
    for r, cls in enumerate(CLASSES):
        y = th + 18 + r * (ch + cap)
        d.text((16, y + ch // 2 - 30), cls, font=font(26, True), fill=FG)
        sub = CLASS_SUB[cls].split(" - ")
        d.text((16, y + ch // 2 + 6), sub[0], font=font(15), fill=DIM)
        d.text((16, y + ch // 2 + 26), sub[1][:24], font=font(13), fill=DIM)
        if len(sub[1]) > 24:
            d.text((16, y + ch // 2 + 44), sub[1][24:].strip(), font=font(13), fill=DIM)
        for t in range(1, 5):
            p = os.path.join(CELLS, f"{prefix}_{cls}_T{t}.png")
            x = lw + (t - 1) * cw
            if os.path.exists(p):
                im.paste(Image.open(p).convert("RGB").resize((cw, ch), Image.LANCZOS), (x, y))
            e = man.get(f"{cls}_T{t}_helmet")
            if e:
                d.text((x + 12, y + ch + 6), f"{e['tris']} tris   {' / '.join(e['slots'])}", font=font(14), fill=DIM)
    im.save(os.path.join(OUT, name))
    print("wrote", os.path.join(OUT, name), im.size)


def lineup(cls):
    man = manifest()
    cw, ch = 400, 714
    th = 100
    W, H = 4 * cw, th + 2 * ch + 60
    im = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(im)
    d.text((20, 16), f"{cls}: rigid kit by tier", font=font(30, True), fill=FG)
    d.text((20, 56), f"{CLASS_SUB[cls]}. Front 3/4 (top), back 3/4 (bottom). Base layer = the tier's vanilla chest + legs in "
                     f"their real game textures (body composite as Custom/Player draws it); our plates still clay.",
           font=font(14), fill=DIM)
    for t in range(1, 5):
        x = (t - 1) * cw
        d.text((x + 14, th - 22), TIER_NAME[t], font=font(17, True), fill=FG)
        for k, view in enumerate(("front", "back")):
            p = os.path.join(CELLS, f"lineup_{cls}_T{t}_{view}.png")
            if os.path.exists(p):
                im.paste(Image.open(p).convert("RGB").resize((cw, ch), Image.LANCZOS), (x, th + k * ch))
        kit = [v for k2, v in man.items() if not k2.startswith("_") and v.get("class") == cls and v.get("tier") == t
               and not v.get("part", "").startswith("helmet_") and not v.get("part", "").endswith("_v1")]
        tot = sum(v["tris"] for v in kit)
        d.text((x + 14, th + 2 * ch + 10), f"kit {tot} tris, {len(kit)} pieces", font=font(15), fill=DIM)
        d.text((x + 14, th + 2 * ch + 32), ", ".join(sorted(v["part"] for v in kit)), font=font(12), fill=DIM)
    im.save(os.path.join(OUT, f"lineup_{cls}.png"))
    print("wrote", os.path.join(OUT, f"lineup_{cls}.png"), im.size)


REDO_ROWS = [("Mage", 1), ("Mage", 2), ("Paladin", 1), ("Paladin", 2), ("Paladin", 3), ("Paladin", 4)]


def redo_grid(prefix, name, title, note):
    man = manifest()
    cw = ch = 470
    lw, th, cap = 200, 132, 100
    W, H = lw + 2 * cw + 20, th + len(REDO_ROWS) * (ch + cap) + 20
    im = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(im)
    d.text((24, 16), title, font=font(28, True), fill=FG)
    for k, line in enumerate(wrap(note, 120)):
        d.text((24, 54 + 18 * k), line, font=font(15), fill=DIM)
    for c, v in enumerate(("A", "B")):
        d.text((lw + c * cw + 14, th - 8), f"Variant {v}", font=font(20, True), fill=FG)
    for r, (cls, t) in enumerate(REDO_ROWS):
        y = th + 22 + r * (ch + cap)
        d.text((14, y + 150), cls, font=font(26, True), fill=FG)
        d.text((14, y + 186), TIER_NAME[t].split("  ")[0], font=font(24, True), fill=FG)
        d.text((14, y + 220), TIER_NAME[t].split("  ")[1], font=font(14), fill=DIM)
        for c, v in enumerate(("A", "B")):
            x = lw + c * cw
            p = os.path.join(CELLS, f"{prefix}_{cls}_T{t}_{v}.png")
            if os.path.exists(p):
                im.paste(Image.open(p).convert("RGB").resize((cw, ch), Image.LANCZOS), (x, y))
            e = man.get(f"{cls}_T{t}_helmet_{v}")
            chosen = man.get(f"{cls}_T{t}_helmet", {})
            if e is None and chosen.get("chosen_variant") == v:
                e = dict(chosen)
                e["concept"] = "CHOSEN. " + e.get("concept", "")
            if e:
                d.text((x + 10, y + ch + 4), f"{cls} T{t} {v}: {e['tris']} tris", font=font(14, True), fill=FG)
                d.text((x + 215, y + ch + 6), " / ".join(e["slots"]), font=font(12), fill=DIM)
                for k, line in enumerate(wrap(e.get("concept", ""), 62)[:4]):
                    d.text((x + 10, y + ch + 24 + 17 * k), line, font=font(13), fill=DIM)
    im.save(os.path.join(OUT, name))
    print("wrote", os.path.join(OUT, name), im.size)


def m34_grid(prefix, fam_prefix, name, title, note):
    """Mage T3/T4 redo: rows T3, T4 x columns A, B, with the chosen T1 B and T2 B small at the side (family check)."""
    man = manifest()
    cw = ch = 470
    side = 250
    lw, th, cap = 150, 132, 100
    W, H = lw + 2 * cw + side + 30, th + 2 * (ch + cap) + 20
    im = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(im)
    d.text((24, 16), title, font=font(28, True), fill=FG)
    for k, line in enumerate(wrap(note, 140)[:3]):
        d.text((24, 54 + 18 * k), line, font=font(15), fill=DIM)
    for c, v in enumerate(("A", "B")):
        d.text((lw + c * cw + 14, th - 8), f"Variant {v}", font=font(20, True), fill=FG)
    d.text((lw + 2 * cw + 24, th - 8), "Family (chosen)", font=font(17, True), fill=FG)
    for r, t in enumerate((3, 4)):
        y = th + 22 + r * (ch + cap)
        d.text((14, y + 170), f"Mage T{t}", font=font(24, True), fill=FG)
        d.text((14, y + 204), TIER_NAME[t].split("  ")[1], font=font(13), fill=DIM)
        for c, v in enumerate(("A", "B")):
            x = lw + c * cw
            p = os.path.join(CELLS, f"{prefix}_Mage_T{t}_{v}.png")
            if os.path.exists(p):
                im.paste(Image.open(p).convert("RGB").resize((cw, ch), Image.LANCZOS), (x, y))
            e = man.get(f"Mage_T{t}_helmet_{v}")
            if e:
                d.text((x + 10, y + ch + 4), f"Mage T{t} {v}: {e['tris']} tris", font=font(14, True), fill=FG)
                d.text((x + 200, y + ch + 6), " / ".join(e["slots"]), font=font(12), fill=DIM)
                for k, line in enumerate(wrap(e.get("concept", ""), 64)[:5]):
                    d.text((x + 10, y + ch + 22 + 16 * k), line, font=font(13), fill=DIM)
    for k, t in enumerate((1, 2)):
        x, y = lw + 2 * cw + 20, th + 22 + k * (side + 70)
        p = os.path.join(CELLS, f"{fam_prefix}_Mage_T{t}.png")
        if os.path.exists(p):
            im.paste(Image.open(p).convert("RGB").resize((side, side), Image.LANCZOS), (x, y))
        d.text((x + 6, y + side + 4), f"Mage T{t} (B, approved)", font=font(13, True), fill=FG)
    im.save(os.path.join(OUT, name))
    print("wrote", os.path.join(OUT, name), im.size)


def t4fix_sheet():
    rep_path = os.path.join(HERE, "out", "armor", "t4fix_report.json")
    rep = json.load(open(rep_path)) if os.path.exists(rep_path) else {}
    cw, ch = 300, 536
    lw, th, cap = 170, 118, 64
    W, H = lw + 4 * cw + 30, th + 3 * (ch + cap) + 10
    im = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(im)
    d.text((20, 14), "T4 plate fix: option A (keep the Deep North base) | option B (slimmer base)", font=font(26, True),
           fill=FG)
    for k, line in enumerate(wrap("Owner 2026-11-17: 'fix t4 plates'. Both options use the strict fit (the vanilla base "
                                  "layer fully cleared, longer reach). Numbers = triangle pairs intersecting in the bind "
                                  "pose, plates vs base layer / vs body, with today's T4 plates for comparison. Base "
                                  "layer in grey-brown; the T4 helmet as it stands (Mage: crown variant A).", 170)):
        d.text((20, 50 + 18 * k), line, font=font(14), fill=DIM)
    heads = ["A  front 3/4", "A  back 3/4", "B  front 3/4", "B  back 3/4"]
    for c, hname in enumerate(heads):
        d.text((lw + c * cw + 10, th - 18), hname, font=font(16, True), fill=FG)
    for r, cls in enumerate(CLASSES):
        y = th + 6 + r * (ch + cap)
        cur, a, b = rep.get(f"{cls} current", {}), rep.get(f"{cls} A", {}), rep.get(f"{cls} B", {})
        d.text((12, y + 200), cls, font=font(22, True), fill=FG)
        d.text((12, y + 232), f"today: {cur.get('base', '?')} / {cur.get('body', '?')}", font=font(13), fill=DIM)
        for c, (opt, view) in enumerate((("A", "front"), ("A", "back"), ("B", "front"), ("B", "back"))):
            p = os.path.join(CELLS, f"t4fix_{cls}_{opt}_{view}.png")
            if os.path.exists(p):
                im.paste(Image.open(p).convert("RGB").resize((cw, ch), Image.LANCZOS), (lw + c * cw, y))
        for c, (opt, e) in enumerate((("A", a), ("B", b))):
            x0 = lw + 2 * c * cw + 10
            base = " + ".join(e.get("base_layer", []))
            d.text((x0, y + ch + 6), f"Option {opt}: base {e.get('base', '?')} / body {e.get('body', '?')} pairs",
                   font=font(14, True), fill=FG)
            d.text((x0, y + ch + 26), base, font=font(12), fill=DIM)
    im.save(os.path.join(OUT, "t4_plates_fix.png"))
    print("wrote", os.path.join(OUT, "t4_plates_fix.png"), im.size)


def bracer_sheet():
    import json as _json
    man = manifest()
    cw, ch_full, ch_close = 280, 500, 280
    th = 110
    W = 8 * cw
    H = th + ch_full + ch_close + 70
    im = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(im)
    d.text((20, 14), "SpellSword T4 bracers: before (left) | the bracer fix (right)", font=font(24, True), fill=FG)
    o, n = man.get("SpellSword_T4_bracer_l_v2", {}), man.get("SpellSword_T4_bracer_l", {})
    ob, nb = o.get("bind_pose_overlaps", {}), n.get("bind_pose_overlaps", {})
    note = (f"Owner 2026-11-17: 'fix t4 bracers'. Before: {o.get('tris', '?')} tris each, base pairs per bracer "
            f"{ob.get('chest', 0) + ob.get('legs', 0)} (inflated over the Deep North Medium base's elbow cuff). After: "
            f"{n.get('tris', '?')} tris each, {nb.get('chest', 0) + nb.get('legs', 0)} base pairs: a hinged frost-steel shell "
            "of three lames below the cuff, leather straps inside, rune ridge between glowing grooves, flared rims, ice stone. "
            "Base layer textured as in game; our pieces still clay.")
    for k, line in enumerate(wrap(note, 150)[:3]):
        d.text((20, 44 + 17 * k), line, font=font(13), fill=DIM)
    col = 0
    for ver, lab in (("old", "before"), ("new", "after")):
        for view in ("front", "back"):
            for shot, hh, y in (("full", ch_full, th), ("close", ch_close, th + ch_full + 30)):
                p = os.path.join(CELLS, f"ssbracer_{ver}_{view}_{shot}.png")
                if os.path.exists(p):
                    im.paste(Image.open(p).convert("RGB").resize((cw, hh), Image.LANCZOS), (col * cw, y))
            d.text((col * cw + 8, th + ch_full + 6), f"{lab}: {view}", font=font(14, True), fill=FG)
            col += 1
        col += 2 if ver == "old" and False else 0
    im = im.crop((0, 0, 4 * cw, H))
    im.save(os.path.join(OUT, "spellsword_t4_bracers.png"))
    print("wrote", os.path.join(OUT, "spellsword_t4_bracers.png"), im.size)


def vanilla_sheet():
    cells = [("clay (how the stage-1 lineups showed it)", "vanilla_bronze_clay.png"),
             ("textured: front 3/4", "vanilla_bronze_front.png"), ("side", "vanilla_bronze_side.png"),
             ("back 3/4", "vanilla_bronze_back.png")]
    cw, ch, th = 400, 714, 130
    im = Image.new("RGB", (4 * cw, th + ch + 40), BG)
    d = ImageDraw.Draw(im)
    d.text((20, 14), "Method check: plain vanilla Bronze set (ArmorBronzeChest + ArmorBronzeLegs), no plates", font=font(24, True),
           fill=FG)
    note = ("Most of a Valheim chest/legs armour is a texture on the player's own body: VisEquipment copies the item's "
            "m_armorMaterial _ChestTex/_LegsTex (+ bump, metal) onto the body material (VisEquipment.cs:1041-1045, "
            "1122-1126) and Custom/Player blends skin -> chest (by _ChestTex.a) -> legs (by _LegsTex.a) in the body UV0. "
            "Reproduced here offline from the 1.0.21 client bundle: the bronze scale vest, leather tunic, green trousers "
            "and bronze-plated boots and bracers are the in-game look. _SkinColor is player-chosen (a mid tone here).")
    for k, line in enumerate(wrap(note, 175)):
        d.text((20, 50 + 17 * k), line, font=font(13), fill=DIM)
    for i, (lab, f) in enumerate(cells):
        p = os.path.join(CELLS, f)
        if os.path.exists(p):
            im.paste(Image.open(p).convert("RGB").resize((cw, ch), Image.LANCZOS), (i * cw, th))
        d.text((i * cw + 12, th + ch + 10), lab, font=font(15, True), fill=FG)
    im.save(os.path.join(OUT, "vanilla_base_check.png"))
    print("wrote", os.path.join(OUT, "vanilla_base_check.png"))


if __name__ == "__main__":
    vanilla_sheet()
    t4fix_sheet()
    m34_grid("redo", "helm", "mage_t3t4_redo_grid.png", "Mage T3-T4 redo: caster crowns, variants A | B (stage 1)",
             "Owner 2026-11-17: 'redo mage t3 t4'. Crowns continuing T1 B (root crown) and T2 B (veiled iron crown), "
             "shown small on the right for the family check. 3/4 view on the vanilla head, hide hair. Clay colours: "
             "metal by tier, Fur/cloth mid-grey, Mail dark; Glyph violet, Crystal = tier glow (ember T3, ice T4).")
    m34_grid("redomatcap", "matcap", "mage_t3t4_redo_matcap.png", "Mage T3-T4 redo: matcap + wireframe",
             "Same views, neutral matcap with the triangle wireframe.")
    redo_grid("redo", "helmets_redo_grid.png", "Helmet redo: Mage T1-T2, Paladin T1-T4, variants A | B (stage 1: form)",
              "Owner review 2026-11-17: 'change the 2 mage helmets and the paladin helmets try again entirely'. "
              "3/4 view on the vanilla head (hide hair). Clay colours: metal by tier, Gilt = gold, Bone, Wood, "
              "Leather, Fur, Mail = dark metal; Glyph glows in the class colour, Crystal in the tier glow. "
              "Pick one per row; the first pass is kept as helmets_grid_v1.png.")
    redo_grid("redomatcap", "helmets_redo_matcap.png", "Helmet redo: matcap + wireframe",
              "Same views, neutral matcap with the triangle wireframe, to judge form and topology.")
    grid("helm", "helmets_chosen_grid.png", "Runic class helmets as chosen (stage 1: form)",
         "The line-up as approved 2026-11-17: Mage T1 B, T2 B, T3 B, T4 A; SpellSword T1-T4 as modelled; Paladin "
         "T1-T4 B. 3/4 view on the vanilla head. Clay colours: metal per tier, Gilt gold, Bone, Wood, Leather, Fur "
         "mid-grey, Mail dark; glow = Glyph (class colour) and Crystal (tier glow).")
    grid("matcap", "helmets_chosen_matcap.png", "Runic class helmets as chosen: matcap + wireframe",
         "Same views, neutral matcap with the triangle wireframe, to judge form and topology.")
    for c in CLASSES:
        lineup(c)
