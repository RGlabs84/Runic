# runic-film: the Runic hype video, filmed inside the game

This folder films Runic's hype video inside the real Valheim 1.0.21 client with no one at the keyboard, then cuts it to the
music. Everything on screen is Runic's own code running:

- **Casts** go through `CastPipeline.TryCast`, the call Alt+1 makes, and the server approves each one.
- **Swings** go through `Humanoid.StartAttack`. Runic Charge counts the hits in its own hook, so a burst on screen is a real burst.
- **Inscriptions** go through `InscriptionCost.RequestInscribe`.
- **The rune stone** is read through `RuneStoneObject.Interact`.

The method follows `libs-Tools/VALHEIM-IN-GAME-FILMING-FACTS.md` and MASTER_IMPLEMENTATIONS lessons 52 to 54. The
VALtima pipeline was rebuilt from those facts, so nothing was copied from it.

**State (2026-11-18):** the pipeline is written. The driver builds clean (0 errors, 0 warnings). The edit pipeline
passed its offline test: a dummy cut on the real music and beat grid. **Nothing has been filmed yet.** The take waits
for the class armor to be in game and for the DLL to be frozen again (see "Before filming").

## Files

| File | What |
|:--|:--|
| `RunicFilm.csproj`, `src/*.cs` | The film driver, a BepInEx plugin forked from `../runic-autotest`. It compiles against `frozen/Runic.dll` and does nothing unless `RUNIC_FILM_OUT` is set. Runic.csproj excludes `tools/**`, so this project never leaks into the mod build. |
| `src/Film.cs` | The plugin entry, the shot loop, the quit, the watchdog and the mute. |
| `src/World.cs` | The world load (no menus), the **stages**, the light, vegetation clearing and helpers. A stage is a flat, dry spot of a biome found from the world generator. Its frame is taken from the real sun, so the sun is on the camera's side. |
| `src/Capture.cs` | The frame-exact capture: `Time.captureFramerate` = 60, then `ReadPixels` at `WaitForEndOfFrame` into an ffmpeg pipe (its own clean environment, no doorstop). Also the graphics settings (every setting at maximum; motion blur, depth of field and chromatic aberration off) and the overlay removal (HUD, minimap, raven). |
| `src/Cam.cs` | The free camera: a postfix on `GameCamera.LateUpdate`. Keys are eased (a 0.7 s cosine ramp at each end) and joined with Catmull-Rom curves. A key can follow a live anchor (`hero`, `foeN`, `weapon`, `left`) with smoothing. The camera never goes below the terrain or the sea, and runs on the capture clock, so slow motion never slows it. |
| `src/Actions.cs` | The cues (cast, attack, block, wake, book, slot, read), the preparation, the class sets, the foes, Runic Charge built up by real hits before a take, and the events every take records. The preparation grants all runes, sets skill 100, equips the spellbook, places the station and its 7 extensions, and inscribes the arsenal. |
| `src/Runner.cs` | One take: stage, hero, foes, camera, the camera's path cleared, a settle, then N frames captured while the cues run. Slow motion is `Game.m_timeScale`. |
| `src/ShotList.cs` | Reads `shots.json`. |
| `make_shots.py`, `shots.json` | **The shot list as data.** Edit `make_shots.py` and run it. The driver reads `shots.json` at start, so a camera change needs no rebuild. |
| `film.sh` | The launcher, forked from `run-autotest.sh`: a fresh profile and throwaway HOME, the Steam client in a borderless window at the capture size, ONE client at a time. It refuses while any Valheim client runs, and makes the review grids afterwards. |
| `review.py` | `clips`: a 10-frame grid (0 to 90 %) and the mean luma for every take. `timeline`: a frame every 2 s of a cut. `contact`: one frame per segment. |
| `beats.py`, `beats.json` | Measures the music's beat grid. |
| `edit_plan.py` | **The cut**, in beats. It lists the segments, how each clip is synced (an event on a beat), and the captions. |
| `captions.py` | Draws the caption overlays (Cinzel) into `media/hype/cards/captions/`, all of them redrawn on every run. |
| `edit.py` | The edit: each segment rendered to its exact frame count, joined, the music crossfaded and levelled (two-pass loudnorm, −14 LUFS, −1.5 dBTP), captions and mux. It writes `timing.tsv` and checks the title lands at track 243.06 s (±1 frame) and that every clip window lies inside its clip. |
| `dummy_take.py` | The offline test. `make` builds placeholder clips from `shots.json`, with a white flash at every synced event. `verify` finds the flashes in the cut, checks each landed on its beat, and cross-correlates the audio at the title with the track at 243.06 s. |
| `frozen/Runic.dll` | The build we film with: md5 `c74cbe3f…` (2026-11-18 00:27, autotest 92/92). **It predates the class armor: freeze again before filming.** |

