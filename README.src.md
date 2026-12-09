<!--
  SOURCE of the store README (README schema v3, ../libs-Tools/README-SCHEMA-v3.md). Edit THIS file. Every build forges
  HexiumDist/README.md from it (tools/fold.py runs ../libs-Tools/readme-forge/forge_readme.py); never edit that output.
  Numbers come from readme_gen.py (read from the code); every setting name goes through {{key ...}} and is checked.
-->
# ᚨ Runic

{{rune ᚨ | RUNIC | THE ELDER FUTHARK, AWAKE | 2c5a63}}
{{badge VERSION | {{version}} | 8b1e1e}}
{{badge STATUS | ALPHA | b8860b}}
{{badge CLIENT + SERVER | SERVER-AUTHORITATIVE | 1f4e79}}

| 📜 **{{gen counts}}** | ⚔️ **Rune-cut** | 🛡️ **3 classes** | 🔒 **Server-held** |
|:-:|:-:|:-:|:-:|
| runes to learn and cast | any weapon, bow, shield or armor piece | SpellSword · Paladin · Mage | your runes, skills and cooldowns |

> *Odin hung nine nights on the windswept tree to win the runes. You only have to read a stone in a draugr's crypt — but the runes remember who carved them, and they do not forgive a careless hand.*

### Learn the runes. Carve them into your steel. Cast them on the wind.

Runic turns the twenty-four runes of the Elder Futhark, and twelve bind-runes cut from them, into magic you earn across the whole journey, from the Meadows to the Deep North. Read rune stones in dungeons and camps, find tablets in chests and on fallen bosses, prepare four spells in your spellbook and cast them with a keypress.

Every rune is also a mark you can cut into a weapon, bow or shield for good: land your blows and the rune bursts out on its own. Runes of protection go into your armor too, and burst when you are struck. Three armor classes shape how you wield it, and the server keeps every rune you know, so nobody can grant themselves the gods' secrets.

---

{{rune ᛞ | NEW IN {{version}} | RUNIC SPEAKS YOUR LANGUAGE | 8b1e1e}}

**Every rune, spell, window and message in your game's language.**

| You | It |
|---|---|
| **play Valheim in German, French, Spanish, Brazilian Portuguese, Russian, Polish, Chinese, Korean or Japanese** | Runic's spell names, tablets, shards, armor, the spellbook, the Inscribe panel and every message follow the game's language. Change it in the game's settings and Runic follows |
| **spot a clumsy word** | the nine translations are machine-made and await native speakers: fix any word for yourself in a minute, with no rebuild (see *Fix a word, or add your language* below), and send it to us if you like |
| **run a server** | nothing to set: each player sees their own language. Setting names and descriptions stay English |
| **play on a server** | everyone updates together: this version turns away older ones |

🔹 0.2.2 kept Runic's loot to the world's own chests and gave carved gear its own look back: below and in the CHANGELOG · 🔹 **Built for Valheim 1.0.32**

---|---|
| **build a crypt or camp chest** with a mod that puts them in the build menu | it holds no rune tablets and no Rune Shards. Only chests the world generated roll them. Each of those: {{gen chest_odds}} |
| **carve a rune** into a weapon, shield, bow or armor piece | the item keeps its own look. Its rune shows as runes moving on the weapon, the colour of its swing and a spray of runes when it bursts, all in your colour |
| **liked the old glow** on the item itself | turn {{key Item Glow}} on. It is yours alone |
| **play on a server** | everyone updates together: this version turns away older ones |

🔹 The chest shards and HearthShare support of 0.2.1, and the bind-runes, armor runes and colour pick of 0.2.0, are all below and in the CHANGELOG · 🔹 **Built for Valheim 1.0.32**

---

{{rune ᚾ | BEFORE YOU INSTALL | READ THIS | b8860b}}

| | If… | Then… |
|---|---|---|
| 🧪 | you install this **alpha** | it has passed automated single-player and dedicated-server tests. Back up your world first. |
| 🤝 | you play on a **server** | install Runic on the server **and** every player. Players without it, or with a different version, are turned away — a vanilla player opening a chest could otherwise wipe modded items for everyone. |
| 🌍 | you add it to an **old world** | rune stones appear only in dungeons and camps generated after install; every existing chest gets one tablet roll and one shard roll instead, so old worlds still teach runes. |
| ✂️ | you **carve a rune** into an item | it is permanent. One rune per item, and it can never be changed. |
| ⌨️ | **Alt+1 to Alt+4** or **Alt+B** clash with another mod | rebind them in the settings. |
| 🏜️ | you play with **The Wastes** | three Wastes spells join the book. Without The Wastes they never appear, and nothing else changes. |
| 🔁 | you **update from 0.1.x or 0.2.0** | learned runes, skills, loadouts and carvings all carry over. The server and every player must update together. |

