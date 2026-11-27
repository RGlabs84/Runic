#!/usr/bin/env python3
"""Writes shots.json, the film driver's shot list (RunicFilm reads it at start; a camera path changes with no rebuild).

Stage coordinates: x = right of the action axis (the SUN is on the -x side, so a camera at x < 0 sees lit faces), y = up from
the stage's ground, z = along the action axis (hero -> foes). Anchors: ["stage"|"hero"|"foeN"|"weapon"|"left", x, y, z].
Every spell is taken from Core/Runes.cs; the draft numbers are media/hype/SHOTS-DRAFT.md's.
Run:  python3 make_shots.py   (writes shots.json beside it)
"""
import json, os

def K(t, pos, look, fov=45, roll=0):
    return {"t": t, "pos": pos, "look": look, "fov": fov, "roll": roll}
def S(x, y, z): return ["stage", x, y, z]
def H(x, y, z): return ["hero", x, y, z]
def F(i, x, y, z): return ["foe%d" % i, x, y, z]
def W(x, y, z): return ["weapon", x, y, z]
def LH(x, y, z): return ["left", x, y, z]
def cast(t, rune, at="foe0"): return {"t": t, "do": "cast", "rune": rune, "at": at}
def attack(t, at="foe0"): return {"t": t, "do": "attack", "at": at}
def foe(prefab, at, hp=0, awake=0.0, count=1, spread=1.6, level=1):
    return {"prefab": prefab, "at": at, "hp": hp, "awake": awake, "count": count, "spread": spread, "level": level}

stages = {
    # Act 1: a Black Forest clearing at twilight for the rune stone.
    "forest":  {"biome": "BlackForest", "flatRadius": 8,  "flatTolerance": 2.5, "minAboveWater": 2, "biomeRadius": 60,
                "day": 0.755, "env": "Clear", "clear": 0, "fill": 0},
    # The station at dusk, its carved runes glowing (STATUS: the 8 approved models are in game).
    "station": {"biome": "Meadows", "flatRadius": 10, "flatTolerance": 1.2, "minAboveWater": 2, "biomeRadius": 40,
                "day": 0.74, "env": "Clear", "clear": 12, "fill": 0},
    # The battle: a Black Forest arena at golden hour (sun ~12 deg up, FACTS table), cleared 18 m round, forest at its edge.
    "battle":  {"biome": "BlackForest", "flatRadius": 14, "flatTolerance": 2.0, "minAboveWater": 2, "biomeRadius": 50,
                "day": 0.715, "env": "Clear", "clear": 18, "fill": 0.5},
    # The undead beat: dry ground in the Swamp at dusk, a cool fill so the draugr read (FACTS: night 0.8 was murky, luma 46).
    "swamp":   {"biome": "Swamp", "flatRadius": 8, "flatTolerance": 1.5, "minAboveWater": 0.3, "maxAboveWater": 4, "biomeRadius": 30,
                "day": 0.745, "env": "Clear", "clear": 12, "fill": 0.7, "fillColor": [0.80, 0.90, 1.0]},
}

# The arsenal: inscribed at the station by InscriptionCost.RequestInscribe in the preparation. One rune per item, for good.
# The six blade motion styles (Core/Vfx/RuneVisuals.cs): drip, swirl, fly off, rise, crackle, pulse.
arsenal = {
    "blade": {"item": "SwordBlackmetal", "rune": "Thurisaz"},  # crackle, Freyr gold: the SpellSword's blade
    "drip":  {"item": "SwordSilver",     "rune": "Isa"},       # drip, Heimdall ice
    "swirl": {"item": "Battleaxe",       "rune": "Jera"},      # swirl, Heimdall ice
    "fly":   {"item": "SpearElderbark",  "rune": "Tiwaz"},     # fly off, Tyr crimson
    "rise":  {"item": "BowDraugrFang",   "rune": "Kenaz"},     # rise, Freyr gold: the Mage's bow
    "pulse": {"item": "MaceSilver",      "rune": "Mannaz"},    # pulse, Tyr crimson: the Paladin's mace
    "ward":  {"item": "ShieldBlackmetal","rune": "Algiz"},     # swirl, Heimdall ice: the Paladin's shield
}
CLASS = {
    "SpellSword": {"class": "SpellSword", "weapon": "blade", "shield": None},
    "Mage":       {"class": "Mage",       "weapon": "rise",  "shield": None},
    "Paladin":    {"class": "Paladin",    "weapon": "pulse", "shield": "ward"},
}