## The music and the beat grid

The track is "For the King" by Alexandr Zhelanov, CC BY 4.0 (`media/hype/CREDITS.txt`). The credit is on the end card.

`beats.py` measures **140.0 BPM**, so one beat is 0.42857 s.

- **MUSIC-PLAN's first estimate (143.6 BPM) is off.** It does not match the plan's own heavy hits: those fall every
  12 beats at 140 BPM, at B beats 17, 29, 41, 53, 65, 89, 101 and 113, counted from 190.37 s.
- **The opening has the same tempo,** with its beat at 0.079 s.
- **The two sections join on the beat.** The battle section crossfades in at video 22.0 s, offset by 171.865 s, so its
  beats continue the opening's.
- **The title** lands on its first frame at video 71.200 s, which is track 243.065 s. The target is 243.06, so it is 5 ms off.

The video runs 84.08 s (5045 frames at 60 fps). Its structure:

| Video time | What |
|:--|:--|
| 0–7.8 s | The two studio cards, unedited masters, with letterbox bars |
| 7.8–21.9 s | The cold open and build-up, on the opening's 3-beat pulse |
| 21.9–24.1 s | THE RUNES REMEMBER |
| 24.1–71.2 s | The battle, with phrase hits on the shot changes that matter |
| 71.2–76.4 s | The title, slammed in with a flash and a slow push |
| 76.4–84.1 s | The end card |

## Shot list

Every spell comes from `Core/Runes.cs`. The "Draft #" column is the shot's number in `media/hype/SHOTS-DRAFT.md`.

Stage coordinates work like this:

- **x** points right of the action. The sun is on the −x side, so a camera at x < 0 sees lit faces.
- **y** points up.
- **z** runs along the action, from the hero toward the foes.

