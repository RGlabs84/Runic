# Runic: Design

Valheim BepInEx mod: **magic powers and magic weapons built on the Elder Futhark.**
`net48`, pure BepInEx + HarmonyX + vendored ServerSync. **No Jotunn.** Multiplayer-first.
Target game version: **1.0.31** since 0.2.0 (decompile: `libs-Tools/1.0/DECOMPILED/`; 0.1.x targeted 1.0.21).
`libs-Tools` = `~/ArchShare/WubarrkCODING/ValheimMods/libs-Tools` (the live copy; `PAUSED/libs-Tools`
is a snapshot).

Decided with the user on 2026-11-17, replacing the paused weapons/staves/armor plan at
`~/ArchShare/WubarrkCODING/ValheimMods/PAUSED/Runic/PLAN.md`. That plan is history only: its donor
tables, Thorium chain and 7-weapon roster are **not** part of this design.

---

## 1. Pillars

| | Decision |
|:--|:--|
| Magic powers | **Spells learned into a spellbook**, 4 ready at a time, cast on keys |
| Magic weapons | **No new weapon roster.** Runes are **permanently inscribed onto vanilla items** |
| Schools | **The three aettir** of the Elder Futhark: Freyr's, Heimdall's, Tyr's. 8 runes each, 24 total |
| Progression | **Spread across all biomes**, Meadows (after Eikthyr) to Deep North. The aettir are **parallel schools**: each has early and late runes |
| Cost | **Cooldowns only.** No Eitr, stamina or new resource bar |

---

## 2. Spells and the spellbook

- **The spellbook is a craftable item that equips in the 1.0 trinket slot.** Without it equipped, no
  spells can be cast. It competes with vanilla trinkets (adrenaline powers) on purpose. It moved from
  the utility slot because VikingOS gives Wishbone and Demister their own slots, which would make the
  cost meaningless there.
- Opening the book shows every learned rune and the **4 spell slots**. The loadout is chosen there.
- **The spellbook window opens with Alt+B** (configurable, local).
- **Spells are cast with Alt+1, Alt+2, Alt+3 and Alt+4** by default (configurable; local, unsynced
  keybind config).
  - Vanilla binds nothing to Alt.
  - Vanilla fires a hotbar slot on its plain number key whether or not Alt is held (`Player.Update`
    checks `Hotbar{i}`). So a prefix on `Player.UseHotbarItem` skips the hotbar item while Alt is
    held and a spellbook is equipped.
- **Aiming varies by spell**: projectiles go toward the crosshair, ground spells land at the aimed
  point, self/ally spells centre on the caster.
- **Cooldown classes, by role:**
  - **S (short):** attacks.
  - **M (medium):** defence, control, support.
  - **L (long):** the ultimate of each aett, several minutes like vanilla Forsaken powers.
  - Exact seconds are config, tuned in a balance pass.
- **Cooldowns are kept by the server** (§7b), like the vanilla Forsaken power. Relogging or dying
  never resets a long ultimate.
- **The spellbook window uses the shared gilt-frame IMGUI theme** (`GiltFrameTheme`, `FrameStyle.Runic`),
  as TerroritySmellatory and YR do.

### Learning

A rune is learned when **both** conditions are met:
1. **You read its rune stone or use its tablet.** That teaches the rune.
2. **Your skill in its aett reaches the rune's tier level.** Only then can it be slotted.
   A learned rune below your skill level shows in the book as learned but locked.

Runes come from three sources:

**Rune stones (physical, in the world):**
- Stones appear in **newly generated dungeons and camps**: burial chambers, crypts, frost caves,
  infested mines, goblin camps, draugr villages, and so on.
- Dungeons get stones placed when the interior is generated, on room floors.
- Camps have no interior, so their stones go on the ground outdoors. Nothing in the workspace does
  this yet.
- **A stone is consumed on read.** The first player to read it learns the rune and the stone
  crumbles. The server decides who read it first.
- Dungeons that already exist do **not** get stones; their chests carry tablets instead.
- **BetterWorlds dungeon resets refresh stones** (default, no dependency): a BW reset rebuilds the
  interior through the same generator call, so the new interior is seeded again and the old one's
  stones go with it (Runic registers no BW keep rule). Dev-command locations (`location`) get no camp
  stones.

**Tablets in chests:**
- Rune tablets are items, used from the inventory, that teach a rune. They roll into **dungeon and
  camp chests**, old worlds included.
- **Old chests are topped up once.** After install, every dungeon and camp chest, looted or not,
  gets one tablet roll added once. Each chest is marked so it never repeats. This is how
  long-running servers get runes.
- **0.2.1 (decided with the owner 2026-12-02): the roll rides inside the chest's own loot roll.** The tablet roll and the
  chest shard roll (§3) are added to `DropTable.GetDropListItems` for every loot chest's table, so every roller of that
  table gets them: vanilla's fill, and per-player loot mods. **HearthShare** (Twigology) gives each player a personal
  share rolled on the server from the chest PREFAB's table; 0.2.0 added the tablet to the shared inventory after the fill,
  so HearthShare players never saw one (owner report 2026-12-02). A soft hook on HearthShare's `Roll(Container, Vector3)`
  lends the chest position, which picks the tier. The top-up marker is versioned: 1 = tablet roll (0.1.x/0.2.0),
  2 = tablet + shards; an old chest rolls only what it has not had (`Features/World/ChestLoot.cs`, `ChestTablets.cs`,
  `HearthShareCompat.cs`).

- **0.2.2 (owner 2026-12-06): only chests the world made.** Other mods put the crypt and camp chest prefabs in the build
  menu, loot table and all, and every placed chest paid out a Runic roll. A chest whose ZDO has a `creator`
  (`Piece.SetCreator`, written by `Player.PlacePiece`) gets no Runic loot, tablets or shards, on any path
  (`Features/World/WorldChests.cs`).
  - **The roll moved off the fill.** `Player.PlacePiece` instantiates the chest first; `Container.Awake` fills it inside
    that call, and the creator is written only afterwards. At the fill a chest being placed reads creator 0, like a world
    chest. So the fill adds nothing and leaves the chest owed one roll (marker 0); the owner's next
    `Container.CheckForChanges` tick pays it, after reading the creator. That is the same path as the old top-up.
  - HearthShare's personal shares still roll inside the prefab's table; the hook looks up the chest ZDO at the roll's
    position and skips a player-built one.
  - Not told apart (the ZDO says nothing): a chest spawned with no creator at all (the `spawn` devcommand, a build mod that
    never sets one). Whoever can do that can spawn shards directly.
  - `RunicSyncFloor` is 0.2.2, because the roll runs on the client that owns the chest.

**What a stone or tablet holds:**
- **A random rune of the area's tier or lower,** from any aett, **weighted toward the area's own
  tier** (decided 2026-11-17). Stones and chests share one pool and one weight ("Own Tier Weight").
- **It is fixed when created and visible.** Hovering a stone or reading a tablet's tooltip names the
  rune, so a group can hand each find to whoever needs it.

**Already known:**
- **Tablet:** using it breaks it into Rune Shards of its tier (§3).
- **Stone:** hovering says you already know it, and a first Use does nothing. A second Use breaks it
  into Rune Shards, which spends it for the whole group. The server drops the shards where the stone
  stood, so they are never lost to a disconnect.

**Boss drops:**
- **Each boss drops one tablet for every rune at its tier.** The roster's tiers are kept as drafted,
  so the count varies by boss (§4). The boss is the guaranteed source; stones and chests are random.
- Whether each player near the kill gets their own set (`m_onePerPlayer`) is left to the balance
  pass.

### Skills

There are **three new skills, one per aett**: Freyr's Aett, Heimdall's Aett and Tyr's Aett.
Each one gains experience from three sources:
- **Casting** a spell from that aett. This is the main source.
- **Learning** a rune from that aett: a lump sum on reading a stone or using a tablet.
- **Inscription bursts** of that aett's runes. This is **very minor** and only a trickle, so melee
  players aren't locked out of magic entirely.

**Aett skills lose experience on death like any vanilla skill.** Learned runes, inscriptions and the
spellbook loadout are never lost.

---

## 3. Inscriptions (magic weapons)

- **What can be inscribed:** vanilla **melee weapons, bows/crossbows and shields**.
- **One rune per item, permanent.** Once inscribed, it can never be removed or replaced.
- **The rune must be learned**, and the inscription tier must be unlocked at the Runic station.
- **The inscription echoes its spell:** each rune's burst is a smaller passive version of that
  rune's spell (see roster).