shots = []
def shot(id, draft, stage, dur, note, cls=None, cam=(), cues=(), foes=(), **kw):
    d = {"id": id, "draft": str(draft), "stage": stage, "dur": dur, "note": note, "cam": list(cam), "cues": list(cues), "foes": list(foes)}
    if cls: d.update({k: v for k, v in CLASS[cls].items() if v is not None})
    d.update(kw)
    shots.append(d)

# ---------------------------------------------------------------- Act 1 (forest, station)
shot("S03", 3, "forest", 5.5, "A carved rune stone in a Black Forest clearing at twilight, its rune glowing; a slow push-in along a clear line",
     cam=[K(0, S(-10, 1.5, 2.4), S(0, 1.3, 3), 45), K(5.5, S(-3.0, 1.15, 2.9), S(0, 1.1, 3), 40)],
     stone="Algiz", stoneAt=[0, 0, 3], hero=[-1.5, 0, -7], hideHero=True, fight=False, settle=4)
shot("S04", 4, "forest", 4.5, "The hero reads the stone (RuneStoneObject.Interact): the server teaches Algiz, the stone crumbles",
     cam=[K(0, S(-3.9, 1.3, 3.9), S(0, 1.1, 3), 42), K(4.5, S(-3.5, 1.25, 3.7), S(0, 1.0, 3), 40)],
     cues=[{"t": 1.4, "do": "read"}], stone="Algiz", stoneAt=[0, 0, 3], stoneRevoke=True,
     hero=[-1.7, 0, 3], face=[1, 0, 0], fight=False, **{"class": "SpellSword", "weapon": "blade"})
shot("S05", 5, "station", 5.5, "The Runic station and its 7 extensions at dusk, every carved rune glowing; a crane down from 6.5 m to eye level",
     cam=[K(0, S(-8, 6.5, -3.5), S(0.6, 0.3, 0), 50), K(5.5, S(-4.6, 1.3, -1.6), S(0.4, 1.0, 0), 45)],
     station=True, hero=[-9, 0, 6], hideHero=True, fight=False, settle=4)
shot("S06", 6, "station", 5.0, "The spellbook opens beside the station; four runes go into the four slots, one per aett plus Sowilo",
     cam=[K(0, S(-4.2, 1.9, 2.4), S(0, 1.0, 0), 45), K(5.0, S(-3.9, 1.8, 2.2), S(0, 1.0, 0), 44)],
     cues=[{"t": 0.0, "do": "slot", "slot": i, "rune": ""} for i in range(4)] + [
         {"t": 0.2, "do": "book"},
         {"t": 0.8, "do": "slot", "slot": 0, "rune": "Thurisaz"}, {"t": 1.3, "do": "slot", "slot": 1, "rune": "Isa"},
         {"t": 1.8, "do": "slot", "slot": 2, "rune": "Tiwaz"}, {"t": 2.3, "do": "slot", "slot": 3, "rune": "Sowilo"},
         {"t": 2.6, "do": "detail", "rune": "Sowilo"}],
     station=True, hero=[-1.8, 0, 0.9], face=[1, 0, -0.5], fight=False, **{"class": "Mage", "weapon": "rise"})

# ---------------------------------------------------------------- Act 2: the battle (battle stage)
GD, GDE, GDS, TROLL = "Greydwarf", "Greydwarf_Elite", "Greydwarf_Shaman", "Troll"
shot("S07", 7, "battle", 4.0, "The host charges out of the forest edge: a troll, greydwarves, a brute and a shaman", "SpellSword",
     cam=[K(0, H(-1.9, 1.9, -2.8), S(0, 1.3, 13), 42), K(4.0, H(-1.6, 1.8, -2.0), S(0, 1.3, 11), 40)],
     foes=[foe(TROLL, [1.5, 0, 18], awake=0.0), foe(GD, [-1, 0, 13], count=3, spread=3, awake=0.0), foe(GDE, [2.5, 0, 14], awake=0.0), foe(GDS, [-3, 0, 16], awake=0.0)], camSmooth=0.25)