| Shot | Draft # | Stage | Class (weapon) | Length | What it shows |
|---|---|---|---|---|---|
| S03 | 3 | forest | - | 5.5 s | A carved rune stone in a Black Forest clearing at twilight, its rune glowing; a slow push-in along a clear line |
| S04 | 4 | forest | SpellSword (blade) | 4.5 s | The hero reads the stone (RuneStoneObject.Interact): the server teaches Algiz, the stone crumbles |
| S05 | 5 | station | - | 5.5 s | The Runic station and its 7 extensions at dusk, every carved rune glowing; a crane down from 6.5 m to eye level |
| S06 | 6 | station | Mage (rise) | 5.0 s | The spellbook opens beside the station; four runes go into the four slots, one per aett plus Sowilo |
| S07 | 7 | battle | SpellSword (blade) | 4.0 s | The host charges out of the forest edge: a troll, greydwarves, a brute and a shaman |
| S08 | 8 | battle | SpellSword (blade) | 3.4 s | Thurisaz (Thurs-Thorn): lightning strikes the lead greydwarf |
| S09 | 9 | battle | Mage (rise) | 3.4 s | Kenaz (Torch): a fire bolt sets a brute alight, over the Mage's shoulder |
| S10 | 10 | battle | SpellSword (blade) | 3.6 s | Uruz (Aurochs Rush): the SpellSword charges through two greydwarves, knockback |
| S11 | 11 | battle | Mage (rise) | 3.6 s | Isa (Ice Lock): the troll frozen in place |
| S12 | 12 | battle | SpellSword (blade) | 5.5 s | SpellSword: the Thurisaz blade crackles; real hits filled the Runic Charge, the next hit BURSTS (slow motion) |
| S13 | 13 | battle | Mage (rise) | 3.6 s | Hagalaz (Hailstorm): hail hammers the pack |
| S14 | 14 | battle | Paladin (pulse + ward) | 4.6 s | Tiwaz (Tyr's Mark) on the troll, then the Paladin's mace lands on the marked troll |
| S15 | 15 | battle | Mage (rise) | 3.4 s | Laguz (Undertow): a water wave throws the greydwarves back, soaked |
| S16 | 16 | battle | Paladin (pulse + ward) | 5.5 s | Paladin: Mannaz (Kinship) war cry, the Algiz shield blocks until its rune bursts, then Algiz (Elk-Ward) |
| S17 | 17 | battle | SpellSword (blade) | 3.4 s | Ehwaz (Sleipnir's Stride): a blink at the troll |
| S18 | 18 | battle | Paladin (pulse + ward) | 5.2 s | Ingwaz (Seed of Ing): a seed planted among the pack, 2.5 s, then it explodes |
| S19 | 19 | battle | Mage (rise) | 4.6 s | Mage: Jera (Harvest) drains the pack round her, then Ansuz (Odin's Word) shouts them into fear |
| S20a | 20 | battle | SpellSword (drip) | 2.2 s | Blade motion close-up: drip (Isa on a silver sword) |
| S20b | 20 | battle | SpellSword (swirl) | 2.2 s | Blade motion close-up: swirl (Jera on a battleaxe) |
| S20c | 20 | battle | SpellSword (fly) | 2.2 s | Blade motion close-up: fly off (Tiwaz on a spear) |
| S20d | 20 | battle | Mage (rise) | 2.2 s | Blade motion close-up: rise (Kenaz on a bow) |
| S20e | 20 | battle | SpellSword (blade) | 2.2 s | Blade motion close-up: crackle (Thurisaz on a sword) |
| S20f | 20 | battle | Paladin (pulse) | 2.2 s | Blade motion close-up: pulse (Mannaz on a mace) |
| S21 | 21 | battle | Paladin (pulse + ward) | 3.6 s | Dagaz (Dawnbreak): a blinding flash, the greydwarves lose their target |
| S22b | 22b | battle | SpellSword (blade) | 4.4 s | The Elder (boss) looms over the clearing; a low push past the SpellSword |
| S25 | 25 | battle | SpellSword (blade) | 5.0 s | The Elder takes Thurisaz, then the charged blade's burst |
| S26m | 26 | battle | Mage (rise) | 3.0 s | Hero shot, low angle: the Mage in class armor, Fehu round them |
| S26s | 26 | battle | SpellSword (blade) | 3.0 s | Hero shot, low angle: the SpellSword in class armor, Raidho round them |
| S26p | 26 | battle | Paladin (pulse + ward) | 3.0 s | Hero shot, low angle: the Paladin in class armor, Eihwaz round them |
| S22 | 22 | swamp | Mage (rise) | 4.4 s | Draugr advance across the bog at dusk |
| S23 | 23 | swamp | Mage (rise) | 5.0 s | Sowilo (Sunburst): a spirit nova, extra against undead, tears through the draugr ring (slow motion) |
| S24 | 24 | swamp | Paladin (pulse + ward) | 4.2 s | Wunjo (Joy): cleansed and buffed, the Paladin stands in the glow |

**Changes from SHOTS-DRAFT, each made so the shot shows only what Runic really does:**

- **#4:** the rune stone has no "glyph streams into the reader" effect. The real read is filmed instead: the server
  teaches the rune and the stone crumbles (`fx_stone_L_destroyed`).
- **#22:** nothing makes draugr rise from the bog. They advance across it instead.
- **#26:** single player has one hero, so the line-up became three hero shots in turn, one per class. Each shot is cut
  on two beats and carries its own aura spell: Fehu, Raidho or Eihwaz.
- **Added:** the Elder as the boss-scale moment (S22b looms, S25 takes Thurisaz and a charged burst).
- **The montage (#20):** six inscribed weapons, one for each motion style. The arsenal is in `make_shots.py`.

**Captions** (`edit_plan.CAPTIONS`), each one taken from README.src.md:

- "Runes are found, not bought."
- "The Runic station / seven extensions, one per biome"
- "Prepare four spells"
- FREYR'S AETT, HEIMDALL'S AETT and TYR'S AETT, in each aett's colours
- "Carve a rune into your steel"
- "Each rune moves its own way"
- SPELLSWORD, MAGE and PALADIN

## Before filming (the order)

1. **The class armor must be in game,** and the owner or the coordinator must say go. The armor shots take their pieces
   from Runic's own names (`RunicIds.Armor(class, tier, "Helmet"|"Chest"|"Legs")`). The tier comes from `setTier` in
   `shots.json` (4 by default) or from `RUNIC_FILM_SETS="SpellSword:4,Paladin:3,Mage:4"`. If a piece is missing, the hero
   wears what he has, and `driver.log` says `dress … worn reads …`.
2. **Freeze the DLL again and rebuild the driver** against it (the build catches any rename in Runic's internals):
   ```bash
   cd ~/WubarrkCODING/MagicRunicMod
   cp -p bin/Runic.dll bin/Runic.pdb tools/runic-film/frozen/ && md5sum bin/Runic.dll tools/runic-film/frozen/Runic.dll
   ~/valheim-testbed/heavy.sh 4G runic-film-build bash -c "dotnet build tools/runic-film/RunicFilm.csproj -c Release"
   RUNIC_DRY=1 tools/runic-film/film.sh
   ```

## Filming, reviewing, cutting

```bash
cd ~/WubarrkCODING/MagicRunicMod
# All shots, alone on the machine. The client sat at about 11 GB at 1440p in VALtima. RUNIC_FILM_W/H=1920/1080 if RAM is short.
~/valheim-testbed/heavy.sh 12G runic-film tools/runic-film/film.sh
# Look at EVERY ~/valheim-testbed/film-runic/latest/review/<id>.jpg and luma.tsv. Then refilm the bad shots only:
~/valheim-testbed/heavy.sh 12G runic-film tools/runic-film/film.sh S08,S12
# A refilm is a new take folder: copy the good clips (<id>.mp4 + <id>.events.json) into ONE take folder for the edit.
~/valheim-testbed/heavy.sh 4G runic-edit python3 tools/runic-film/edit.py ~/valheim-testbed/film-runic/latest
# Watch the result: a frame every 2 s, and the contact sheet.
python3 tools/runic-film/review.py timeline media/hype/Runic-hype-draft1.mp4 2
python3 tools/runic-film/review.py contact media/hype/Runic-hype-draft1.mp4 ~/valheim-testbed/film-runic/latest/edit/timing.tsv media/hype/Runic-hype-draft1-contact.jpg
```

The offline test needs no game. It last passed on 2026-11-18:

- all 18 synced events landed within 8 ms of their beats;
- the title's audio lag was −5.4 ms;
- the cut measured −13.9 LUFS, with peaks at −1.4 dBFS.

```bash
D=/tmp/runic-dummy; python3 tools/runic-film/dummy_take.py make $D
~/valheim-testbed/heavy.sh 4G runic-edit python3 tools/runic-film/edit.py $D --dummy && python3 tools/runic-film/dummy_take.py verify $D
```

## What a take writes

The take folder is `~/valheim-testbed/film-runic/take-<stamp>/`. It holds:

| File | Contents |
|:--|:--|
| `clips/<id>.mp4` | The take, at the capture size, 60 fps, x264 crf 14 |
| `clips/<id>.events.json` | Every cast, verdict, Cast() result, Runic Charge burst, attack and cue, with its capture frame. The edit puts these on the beats. |
| `shots.tsv` | One line per shot: OK or FAIL, frames, events |
| `driver.log`, `messages.log` | Every step, and the messages the player would have seen |
| `LogOutput.log`, `Player.log`, `game.out` | The game's own logs |
| `mem.csv` | The client's memory use |
| `review/` | The 10-frame grids and `luma.tsv` |

## Notes and limits

- **No game sound.** A frame-exact take runs slower than real time (about 27 frames per wall-clock second at 1440p), so
  its audio cannot be in sync. The client is muted and the video carries the music only.
- **Light.** Each stage has a fixed hour and weather (EnvMan's debug override). The battle is at golden hour (0.715) and
  the swamp at dusk (0.745), both with a soft fill light that follows the camera. Night shots came out murky in VALtima
  (luma 46): judge each take by its grid and luma, and change `day`, `env` or `fill` in `make_shots.py` if needed.
- **The hero takes only a scratch.** He keeps god mode, full health and full stamina, and `Game.m_enemyDamageRate` is
  set to 0.02 during takes, so a hit never staggers him out of a cast. Blocks and parries still run, which the shield
  burst needs.
- **Never touched:** the owner's saves and prefs (the run uses a fake HOME), any client the script did not start, the
  file server.
- **Not tested until the first take:** everything that needs the running game.
  - the capture pipe at 1440p;
  - whether the borderless window really gives a 2560 × 1440 back buffer on this two-monitor desktop (the driver logs
    `Screen.width × height`, and every take records its real size);
  - the stage search for each biome;
  - the AI wake timing;
  - the precharge loops;
  - and every camera path. Expect some refilms (VALtima's v2: 7 of 17 shots fit on the first take).