- **Runic Charge:** 5 hits with an inscribed item fill the charge, the inscribed rune's **burst
  fires**, and the charge resets.
  - Bows and crossbows count arrow/bolt hits.
  - Shields count blocks and parries.
- **The charge level shows on the item, visible to every player** (§7): the rune particles on a held weapon, shield or bow
  grow busier as it fills (0.2.2: no longer a glow on the item's surface, see §3c).
- **Inscription cost** is **Rune Shards** plus vanilla materials from the matching biome.
  - There is one shard per biome tier, e.g. "Black Forest Rune Shard".
  - **The rune's tier sets the shard tier,** whatever the item. Inscribing Sowilo (T8) needs Deep North
    shards even on an early weapon.
  - **Of the creatures, only starred monsters drop shards** (1★ and 2★), with 2★ dropping more often.
  - Duplicate tablets and stones also break into shards (§2).
  - **Dungeon and camp chests roll shards too** (0.2.1, owner 2026-12-02): 35% per chest roll ("Shard Chance"), 1–2 shards
    ("Shard Min" / "Shard Max") of the chest's area tier, Wastes Rune Shards in The Wastes. Rolled with the chest's loot
    like the tablet (§2), so HearthShare's personal shares include it, and once as the top-up of chests that filled before.
- **Burst strength = a share of the item's own damage, multiplied up by the rune's aett skill.**
  Better weapons and a stronger school both make bursts hit harder. Shields scale from block power.

---

## 4. The 24 runes

The tier is the rune's biome and the aett-skill level that unlocks it. **One tier per biome:**

| Tier | Biome | Boss (drops that tier's tablets) | Runes at this tier |
|:-:|:--|:--|:-:|
| T1 | Meadows | Eikthyr | 4 |
| T2 | Black Forest | The Elder | 5 |
| T3 | Swamp | Bonemass | 3 |
| T4 | Mountains | Moder | 3 |
| T5 | Plains | Yagluth | 3 |
| T6 | Mistlands | The Queen | 3 |
| T7 | Ashlands | Fader | 1 (Wunjo) |
| T8 | Deep North | Kall Fimbulbringer | 2 (Sowilo, Othala) |

The roster's tiers are kept as drafted, so boss drops vary (decided 2026-11-17). Fader's single
tablet is the thinnest; revisit in the balance pass if it feels bad.

Spells hit allies with buffs and heals; damage follows the vanilla PvP toggle (§7).

Colour per aett (one colour per school):
- **Freyr's:** gold/green.
- **Heimdall's:** ice-blue/white.
- **Tyr's:** crimson/iron.

### Freyr's aett

| Rune | Spell | Tier | CD | Spell | Burst (inscribed) |
|:--|:--|:-:|:-:|:--|:--|
| Thurisaz | Thurs-Thorn | T1 | S | Lightning strike at the crosshair | Small lightning hit |
| Fehu | Plenty | T1 | M | Group health + stamina regen | Brief self regen |
| Kenaz | Torch | T2 | S | Fire bolt that burns | Burn on target |
| Uruz | Aurochs Rush | T3 | M | Forward charge with knockback | Knockback on hit |
| Raidho | Swift Road | T4 | M | Group move speed, less stamina drain | Self speed |
| Ansuz | Odin's Word | T5 | M | Cone shout: stagger/fear | Stagger |
| Gebo | Gift | T6 | M | Heal an ally with your own health | Heal nearest ally |
| Wunjo | Joy | T7 | L | Group cleanse + big buff | Self cleanse |

### Heimdall's aett

| Rune | Spell | Tier | CD | Spell | Burst (inscribed) |
|:--|:--|:-:|:-:|:--|:--|
| Isa | Ice Lock | T1 | M | Freeze/root target | Short slow |
| Eihwaz | Yew Bark | T2 | M | Self damage reduction | Brief armor buff |
| Nauthiz | Need-fire | T2 | M | Self heal, bigger at low health | Small heal at low health |
| Hagalaz | Hailstorm | T3 | S | Ground-target hail area | Frost hit |
| Jera | Harvest | T4 | M | Drain nearby foes, heal self | Small life drain |
| Perthro | Lot-cup | T5 | M | Random boon (gamble) | Random small boon |
| Algiz | Elk-Ward | T6 | M | Ward on an ally that absorbs damage | Small self shield |
| Sowilo | Sunburst | T8 | L | Spirit nova, extra against undead | Spirit damage hit |

### Tyr's aett

| Rune | Spell | Tier | CD | Spell | Burst (inscribed) |
|:--|:--|:-:|:-:|:--|:--|
| Tiwaz | Tyr's Mark | T1 | S | Mark a target: it takes more damage | Short mark |
| Berkano | Birch Bloom | T2 | M | Burst heal on self or ally | Small self heal |
| Laguz | Undertow | T2 | S | Water wave: knockback + Wet | Applies Wet |
| Ehwaz | Sleipnir's Stride | T3 | M | Short blink/leap | Brief speed |
| Mannaz | Kinship | T4 | M | Group damage buff (war cry) | Self damage buff |
| Ingwaz | Seed of Ing | T5 | S | Planted delayed explosion | Delayed small blast |
| Dagaz | Dawnbreak | T6 | M | Blinding flash: foes lose their target | Stagger |
| Othala | Homecoming | T8 | L | Channel, then recall to bed. **Blocked when carrying non-teleportable items**, like portals | None (utility) |

Lean on vanilla damage types wherever they fit: `Lightning` (Thurisaz), `Fire` (Kenaz), `Frost`
(Hagalaz, Isa), `Spirit` (Sowilo, which is also vanilla's anti-undead type). Vanilla `Wet`, burning
and frost-slow effects are reused where they match rather than authored again.

---

## 2b–4c. Release 0.2.0 (approved by the owner 2026-11-27)

The owner approved all of this on 2026-11-27. The plan page is https://claude.ai/artifact/5J2c7Yf2kVX6QZJFfhSqRr. Game target: **1.0.31**
(`libs-Tools/1.0/DECOMPILED/`, per-type `libs-Tools/Decompiled_1.0.31/`). Core contracts for all of it are in place (see FEATURES.md
"0.2.0 Core contracts").

### 2b. The spellbook window

- **It can be opened and used without the inventory.** Alt+B opens it anywhere. While it is open:
  - the mouse is free and visible;
  - movement, attacks and camera look are blocked.
- The book also frees and shows the cursor itself on every frame it is open (`ZCursor`). It no longer relies only on the
  StoreGui trick, so a mod that re-locks the cursor can't trap it.
- Alt+B with the inventory open closes the inventory and opens the book.
- The click that opens or closes the book never swings a weapon.
- Esc or Alt+B closes it.
- **Equipping:**
  - Hover a rune and press 1–4: it goes in that slot.
  - Drag a rune onto a slot: it goes in that slot.
  - Left-click a rune: it goes in the first empty slot. If all four are full, the rune is only selected.
  - Right-click a slot: clears it. This replaces the Clear button.
- **Right-click a ready rune to cast it.** The book closes, and the spell fires at the crosshair through the normal cast
  pipeline (`RunicCasting.TryCastRune`). The server's checks are unchanged and don't require the rune to be in a slot.
- **The glow colour picker** is a row in the book: 12 swatches (`RunicGlowColor.Swatches`), a hex box and a reset (§3c).
- Bind-runes show their two parents, e.g. "Thurisaz+Fehu" (`RuneDef.Label`).
- Wastes spells are hidden when The Wastes isn't installed (`RuneCatalog.OfAett` already filters them).

### 3b. Armor inscriptions

- **What can be inscribed:** helmet, chest and legs (`ItemRunes.IsArmor`). As with weapons, it's one rune per piece and
  permanent.
- **Only defensive runes go on armor** (`RuneDef.ArmorOk`; `ItemRunes.CanInscribeWith` enforces it). That is 14 runes:
  - 8 existing: Fehu, Gebo, Wunjo, Eihwaz, Nauthiz, Algiz, Berkano, Dagaz;
  - 6 new: Oasis Bloom, Mending Light, Gjallar Call, Warden's Aegis, Tyr's Oath, Rallying Light.
- **Armor charge:** 5 hits TAKEN fill it (configurable). It is separate from the weapon charge and is published as player
  ZDO `wubrunic_armor_charge`.
- **When it fills,** each DIFFERENT rune on the worn armor bursts once (`BurstContext.FromArmor`). The same rune on two
  pieces bursts once. Then the charge resets.
- **Burst strength** comes from the piece's armor value at quality 1 (the same share formula as weapons, class bonuses applied
  once by Inscriptions). **It grows with upgrades** (owner, 2026-11-27: keep the base values, increase as armor is upgraded):
  ×(1 + Armor Burst Per Upgrade × (quality − 1)). The default is 0.25, so quality 4 is ×1.75.
- **Burst targets:** the wearer and allies; the attacker for Dagaz. Never damage the wearer.
- **Armor runes on the network:** player ZDO `wubrunic_armor_inscribed` (6 bits per slot plus hits needed).
- **Weapon runes on the network:** the 36 runes no longer fit 5 bits, so weapon slots move to `wubrunic_inscribed2` (6 bits
  per slot). 0.2.0 stops writing `wubrunic_inscribed`. Every peer runs 0.2.0 (ModRequired version match).

### 3c. Gear VFX and the one glow colour

- **0.2.2 (owner 2026-12-06): the glow on the item itself is OFF by default.** "After imbuing a weapon and armor the glow
  isn't working right and it makes the object look like crap; keep the rune effect, lose the glow."
  - Why it looked bad: almost no vanilla item has an emission mask, so the glow (emission on every material, a metal
    tint, vanilla's upgrade sheath recoloured, a point light; on armor the whole piece) lit the WHOLE model. AwayFromHome's
    Keeper Stone hit the same wall: **no mask, no glow** (an unmasked glow reads as an object made of light, and dimming
    it only makes a paler one).
  - **Kept, in the wearer's colour:** rune particles on held weapons, shields and bows; the swing-trail colour; the spray
    of runes on a burst (weapon and armor); the class-set sparks. An inscribed item otherwise looks exactly as it did.
  - **A class armor piece keeps the glyph lines it was crafted with** (its class colour); inscribing no longer recolours
    or brightens them.
  - The old glow is the LOCAL setting "Item Glow" (Inscriptions - Client, default off). The bullets below marked (glow)
    describe it and apply only while it is on. A slot is re-dressed when the setting flips.

- **One colour per player** for ALL their inscribed gear: armor, weapons, bows and shields. That covers the charge glow, the
  burst flare and the class-set sparks, whatever runes are on the gear. The owner's words: "no blue head with red chest and
  purple pants".
- **Choosing it:** the player picks it in the spellbook. The default is Runic gold.
- **Storage:** saved in `Player.m_customData` (`wubrunic.glowcolor`) and published to the player ZDO (`wubrunic_glow_color`).
  Every peer draws the WEARER's colour (`RunicGlowColor.For(character)`).
- **Aett colours** stay for spell VFX and UI text, but never for gear glow.
- **Runic class armor** (Mage, SpellSword, Paladin):
  - (glow) The existing glyph lines (their emission maps) light in the chosen colour.
  - (glow) The glow brightens in 5 steps with the armor charge and flares on the burst.
  - A full inscribed class set (helmet, chest and legs of one class) adds slow rune sparks rising while the charge is full.
- **Vanilla and other armor:** (glow) a soft emissive glow in the chosen colour on the piece's own material, plus the same
  steps and flare. No sparks.
- **Weapons:** (glow) today's glow and charge visuals switch from the aett colour to the chosen colour.
- **Visual intensity** stays a local setting.
- **Everything is read from ZDO values** in `VisEquipment.UpdateEquipmentVisuals`. Nothing is sent every frame.
- **Look approval:** before release the owner gets screenshots of each class at T1 and T4, in sample colours, at every charge
  step, the burst and the sparks (morning sun, §9 32).

### 3d. Inscribing pulls from nearby chests

- **The cost is now described as vanilla `Piece.Requirement[]`:**
  - checked with `Player.HaveRequirementItems` (through a transient `Recipe` with only `m_resources`);
  - spent with `Player.ConsumeResources`.
- So any chest-crafting mod that hooks vanilla crafting counts the Runic table:
  - **QoLoLoL CraftyBoxes** (New Dawn) adds chest contents only inside `HaveRequirements` / `HaveRequirementItems` /
    `ConsumeResources` / `InventoryGui.SetupRequirement` / `DoCrafting`. This was checked by decompiling `QoLoLoL.dll` from
    the New Dawn Gale profile.
  - **AzuCraftyBoxes** is expected to work the same way. It needs one test.
- **Each cost line shows met / not met (✓/✗).** An exact count isn't possible, because chest totals aren't readable in a way
  that works for every mod. Without such a mod, the cost behaves exactly as before.
- **Wastes spells cost** `RunicIds.ShardWastes` plus a Wastes material (`RunicIds.ShardFor(rune)`). The default material is
  `OrichalcumScrap`.

### 4b. The 12 bind-runes

All 24 Elder Futhark runes are taken, so each new spell is a **bind-rune**: two runes of the same aett drawn as one glyph
(`RuneGlyphs.Binds`, atlas cells 24–35, 6×6 atlas). Ids are the spell names: they're save identity, so never rename one.
They're learned like any rune (stones, tablets, boss drops). Two elemental attacks plus two defence/heal spells per aett.

| Id | Aett | Parents | Tier | CD | Spell | Burst | Armor |
|:--|:--|:--|:-:|:-:|:--|:--|:-:|
| BrambleBlight | Freyr | Thurisaz+Fehu | T3 | S | Thorn patch at aim point: poison over time + slow | Poison on target | |
| ChainLightning | Freyr | Thurisaz+Raidho | T5 | S | Bolt jumps to 3 more foes, weaker each jump | Arc to one nearby foe | |
| OasisBloom | Freyr | Fehu+Gebo | W | M | Spring ring 10 s: allies inside heal over time (Wastes twist §4c) | Heal pulse; on armor slows heat build-up | ✓ |
| MendingLight | Freyr | Gebo+Wunjo | T7 | M | Big heal on one ally, clears burning and poison | Clear one DoT from self | ✓ |
| GjallarCall | Heimdall | Algiz+Nauthiz | T2 | M | Taunt: nearby foes target you; you gain armor + stagger resist | Brief armor buff | ✓ |
| FrostLance | Heimdall | Isa+Hagalaz | T4 | S | Ice spear through 2 foes, slows | Frost hit | |
| WardensAegis | Heimdall | Algiz+Eihwaz | T5 | M | Smaller absorb shield on every ally in range | Small absorb shield | ✓ |
| Sirocco | Heimdall | Hagalaz+Perthro | W | S | Cone of scorching sand: fire + slash, foes lose target 2 s (Wastes twist §4c) | Sand-burn hit | |
| StormSurge | Tyr | Laguz+Tiwaz | T5 | S | Lightning bolt; double damage + stun on Wet foes | Lightning hit, more on Wet | |
| TyrsOath | Tyr | Tiwaz+Mannaz | T6 | M | Allies in range take 20% less damage; you gain armor | Brief damage reduction | ✓ |
| SunforgeBrand | Tyr | Ingwaz+Dagaz | W | S | Sun-fire pillar at aim point after 1 s: fire + spirit, burning ground (Wastes twist §4c) | Fire hit | |
| RallyingLight | Tyr | Berkano+Dagaz | T8 | L | Group heal + cleanse, then 3 s of 90% damage reduction | None on weapons; on armor: small heal pulse + 2 s of 40% damage reduction | ✓ |

**Tablets per boss after 0.2.0:**

| Boss | Tablets |
|:--|:-:|
| Eikthyr | 4 |
| The Elder | 6 |
| Bonemass | 4 |
| Moder | 4 |
| Yagluth | 6 |
| The Queen | 4 |
| Fader | 2 |
| Kall | 3 |
| Ragnaros (The Wastes) | 3 |

The total is 36 runes. Cooldown seconds and magnitudes are set in the balance pass.

### 4c. The Wastes spells (Oasis Bloom, Sirocco, Sunforge Brand)

- **Soft link only** (`Core/WastesCompat.cs`): no reference to The Wastes' assembly, and no Jotunn. Runic finds it by its
  GUID `com.monkeymagicman.thewastes` and calls `TheWastes.WastesBiome.Is` by reflection.
- **Without The Wastes,** the three spells are hidden, never roll and never drop.
- **Where they come from:** only in the Wastes. That means:
  - stones in its dungeons (they use vanilla `DungeonGenerator`, so the stone seeding reaches them unchanged);
  - tablets in Wastes chests;
  - **Ragnaros** (the creature with key `colossus` in `WastesCreatures`) drops all three.
- **Cost:** a Wastes Rune Shard (`Runic_Shard_Wastes`, dropped by starred Wastes creatures) plus a Wastes material.
- **Skill and station gates:** the T7 level (`RuneCatalog.WastesTier`).
- **Wastes twists** (they do nothing outside the Wastes, and the spells still work anywhere):
  - **Oasis Bloom:** inside the ring the heat meter cools. Leaving it applies The Wastes' own `TheWastes_HeatResist` for
    3 min (`WastesCompat.HeatResistHash`, by hash, the effect its mead grants).
  - **Sirocco:** double reach while `WastesCompat.IsSandstorm()`.
  - **Sunforge Brand:** +50% while `WastesCompat.IsWastesDay(point)`.
- **Bug fixed in this release:** `WorldTiers.TierOf` returned T1 for the Wastes biome (id 1024 via EWD), so Wastes
  tombs and chests rolled Meadows runes. The Wastes now counts as T7, and its pool adds the Wastes spells.

### 4d. Ninefall (release 0.3.0)

Ninefall is an upcoming Valheim overhaul from the same studio. It adds no player magic of its own: Runic is its magic system.
Ninefall publishes a small read-only API, `Ninefall.Core.NinefallApi` (API version 1), and Runic asks it two questions. The
details of Ninefall's realms stay in Ninefall's own design and are not repeated here.

**What it fixes on a Ninefall world:**

| # | Where in Runic | What Ninefall changes | Without the link |
|---|---|---|---|
| R1 | `BossDrops.BossTier`: the vanilla eight by prefab hash | Some realm bosses are new prefabs | Those bosses drop no tablets |
| R2 | `WorldTiers.TierOf`: unknown biomes fall to `return 1` | A realm can be a partner mod's own Expand World Data biome | Its stones, chests and shards roll Meadows-tier runes |

- **Soft link only** (`Core/NinefallCompat.cs`, shaped like `WastesCompat`): no reference to Ninefall's assembly and no Jotunn.
  Runic finds it by GUID `wubarrk.ninefall.core`.
  - Linking happens once, on the first call after the world exists (an earlier call answers 0 and does not use up the try): `Type.GetType("Ninefall.Core.NinefallApi, Ninefall.Core")`,
    then `ApiVersion` read with `GetRawConstantValue()`. Anything but 1 logs one warning, links nothing and answers 0 (the version
    goes up only when a signature changes). `RealmTier(Heightmap.Biome)` and `BossTierByHash(int)` are bound with
    `Delegate.CreateDelegate`, so no later call goes through reflection. A missing type or method logs one warning.
  - Every call is wrapped in try/catch and answers 0 on any error; Runic then behaves as it does without Ninefall.
- **`WorldTiers.TierOf`** checks, in order: `WastesCompat.IsWastes` → `RuneCatalog.WastesTier` (stays first: it also picks the
  Wastes pool through `IsWastesSpot`); then `NinefallCompat.RealmTier(biome)` when above 0; then the vanilla switch. Ninefall keeps
  every vanilla id at its vanilla number, so only partner-realm biomes change. The ocean never reaches `TierOf` (`TierAt` walks to
  land first). `TierAt` feeds stones, chests and shards, so this one line covers all three.
- **`BossDrops.BossTier`:** after the vanilla and Ragnaros lookup misses, `NinefallCompat.BossTierByHash(zdo.GetPrefab())`; a tier
  above 0 drops every ordinary rune of that tier, the same set as the vanilla boss of that tier. Misses are not cached (Ninefall's
  bosses register as they are built). Who drops, where and when are unchanged: the boss's owner, inside vanilla's own gate.
- **Server authority (§7b):** unchanged. Tiers come from static data that every peer agrees on, with nothing sent over the network
  and nothing for a client to claim.
- **ServerSync:** one synced, server-locked bool, **"Ninefall Link"** (section `World - Compatibility`, default on; owner
  2026-12-08). On, the link works by itself when Ninefall is installed. Off, `TierOf` and `BossTier` skip Ninefall's
  answers, and Runic behaves as without Ninefall. It is read at each call, so a change applies at once, with nothing to
  reload. Stones and loot already placed keep what they rolled. The server's value reaches every peer, so whoever owns the
  stone, chest or kill uses the same rule. `RunicSyncFloor` is 0.3.0: a boss's owner can be a client, an older client that
  owns a Ninefall boss would drop nothing, and every peer must know the switch.
- **Menus v2 / 9L:** no new window and no new player text, only log lines. The switch's name and description stay English
  (9L rule 6: config keys are file keys, and ConfigurationManager has no localization).
- **Not covered:** a boss that belongs to a partner mod (not to Ninefall) needs Runic's own soft link to that mod, like the
  Ragnaros line; each is its own change. Nothing else in Runic is affected: Ninefall keeps the vanilla `Crystal` prefab and the
  vanilla biome ids, and none of its names clash with `Runic_*` or `runic_`.
- **README:** a Ninefall row goes into the compatibility table once Ninefall is public.

### 4e. Languages (9L, release 0.3.0)

The studio's 9L schema (`libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md`), in the no-Jotunn shape of Njord 2.1.2.
- **Every player-visible word is a `$runic_` token** (or a vanilla one, such as `$biome_*`). Features add the English from
  Init through `RunicWords.Add`; much of it is built from the rune catalog, so the code is the English source.
- **`Core/RunicWords.cs`:** a `Localization.SetupLanguage` postfix writes every Runic key into Valheim's own dictionary,
  English first and the language on top, then flushes the LRU cache. A key a language lacks stays English.
  - The nine languages are embedded as `Runic.Translations.<Language>.json` (from `Translations/<Language>/runic.json`).
  - Player overrides: `BepInEx/config/Runic/Translations/<Language>/*.json`, later wins key by key; a broken file is a
    warning, never an error. `TEMPLATE-English.json` sits at the folder's top level, rewritten when the English changes.
  - `FlatJson` (copied from Njord) reads and writes the files: no JSON library.
- **Values in messages** use `$1`, `$2` (`Localization.Localize(token, words...)`), so each language orders them freely.
- **Stays English** (9L rule 6): config names and descriptions, the console, the log and admin command text.
- **Nothing travels as text between peers:** every message Runic shows is built on the machine that shows it.
- **Gate:** `tools/check_translations.py` (0 failed of N, against the template a server smoke writes), the server smoke's
  9L lines (11 languages with a test override, the broken file skipped), autotest phase T (every token in every language,
  spellbook pictures in German, Russian, Chinese, Japanese and Korean).

---

## 5. Class armor sets

These are the three sets from the old plan, repurposed into classes. Each class comes in **4 biome
tiers** (12 sets), and each tier upgrades through **quality levels** like vanilla gear.

| Armor tier | Crafted from | Light (Mage) donor era | Medium (SpellSword) | Heavy (Paladin) |
|:-:|:--|:--|:--|:--|
| 1 | Black Forest–Swamp | Troll / Root era | Troll / Root era | Bronze era |
| 2 | Mountains–Plains | Fenring / Wolf / Padded era | Wolf / Padded | Iron / Padded |
| 3 | Mistlands–Ashlands | `ArmorMage` → `_Ashlands` | `AshlandsMedium` | `Flametal` |
| 4 | Deep North | `DeepNorthMage` | `DeepNorthMedium` | `DeepNorthHeavy` |

Exact donors are picked once the armor numbers are re-measured on 1.0.21 (§8).

| Set | Weight class | 3-piece bonus |
|:--|:--|:--|
| **SpellSword** | Medium | Runic Charge builds faster, bursts hit harder |
| **Paladin** | Heavy | Bigger ally buff/heal radius, stronger shield-inscription bursts |
| **Mage** | Light | Shorter spell cooldowns, stronger spells |

---

## 6. The Runic station

- **It can be built in the Meadows, after Eikthyr,** from wood, stone and an Eikthyr drop (e.g. Hard
  Antler). The spellbook and T1 spells are usable from then on. Like the workbench and forge, it
  gets one **extension per biome**.
- **Tiers start at higher station levels, as in vanilla.** Each armor tier's recipe needs a minimum
  station level (e.g. the Mountain tier needs level 3). Quality stars stack on top of that, since
  each star needs one more level. So late tiers need most of the extensions built.
- Inscription tiers are gated the same way, by station level.
- The **spellbook** is crafted here.

---

## 7. Multiplayer rules (acceptance criteria, not nice-to-haves)

- **Allies:** heals and buffs apply to group members in range. **Damaging spells hurt players only
  when vanilla PvP allows it**, exactly like weapons.
- **Everyone sees every effect.** Spell VFX, inscription glows and Runic Charge must render for
  remote players too. VFX may read only replicated state: equipped items, ZDO values, and networked
  spell/projectile prefabs. A `if (player != Player.m_localPlayer) return;` in a VFX path is a bug.
- **State lives where it persists and replicates naturally:**
  | State | Where |
  |:--|:--|
  | Learned runes, skill-gated unlocks | The server's record, `<world>.runic.json` (§7b) |
  | Aett skills | The server's record; mirrored into vanilla `Skills` (custom skill types) for display |
  | Spell cooldowns | The server's record, end times in world time (§7b) |
  | Spell loadout (4 slots) | The spellbook item's `ItemData.m_customData` |
  | Inscription | The inscribed item's `ItemData.m_customData` (travels with the item: chests, drops, trades) |
  | Runic Charge level | Player ZDO int, owner-written, read by all |
  | Stone consumed / dungeon seeded | The stone's / dungeon's ZDO |
- **The server is the authority** for stone consumption and dungeon seeding. A stone can't be
  learned twice in a race.
- **ServerSync with `ModRequired = true`.** Vanilla clients must not join: a vanilla client opening
  a chest wipes modded items for everyone.
- Gameplay numbers (cooldowns, burst strength, XP rates) are **synced**. Keybinds and visual
  intensity are **local**.

---

## 7b. Server authority (decided 2026-11-17)

**The server owns progression and casts.** Clients only mirror the server's record for the UI and ask
permission. Vanilla trusts clients for inventory and skills; Runic is deliberately stricter.

**What the server owns, per player:**

| State | Server-side | Client sees |
|:--|:--|:--|
| Learned runes | The record's learned set | A mirror pushed by the server |
| Aett skills (3) | XP and level in the record | Mirror copied into the vanilla Skills entry (display, local scaling) |
| Spell cooldowns | End time per rune, in world time (`ZNet.GetTimeSeconds`) | Remaining seconds, pushed by the server |
| Class set (for cooldown/power bonuses) | Read from the player's character ZDO equipment hashes (helmet, chest, legs) | n/a |

**Record key:** `<platform id>:<player id>`.
- The platform id is the peer's socket host name: the Steam or platform account, which the client can't
  forge.
- The player id is `s_playerID` from the character ZDO (libs-Tools/PLAYER-IDENTITY-FACTS.md).
- Together they keep each character's record separate. They can't be borrowed by another account.

**Persistence:** a JSON file beside the world save (`<world>.runic.json`), written atomically (temp file
then rename) whenever the world saves, and on shutdown. Loaded when the server starts. Single-player and
listen hosts run the same code; the host is the server.

**Protocol** (each connection's own `ZRpc`, never routed RPCs; the connection a message arrives on is the
sender's identity, never the payload. Transport details in "Implementation decisions" below):
- **Hello, client to server**, sent when the local player spawns. The server answers with the full state:
  learned runes, the 3 skill XP and level values, and cooldowns remaining.
- **Cast request, client to server**: sequence number, rune id. The server checks learned, aett skill
  level against the tier gate, and cooldown, then answers.
  - **Approved:** the server starts the cooldown, raises cast XP, and replies with the spell power (skill
    factor) and the cooldown length. The client then runs `ISpell.Cast` using the **server's** skill
    factor.
  - **Refused:** the reply carries a reason token.
  - Casting therefore waits one round trip (your ping).
  - If a spell's `Cast` then returns false (no target, and so on), the client sends a **cast void**. The
    server refunds that cooldown, only within a few seconds of approving it.
- **Othala refund, client to server**: shortens Othala's cooldown to the cancel value. Accepted only during
  the channel window after an approved Othala cast.
- **Learning:**
  - **Rune stones:** the server writes the record directly when it approves a read. No client claim is
    involved.
  - **Tablets:** the client reports using one (`learn request`). The server can't see inventories, so this
    has vanilla-level trust. It is rate-limited and logged.
- **Inscribe request, client to server**: the server checks the rune is learned and that a Runic station
  is within reach of the player's position (from the ZDO). Only then does the client spend the items and
  write the inscription.
- **Burst XP, client to server**: rate-limited and capped per minute.
- **State push, server to client**: after any change, the server pushes the changed parts.

**Death penalty:** the server applies vanilla's skill-loss rule to the 3 aett skills when the player dies.
It detects the death from the server's own view (the tombstone ZDO or the character's dead state), not from
a client message.

**Core API stays the same for features.** `PlayerRunes.GetLearned/IsLearned`, `SpellCooldowns.Get/IsReady`
and `AettSkills.Level/Factor` now read the mirror. Writes (`Learn`, `Start`, `Raise`) become requests, or
are allowed only on the server.

### 7b. Implementation decisions (Core/Authority, 2026-11-17)

Code: `Core/Authority/`. Feature API: FEATURES.md "Authority API". Verified against the 1.0.21 client and server
assemblies (decompiled locally from the Steam installs; the libs-Tools share was unreadable that afternoon).

- **Identity.** Platform id = `ZNetPeer.m_socket.GetHostName()`, normalised like vanilla's `ZNet.ListContainsId`
  (a Steam socket returns the bare SteamID, a PlayFab socket `Steam_…`; both become `Steam_<id>`). Player id =
  `s_playerID` on the character ZDO. The host's own player uses `PlatformManager.DistributionPlatform.LocalUser`
  (`"local"` if none). A request that arrives before the character ZDO has synced gets `not_ready`; the client
  repeats Hello every 3 s until it has a state.
- **Transport (`RunicRpc`, rebuilt 2026-11-17 on per-peer ZRpc).** Ported from TerroritySmellatory
  (`Net/ConnectionPatches.cs`, `Net/Protocol.cs` "THE WIRE"; libs-Tools MASTER_IMPLEMENTATIONS #31,
  `IMPLEMENTATIONS/TerroritySmellatory.md` §3). Every message travels as one `ZPackage` over a connection's own
  `ZRpc`, registered per connection in a `ZNet.OnNewConnection` postfix (ServerSync's seam: before any handshake
  traffic, redone for every connection of every session, so nothing goes stale across world joins).
  - **Identity:** on the server the `ZNetPeer` is captured in the handler closure, so the connection is the sender;
    `RunicSender` carries its uid, socket host name (+ normalised platform id), admin verdict
    (`ZNet.IsAdmin(peer.m_socket.GetHostName())`), character ZDOID/ZDO and `s_playerID`. Messages from a peer that
    is not `IsReady()` (no PeerInfo yet) are ignored.
  - **Direction by registration:** a to-server name is registered only on the server's client connections, a
    to-client name only on a client's server connection. A message sent the wrong way finds no handler and vanilla
    drops it silently (`ZRpc.HandlePackage`), exactly as a vanilla peer drops all of Runic's.
  - **Why not routed:** a routed RPC's sender id is whatever the client wrote
    (ROUTED-RPC-SENDER-AND-COMPANION-LINK-FACTS §1); a routed `Everybody` is relayed client-to-client by the server;
    and Wonderland's ModEnforcement kicks a non-admin for an unknown routed hash. None of that applies to ZRpc, so the
    old header-peek guard on `ZRoutedRpc.RPC_RoutedRPC` is gone from Core.
  - **Broadcast** (`RunicRpc.Broadcast`, cosmetic effects such as `RuneFx`): client -> server -> every other peer
    whose character is in the world (`IsReady` and `m_characterID` set), plus the listen host's own player; from
    the server, to all of them. The server re-sends the bytes itself after a 4 KiB size cap, a per-client token
    bucket (20/s, burst 40) and the feature's optional relay filter; receivers still clamp what they draw.
  - **No peer for the host's own player** (single player, listen host): to-server messages, to-client messages for
    `ZNet.GetUID()` and the sender's own copy of a broadcast are queued and delivered on the next frame, so a reply
    is never synchronous anywhere. A dedicated server has no local player and gets no local broadcast copy.
- **File.** `<save data>/worlds_local/<world>.runic.json` (+ `.tmp` during a write, `File.Replace`). Beside the
  world **folder**, not inside it, so vanilla's rename/backup/copy plumbing never deletes it; it is not backed up
  with the world either. Cloud-stored worlds still keep it in the host's local folder. Saved on
  `ZNet.WorldSaveStarted` (every world save, including `Shutdown(save)`) and in a `ZNet.OnDestroy` prefix;
  loaded in a `ZNet.Awake` postfix on the server. An unreadable file is moved to `.corrupt-<time>` (never
  overwritten) and the session starts empty with an error in the log.
- **Cast XP is granted when the void window closes** (config `4 - Authority / Cast Void Window`, 5 s), not at
  approval, so a voided cast earns nothing and void-spamming can't farm XP. Approval starts the cooldown at once.
- **Skill math** is vanilla `Skills.Skill.Raise` with `m_increseStep` 1 and `Game.m_skillGainRate` (world
  modifier); one level per raise at most; the server's level gates runes (`AettSkills.RequiredLevel`). The skill
  factor sent with an approval is `floor(level)/100` (vanilla's `GetSkillFactor` without status-effect skill
  modifiers, which the server can't see).
- **Server-side cast checks:** learned, tier gate, cooldown, spell registered, not dead and a spellbook in the
  trinket slot (both from the character ZDO: `s_dead`, `s_trinketItem`), ≥ 0.2 s since the last request.
  Cooldown = `ISpell.BaseCooldown × CooldownMultiplier × class bonus`, the class read from the character ZDO's
  `s_helmetItem/s_chestItem/s_legItem` (drop-prefab name hashes → ObjectDB → `m_setName`).
- **Cancel refunds** (Othala) are declared with `ServerRules.DeclareCancelCooldown(rune, cancel, window)`. One
  refund per approved cast, within the window; the result is `min(left, cancel × multipliers)`, at least 0.1 s.
- **Death** is read from the character ZDO's `s_dead` (scanned every 0.5 s for each peer, and the host's own
  player), once per character ZDO. Vanilla's rule: world key `DeathSkillsReset` clears; otherwise a hard death
  (more than the Player prefab's `m_hardDeathCooldown` world-seconds since the last death) lowers each aett skill
  by `level × m_DeathLowerFactor × Game.m_skillReductionRate` and zeroes XP; any death restarts the clock. The
  local vanilla copy also drops (vanilla `Skills.OnDeath`) and is then overwritten by the push.
- **Client-observed XP** (vanilla `RaiseSkill` on an aett type, e.g. a projectile whose `m_skill` is an aett skill,
  inscription bursts, legacy `AettSkills.Raise`) never touches local `Skills`; it is batched every 2 s and capped
  on the server at `Reported XP Per Minute` per aett (default 6, max 5 per report).
- **Tablet learns** are rate-limited (`Tablet Learns Per Minute`, default 6) and every one is logged.
- **Inscribe** needs the rune learned and a `Runic_Station` ZDO within `Inscribe Station Range` (default 6 m; the
  character ZDO position lags a little) of the player, searched in the player's zone and its 8 neighbours.
- **State push** sends the whole record (≤ 24 ids, 6 floats, the live cooldowns): simpler than deltas and small.
- **Null-SkillDef guard:** until Casting calls `AettSkills.MarkRegistered()`, a `Skills.GetSkill` prefix hands
  back a detached skill for aett types and every raise is a no-op, so nothing can put a null-`m_info` entry into
  `m_skillData` (which makes `Skills.Save` throw).
- **Admin commands** (`runic_grant`, `runic_revoke`, `runic_setskill`, `runic_resetcd`, `runic_who`): not
  cheat-gated; a client forwards them with `ZNet.RemoteCommand`, the server's adminlist check runs in
  `RPC_RemoteCommand`, answers return via `ZNet.RemotePrint`. Targets: `me`, a connected player's name (exact or
  unique prefix), or a saved record's name.
- **Trust limits (state them in docs):** a modded client can still run a spell's effects without asking (effects
  are client-side); the tablet and burst/hit XP reports are the client's word (rate-limited, capped, logged);
  `s_playerID` and equipment hashes are client-written ZDO values, but the platform id half of the key keeps a
  forged player id inside that account's own records.

## 8. Reuse map (cross-referenced 2026-11-17)

Paths are relative to `~/ArchShare/WubarrkCODING/ValheimMods/`. **YR** = `YggdrasilsReckoning/`, **BW** =
`BetterWorlds/modules/BetterWorlds.Dungeons/`, **D** = the 1.0.21 decompile. None of the sources below use
Jotunn in the code we'd take. **Status** says how far each source has been proven:
- **live:** shipped and played on 1.0.x.
- **booted:** built and booted on a server, never playtested.
- **decompile:** taken from the game code, nothing in the workspace does it.

The `:line` citations in `VALHEIM-API-REFERENCE/` and `IMPLEMENTATIONS/Runic.md` are from the pre-1.0
build. Their behaviour descriptions still hold; re-find the lines in the 1.0.21 decompile.

### Already in this project

| File | From | Notes |
|:--|:--|:--|
| `Core/PrefabCloner.cs`, `Core/RunicHash.cs` | `PAUSED/Runic/Core/` | Jotunn-free clone + register. Logic matches 1.0.21 (`UpdateRegisters`, `m_namedPrefabs`, `CopyOtherDB`) |
| `Core/RunicRegistry.cs` | YR `Registration/YggRegistry.cs` shape | One `TryRegister` from `ObjectDB.Awake`, `CopyOtherDB` and `ZNetScene.Awake`. Features add stages via `AddItemStage` / `AddSceneStage` |
| `Core/RunicConfig.cs` | TerroritySmellatory `Core/TSConfig.cs` | `ModRequired = true`, lock entry, synced/local split |
| `Core/NinefallCompat.cs` | Runic's own `Core/WastesCompat.cs` shape | Soft link by GUID, `ApiVersion` guard, `Delegate.CreateDelegate`, every call try/catch → 0 (§4d) |

### Spells (§2, §4)

| Need | Source | Status |
|:--|:--|:--|
| 3 aett skills | `WingsoftheValkyrie/FlyingSkill.cs` (whole file) + `FlyingSkillCommands.cs`. Skill id = `Math.Abs(stableHash("…"))`, `SkillDef` added in `Skills.Awake`, **`IsSkillValid` postfix is mandatory** or saved levels are dropped on load | live |
| Projectile spells (Thurisaz, Kenaz) | YR `Bosses/Elements/FireKit.cs:76-140, 259-276`: clone a donor projectile at `ZNetScene.Awake`, spawn with `IProjectile.Setup(owner, vel, -1, HitData…)` | booted |
| Ground-target spells (Hagalaz, Thurisaz strike) | YR `Bosses/Elements/LightningKit.cs:186-207`: spawn `lightningAOE`, call `Aoe.Setup` on its **child** Aoes | booted |
| Crosshair aim point | `MistsofAvalor/Commands/AvalorCommands.cs:243-257`: ray from `m_eye`, with a fallback point | live |
| Status effects (buffs, DoTs, slow) | YR `Registration/StatusEffects.cs:139` (`Ensure`), `Fatty/Synergies/SynergyEffects.cs:20-44`: code-built `SE_Stats`, `.name` set first, icons borrowed from vanilla Frost/Burning/Wet/Poison | live (Fatty) |
| Effects on allies | YR `Bosses/VariantBehaviour.cs:173-205`: `Player.GetPlayersInRange`, `SEMan.AddStatusEffect(int hash…)` (routes to the owner), `Character.Heal` (routes itself) | booted |
| Elk-Ward (Algiz) | Vanilla `SE_Shield` (`m_absorbDamage`, `SetLevel`). The skill level travels in the RPC, so it scales on remote allies | decompile |
| Fear / lose target (Ansuz, Dagaz) | ShadowsOfMidgard `Act/AlertDriver.cs:360-385`, `Act/BehaviorSystem.cs:437`. Only the creature's owner can change it | live |
| Uruz charge, Ehwaz leap | YR `Bosses/Elements/WindKit.cs:240-254`, `WingsoftheValkyrie/FlightController.cs`: `Character.ForceJump`, reset `m_maxAirAltitude` | booted / live |
| Othala recall | `TortalPortal/FilterPatch.cs`, `CorpseRun.cs:898-934`: `IsTeleportable(false)` (respects TortalPortal's filter), `PlayerProfile.GetCustomSpawnPoint`. **Don't copy** MistsofAvalor's `SE_AvalorRecall`: it teleports on death and has no checks | live |
| Cooldown display | Vanilla `Hud.UpdateGuardianPower` (Forsaken power readout); `Fatty/Patches/HudPatches.cs:264` | decompile / live |
| Free skill XP on projectile hits | Set `hitData.m_skill` to the aett skill; `Projectile.OnHit` calls `RaiseSkill` | decompile |

### Inscriptions and Runic Charge (§3)

| Need | Source | Status |
|:--|:--|:--|
| **The whole system** | **YR `Runecrafting/`** + `docs/WEAPON-IMBUES.md`: `Imbues.cs`, `CombatHooks.cs`, `ImbueSync.cs`, `ImbueUi.cs`, `WeaponDress.cs`. It is almost exactly our inscription design | booted |
| On-hit trigger | YR `CombatHooks.cs`: a `GetDamage` postfix, a `SEMan.ModifyAttack` proc, and a `Character.Damage` prefix on the attacker's side | booted |
| On-block / parry trigger | `Humanoid.BlockAttack` postfix (runs on the victim's client); `WhereTheCrowFlies/Patches/CombatReporter.cs:1253`. Vanilla's own block-charge (`m_maxBlockCharges`) is the model | live |
| Inscription survives forge upgrades | YR `Imbues.cs:238-290`, a `DoCrafting` prefix/postfix that carries `m_customData` across | booted, path confirmed on 1.0.21 |
| Glow visible to everyone | YR `ImbueSync.cs:28-50`: owner writes a ZDO int in `Humanoid.SetupVisEquipment`, every peer reads it in `VisEquipment.UpdateEquipmentVisuals` and tints the attached item (`UpgraderGlow`, `MeleeWeaponTrail`) | booted |
| Rune on the tooltip, badge on the slot | YR `ImbueUi.cs`: static `GetTooltip` postfix, `InventoryGrid.UpdateGui`, `HotkeyBar.UpdateIcons` | booted |

### Learning, world and saving (§2, §7)

| Need | Source | Status |
|:--|:--|:--|
| Learned runes per player | `Player.m_customData`. Read in a `Player.Load` postfix, write in a `Player.Save` prefix, and handle new characters in `OnSpawned`. Patterns: `Fatty/Progression/MilestoneStore.cs`, `WingsoftheValkyrie/FlightLog*.cs` | live |
| Stones in newly generated dungeons | BW `Patches/GenerationPatches.cs:181-219` + `Core/DungeonChests.cs:60-125`: a `DungeonGenerator.Save` postfix, raycast the room floors, write persistent ZDOs | live |
| Mark dungeons, find old ones | BW `Core/DungeonTag.cs:52-80, 181-275`: a tag on the generator ZDO; `AdoptAll` scans existing generators on the world's first tick | live |
| Stone consumed with server authority | `ValtimaOnline/TreasureMaps/TreasureServer.cs`: routed RPC to the server, flag the ZDO, reply to the reader, claim ownership, then `DestroyZDO` | live |
| Boss and monster tablet drops | `MistsofAvalor/Mobs/AvalorMobModifier.cs:226-266` (`EnsureKeyDrop`), or VALtima `TreasureClient.cs:272` (the server rolls the drop) | live |
| Tablet / book "use" | `ValtimaOnline/TreasureMaps/TreasurePatches.cs:35`: `Humanoid.UseItem` prefix | live |
| Admin RPC to a player's client | TerroritySmellatory.md §3 (per-peer `ZRpc`) | live |

### UI, input and visuals (§2, §5, §7)

| Need | Source | Status |
|:--|:--|:--|
| Spellbook window | `BarrkUI/HallOfArms/UI/HallOfArmsWindow.cs` (own canvas, Esc closes), `HallOfArmsPanel.cs:787` (vanilla tooltips), `NorseArt.cs` (code-drawn Norse 9-slice art). The IMGUI alternative is `libs-Tools/SharedUI/GiltFrameTheme.cs` (`FrameStyle.Runic`) | live |
| Input focus while a panel is open | `libs-Tools/SharedUI/UIFocus.cs` (`<Compile Include>`, never copy) | live |
| 4-slot spell bar on the HUD | `BarrkUI/HallOfArms/UI/QuickBar.cs`: `Hud.Awake` postfix, font copied from `hud.m_hoverName` | live |
| Keybinds | `WingsoftheValkyrie/ValkyrieInput.cs:36-51` (copies `TakeInput`'s checks, keyboard + gamepad), `BarrkUI/HallOfArms/Engine/QuickSlots.cs` | live |
| `$token` text | YR `Registration/LocalizationHook.cs` + `Words.cs` (re-add after `SetupLanguage`) | booted |
| Hammer piece (the station) | YR `Registration/Pieces.cs` (`blackforge` clone into the Hammer), `AwayFromHome/KeeperStone.cs:204, 500-570` | live (piece) |
| Recipes | YR `Registration/Recipes.cs` (re-entrant `m_recipes` add) | booted |
| Rune glyph textures | `PAUSED/Runic/VFX/RunicRuneTexture.cs` (16 glyphs as data) + `RunicRuneMaterial.cs`; `BarrkUI/.../RuneStrokes.cs` (17 Futhark runes as strokes) | live (donor) |
| Offline texture preview | `libs-Tools/CSharp/TexturePreview` (needs the rasteriser split from `Texture2D`) | tool |
| Armor donors on 1.0 | `libs-Tools/1.0/ASSET-DATA/sf_data.json` (1.0.15). **Re-run its `tools/` extraction on 1.0.21 before trusting numbers.** Tier ladders: Light `ArmorMage` 16 → `_Ashlands` 19 → `DeepNorthMage` 22; Medium `AshlandsMedium` 28 → `DeepNorthMedium` 34; Heavy `Flametal` 38 → `DeepNorthHeavy` 44; earlier tiers from Root/Fenring/Troll/Bronze/Iron/Padded/Carapace. Avoid `SP_`/`FW_` variants | data |

### Nothing to reuse: build from scratch

- **Spells:**
  - Casting from a key with no weapon attack.
  - Per-spell cooldowns.
  - Cone attack (Ansuz).
  - Short blink: `TeleportTo` is unusable, so use velocity/`ForceJump`.
  - Delayed explosion (Ingwaz).
  - Life drain (Jera, Gebo).
  - Damage-taken mark (Tiwaz): likely `SE_Stats.m_mods` set to Weak, untested.
  - Channelled cast with interrupt (Othala).
- **Multiplayer effects:**
  - **Cleanse, or removing a status effect on another player.** Needs a custom RPC to the target's owner.
  - Blinding or clearing a creature's target from a non-owner (Dagaz).
  - Player-cast area spells that respect PvP (see §9).
- **World:**
  - ~~Seeding stones into dungeons that already exist~~: dropped. Old dungeons get tablets in chests
    instead.
  - The one-time tablet top-up of existing chests.
  - A consumable world object with its own networked prefab (vanilla `RuneStone` has no ZNetView).
  - Anything placed in camps.
- **Station:**
  - **A custom crafting station that recipes target, with custom extensions.** Matching rules are known from the decompile (§9).
- **UI:**
  - Cooldown overlays for custom slots.
  - Opening a UI from an equipped utility item.
  - Gamepad bindings.
  - A custom tooltip seen working in game.
- **Visuals and data:**
  - A 24-glyph Futhark atlas.
  - 1.0.21 armor values.

---

## 9. Known traps (verified against the 1.0.21 decompile)

**Status effects and set bonuses**
1. **`SE_Stats.m_armorMultiplier` is a delta:** `armor *= 1 + m`. Use `-0.15` for −15%, never `0.85`.
2. **`SE_Stats.m_damageModifier` is ignored unless `m_modifyAttackSkill` matches.** It defaults to
   `None`, so set `Skills.SkillType.All`.
3. **Set bonuses need `m_setSize > 1`.** `GetSetCount` counts both hands, so class sets must use set
   names no weapon or shield carries.
4. **`m_stealthModifier` only matters while sneaking.** Lower is stealthier.
5. **Status-effect pitfalls:**
   - `.name`, not `m_name`, is the hash identity.
   - A negative `m_healthOverTime` does nothing; use the tick fields.
   - The instance overload of `AddStatusEffect` changes only the local copy.
   - Nothing removes a status effect remotely.

**Spells and multiplayer**
6. **Player-cast Aoe never hits players.** `Aoe.ShouldHit` rejects non-enemies unless `m_hitFriendly`,
   and same-`m_name` targets unless `m_hitSame`, and every player shares `m_name`. Set both from
   `caster.IsPVPEnabled()` on each cast. Projectiles respect PvP on their own.
6b. **An Aoe whose `m_skill` is an aett skill also rolls vanilla's random skill factor (0.4–1.0) on
    damage,** on top of our own ×(1 + skill) scaling. Prefer projectiles or direct hits for damage
    spells, or leave `m_skill` unset on the Aoe and raise XP yourself.
6c. **Target filter:** offensive spells use `SpellKit.IsFoe` (CanHarm plus `BaseAI.IsEnemy`), so tamed
    animals and neutral Dvergr are spared. `CanHarm` alone treats them as fair game.
6d. **Class burst bonuses live in `BurstContext.ItemPower`.** Inscriptions multiplies them in; a rune's
    `Burst` must not apply them again.
6e. **Legacy particle shaders soft-fade near surfaces.** `Legacy Shaders/Particles/*` (what `RuneMaterials` resolves
    to) fade a quad out as it nears opaque geometry, so a decal-style quad millimetres off a surface is invisible. Use it
    for free-floating particles only; draw surface glyphs with `Sprites/Default` (always included, alpha-blended, no
    depth fade). Found in the first in-game test (the rune stone's panel glyph).
7. **`Projectile.Setup` overwrites** damage, push and the status-effect hash from the `HitData` it is
   given. Put the effect in `HitData.m_statusEffectHash`. Projectile logic runs on the owner only.
8. **`TeleportTo` waits 2 s, needs `m_teleportCooldown >= 2`, and takes 8 s or more for distant trips.**
   A bed spawn with no bed within 5 m is void.
9. **`ZRoutedRpc.instance` is null at plugin Awake and replaced on each world join.** The sender id can
   be forged, so the server decides stone consumption. Runic's own messages therefore use `RunicRpc` (per-peer
   ZRpc, §7b "Transport"), not routed RPCs.

**Items and crafting**
10. **Forge upgrades wipe `ItemData.m_customData`.** `DoCrafting` removes the item and adds a fresh one,
    which would erase inscriptions. Carry the data across (YR `Imbues.cs:238-290`). 1.0.21 upgrades
    can also fail or break the item.
11. **Each quality star needs one more station level:** `max(1, m_minStationLevel) + (quality − 1)`.
    Decided: each tier's recipe starts at a higher `m_minStationLevel`, and stars stack on top (§6).
12. **Custom station identity.** `StationExtension.FindExtensions` matches by `CraftingStation.m_name`
    and de-duplicates by piece `m_name`. The cloned station and every extension need unique names, or
    workbench extensions and recipes attach to it.
13. **A piece shows in the Hammer only once every material is known.** Set `Piece.m_usage`. 1.0.21 has
    9 piece categories.
14. **Items with more than 10,000 total damage are flagged as cheated.** Clamp config multipliers.

**Saving and world**
15. **Config isn't available at `ObjectDB.Awake`.** Re-apply config-derived values on every pass and on
    `SettingChanged`.
16. **Never write bytes into `Player.Save` / `Load`; 1.0.21 appends its own.** Use `m_customData`.
    `Player.Update` can run before `Load`.
17. **Dungeon interiors sit at y > 2500.** Only raycasts against room colliders find floor; height
    queries mean nothing there. ZDOIDs change on every load, so key by zone or your own id.
18. **Write a ZDO key as 0 rather than `RemoveInt`.** Peers merge, so a removed key lingers.
19. **Only one `Hoverable` / `Interactable` per object.** On 1.0 the interface also needs
    `GetHoverOffset()`.
20. **Donor stats must be re-measured on 1.0.21.**

**UI and input**
21. **Alt+number also fires the hotbar item.** `Player.Update` checks plain `Hotbar{i}` without looking
    at Alt (1.0.21). Spells use Alt+1–4, so `Player.UseHotbarItem` must be skipped while Alt is held
    and a spellbook is equipped. VikingOS uses Alt+Z/X/C, P, J and F10, so avoid those.
22. **Input-focus rules:**
    - Set focus tokens from `Update`, never `OnGUI`, or the click that opens the window also swings.
    - Release every token on logout.
    - TextMeshPro text needs a font copied from a live text.
    - `Image.fillAmount` needs a sprite.

**Custom models on cloned pieces (Runic station, 2026-11-17)**
23. **One AssetBundle, one loader.** Unity refuses to open the same bundle twice ("another AssetBundle with the same
    files is already loaded"), so `runic_assets` is opened only by `Core/RunicBundle.cs`, for World and Items alike.
24. **Remove a donor's solid colliders; don't just disable them.** `WearNTear.SetupColliders` collects every collider,
    disabled ones included, and reads `collider.bounds` for its support boxes; a disabled collider reports empty bounds. Disable renderers instead of deactivating objects (§11 of VANILLA-PIECE-INTEROP-FACTS: WearNTear re-activates
    new/worn/broken and the snow shell). Clear `WearNTear.m_fragmentRoots`, or a broken piece throws the donor's shards.
25. **`Material.SetColor` sRGB-decodes in Valheim's linear colour space.** The art tables (station_materials.json) hold
    the linear multipliers the Blender renders used, so tints and HDR glows go in with `SetVector` (SetColor would turn a
    0.66 tint into 0.39).
26. **A donor locator can name a bundle root that is not a ZNetScene prefab.** `drakkar_sail` (linen's `sail_white`)
    exists in the client bundle but not in ZNetScene, so `GetPrefab("VikingShip")` never reaches it. The texture is the
    choice: StationLook falls back to finding the texture by name on any ZNetScene prefab (the Karve's sail) and logs where.

**Worn class armour on the player rig (2026-11-18)**
27. **VisEquipment's attach paths keep the template's WORLD scale.** `AttachArmor` does `Instantiate(child, bone,
    worldPositionStays: true)` and `AttachItem` uses `SetParent(joint)`; both then zero only position and rotation. The rig's
    bones sit at world scale 95 (measured in game: LeftArm lossy 95.0), so a child authored at local scale 1 ends up at
    1/95. Our attach roots carry `RunicArmorMount`, which resets the local scale to 1 on wake and on re-parent.
28. **`AttachArmor` hangs EVERY `attach_<Joint>` child of a chest/legs item on the bone of that name; `AttachItem` takes only
    the FIRST `attach`/`attach_skin` child of a helmet and adds the prefab's `equipoffset` WORLD position.** Rename a donor's
    own `attach`/`attach_skin`/`equipoffset` (renaming keeps the dropped item's colliders), and keep plate children inactive
    in the template so the dropped item doesn't show them.
29. **An armour FBX has no SlotTag, and Unity reorders its submeshes on import** (measured, for example
    `Mage_T1_helmet` 0 Leather, 1 Glyph, 2 Bone, 3 Wood, 4 Crystal against the manifest's Leather, Glyph, Crystal, Bone,
    Wood). Order them by the importer's material NAMES and check every submesh's triangle count against `slot_tris`.
30. **A normal map loaded at runtime (`LoadImage`) is not Unity's "Normal map" import.** Keep the tangent RGB and set A = 1,
    which decodes right in both unpack paths (AG: x = r * a = r; RGB: x = r). The masks and metal maps go in linear, the
    albedos in sRGB.
31. **A look-swapped clone carries the LOOK donor's whole SharedData.** The T4 Mage/Paladin chest and legs are clones of
    Mistlands items, so every gameplay field is copied from the Deep North stat donor (`ArmorSets.CopyGameplay`), not
    only the ones `Apply` names.
32. **Screenshots: Valheim's noon sun with bloom blows out ivory and frost-steel when the camera has the sun behind it.**
    Use a morning sun (`m_debugTime` 0.37) for look checks; the Blender previews have no bloom.

---

## 10. Open items

**Decided 2026-11-17 (folded into §2, §3, §6)**
- **Station tiers:** each tier's recipe starts at a higher station level, and quality stars stack on top.
- **Old dungeons:** no stone seeding. Their chests get tablets, with a one-time top-up of every chest.
- **Camps:** get stones too, on the ground outdoors.
- **Spellbook:** goes in the trinket slot.
- **Carving item:** drops from monsters, one tier per biome.
- **Bosses:** each drops one tablet for every rune at its tier (counts vary, §4).

**Also decided 2026-11-17**
- **Tiers:** one per biome, T1 Meadows (Eikthyr) to T8 Deep North (Kall). The roster's tiers are
  kept, so boss drops vary.
- **Shards:** Rune Shards drop from starred monsters only, and the rune's tier sets the shard tier.
  **Changed 2026-12-02 (0.2.1):** dungeon and camp chests roll shards too (§3).
- **Stones and chest tablets:** hold a random rune of the area's tier or lower, fixed when created
  and visible.
- **Duplicates:** a known tablet breaks into shards; a known stone needs a second Use to break.
- **Armor:** 4 tiers per class (§5).
- **Spellbook window:** gilt-frame IMGUI.
- **Station:** buildable in the Meadows after Eikthyr.
- **Bursts:** scale with item damage × aett skill.
- **Death:** aett skills lose XP like vanilla.
- **Cooldowns:** kept by the server per character (§7b), so relogging and dying never reset them.
- **Keys:** Alt+1–4.

**Decisions needed**
- None blocking the build. Exact armor donors wait for the 1.0.21 re-measure.

**New work these decisions add (no precedent)**
- Stones on the ground in camps.
- The one-time chest top-up. Mark each chest's ZDO, and leave chests nobody has opened to the normal
  fill.

**To do**
- The Runic station's look, its donor, and its extension list per biome.
- Exact cooldowns, burst magnitudes, shard drop rates and XP rates (a balance pass).
- The 24-glyph Futhark atlas.
