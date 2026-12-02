"""Generated blocks for README.src.md (called by libs-Tools/readme-forge/forge_readme.py, README schema v3).

Everything here is READ FROM THE CODE, so the store page always shows what the DLL ships:
  - the 36 runes (24 Elder Futhark + 12 bind-runes since 0.2.0), their spells, tiers, cooldown classes, bursts, armor
    and Wastes flags: Core/Runes.cs (RuneCatalog.All: R(...) / B(...) wrapped in A(...) armor, W(...) Wastes)
  - default cooldown seconds per class: Core/Spells.cs (SpellRegistry.DefaultCooldown)
  - tier -> biome: Core/Runes.cs (RuneCatalog.TierBiome); tier -> boss: Features/World/BossDrops.cs
  - class bonuses: Core/ClassBonuses.cs
  - chest odds (0.2.1): the World - Chests defaults in Features/World/WorldFeature.cs
"""
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))

# What each rune seals on this page (the rune legend's last column).
RUNE_SEALS = {
    "ᚨ": "the name: Odin's rune, the god who won the runes",
    "ᛞ": "what is new",
    "ᚾ": "what you need to know first",
    "ᛊ": "the three aettir and their spells",
    "ᛈ": "the spellbook and the spell bar",
    "ᛏ": "rune-cut weapons",
    "ᛒ": "how runes are learned",
    "ᛉ": "the class armor and the Runic station",
    "ᚲ": "the runes you can see",
    "ᛁ": "the server's authority",
    "ᛃ": "the ledger of numbers",
    "ᚠ": "the toolbox",
    "ᚷ": "multiplayer",
    "ᛗ": "other mods",
    "ᛚ": "the settings",
    "ᛟ": "the credits",
}

GLYPH = {
    "Fehu": "ᚠ", "Uruz": "ᚢ", "Thurisaz": "ᚦ", "Ansuz": "ᚨ", "Raidho": "ᚱ", "Kenaz": "ᚲ", "Gebo": "ᚷ", "Wunjo": "ᚹ",
    "Hagalaz": "ᚺ", "Nauthiz": "ᚾ", "Isa": "ᛁ", "Jera": "ᛃ", "Eihwaz": "ᛇ", "Perthro": "ᛈ", "Algiz": "ᛉ", "Sowilo": "ᛊ",
    "Tiwaz": "ᛏ", "Berkano": "ᛒ", "Ehwaz": "ᛖ", "Mannaz": "ᛗ", "Laguz": "ᛚ", "Ingwaz": "ᛜ", "Dagaz": "ᛞ", "Othala": "ᛟ",
}
AETT_NAME = {"Freyr": "🟡 Freyr's aett", "Heimdall": "🔵 Heimdall's aett", "Tyr": "🔴 Tyr's aett"}
BIOME = {"Meadows": "Meadows", "BlackForest": "Black Forest", "Swamp": "Swamp", "Mountains": "Mountains",
         "Plains": "Plains", "Mistlands": "Mistlands", "Ashlands": "Ashlands", "DeepNorth": "Deep North"}
BOSS = {"Eikthyr": "Eikthyr", "gd_king": "The Elder", "Bonemass": "Bonemass", "Dragon": "Moder",
        "GoblinKing": "Yagluth", "SeekerQueen": "The Queen", "Fader": "Fader", "FrozenKing": "Kall Fimbulbringer"}
CD_WORD = {"Short": "short", "Medium": "medium", "Long": "long"}


def _read(rel):
    with open(os.path.join(HERE, rel), encoding="utf-8-sig") as fh:
        return fh.read()


_STR = r'"((?:[^"\\]|\\.)*)"'
_ENTRY = re.compile(r'(?P<wrap>(?:[AW]\()*)(?P<kind>[RB])\("(?P<id>\w+)",\s*Aett\.(?P<aett>\w+),\s*(?P<tier>\d+|WastesTier),\s*'
                    + _STR + r',\s*CooldownClass\.(?P<cd>\w+),\s*' + _STR + r',\s*' + _STR
                    + r'(?:,\s*"(?P<pa>\w+)",\s*"(?P<pb>\w+)")?\)')
EXPECTED_RUNES = 36


