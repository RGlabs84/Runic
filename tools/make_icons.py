#!/usr/bin/env python3
"""
Builds every Runic icon from the five source paintings in Assets/Icons/.

  python3 -I tools/make_icons.py          (run from the project root)

Inputs  (1024x1024 PNGs, item ones with real alpha):
  icon_1_standing_stone.png  mod icon (opaque)
  icon_2_blank_tablet.png    tablet with an EMPTY recessed panel
  icon_3_grimoire.png        spellbook
  icon_4_stone_shard.png     shard with a neutral white vein
  icon_5_workstation.png     Runic station
Outputs:
  HexiumDist/icon.png                       256x256 mod icon (Thunderstore/Hexium size)
  Assets/Icons/generated/spellbook.png      128x128
  Assets/Icons/generated/tablet_<Rune>.png  128x128 x24 - the exact in-game glyph carved and lit in its aett colour
  Assets/Icons/generated/shard_T<n>.png     128x128 x8  - vein recoloured per biome tier
  Assets/Icons/generated/station.png        128x128
  Assets/Icons/generated/station_ext<2-8>.png 128x128 x7 - from renders of OUR textured extension models:
      blender ... unity/blender/make_station.py -- ext2 ext3 ext4 ext5 ext6 ext7 ext8 --no-export --icons unity/previews/station/icons/raw
      python3 -I tools/make_icons.py --station-ext     (also writes unity/previews/station/icons_sheet.png)
The glyphs come from Core/Vfx/RuneGlyphs.cs via tools/glyphrender (dotnet), so they always match the game.
"""
import os
import subprocess
import sys
import tempfile

import numpy as np
from PIL import Image, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "Assets", "Icons")
OUT = os.path.join(SRC, "generated")
ICON = 128

# Futhark order = atlas order = Core/Vfx/RuneGlyphs.Order
RUNES = ["Fehu", "Uruz", "Thurisaz", "Ansuz", "Raidho", "Kenaz", "Gebo", "Wunjo",
         "Hagalaz", "Nauthiz", "Isa", "Jera", "Eihwaz", "Perthro", "Algiz", "Sowilo",
         "Tiwaz", "Berkano", "Ehwaz", "Mannaz", "Laguz", "Ingwaz", "Dagaz", "Othala"]
AETT = {r: ("Freyr" if i < 8 else "Heimdall" if i < 16 else "Tyr") for i, r in enumerate(RUNES)}
# Brighter than the in-game additive colours (Core/Vfx/RuneVisuals) because an icon is not additive.
AETT_RGB = {"Freyr": (255, 205, 70), "Heimdall": (120, 200, 255), "Tyr": (235, 60, 45)}

# Biome tier colours for the shard vein (T1 Meadows .. T8 Deep North).
TIER_RGB = {1: (200, 235, 70), 2: (40, 150, 75), 3: (140, 120, 55), 4: (140, 175, 255),
            5: (250, 200, 60), 6: (175, 105, 245), 7: (255, 100, 30), 8: (90, 245, 215)}


def load(name):
    return Image.open(os.path.join(SRC, name)).convert("RGBA")


def save_icon(img, name, size=ICON):
    os.makedirs(OUT, exist_ok=True)
    img.resize((size, size), Image.LANCZOS).save(os.path.join(OUT, name), optimize=True)