---

{{rune ᛊ | I | THE THREE AETTIR | 2c5a63}}

**Thirty-six runes in three families of twelve: the eight Elder Futhark runes of each aett, and four bind-runes cut from them. Each is a spell, and a mark you can carve.**

| Aett | Colour | Its runes lean toward |
|---|---|---|
| 🟡 **Freyr's aett** | gold and green | lightning, fire, poison, charges, gifts, healing and joy |
| 🔵 **Heimdall's aett** | ice-blue and white | roots, wards, hail and frost, taunts, healing and the sun |
| 🔴 **Tyr's aett** | crimson and iron | marks, war cries, storms, oaths, leaps, blasts and the road home |

A **bind-rune** is two runes of one aett cut on a single stave, the way the old carvers joined them. It is learned like any rune. Each aett has two new attacks and two new spells of protection or healing.

Each aett is its own skill, from 0 to 100. A rune unlocks at a skill level set by its tier, and every aett has early runes and late ones, so you can follow one or all three. Spells cost no Eitr: **attacks** recover fast, **defence and support** take longer, and each aett's **ultimate** needs minutes.

<details>
<summary>📖 <b>Read the saga</b> — all thirty-six runes, what they cast, what they do when carved, and which may go on armor</summary>

{{gen aettir}}

</details>

---

{{rune ᛈ | II | YOUR SPELLBOOK | 2c5a63}}

**The spellbook holds what you have learned. Four spells ride ready at your fingertips.**

| You | It |
|---|---|
| **equip the Runic Spellbook** | it takes your trinket slot — magic has a price |
| **press Alt+B**, anywhere | the book opens on its own, with your mouse free: every rune, learned or not, by aett and tier |
| **hover a rune and press 1–4**, or drag it onto a slot | that spell is prepared in that slot |
| **click a ready rune** | it goes into your first empty slot |
| **right-click a ready rune** | the book closes and the spell flies at your crosshair |
| **right-click a slot** | it is emptied |
| **pick a colour in the book's colour row** | the runes of every carved item you wear show in it, for everyone |
| **press Alt+1 … Alt+4** | cast; the bar under your health shows each spell's cooldown |
| **land hits with a carved weapon** | pips on the bar fill toward its burst |

<details>
<summary>📖 <b>Read the saga</b> — why the server answers before the spell flies</summary>

**Every cast is a question.** When you press a spell key, the server checks that you know the rune, that your skill is high enough and that it is off cooldown — then the spell goes. On a server that takes one round trip, about your ping. A spell that finds nothing to do (no wounded ally, a bed you never set) gives the cooldown back.

**Aiming follows the spell.** Bolts fly to your crosshair, hail falls where you look, buffs gather round you and your allies.

</details>

---

{{rune ᛏ | III | RUNE-CUT GEAR | 2c5a63}}

**Carve a rune you know into any weapon, bow or shield, or a rune of protection into your armor. It is yours for good.**

| You | It |
|---|---|
| **open the Runic station and pick an item and a rune** | it costs Rune Shards of the rune's tier and a material of its biome, taken from nearby chests too if you run a chest-crafting mod |
| **land your hits**, or block and parry with a shield | Runic Charge fills |
| **fill the charge** | the rune bursts: a smaller echo of its spell |
| **carve your helmet, chest or legs** | only runes of protection and healing fit armor, fourteen in all |
| **take hits in carved armor** | its charge fills; when full, each different rune on your armor bursts once to guard you and your band, stronger with every upgrade of the piece |
| **look at your gear** | it keeps its own look; its runes move in the one colour you picked in the spellbook, busier as the charge fills |

<details>
<summary>📖 <b>Read the saga</b> — what a carving keeps, and what it never loses</summary>

**Permanent, and safe.** A carved rune travels with the item through chests, drops and item stands, and survives forge upgrades — even an upgrade that fails or breaks keeps the item's rune if the item survives.

**Strength.** A burst grows with the item's own damage (or block power for shields) and with your skill in the rune's aett.