def _runes():
    src = _read("Core/Runes.cs")
    body = src[src.index("public static readonly RuneDef[] All"):src.index("public static readonly string[] TierBiome")]
    wt = int(re.search(r"WastesTier\s*=\s*(\d+)", src).group(1))
    out = []
    for m in _ENTRY.finditer(body):
        wrap = m.group("wrap")
        out.append(dict(id=m.group("id"), aett=m.group("aett"),
                        tier=wt if m.group("tier") == "WastesTier" else int(m.group("tier")),
                        spell=m.group(6).replace("\\'", "'"), cd=m.group("cd"), text=m.group(8), burst=m.group(9),
                        bind=(m.group("pa"), m.group("pb")) if m.group("kind") == "B" else None,
                        armor="A(" in wrap, wastes="W(" in wrap))
    if len(out) != EXPECTED_RUNES:
        raise SystemExit(f"readme_gen: read {len(out)} runes from Core/Runes.cs, expected {EXPECTED_RUNES}")
    return out


def _glyph(r):
    return GLYPH[r["bind"][0]] + GLYPH[r["bind"][1]] if r["bind"] else GLYPH[r["id"]]


def _label(r):
    return f"{r['bind'][0]}+{r['bind'][1]}" if r["bind"] else r["id"]


def _tier_biomes():
    m = re.search(r"TierBiome\s*=\s*\{([^}]*)\}", _read("Core/Runes.cs"))
    names = re.findall(r'"(\w*)"', m.group(1))
    return {i: BIOME.get(n, n) for i, n in enumerate(names) if n}


def _cooldowns():
    body = re.search(r"DefaultCooldown\(CooldownClass c\)(.*?)\n        }", _read("Core/Spells.cs"), re.S).group(1)
    out = {}
    for cls, secs in re.findall(r"case CooldownClass\.(\w+): return ([\d.]+)f;", body):
        out[cls] = float(secs)
    dflt = re.search(r"default: return ([\d.]+)f;", body)
    if dflt:
        for cls in ("Short", "Medium", "Long"):
            out.setdefault(cls, float(dflt.group(1)))
    return out


def _bosses():
    pairs = re.findall(r'KeyValuePair<string, int>\("(\w+)", (\d+)\)', _read("Features/World/BossDrops.cs"))
    return {int(t): BOSS.get(n, n) for n, t in pairs}


def _secs(s):
    s = int(round(s))
    return f"{s // 60} min" if s >= 60 and s % 60 == 0 else f"{s} s"


def aettir(forge):
    """The 36 runes, one table per aett, ordered by tier (Wastes spells last). Bind-runes show both parents."""
    runes, biomes, cds = _runes(), _tier_biomes(), _cooldowns()
    out = []
    for aett in ("Freyr", "Heimdall", "Tyr"):
        out += ["", f"**{AETT_NAME[aett]}**", "",
                "| Rune | Spell | Tier | Cooldown | It does | Cut into gear | On armor |", "|---|---|---|---|---|---|:-:|"]
        for r in sorted((r for r in runes if r["aett"] == aett), key=lambda r: (r["wastes"], r["tier"], r["id"])):
            tier = "🏜️ The Wastes" if r["wastes"] else f"T{r['tier']} {biomes.get(r['tier'], '')}"
            out.append(f"| {_glyph(r)} **{_label(r)}** | {r['spell']} | {tier} | "
                       f"{CD_WORD[r['cd']]} · {_secs(cds[r['cd']])} | {r['text']} | {r['burst']} | {'✓' if r['armor'] else ''} |")
    return "\n".join(out).strip("\n")


def tiers(forge):
    """Tier ladder: biome, the boss that drops that tier's tablets, and how many runes sit there."""
    runes, biomes, bosses = _runes(), _tier_biomes(), _bosses()
    out = ["| Tier | Biome | Boss tablets from | Runes |", "|:-:|---|---|---|"]
    for t in sorted(biomes):
        here = " ".join(_glyph(r) for r in sorted(runes, key=lambda r: r["id"]) if r["tier"] == t and not r["wastes"])
        out.append(f"| T{t} | {biomes[t]} | {bosses.get(t, '—')} | {here} |")
    wastes = [r for r in runes if r["wastes"]]
    if wastes:
        here = " ".join(_glyph(r) for r in sorted(wastes, key=lambda r: r["id"]))
        out.append(f"| 🏜️ | The Wastes (needs The Wastes mod; T{wastes[0]['tier']} skill) | Ragnaros | {here} |")
    return "\n".join(out)


