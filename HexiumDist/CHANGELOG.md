# Changelog

## 0.3.1 (2026-12-10)

Runes sit on both hands of a paired weapon. Built for Valheim 1.0.32.
Works alongside 0.3.0: the server and players can update in any order.

### Fixed

- **Runes on the Early Axes appeared at your feet.** They now move on both axe heads, one set for each hand.
  **Found and reported by HolySpacePapa. Thank you!**
- The same fault is fixed on every other paired weapon: the four Berzerkr axes, Skoll and Hati, and the Bjorn, undead
  Bjorn, Fenrir and gold fist weapons.

## 0.3.0 (2026-12-09)

Runic speaks your language, and is ready for Ninefall. Built for Valheim 1.0.32.
**The server and every player must update together** (0.3.0 turns away older versions).

- **Ten languages.** Spell names, tablets, shards, armor, the spellbook, the Inscribe panel and every message follow the
  game's language: English, German, French, Spanish, Brazilian Portuguese, Russian, Polish, Chinese (Simplified), Korean
  and Japanese. The nine translations are machine-made and await native speakers.
- **Fix a word yourself:** put a file in `BepInEx/config/Runic/Translations/<Language>/`; Runic writes the English it uses
  to `TEMPLATE-English.json` beside it. A new folder adds a new language. A broken file is skipped with a warning.
- Setting names and descriptions, the console and the log stay English.

- **Runic now knows Ninefall's realms.** With Ninefall installed, a realm that is a partner mod's own biome rolls the runes of
  its own tier in stones, chests and shards, instead of Meadows runes.
- **Ninefall's realm bosses drop rune tablets,** the same set as the vanilla boss of their tier.
- Without Ninefall nothing changes. With it, the link turns on by itself. The server can turn it off with "Ninefall Link"
  under World - Compatibility, which makes Runic treat those realms and bosses as it would without Ninefall.

## 0.2.2 (2026-12-06)

Rune tablets and Rune Shards come only from chests the world made. Built for Valheim 1.0.32.
**The server and every player must update together** (0.2.2 turns away older versions).

- **A chest a player builds holds no Runic loot.** Some mods put the crypt and camp chests in the build menu, and every
  chest placed that way rolled tablets and shards. Now only chests the world generated roll them, whoever opens them, and
  with per-player loot mods such as HearthShare too.
- Odds and amounts are unchanged, and so is which world chests roll. Loot already inside a chest stays there.
- **Carved gear keeps its own look.** The glow lit the whole weapon or armor piece, not a rune on it, and washed it out.
  It is now off: a carved item looks as it did before, and its rune shows as the rune particles on the weapon, the colour
  of its swing trail, the spray of runes on a burst and the sparks round a full class set, all in your chosen colour.
  The old glow is the local setting "Item Glow" under Inscriptions - Client, for those who want it back.

## 0.2.1 (2026-12-02)

Chests share their runes with per-player loot mods, and now hold Rune Shards too. Built for Valheim 1.0.32.
**The server and every player must update together.**

- **Rune tablets show up with HearthShare** (and any other mod that rolls a chest's loot for each player). Runic's tablet
  roll is now part of the chest's own loot roll instead of an extra item dropped in after it. Chests a player already
  opened through HearthShare keep the share they rolled.
- **Dungeon and camp chests can hold Rune Shards:** 35% per chest, 1 to 2 shards of the land's tier (Wastes Rune Shards
  in The Wastes). Settings "Shard Chance", "Shard Min" and "Shard Max" under World - Chests.
- **Chests that filled before this update** get one shard roll the next time they load (a chest that never had Runic's
  tablet roll gets both). Each chest rolls only once.

## 0.2.0 (2026-11-27)

Twelve new spells, runes for armor, and a spellbook that gets out of your way. Built for Valheim 1.0.31.
**The server and every player must update together** (Runic turns away a different version). Learned runes, skills, loadouts
and carvings from 0.1.x carry over.

