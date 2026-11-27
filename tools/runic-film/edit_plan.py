"""The cut, on the music's beat grid (beats.json). Read by edit.py.

Time base: VIDEO BEAT b. Video time of beat b = A.phase + b * beat (140 BPM, 0.4286 s). The opening plays the track from 0 s,
so the opening's beats ARE the track's. At video 22.0 s the battle section of the track (B) crossfades in, offset so its beat
grid continues the opening's: B beat n (track B.phase + n * beat) plays at video beat n + B_SHIFT. The phrase hits of B are
n = 17, 29, 41, 53, 65, 89, 101, 113 (every 12 beats); the title lands on the hard stop at TRACK 243.06 s (B beat ~123).

Segment fields:
  b0, b1          video beats (the first segment starts at video 0)
  src             "shot" (a take's clip), "card" (a still), "black"
  id / file       the shot id (clips/<id>.mp4 + .events.json) / the card image
  sync            list of ways to place the clip, first that works wins:
                    {"event": "cast:Thurisaz", "at": <video beat>}   the event's clip time plays at that beat
                    {"clip": 1.0, "at": <video beat>}                 a clip time plays at that beat
  fadein/fadeout  seconds (through black)
  flash           a white flash decaying over this many seconds at the start (the title slam)
  push            a slow push-in (zoom factor at the end, e.g. 1.05)
Captions: (text lines, style, b0, b1); styles in captions.py.
"""
B_SHIFT = 43          # B beat 0 (track ~190.37 s) plays at video beat 43
XFADE = (22.0, 2.08)  # the music crossfade A -> B: starts at video 22.0 s, lasts until the battle's first beat (b56)
TITLE_TRACK = 243.06  # the hard stop in the track: the title card's first frame
END_BEAT = 196        # the end of the video (video beat), the music fades out over END_FADE seconds before it
END_FADE = 3.0

def n(x): return x + B_SHIFT  # B beat -> video beat

def shot(id, b0, b1, *sync, **kw):
    return dict(src="shot", id=id, b0=b0, b1=b1, sync=list(sync), **kw)

def ev(name, at): return {"event": name, "at": at}
def clip(t, at): return {"clip": t, "at": at}

SEGMENTS = [
    # ---- Act 1: the studio cards, then the cold open on the opening's 3-beat pulse
    dict(src="card", file="tools/_precedent/hallmarks/raven-iron-games.jpg", b0=0, b1=9, fadein=0.5, fadeout=0.5),
    dict(src="card", file="tools/_precedent/hallmarks/thorium-wubarrk-production.jpg", b0=9, b1=18, fadein=0.5, fadeout=0.5),
    shot("S03", 18, 27, clip(0.8, 18), fadein=0.6),
    shot("S04", 27, 33, ev("read", 28.5), clip(0.7, 27)),
    shot("S05", 33, 42, clip(0.8, 33)),
    shot("S06", 42, 51, ev("book", 42.3), clip(0.1, 42), fadeout=0.3),
    dict(src="card", file="media/hype/cards/caption-runes-remember.png", b0=51, b1=56, fadein=0.4, fadeout=0.35),
    # ---- Act 2: the battle (B beats; hits at 17, 29, 41, 53, 65, 89, 101, 113)
    shot("S07", n(13), n(17), clip(1.0, n(13))),
    shot("S08", n(17), n(20), ev("cast:Thurisaz", n(17.05)), clip(1.2, n(17))),
    shot("S09", n(20), n(24), ev("cast:Kenaz", n(20.3)), clip(1.0, n(20))),
    shot("S10", n(24), n(29), ev("cast:Uruz", n(24.3)), clip(1.0, n(24))),
    shot("S11", n(29), n(33), ev("cast:Isa", n(29.05)), clip(1.2, n(29))),
    shot("S12", n(33), n(41), ev("burst", n(35.0)), ev("attack", n(33.6)), clip(0.4, n(33))),
    shot("S13", n(41), n(45), ev("cast:Hagalaz", n(41.0)), clip(0.9, n(41))),
    shot("S14", n(45), n(53), ev("cast:Tiwaz", n(45.3)), clip(0.4, n(45))),
    shot("S15", n(53), n(57), ev("cast:Laguz", n(53.05)), clip(1.0, n(53))),
    shot("S16", n(57), n(65), ev("burst-block", n(61.0)), ev("cast:Mannaz", n(57.3)), clip(0.2, n(57))),
    shot("S17", n(65), n(69), ev("cast:Ehwaz", n(65.1)), clip(1.0, n(65))),
    shot("S18", n(69), n(77), ev("cast:Ingwaz", n(69.17)), clip(0.7, n(69))),   # the blast (cast + 2.5 s) lands on n75
    shot("S19", n(77), n(83), ev("cast:Jera", n(77.3)), clip(0.4, n(77))),
    shot("S20a", n(83), n(84), clip(1.0, n(83))),
    shot("S20b", n(84), n(85), clip(1.0, n(84))),
    shot("S20c", n(85), n(86), clip(1.0, n(85))),
    shot("S20d", n(86), n(87), clip(1.0, n(86))),
    shot("S20e", n(87), n(88), clip(1.0, n(87))),
    shot("S20f", n(88), n(89), clip(1.0, n(88))),
    shot("S21", n(89), n(92), ev("cast:Dagaz", n(89.05)), clip(1.0, n(89))),
    shot("S22", n(92), n(96), clip(1.8, n(92))),
    shot("S22b", n(96), n(101), clip(1.4, n(96))),
    shot("S23", n(101), n(107), ev("cast:Sowilo", n(101.1)), clip(1.2, n(101))),
    shot("S24", n(107), n(113), ev("cast:Wunjo", n(107.3)), clip(0.4, n(107))),
    shot("S25", n(113), n(117), ev("burst", n(115.0)), ev("cast:Thurisaz", n(113.1)), clip(0.4, n(113))),
    shot("S26m", n(117), n(119), clip(1.2, n(117))),
    shot("S26s", n(119), n(121), clip(1.2, n(119))),
    shot("S26p", n(121), "TITLE", clip(1.2, n(121))),
    # ---- Act 3: the title slams in on the hard stop, then the end card
    dict(src="card", file="media/hype/cards/title.png", b0="TITLE", b1=178, flash=0.3, push=1.04, fadeout=0.4),
    dict(src="card", file="media/hype/cards/end.png", b0=178, b1=END_BEAT, fadein=0.6, fadeout=1.5),
]

# Captions: short, in the README's voice, nothing beyond the docs (README.src.md).
CAPTIONS = [
    (["Runes are found, not bought."], "lower", 19, 26.5),
    (["The Runic station", "seven extensions, one per biome"], "lower", 34, 41.5),
    (["Prepare four spells"], "lower", 43.5, 50.5),
    (["FREYR'S AETT"], "freyr", n(17), n(23.5)),
    (["HEIMDALL'S AETT"], "heimdall", n(29), n(32.8)),
    (["Carve a rune into your steel"], "lower", n(36), n(40.8)),
    (["TYR'S AETT"], "tyr", n(45), n(50)),
    (["Each rune moves its own way"], "lower", n(83), n(88.8)),
    (["SPELLSWORD"], "class", n(117), n(118.9)),
    (["MAGE"], "class", n(119), n(120.9)),
    (["PALADIN"], "class", n(121), n(122.9)),
]
# S26 clips in the order of the CAPTIONS above: SpellSword first, then Mage, then Paladin.
for seg, sid in zip([s for s in SEGMENTS if s.get("id", "").startswith("S26")], ["S26s", "S26m", "S26p"]):
    seg["id"] = sid