shot("S08", 8, "battle", 3.4, "Thurisaz (Thurs-Thorn): lightning strikes the lead greydwarf", "SpellSword",
     cam=[K(0, S(-4.6, 2.4, 4.2), S(0.3, 1.0, 8.0), 44), K(3.4, S(-4.2, 2.3, 4.9), S(0.3, 1.0, 8.0), 42)],
     cues=[cast(1.2, "Thurisaz")], foes=[foe(GD, [0.4, 0, 8])])
shot("S09", 9, "battle", 3.4, "Kenaz (Torch): a fire bolt sets a brute alight, over the Mage's shoulder", "Mage",
     cam=[K(0, H(-0.9, 1.75, -2.6), S(0.5, 1.2, 10), 45), K(3.4, H(-0.8, 1.7, -2.2), S(0.5, 1.2, 10), 44)],
     cues=[cast(1.0, "Kenaz")], foes=[foe(GDE, [0.8, 0, 10], hp=600)])
shot("S10", 10, "battle", 3.6, "Uruz (Aurochs Rush): the SpellSword charges through two greydwarves, knockback", "SpellSword",
     cam=[K(0, S(-5.2, 2.2, 1.5), H(0, 1.0, 1.5), 44), K(3.6, S(-5.2, 2.2, 6.5), H(0, 1.0, 1.0), 44)],
     cues=[cast(1.0, "Uruz")], foes=[foe(GD, [0.3, 0, 6.5], hp=300), foe(GD, [-0.4, 0, 8], hp=300)], camSmooth=0.25)
shot("S11", 11, "battle", 3.6, "Isa (Ice Lock): the troll frozen in place", "Mage",
     cam=[K(0, S(-4.2, 0.5, 3.0), F(0, 0, 2.4, 0), 45), K(3.6, S(-3.6, 0.55, 3.6), F(0, 0, 2.4, 0), 44)],
     cues=[cast(1.2, "Isa")], foes=[foe(TROLL, [0, 0, 8], hp=2000)])
shot("S12", 12, "battle", 5.5, "SpellSword: the Thurisaz blade crackles; real hits filled the Runic Charge, the next hit BURSTS (slow motion)", "SpellSword",
     cam=[K(0, H(-1.3, 1.25, -1.5), S(0, 1.2, 1.9), 42), K(5.5, H(-1.0, 1.3, -1.0), S(0, 1.2, 1.9), 40)],
     cues=[attack(1.0), attack(2.1), attack(3.2)], foes=[foe(GDE, [0, 0, 1.9], hp=4000)], precharge="melee",
     slowmo=[{"on": "burst", "delay": 0.0, "scale": 0.3, "len": 1.6}])
shot("S13", 13, "battle", 3.6, "Hagalaz (Hailstorm): hail hammers the pack", "Mage",
     cam=[K(0, S(-7, 4.2, 1.5), S(0, 0.6, 10.5), 45), K(3.6, S(-6.4, 3.8, 2.5), S(0, 0.6, 10.5), 44)],
     cues=[cast(0.9, "Hagalaz", "stage:0,0,10")], foes=[foe(GD, [0, 0, 11], count=4, spread=2.5), foe(GDS, [1.5, 0, 13])])
shot("S14", 14, "battle", 4.6, "Tiwaz (Tyr's Mark) on the troll, then the Paladin's mace lands on the marked troll", "Paladin",
     cam=[K(0, S(-4.4, 1.1, 0.4), S(0, 1.7, 1.6), 45), K(4.6, S(-4.0, 1.0, 0.9), S(0, 1.7, 1.6), 44)],
     cues=[cast(0.5, "Tiwaz"), attack(1.4), attack(2.5)], foes=[foe(TROLL, [0, 0, 2.8], hp=5000)])