**Everyone sees it.** Your carved gear shows on every player's screen, in the colour you chose, with no extra network traffic.

</details>

---

{{rune ᛒ | IV | LEARNING THE RUNES | 2c5a63}}

**Runes are found, not bought.**

| Where | What you find |
|---|---|
| 🪨 **Rune stones** in dungeons and camps | read one to learn its rune. The first reader takes it; the hover tells you which rune it holds |
| 📦 **Chests** in dungeons and camps | rune tablets, used from your inventory, and Rune Shards of their land |
| 💀 **Every boss** | a tablet for every rune of its tier |
| ⭐ **Starred monsters** | Rune Shards of their biome, for carving |
| 🏜️ **The Wastes** (with The Wastes mod) | its stones, chests and Ragnaros teach the three Wastes spells; its starred monsters drop Wastes Rune Shards |
| 🔁 **A rune you already know** | the tablet or stone breaks into Rune Shards instead |

Stones and chests favour the runes of the land you stand in, so exploring a new biome mostly teaches that biome's runes.

<details>
<summary>📖 <b>Read the saga</b> — the eight tiers, from Eikthyr to the Deep North, and The Wastes</summary>

{{gen tiers}}

</details>

---

{{rune ᛉ | V | THE CLASSES AND THE STATION | 2c5a63}}

**Wear a full set to take up a class. Build the station to make it all.**

| Class | It is for |
|---|---|
| ⚔️ **SpellSword** (medium) | the carved blade: charge fills faster, bursts hit harder |
| 🛡️ **Paladin** (heavy) | the shield and the band: a wider reach for buffs and heals, stronger shield bursts |
| 🧙 **Mage** (light) | the spell: shorter cooldowns, stronger spells |

Each class comes in four tiers — Black Forest, Mountains, Mistlands and the Deep North — tinted in its colour on you and in your inventory, and each upgrades through quality like vanilla gear. Carve runes of protection into a class set and its glyph lines light in your colour; a full carved set sends runes rising from you while its charge is full.

The **Runic station** goes up in the Meadows once Eikthyr falls. Seven extensions, one per biome, raise it to level eight: the spellbook, every armor tier and every quality star are made there.

---

{{rune ᚲ | VI | RUNES YOU CAN SEE | 2c5a63}}

**Every spell signs itself with its rune, in its aett's colour. Your carved gear shines in the colour you choose.**

| You see | When |
|---|---|
| ✨ **the spell's own rune, flashing** | the moment you cast |
| 💫 **rings and auras of glyphs** | round area spells and buffed allies |
| ☄️ **trails of runes** | behind bolts and hailstones |
| 🗡️ **runes moving on carved weapons** | always, faster as the charge builds |
| 🛡️ **runes bursting from carved armor** | a spray of runes when its charge bursts, and slow sparks round a full class set |
| 🪨 **a carved rune stone** | glowing in its aett's colour, its rune lit in the panel |

All of it is drawn from the real Elder Futhark, by the mod itself — no extra textures to download, nothing a server has to send.

---

{{rune ᛁ | VII | THE SERVER IS LAW | 2c5a63}}

**What you know, how skilled you are and when you may cast again — the server keeps it all.**

| The law | What it means |
|---|---|
| 📜 **The server's record** | learned runes, the three aett skills and every cooldown live on the server, beside the world save |
| ❓ **Every cast is asked** | the server approves a spell before it is cast |
| 🪨 **Stones are the server's** | it decides who read a stone first; two readers can never both learn it |
| 💀 **Death costs skill** | the server applies the vanilla skill loss to the three aett skills |
| 🔒 **Locked settings** | the server's numbers win for everyone, and they reach you live |

---

{{rune ᛃ | THE LEDGER | CLASS BONUSES | 3d3d3d}}

**What a full class set gives, out of the box.** Each 🟩 is 5% more, each 🟧 5% less.

{{gen classes}}

**Default cooldowns:** {{gen cooldowns}}. The server's {{key Cooldown Multiplier}} scales them all.

---

{{rune ᚠ | THE TOOLBOX | QUICK START · HOW-TO | 1b1b1b | 8b1e1e | e8c35a}}

**First ten minutes:** defeat Eikthyr → build the **Runic station** (wood, stone, hard antler) → make the **Runic Spellbook** (deer hide, leather scraps, resin) → equip it in your trinket slot → read a rune tablet or stone → **Alt+B** to prepare it → **Alt+1** to cast.