def glyph_masks(cell=256):
    """Renders the in-game atlas with tools/glyphrender and returns {rune: alpha float array}."""
    with tempfile.TemporaryDirectory() as tmp:
        raw = os.path.join(tmp, "atlas.rgba")
        proj = os.path.join(ROOT, "tools", "glyphrender")
        subprocess.run(["dotnet", "run", "--project", proj, "-c", "Release", "--", raw, str(cell)],
                       check=True, capture_output=True)
        data = np.frombuffer(open(raw, "rb").read(), dtype=np.uint8)
    w = h = cell * 5
    atlas = data.reshape(h, w, 4)
    masks = {}
    for i, r in enumerate(RUNES):
        cx, cy = (i % 5) * cell, (i // 5) * cell
        masks[r] = atlas[cy:cy + cell, cx:cx + cell, 3].astype(np.float32) / 255.0
    return masks


def make_tablets(masks):
    base = load("icon_2_blank_tablet.png")
    arr = np.asarray(base).astype(np.float32)
    inside = arr[..., 3] / 255.0
    # The recessed panel in this painting: centre ~ (492, 565), ~330 px tall, leaning with the slab.
    centre, height, lean = (490, 568), 560, -7.0
    for rune in RUNES:
        a = masks[rune]
        # Split the rasteriser's alpha into ink (the cut) and halo (the glow) - ink is the solid core.
        ink = np.clip((a - 0.55) / 0.45, 0, 1)
        halo = a
        g_ink = Image.fromarray((ink * 255).astype(np.uint8)).resize((height, height), Image.LANCZOS).rotate(lean, Image.BICUBIC, expand=True)
        g_halo = Image.fromarray((halo * 255).astype(np.uint8)).resize((height, height), Image.LANCZOS).rotate(lean, Image.BICUBIC, expand=True)
        g_halo = g_halo.filter(ImageFilter.GaussianBlur(10))

        def place(mask_img, dx=0, dy=0):
            canvas = Image.new("L", base.size, 0)
            canvas.paste(mask_img, (centre[0] - mask_img.width // 2 + dx, centre[1] - mask_img.height // 2 + dy))
            return np.asarray(canvas).astype(np.float32) / 255.0 * inside

        ink_m, shadow_m, halo_m = place(g_ink), place(g_ink, 5, 6), place(g_halo)
        col = np.array(AETT_RGB[AETT[rune]], dtype=np.float32)
        rgb = arr[..., :3].copy()
        rgb *= (1 - 0.55 * shadow_m)[..., None]                 # the cut's shadow on the lower-right lip
        rgb = rgb * (1 - 0.85 * ink_m)[..., None] + col * (0.85 * ink_m)[..., None]   # lit groove
        rgb += col * (0.6 * halo_m)[..., None]                # glow spilling onto the stone
        out = np.dstack([np.clip(rgb, 0, 255), arr[..., 3]]).astype(np.uint8)
        save_icon(Image.fromarray(out, "RGBA"), f"tablet_{rune}.png")


def make_shards():
    base = np.asarray(load("icon_4_stone_shard.png")).astype(np.float32)
    rgb, alpha = base[..., :3], base[..., 3]
    lum = rgb.mean(axis=2) / 255.0
    sat = (rgb.max(axis=2) - rgb.min(axis=2)) / 255.0
    # The vein is the bright, slightly blue-white band; the stone body is mid grey.
    vein = np.clip((lum - 0.68) / 0.22, 0, 1) * np.clip(1 - sat * 3, 0, 1)
    vein = np.asarray(Image.fromarray((vein * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(2))).astype(np.float32) / 255.0
    for tier, c in TIER_RGB.items():
        col = np.array(c, dtype=np.float32)
        tinted = rgb * (1 - 0.12) + (rgb * col / 255.0) * 0.12              # a whisper of tier colour on the stone
        lit = np.clip(lum[..., None] * col * 1.25 + 30 * vein[..., None], 0, 255)
        out_rgb = tinted * (1 - vein[..., None]) + lit * vein[..., None]
        out = np.dstack([np.clip(out_rgb, 0, 255), alpha]).astype(np.uint8)
        save_icon(Image.fromarray(out, "RGBA"), f"shard_T{tier}.png")


# ------------------------------------------------------------------------------------------ station extensions

STATION_RAW = os.path.join(ROOT, "unity", "previews", "station", "icons", "raw")
STATION_SHEET = os.path.join(ROOT, "unity", "previews", "station", "icons_sheet.png")
EXT_NAMES = {2: "Carving Block", 3: "Hide Stretcher", 4: "Frost Whetstone", 5: "Linen Scroll Rack",
             6: "Galdr Lectern", 7: "Ember Reliquary", 8: "Northern Rune Loom"}
OUTLINE_RGB = (36, 28, 21)    # the dark brown edge of station.png (mean of its soft alpha edge)


def ext_icon(raw):
    """One build-menu icon from a 512 px transparent render of OUR textured model (make_station.py --icons): framed
    tight like station.png (about 112 of 128 px), a touch brighter and warmer so it sits beside the painted icons, a 1 px
    dark outline and a soft drop shadow so it reads on Valheim's dark UI. Worked at 4x, then reduced."""
    im = Image.open(raw).convert("RGBA")
    im = im.crop(im.getbbox())
    big = ICON * 4
    fit = 112 * 4
    scale = fit / max(im.size)
    im = im.resize((max(1, round(im.width * scale)), max(1, round(im.height * scale))), Image.LANCZOS)
    a = np.asarray(im).astype(np.float32)
    rgb, alpha = a[..., :3] / 255.0, a[..., 3]
    rgb = np.clip(rgb, 0, 1) ** (1 / 1.12)                              # lift the Blender midtones a little
    grey = rgb.mean(axis=2, keepdims=True)
    rgb = np.clip(grey + (rgb - grey) * 1.12, 0, 1)                    # and a little colour
    obj = Image.fromarray(np.dstack([rgb * 255, alpha]).astype(np.uint8), "RGBA")
    canvas = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    ox, oy = (big - obj.width) // 2, (big - obj.height) // 2
    mask = Image.new("L", (big, big), 0)
    mask.paste(obj.getchannel("A"), (ox, oy))
    shadow = mask.filter(ImageFilter.GaussianBlur(6)).point(lambda v: int(v * 0.45))
    shadow_layer = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    shadow_layer.putalpha(Image.new("L", (big, big), 0))
    shadow_layer.paste(Image.new("RGBA", (big, big), (10, 8, 6, 255)), (6, 8), shadow)
    outline = mask.filter(ImageFilter.MaxFilter(9)).point(lambda v: int(v * 0.9))
    outline_layer = Image.new("RGBA", (big, big), OUTLINE_RGB + (0,))
    outline_layer.putalpha(outline)
    canvas = Image.alpha_composite(canvas, shadow_layer)
    canvas = Image.alpha_composite(canvas, outline_layer)
    canvas.alpha_composite(obj, (ox, oy))
    return canvas.resize((ICON, ICON), Image.LANCZOS)


def make_station_ext_icons():
    """Assets/Icons/generated/station_ext<tier>.png for T2..T8, and the contact sheet of all 8 build-menu icons."""
    os.makedirs(OUT, exist_ok=True)
    icons = [("Runic Station", Image.open(os.path.join(OUT, "station.png")).convert("RGBA"))]
    for tier in range(2, 9):
        raw = os.path.join(STATION_RAW, f"Runic_Station_Ext{tier}.png")
        if not os.path.exists(raw):
            raise SystemExit(f"missing {raw}: run make_station.py --icons {STATION_RAW} first")
        icon = ext_icon(raw)
        icon.save(os.path.join(OUT, f"station_ext{tier}.png"), optimize=True)
        icons.append((f"T{tier} {EXT_NAMES[tier]}", icon))
    contact_sheet(icons)
    print("station extension icons written to", OUT, "; sheet", STATION_SHEET)


def contact_sheet(icons):
    """Real size (as the build menu shows them, on its dark panel) and 4x (nearest, every pixel visible)."""
    from PIL import ImageDraw
    n, pad = len(icons), 16
    cell4 = ICON * 4
    w = pad + n * (cell4 + pad)
    h = 40 + ICON + 2 * pad + cell4 + 2 * pad + 30
    sheet = Image.new("RGBA", (w, h), (34, 30, 26, 255))
    d = ImageDraw.Draw(sheet)
    d.text((pad, 10), "Runic build-menu icons: real size (128 px) on a dark panel, then 4x", fill=(230, 220, 200, 255))
    for i, (label, icon) in enumerate(icons):
        x = pad + i * (cell4 + pad)
        slot = Image.new("RGBA", (ICON + 8, ICON + 8), (52, 46, 40, 255))
        sheet.alpha_composite(slot, (x, 36))
        sheet.alpha_composite(icon, (x + 4, 40))
        y4 = 40 + ICON + 2 * pad
        sheet.alpha_composite(Image.new("RGBA", (cell4, cell4), (60, 54, 48, 255)), (x, y4))
        sheet.alpha_composite(icon.resize((cell4, cell4), Image.NEAREST), (x, y4))
        d.text((x, y4 + cell4 + 8), label, fill=(230, 220, 200, 255))
    sheet.convert("RGB").save(STATION_SHEET, optimize=True)


def main():
    if "--station-ext" in sys.argv:          # only the extension icons (needs make_station.py --icons renders)
        make_station_ext_icons()
        return
    os.makedirs(OUT, exist_ok=True)
    # Mod icon: 256x256, opaque.
    dist = os.path.join(ROOT, "HexiumDist")
    os.makedirs(dist, exist_ok=True)
    Image.open(os.path.join(SRC, "icon_1_standing_stone.png")).convert("RGB").resize((256, 256), Image.LANCZOS) \
        .save(os.path.join(dist, "icon.png"), optimize=True)
    save_icon(load("icon_3_grimoire.png"), "spellbook.png")
    save_icon(load("icon_5_workstation.png"), "station.png")
    make_shards()
    make_tablets(glyph_masks())
    print("icons written to", OUT, "and HexiumDist/icon.png")


if __name__ == "__main__":
    sys.exit(main())