shot("S15", 15, "battle", 3.4, "Laguz (Undertow): a water wave throws the greydwarves back, soaked", "Mage",
     cam=[K(0, S(-3.6, 3.3, 1.8), S(0, 0.5, 5.5), 46), K(3.4, S(-3.3, 3.1, 2.5), S(0, 0.5, 5.5), 44)],
     cues=[cast(1.0, "Laguz", "stage:0,1,6")], foes=[foe(GD, [0, 0, 5], count=3, spread=1.8)])
shot("S16", 16, "battle", 5.5, "Paladin: Mannaz (Kinship) war cry, the Algiz shield blocks until its rune bursts, then Algiz (Elk-Ward)", "Paladin",
     cam=[K(0, H(-2.4, 0.7, 2.6), H(0, 1.3, 0), 44), K(5.5, H(-2.0, 0.75, 2.1), H(0, 1.3, 0), 42)],
     cues=[cast(0.3, "Mannaz", "hero"), {"t": 0.9, "do": "block"}, {"t": 3.6, "do": "unblock"}, cast(3.8, "Algiz", "hero")],
     foes=[foe(GD, [0, 0, 2.2], hp=3000, count=2, spread=1.0), foe(GDE, [0.6, 0, 2.8], hp=3000)], precharge="block", camSmooth=0.3)
shot("S17", 17, "battle", 3.4, "Ehwaz (Sleipnir's Stride): a blink at the troll", "SpellSword",
     cam=[K(0, S(-9, 1.6, 2.5), H(0, 1.2, 2), 45), K(3.4, S(-9, 1.6, 4.5), H(0, 1.2, 1), 45)],
     cues=[cast(1.0, "Ehwaz")], foes=[foe(TROLL, [0, 0, 9], hp=3000)], camSmooth=0.25)
shot("S18", 18, "battle", 5.2, "Ingwaz (Seed of Ing): a seed planted among the pack, 2.5 s, then it explodes", "Paladin",
     cam=[K(0, S(-4.4, 4.3, 5.6), S(0, 0.3, 9.5), 46), K(5.2, S(-4.0, 4.0, 6.4), S(0, 0.3, 9.5), 44)],
     cues=[cast(0.8, "Ingwaz", "stage:0,0,9.5")], foes=[foe(GD, [0, 0, 10], count=4, spread=2.2, awake=2.2)])
shot("S19", 19, "battle", 4.6, "Mage: Jera (Harvest) drains the pack round her, then Ansuz (Odin's Word) shouts them into fear", "Mage",
     cam=[K(0, H(-3.6, 1.1, 1.6), H(0, 1.2, 1.4), 45), K(4.6, H(-3.2, 1.0, 1.9), H(0, 1.2, 1.4), 44)],
     cues=[cast(0.5, "Jera", "hero"), cast(1.7, "Ansuz", "ahead")], foes=[foe(GD, [0, 0, 4], count=4, spread=3.0, hp=800)], camSmooth=0.3)
for sub, key, cls, anchor, note in [("a", "drip", "SpellSword", W, "drip (Isa on a silver sword)"),
                                    ("b", "swirl", "SpellSword", W, "swirl (Jera on a battleaxe)"),
                                    ("c", "fly", "SpellSword", W, "fly off (Tiwaz on a spear)"),
                                    ("d", "rise", "Mage", LH, "rise (Kenaz on a bow)"),
                                    ("e", "blade", "SpellSword", W, "crackle (Thurisaz on a sword)"),
                                    ("f", "pulse", "Paladin", W, "pulse (Mannaz on a mace)")]:
    shot("S20" + sub, 20, "battle", 2.2, "Blade motion close-up: " + note, None,
         cam=[K(0, H(1.0, 1.75, 1.1), anchor(0, 0, 0), 36), K(2.2, H(0.85, 1.7, 0.9), anchor(0, 0, 0), 34)],
         fight=False, camSmooth=0.15, settle=2.0, **{"class": cls, "weapon": key})
shot("S21", 21, "battle", 3.6, "Dagaz (Dawnbreak): a blinding flash, the greydwarves lose their target", "Paladin",
     cam=[K(0, H(-2.8, 0.6, 3.2), H(0, 1.3, 0), 45), K(3.6, H(-2.4, 0.65, 2.7), H(0, 1.3, 0), 44)],
     cues=[cast(1.0, "Dagaz", "hero")], foes=[foe(GD, [0, 0, 3.5], count=5, spread=3.5)], camSmooth=0.3)