| Key | Does |
|---|---|
| **Alt+1 … Alt+4** | cast the four prepared spells |
| **Alt+B** | open the spellbook, anywhere (it closes the inventory if that is open) |
| **1 … 4** over a rune in the book | prepare it in that slot |
| **Right-click** a rune / a slot in the book | cast it now / empty the slot |
| **E** on a rune stone | read it (press again within a few seconds to break a rune you know into shards) |

<details>
<summary>🛠️ <b>Admin commands</b> — the server runs them, for any player</summary>

| Command | Does |
|---|---|
| `runic_grant <player\|me> <Rune\|all>` | teach runes |
| `runic_revoke <player\|me> <Rune\|all>` | forget runes |
| `runic_setskill <player\|me> <FreyrsAett\|HeimdallsAett\|TyrsAett\|all> <0-100>` | set aett skills |
| `runic_resetcd <player\|me>` | clear cooldowns |
| `runic_who [player]` | show a player's runes, skills and cooldowns |

</details>

<details>
<summary>🛠️ <b>Move the spell bar</b></summary>

Open your inventory and drag the bar where you want it: the place is saved ({{key Spell Bar Offset X}} and {{key Spell Bar Offset Y}}). Right-click it there to put it back. VikingOS's layout editor (F10) can move it too; once it has, the bar stays where VikingOS puts it. {{key UI Scale}} resizes it, and {{key Show Spell Bar}} turns it off.

</details>

<details>
<summary>🛠️ <b>Make runes rarer or more common</b></summary>

{{key Tablet Chance}} sets how often a chest holds a tablet, and {{key Shard Chance}} how often it holds Rune Shards ({{key Shard Min}} to {{key Shard Max}}); {{key Stones Per Dungeon}} and {{key Stones Per Camp}} set how many stones a new location gets; {{key Own Tier Weight}} sets how strongly stones and chests favour the land's own runes (1 makes every eligible rune equally likely).

</details>

<details>
<summary>🛠️ <b>Fix a word, or add your language</b></summary>

Runic writes every English word it uses to `BepInEx/config/Runic/Translations/TEMPLATE-English.json`. Copy the lines you want into a file of your own, say `BepInEx/config/Runic/Translations/German/my-words.json`, and change the text after the colon. The folder name is the game's own name for the language (`German`, `Portuguese_Brazilian`, `Chinese`, ...): a new folder adds a new language. Keep `$1` and `$2` where they are (they are the values) and do not rename the keys. Your file wins over the built-in words, key by key, the next time the game starts; a broken file is skipped with a warning in the log, and the built-in words stay.

</details>

<details>
<summary>🛠️ <b>Too many runes on your weapon?</b></summary>

Turn {{key Rune Particles}} off. If you liked the old glow on the item itself, turn {{key Item Glow}} on and set {{key Glow Intensity}}. These are yours alone and never synced.

</details>

---

{{rune ᚷ | MULTIPLAYER | WHO NEEDS WHAT | 1f4e79}}

| 🌍 Works with vanilla players | 🏰 Needs it on the server | 🤝 Needs it on both ends |
|---|---|---|
| no — vanilla players are turned away, to keep modded items safe in shared chests | the record of runes, skills and cooldowns; approving casts; rune stones, chest tablets and boss drops | everything else: spells, the spellbook, carving, the armor and every rune you see |

**Versions:** a player whose Runic is a different version from the server's is turned away, with a message naming both.

---

{{rune ᛗ | COMPATIBILITY | OTHER MODS | 2e5e3a}}

| Mod | How they get on |
|---|---|
| ⚠️ **Mods that take the trinket slot** | the spellbook needs it while you cast |
| **VikingOS** | built for it: move the spell bar in its layout editor or by dragging it; whichever moved it last keeps it, and the two never fight |
| **QoLoLoL** | tested together: the Inscribe panel finds free space around its equipment panel and carved windows, and the spell bar draws above them while you move it. Its CraftyBoxes lets carving use nearby chests |
| **Chest-crafting mods** (QoLoLoL CraftyBoxes, AzuCraftyBoxes) | carving at the Runic station uses vanilla's own crafting checks, so these mods count your nearby chests |
| **HearthShare** and other per-player loot mods | Runic's tablets and shards roll inside the chest's own loot, so every player's personal share can hold them |
| **The Wastes** | built for it: three Wastes spells, Wastes Rune Shards and Ragnaros's tablets; Oasis Bloom eases its heat, Sirocco rides its sandstorms, Sunforge Brand burns hotter by its day. Optional: Runic runs the same without it |
| **TortalPortal** | Homecoming (Othala) obeys its teleport rules |
| **Shadows of Midgard** | built for it: Odin's Word still makes monsters flee |
| **BetterWorlds dungeons** | a dungeon reset brings fresh rune stones |
| **Servers with an RPC whitelist** (Wonderland) | Runic talks only on each player's own connection, so it never trips the whitelist |
| **Configuration Manager** | every setting shows; synced settings lock for anyone who is not an admin |