def _class_consts():
    src = _read("Core/ClassBonuses.cs")

    def mult(name, cls):
        m = re.search(name + r"\([^)]*\)\s*=>\s*(?:\w+\(\w+\)|c)\s*==\s*RunicClass\." + cls + r"\s*\?\s*([\d.]+)f?\b", src)
        if not m:
            raise SystemExit(f"readme_gen: {name} for {cls} not found in Core/ClassBonuses.cs")
        return float(m.group(1))

    return {
        "cooldown": mult("CooldownMultiplier", "Mage"),
        "power": mult("SpellPowerMultiplier", "Mage"),
        "charge": int(mult("ChargeHitReduction", "SpellSword")),
        "burst": mult("BurstMultiplier", "SpellSword"),
        "radius": mult("AllyRadiusMultiplier", "Paladin"),
        "shield": mult("ShieldBurstMultiplier", "Paladin"),
    }


class _Match:
    def __init__(self, kind, arg):
        self._g = (kind, arg)

    def group(self, i):
        return self._g[i - 1]


def _gauge(forge, pct):
    return forge.token(_Match("gauge", f"{pct:+d}"))


def classes(forge):
    """Class set bonuses with gauges (full 3-piece set, any tiers)."""
    c = _class_consts()
    cd = round((c["cooldown"] - 1) * 100)
    rows = [
        ("🧙 **Mage**", "light", "spell cooldowns", cd, f"**{cd:+d}%**"),
        ("🧙 **Mage**", "light", "spell strength", round((c["power"] - 1) * 100), f"**{round((c['power'] - 1) * 100):+d}%**"),
        ("⚔️ **SpellSword**", "medium", "inscription bursts", round((c["burst"] - 1) * 100), f"**{round((c['burst'] - 1) * 100):+d}%**"),
        ("⚔️ **SpellSword**", "medium", "hits to fill Runic Charge", None, f"**{-c['charge']:+d} hit**"),
        ("🛡️ **Paladin**", "heavy", "ally buff and heal radius", round((c["radius"] - 1) * 100), f"**{round((c['radius'] - 1) * 100):+d}%**"),
        ("🛡️ **Paladin**", "heavy", "shield-inscription bursts", round((c["shield"] - 1) * 100), f"**{round((c['shield'] - 1) * 100):+d}%**"),
    ]
    out = ["| Class | Armor | Full set gives | Bonus |", "|---|---|---|---|"]
    for cls, armor, what, pct, label in rows:
        g = _gauge(forge, pct) + " " if pct is not None else ""
        out.append(f"| {cls} | {armor} | {what} | {g}{label} |")
    return "\n".join(out)


def cooldowns(forge):
    """Default cooldown per class of spell."""
    cds = _cooldowns()
    return " · ".join(f"**{CD_WORD[k]}** {_secs(cds[k])}" for k in ("Short", "Medium", "Long"))


def counts(forge):
    """Rune counts per aett, for the hook line."""
    runes = _runes()
    return str(len(runes))


def _chest_default(key):
    """A World - Chests default from Features/World/WorldFeature.cs: Synced(..., ChestsSection, "<key>", <value>, ...)."""
    src = _read("Features/World/WorldFeature.cs")
    m = re.search(r'ChestsSection,\s*"' + re.escape(key) + r'",\s*([0-9.]+)f?\s*,', src)
    if not m:
        raise SystemExit(f"readme_gen: no default for chest setting {key!r} in Features/World/WorldFeature.cs")
    return float(m.group(1))


def chest_odds(forge):
    """0.2.1: what a dungeon/camp chest rolls by default (tablet and Rune Shard chances, shard count)."""
    tablet = _chest_default("Tablet Chance")
    shard = _chest_default("Shard Chance")
    lo, hi = int(_chest_default("Shard Min")), int(_chest_default("Shard Max"))
    count = f"{lo}" if hi <= lo else f"{lo}–{hi}"
    return f"**{tablet:.0%}** a rune tablet · **{shard:.0%}** {count} Rune Shards"
