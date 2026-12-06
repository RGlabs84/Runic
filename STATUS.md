# Runic: status and handoff

<!-- CHECKPOINT -->
- **Updated:** 2026-12-06.
- **Current task: 0.2.2**, two owner requests of 2026-12-06, on branch `runic-0.2.2-world-chests-only`, **NOT RELEASED**
  (the owner said "fold and pub to 3", then "wait"). 0.2.1 is what the stores and New Dawn run (main ae1dda3, tag v0.2.1).
- **1. Chest loot only in chests the world made** (BUILT, commits 807ad0a + f9665bc): player-built = ZDO `creator` != 0
  (`Features/World/WorldChests.cs`). Vanilla writes the creator AFTER the chest fills (1.0.32 Player.cs:3103 vs 3113),
  so the roll moved off the fill to the owner's next `CheckForChanges` tick (`ChestTablets`); `ChestLoot` and
  `HearthShareCompat` check their rolls too. Tablets as well as shards. `RunicSyncFloor` 0.1.0 -> 0.2.2.
- **2. Item glow off, rune effects kept** (BUILT, commit c843233): the glow lit the whole model (no emission mask on vanilla
  items; AwayFromHome's "no mask, no glow"). New LOCAL setting `Item Glow` (Inscriptions - Client, default off) gates the
  surface layers in `InscriptionGlow.cs` (material clones, sheath, light) and all of `ArmorGlow`; rune particles, trail
  colour, burst spray and set sparks stay. Class armor keeps its crafted glyph lines. README.src.md NEW IN block is 0.2.2.
- **Checks 2026-12-06 (Windows, both changes, `bin/Runic.dll` 0.2.2 md5 8f375759, stale after any rebuild):** PASS build
  2 of 2 projects, 0 errors / 0 warnings; PASS refcheck 3 of 3 runs, 0 fatal (Runic on the Steam 1.0.32 client and on
  `1.0/server`: 23,102 refs, 76 Harmony targets each; RunicAutoTest on the client: 6,548 refs); PASS IL read 8 of 8
  methods (chest guard order; glow layers behind `ItemGlowOn`, default false); PASS README forge to a scratch folder
  (exit 0, 35 badges unchecked). NOT ASSESSED: autotest (phases M, E, L3) and server smoke (Linux-only launchers), the
  owner's eye on the new look, HearthShare hook binding, fold, design check D2w.1-4 + D3c.g1-3, multiplayer.
- **Next step (owner 2026-12-06: "queue auto tester for changed portion only"):** when the lane is free and no Valheim
  client runs: `powershell -File toolsunic-autotestun-autotest.ps1 -Only BELM` (B = setup, E weapon look, L armor +
  look shots, M chests; Windows launcher, dry run PASS). Then the owner's look, the `mod-release` gate, fold, upload.
- **Blocked on:** the lane (a Valheim client was running at 06:21 EST). Chests with no creator (`spawn`) stay uncovered.
- **Open questions for the owner:** (1) tablets blocked in built chests too? (2) sync floor 0.2.2? (3) is the armor that
  looked bad class armor or vanilla armor, and should class glyph lines still take the wearer's colour? (4) may the
  autotest run on this Windows client (it would write to the real saves folder)?
- **Files in progress:** none (the 11 .sh/.py "modified" entries are Windows exec-bit loss; never commit them).
<!-- /CHECKPOINT -->

**Paused 2026-11-17 (end of day), to be tested by the user at a later date.** The libs-Tools mirror is complete and builds
read it locally. Everything below builds clean and the single-player in-game test passes; the remaining checks need a
human (multiplayer, real play). Read this first, then
[DESIGN.md](DESIGN.md) (rules, §7b server authority, §8 reuse map, §9 traps) and [FEATURES.md](FEATURES.md)
(Rule 0, folder ownership, Authority API, Spell kit, building).

**Tested so far:** the full build is clean, the dedicated server smoke test passed, and the single-player autotest
passed 82 of 82 (2026-11-17). Multiplayer and real play are NOT ASSESSED.

---

## Standing rules (from the user)

- **Rule 0: check libs-Tools and the sibling mods FIRST** and port what they already solved (FEATURES.md).
  Shorthand: WoV = WingsoftheValkyrie, BWH = BlightedWorldHeart (`BlightedHeart/`), YR = YggdrasilsReckoning,
  BW = BetterWorlds, MoA = MistsofAvalor, TS = TerroritySmellatory.
- **Pace access to `~/ArchShare`.** It's an sshfs mount that throttles under sustained reads, and the Claude Code
  sandbox blocks reads of it entirely (verified: sandboxed reads fail, unsandboxed reads work until the mount
  throttles). Use the local mirror `~/WubarrkCODING/libs-Tools/`.
- Up to 7 agents plus the integrator; brief every agent with Rule 0 and the local mirror path.

## Build and test state

- **Full build against the local mirror: 0 errors, 0 warnings** (all three aett migrations included). Folds
  `HexiumDist/Runic-v0.1.0-alpha.1-hexium.zip`.
- **refcheck (libs-Tools/refcheck) OK on both the 1.0.21 client and the dedicated server:** 15,696 references and 70
  Harmony targets resolve.
- **Headless dedicated-server smoke test passed** (`tools/server-smoke.sh`, profile `~/valheim-testbed/profile-runic`,
  port 2530, world RunicDedi):
  - all 9 features load, the aett skills register, and every item registers;
  - the Blender rune-stone bundle loads on the server;
  - the world generates;
  - SIGTERM shuts down cleanly with the world saved;
  - 0 errors and 0 exceptions.
  - Not covered: camp and dungeon stone placement. Those build only when a player's zone loads a location, so they
    need a client.
- **Unattended client test passed** (`tools/runic-autotest/`, a port of Better Continents' BCAutoTest; run with
  `~/valheim-testbed/heavy.sh 10G runic-client tools/runic-autotest/run-autotest.sh`; results and screenshots in
  `~/valheim-testbed/autotest-runic/latest/`): **82 pass, 0 fail, 0 errors or exceptions.**
  - Boot.
  - Server-authoritative grant and skills.
  - Every prefab with an icon.
  - Spellbook in the trinket slot; class set bonuses (client and server read).
  - **24/24 casts approved by the server:** 20 fired, and 4 declined correctly with the cooldown refunded (Gebo with
    no ally, Nauthiz and Berkano at full health, Othala with no bed).
  - Inscribe + RuneBlade on the held sword.
  - Rune stone read and consumed, rune learned.
  - Station level 8 with all 7 extensions.
  - The record saved to `<world>.runic.json`.
  - Fixed on the way: the rune stone's panel glyph was invisible (legacy particle shader soft-fade, DESIGN §9 6e).
  - Not covered: anything a second player sees, charge bursts in real combat, natural stone placement, chest and boss
    drops, and tablet use.
- **Run every build, test and server through `~/valheim-testbed/heavy.sh`** (the machine's RAM gate, shared by all
  sessions), e.g. `~/valheim-testbed/heavy.sh 6G runic-server tools/server-smoke.sh 300`.

## Done (built, reviewed, untested in game)

| Area | State |
|:--|:--|
| Design | DESIGN.md: every decision through 2026-11-17, server authority §7b, reuse map §8, traps §9 |
| Core | Clone/register spine, config (ModRequired, re-applied on every config change incl. ServerSync's), text, rune catalog, ids, class bonuses, key labels |
| Server authority | Core/Authority: per-player records in `<world>.runic.json`, server-approved casts/learning/inscribing, death penalty, admin commands. Transport = per-peer ZRpc (TS pattern #31, Wonderland-safe) |
| Spell kit | Core/Spells: shared helpers ported from YR (effects with lifetimes, tinted local copies, status effects with clamped magnitude/duration, hits, targets, messages) |
| Rune visuals | Core/Vfx: 24-glyph Futhark atlas, MoA rune material, RuneBlade (6 per-rune motion styles; YR trail axis), RuneTrail, RuneFx (relayed broadcast) |
| Casting | Server-approved casts, Alt+1–4 (exact-key match), hotbar suppression only for real spell keys, skills registered, admin aliases |
| Aett spells | Freyr and Heimdall migrated onto the spell kit (stand-in type-checks: 0 errors; real build pending the mirror). New config keys: Heimdall `Burst Max Armor` (100), Algiz `Max Absorb` (400). Tyr migrated too (Othala on server refunds, always a distant teleport; leaking effects fixed; crimson tint now visible to everyone). No routed RPCs remain in any feature |
| Items | Spellbook (trinket), 24 tablets (server-approved learning), 8 shards, Runic station + 7 extensions, 36 class armor pieces (tinted body textures + tinted icons), recipes (tier floors 1/3/4/5) |
| Inscriptions | Server-approved inscribing, Runic Charge, bursts, per-rune blade runes for every peer, tooltip/badges, upgrade carry-over |
| World | Rune stones (custom Blender/Unity model, server-authoritative reading, server spawns shards), dungeon + camp placement, chest tablets (MoA insertion) + one-time top-up, boss tablets (BWH owner-only OnDeath), starred-monster shards |
| UI | Spellbook window (gilt Runic frame), HUD spell bar (uGUI port of BarrkUI QuickBar; charge pips without a book) |
| Art | Mod icon, spellbook, 24 tablets, 8 shards, station icons (`tools/make_icons.py`); rune stone bundle (`unity/build-bundle.sh`) |
| Packaging | `tools/fold.py` (TS fold + BarrkUI dual-store rules), manifest, CHANGELOG, LICENSE |

## Open / next (in order)

1. ~~Mirror + full build~~ done. ~~Wunjo server check~~ done (`RunicAuthority.ServerConsumeRecentCast`: one approved
   cast authorises one cleanse). ~~Stale routed-RPC notes~~ done. Optional still: auras for late joiners via the
   caster's ZDO (WoV pattern).
4. **Remaining in-game checks** (single-player automation passed, see above). Still to do: two clients on the dedicated
   server (`tools/server-smoke.sh` rig), plus real play. Watch for: single player, then a dedicated server with two clients
   (`libs-Tools/DEDICATED-SERVER-TESTBED`). Watch for:
   - casts approved, cooldowns, skill gates
   - rune visuals visible to the other client
   - inscription runes on weapons
   - rune stones: model, glyph, reading, shards
   - chest tablets and boss drops
   - Runic station extensions attaching
   - the tinted worn armor
   - the record file being saved
5. Balance pass: cooldowns, burst sizes, XP, drop rates, armor numbers.
6. ~~README~~ done to **schema v3** (2026-11-17): edit `README.src.md`; every build forges `HexiumDist/README.md` via
   `tools/fold.py` -> `libs-Tools/readme-forge/forge_readme.py`. Numbers come from `readme_gen.py` (read from the code),
   setting names are checked against the code. Before an upload: run the fold with `RUNIC_CHECK_BADGES=1` (fetches all
   35 badges) and confirm Hexium renders the rune-logo badges (schema §1: not yet confirmed on Hexium).
7. Visual check: in the in-game screenshots the runes round the inscribed Thurisaz sword look red-orange, not Freyr's
   gold. Probably Mannaz's crimson aura still on the tester from phase D; confirm in real play.
8. Decisions still open:
   - Should sheathed weapons show runes?
   - Shields: runes across the face rather than along the longest edge?