---

{{rune ᛚ | SETTINGS | CONFIGURATION MANAGER · F1 | b8860b}}

Setting names and descriptions are in English only: they are the config file's own keys (renaming them would lose every server's settings), and Configuration Manager cannot translate them.

<details>
<summary>🔒 <b>Server-synced</b> — set on the server, locked to admins</summary>

| Section | Setting | What it does |
|---|---|---|
| 0 - Server Sync | {{key Lock Configuration}} | only the server and admins can change synced settings (on) |
| 1 - Spells | {{key Cooldown Multiplier}} · {{key Max Status Duration}} · {{key Max Status Magnitude}} | scale every cooldown; cap what any spell effect may do |
| 2 - Inscriptions · Inscriptions | {{key Charge Hits To Burst}} · {{key Shard Cost}} · {{key Material Cost}} · {{key Charge Per Parry}} · {{key Armor Hits To Burst}} · {{key Armor Burst Per Upgrade}} · {{key Wastes Material}} | what carving costs, how fast weapon charge fills, how many hits taken fill the armor charge, how much stronger armor bursts get per upgrade, and the material Wastes spells cost |
| 4 - Authority | {{key Cast Void Window}} · {{key Inscribe Station Range}} · {{key Tablet Learns Per Minute}} · {{key Reported XP Per Minute}} | the server's guard rails |
| Casting - Gameplay | {{key Max Range}} · {{key XP Per Cast}} · {{key XP Per Rune Learned}} | aiming range and aett skill gain |
| AettFreyr / AettHeimdall / AettTyr - *rune* | one section per spell: its damage, radius, duration, {{key Base Cooldown}} and burst | tune any single spell |
| Items - Armor · Items - Tablets | {{key Mage Armor Multiplier}} · {{key Shards Per Piece}} · {{key Duplicate Tablet Shards}} | armor strength and costs |
| World - Rune Stones · Chests · Drops | {{key Stones Per Dungeon}} · {{key Camp Locations}} · {{key Tablet Chance}} · {{key Shard Chance 1 Star}} | how runes and shards appear in the world |
| The Wastes (with The Wastes mod) | {{key Wastes Spell Weight}} · {{key Heat Cooling Per Second}} · {{key Heat Resistance Seconds}} · {{key Wastes Day Bonus}} | how often Wastes stones and chests give Wastes spells; Oasis Bloom's heat relief; Sunforge Brand's daytime bonus |

</details>

<details>
<summary>🖥️ <b>Local</b> — your own, never synced</summary>

| Section | Settings |
|---|---|
| Casting - Keys | {{key Spell Slot 1}} · {{key Spell Slot 2}} · {{key Spell Slot 3}} · {{key Spell Slot 4}} |
| UI - Client | {{key Spellbook Key}} · {{key Show Spell Bar}} · {{key Spell Bar Offset X}} · {{key Spell Bar Offset Y}} · {{key UI Scale}} |
| Inscriptions - Client | {{key Rune Particles}} · {{key Item Glow}} · {{key Glow Intensity}} (weapons and armor) |
| 3 - Client | {{key Debug Logging}} |

</details>

---

{{rune ᛟ | CREDITS | THANK YOU | 1b1b1b | c9a227 | 1b1b1b}}

**Needs:** BepInExPack for Valheim · JsonDotNET · **Carries:** ServerSync by blaxxun · **Built on the shoulders of** *Wings of the Valkyrie*, *Mists of Avalor*, *Yggdrasil's Reckoning*, *TerroritySmellatory*, *BlightedWorldHeart*, *Njord* (the language loader), *VikingOS* and *BetterWorlds* · **Works with** *The Wastes* by MonkeyMagicMan (optional) · *Made by Wubarrk.* · **License:** MIT

<details>
<summary>ᛟ <b>The runes on this page</b> — every banner is sealed with one</summary>

{{runes}}

</details>
