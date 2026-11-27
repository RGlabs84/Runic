#!/usr/bin/env python3
"""Renders the caption overlays (edit_plan.CAPTIONS) as transparent 1920x1080 PNGs in media/hype/cards/captions/.

Cinzel (the system's /usr/share/fonts/noclip/Cinzel-Variable.ttf), a soft dark halo for legibility over any frame.
Styles: lower (lower third, white), freyr / heimdall / tyr (the aett's colours, README "THE THREE AETTIR"), class (large).
Every caption picture is regenerated on every run (FACTS: cached caption pictures go stale when a caption is removed).
"""
import glob, os, sys
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
MOD = os.path.abspath(os.path.join(HERE, "..", ".."))
OUT = os.path.join(MOD, "media", "hype", "cards", "captions")
FONT = "/usr/share/fonts/noclip/Cinzel-Variable.ttf"
W, H = 1920, 1080
STYLES = {
    #            size  colour            y-centre  weight (variable-font axis)
    "lower":    (54,  (238, 242, 244),  880,      500),
    "freyr":    (78,  (232, 196, 92),   880,      700),   # gold
    "heimdall": (78,  (176, 226, 255),  880,      700),   # ice-blue
    "tyr":      (78,  (226, 82, 64),    880,      700),   # crimson
    "class":    (96,  (240, 244, 246),  870,      800),
}

def font(size, weight):
    f = ImageFont.truetype(FONT, size)
    try:
        f.set_variation_by_axes([weight])
    except Exception:
        pass
    return f

def render(lines, style, path):
    size, colour, yc, weight = STYLES[style]
    f = font(size, weight)
    small = font(int(size * 0.62), max(400, weight - 200))
    fonts = [f] + [small] * (len(lines) - 1)
    heights = [fo.getbbox(l)[3] - fo.getbbox(l)[1] for fo, l in zip(fonts, lines)]
    gap = int(size * 0.32)
    total = sum(heights) + gap * (len(lines) - 1)
    y = yc - total // 2
    text = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    halo = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    dt, dh = ImageDraw.Draw(text), ImageDraw.Draw(halo)
    for fo, l, h in zip(fonts, lines, heights):
        bb = fo.getbbox(l)
        x = (W - (bb[2] - bb[0])) // 2 - bb[0]
        col = colour if fo is f else (225, 230, 232)
        dh.text((x, y - bb[1]), l, font=fo, fill=(0, 0, 0, 235), stroke_width=6, stroke_fill=(0, 0, 0, 235))
        dt.text((x, y - bb[1]), l, font=fo, fill=col + (255,))
        y += h + gap
    halo = halo.filter(ImageFilter.GaussianBlur(14))
    # A faint glow of the text's own colour for the aett titles.
    if style in ("freyr", "heimdall", "tyr", "class"):
        glow = text.filter(ImageFilter.GaussianBlur(10))
        halo = Image.alpha_composite(halo, glow)
    Image.alpha_composite(halo, text).save(path)

def main():
    sys.path.insert(0, HERE)
    import edit_plan
    os.makedirs(OUT, exist_ok=True)
    for old in glob.glob(os.path.join(OUT, "cap-*.png")):
        os.remove(old)
    for i, (lines, style, b0, b1) in enumerate(edit_plan.CAPTIONS):
        render(lines, style, os.path.join(OUT, f"cap-{i:02d}.png"))
    print(f"{len(edit_plan.CAPTIONS)} captions in {OUT}")

if __name__ == "__main__":
    main()