- **Twelve bind-runes**, two runes of one aett cut on one stave, learned like any rune. Each aett gains two attacks and two
  spells of protection or healing:
  - Freyr's: Bramble Blight (poison), Chain Lightning, Oasis Bloom, Mending Light.
  - Heimdall's: Gjallar Call (taunt), Frost Lance, Warden's Aegis, Sirocco.
  - Tyr's: Storm Surge (double on Wet foes), Tyr's Oath, Sunforge Brand, Rallying Light (ultimate).
- **The Wastes** (optional, MonkeyMagicMan's biome mod): Oasis Bloom, Sirocco and Sunforge Brand are found only there.
  - Wastes stones, Wastes chests and Ragnaros teach them.
  - Starred Wastes monsters drop the new Wastes Rune Shard.
  - Oasis Bloom eases the heat, Sirocco grows in sandstorms, and Sunforge Brand burns hotter by day.
  - Without The Wastes these spells never appear.
- **Runes on armor:** helmet, chest and legs take the fourteen runes of protection and healing.
  - Hits you take fill the armor's charge. When it is full, each different rune on your armor bursts once.
  - Armor bursts grow with upgrades: +25% per upgrade level of the piece (setting "Armor Burst Per Upgrade").
- **One glow colour per player:** pick it in the spellbook. All your carved gear glows in it, on everyone's screen.
  - That covers armor, weapons, bows and shields: the charge glow, the bursts and the class-set sparks.
  - Runic class armor lights its glyph lines, and a full carved class set sends runes rising while its charge is full.
- **The spellbook:**
  - Alt+B opens it anywhere, with the mouse free. If the inventory is open, Alt+B closes it first.
  - Hover a rune and press 1–4, drag it onto a slot, or click it to fill the first empty slot.
  - Right-click a rune to cast it straight away. Right-click a slot to empty it.
- **Carving pulls from nearby chests** when a chest-crafting mod is installed (QoLoLoL CraftyBoxes, AzuCraftyBoxes).
  Carving now uses vanilla's crafting checks. The cost lines show what is met.
- **Fixed:** rune stones and chests in The Wastes handed out Meadows-tier runes. The Wastes now counts as T7.
- **Fixed:** the 0.1.1 changelog heading still said "unreleased".
- The rune glyph sheet grew to 36 runes; each bind-rune glyph is drawn from its two parents.

## 0.1.1 (2026-11-18)

- The Inscribe panel no longer covers the crafting panel's recipe description (on every screen size, not only small
  ones). It opens in free space: beside the crafting panel, in the gap beside it, or under the inventory, around whatever
  other mods add (tested with QoLoLoL's equipment panel and carved theme, and VikingOS). It narrows and shortens to fit.
  When no free space is left (a large GUI scale), it folds into an "Inscribe" tab that opens it on top, with a Hide
  button to fold it back.
- The spell bar can be moved: open the inventory, drag the bar where you want it, and the place is saved
  (Spell Bar Offset X/Y in the config). Right-click it there to put it back. While you move it, it draws above any window
  over it. If VikingOS's layout editor (F10) has moved the bar, VikingOS keeps it and Runic's drag stands aside.

## 0.1.0 (2026-11-18)

The same build as 0.1.0-alpha.1 (identical Runic.dll), released under a plain version number: Gale profile files record
only major.minor.patch, so a pre-release could not be installed from one. Still alpha quality: it has passed automated
single-player and dedicated-server tests.

## 0.1.0-alpha.1 (2026-11-18, Hexium pre-release)

First build of the redesigned Runic (see DESIGN.md in the source).
- 24 Elder Futhark runes in three aettir (Freyr's, Heimdall's, Tyr's), each a spell with an inscription burst.
- Spellbook in the trinket slot, 4 prepared spells on Alt+1 to Alt+4, spellbook window on Alt+B.
- Permanent rune inscriptions on weapons, bows and shields; Runic Charge fires the rune's burst.
- Rune stones in new dungeons and camps, tablets in chests (one-time top-up of existing chests), boss tablets, Rune Shards from starred monsters.
- Runic station with seven extensions; SpellSword, Paladin and Mage armor in four tiers.
- Server-authoritative progression and casting; server-synced config with ModRequired.