shot("S22b", "22b", "battle", 4.4, "The Elder (boss) looms over the clearing; a low push past the SpellSword", "SpellSword",
     cam=[K(0, H(-1.3, 0.4, -2.0), S(0, 6, 16), 48), K(4.4, H(-1.1, 0.45, -1.4), S(0, 6, 16), 46)],
     foes=[foe("gd_king", [0, 0, 16], hp=20000)])
shot("S25", 25, "battle", 5.0, "The Elder takes Thurisaz, then the charged blade's burst", "SpellSword",
     cam=[K(0, S(-5.5, 0.7, -1.5), S(0, 3.0, 4), 45), K(5.0, S(-5.0, 0.8, -0.8), S(0, 3.0, 4), 44)],
     cues=[cast(0.4, "Thurisaz"), attack(1.2), attack(2.3), attack(3.4)], foes=[foe("gd_king", [0, 0, 4.0], hp=30000)], precharge="melee",
     slowmo=[{"on": "burst", "delay": 0.0, "scale": 0.4, "len": 1.0}])
for sub, cls, rune in [("m", "Mage", "Fehu"), ("s", "SpellSword", "Raidho"), ("p", "Paladin", "Eihwaz")]:
    shot("S26" + sub, 26, "battle", 3.0, f"Hero shot, low angle: the {cls} in class armor, {rune} round them", cls,
         cam=[K(0, H(-1.1, 0.35, 2.6), H(0, 1.55, 0), 40), K(3.0, H(-0.85, 0.4, 2.0), H(0, 1.55, 0), 38)],
         cues=[cast(0.2, rune, "hero")], face=[-0.5, 0, 1], fight=False)

# ---------------------------------------------------------------- the undead (swamp)
shot("S22", 22, "swamp", 4.4, "Draugr advance across the bog at dusk", "Mage",
     cam=[K(0, H(1.0, 1.9, -2.5), S(0, 1.2, 12), 46), K(4.4, H(0.8, 1.8, -1.7), S(0, 1.2, 12), 44)],
     foes=[foe("Draugr", [0, 0, 13], count=3, spread=3), foe("Draugr_Elite", [1.2, 0, 15])])
shot("S23", 23, "swamp", 5.0, "Sowilo (Sunburst): a spirit nova, extra against undead, tears through the draugr ring (slow motion)", "Mage",
     cam=[K(0, H(-6.5, 3.5, -5.0), H(0, 0.8, 0), 45), K(5.0, H(-7.8, 4.2, 0.5), H(0, 0.8, 0), 45)],
     cues=[cast(1.2, "Sowilo", "hero")], foes=[foe("Draugr", [0, 0, 0], count=5, spread=6.5, hp=600), foe("Draugr_Elite", [0, 0, 5])],
     slowmo=[{"on": "cast:Sowilo", "delay": 0.05, "scale": 0.3, "len": 1.6}], camSmooth=0.3)
shot("S24", 24, "swamp", 4.2, "Wunjo (Joy): cleansed and buffed, the Paladin stands in the glow", "Paladin",
     cam=[K(0, H(-1.7, 0.5, 2.8), H(0, 1.55, 0), 42), K(4.2, H(-1.25, 0.6, 2.2), H(0, 1.55, 0), 40)],
     cues=[cast(0.6, "Wunjo", "hero")], fight=False)

out = {"_doc": __doc__.strip().splitlines()[0], "uiScale": 1.35,
       "setTier": {"SpellSword": 4, "Paladin": 4, "Mage": 4},
       "stages": stages, "arsenal": arsenal, "shots": shots}
here = os.path.dirname(os.path.abspath(__file__))
with open(os.path.join(here, "shots.json"), "w") as f:
    json.dump(out, f, indent=1)
print(f"shots.json: {len(shots)} shots, {sum(s['dur'] for s in shots):.1f} s of footage, stages {', '.join(stages)}")
