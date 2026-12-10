# RunicAutoTest: Runic's unattended in-game test

RunicAutoTest drives the real Valheim 1.0.21 Steam client through Runic's checks with no one at the keyboard. It runs
in a single-player world, so the host is also the server and Runic's server authority (DESIGN.md §7b) runs in the
same process. It is a port of Better Continents' BCAutoTest (`../_precedent/bc-autotest/`) and DwarvenDefender's
DDPlaytest. The facts behind it are in `libs-Tools/VALHEIM-CLIENT-TEST-DRIVER-FACTS.md`.

The plugin does nothing unless `RUNIC_AUTOTEST_OUT` is set, and it never ships. Runic.csproj excludes `tools/**`.

## Files

| File | What |
|:--|:--|
| `RunicAutoTest.csproj` | net48 plugin. It references `../../bin/Runic.dll` (publicized) and the same libs-Tools DLLs as Runic (`assembly_valheim` publicized) |
| `src/AutoTest.cs` | Plugin entry, results, the Flat runner, watchdog, quit, mute, screenshots, error capture |
| `src/WorldEntry.cs` | Character, world (seed `RunicTest01`), loading without the menus, the test spot, helpers |
| `src/PhasesABC.cs`, `src/PhaseD.cs`, `src/PhasesEFGH.cs`, `src/PhaseI.cs`, `src/PhaseJ.cs`, `src/PhaseK.cs`, `src/PhaseL.cs`, `src/PhaseM.cs` (0.2.2: chest loot only in world-made chests), `src/PhaseN.cs` (0.3.0: the Ninefall link), `src/PhaseT.cs` (0.3.0: every word in ten languages) | The phases |
| `src/Multiplayer.cs` | The two-party test's two roles (0.3.0): the server role answers `RunicMP_Cmd`; the client joins by address and runs phase M |
| `run-autotest.sh` | The launcher (Linux) |
| `run-autotest.ps1` | The launcher on Windows, to the Autotester Standard v2.2 (rebuilt 2026-12-08 on AwayFromHome's rig) |
| `run-mp.ps1` | The two-party test on Windows (2026-12-08, copied from Njord's rig) |

## Running it on Windows (Autotester Standard v2.2)

Every build and test goes through the RAM gate. A client run takes over the screen: only on the owner's go.

```powershell
heavy.ps1 4G  runic-build  dotnet build Runic.csproj -c Release
heavy.ps1 4G  runic-driver dotnet build tools\runic-autotest\RunicAutoTest.csproj -c Release
heavy.ps1 8G  runic-client powershell -NoProfile -ExecutionPolicy Bypass -File tools\runic-autotest\run-autotest.ps1
heavy.ps1 8G  runic-qol    powershell -NoProfile -ExecutionPolicy Bypass -File tools\runic-autotest\run-autotest.ps1 -Only BEGL -ExtraPlugins <QoLoLoL folder>
heavy.ps1 8G  runic-n      powershell -NoProfile -ExecutionPolicy Bypass -File tools\runic-autotest\run-autotest.ps1 -Only N -ExtraPlugins <Ninefall.Core.dll>
heavy.ps1 12G runic-mp     powershell -NoProfile -ExecutionPolicy Bypass -File tools\runic-autotest\run-mp.ps1 -Ninefall <Ninefall.Core.dll>
```

(`heavy.ps1` stands for `powershell -NoProfile -ExecutionPolicy Bypass -File %USERPROFILE%\valheim-testbed\heavy.ps1`.)

- **The four runs together are the client evidence for a release.** The full run is kept free of other mods. Its two
  compat checks say where they run instead (INFO lines, not skips):
  - L6, inscribing paid from a chest, needs QoLoLoL. QoLoLoL's TweakStamina module changes block stamina and would fail
    phase J's guard checks, so L6 has its own run with `-Only BEGL`.
  - N1–N5 need Ninefall.Core: `-Only N`.
- **The rules every run keeps (the standard's section 2):**
  - the client is mirrored to `%USERPROFILE%\valheim-testbed\autotest-runic\client-game`, and BepInEx goes only there;
  - every character and world goes to `<run>\saves` (`RUNIC_AUTOTEST_SAVEDIR`), and the driver refuses to run otherwise, so
    each run starts fresh;
  - the registry `HKCU\Software\IronGate` is put back and compared (R92), and every file under
    `AppData\LocalLow\IronGate` and Steam's `userdata\*\892970` is hashed before and after (R90);
  - preflight (`-Dry`): missing files, the DLL or the driver older than its source, Steam, a running Valheim, RAM;
  - the window is 1920 x 1080;
  - one verdict with its count: any SKIP makes it NOT ASSESSED.
- **Why the saves rule matters here:** until 2026-12-08 the test character and world were kept in the real saves folder
  between runs. Their leftovers made runs depend on earlier ones, and phases J and L failed on a good build: an encumbered
  character could not block, and stations stacked on one spot split their extensions.
  See `libs-Tools/VALHEIM-CLIENT-TEST-DRIVER-FACTS.md`, addendum 2026-12-08.
- **`run-mp.ps1`:**
  - a throwaway dedicated server (port 2730, not public, `-savedir` in the run folder, mirrored to
    `autotest-runic-mp\server-game`) runs Runic, Ninefall.Core and the driver in its server role;
  - the real client joins it once, with an empty admin list, so it meets the lock a normal player meets;
  - phase M: M1 linked on both sides; M2 the same tiers and boss tiers on both sides (D4d.5); M3–M5 the server's synced
    "Ninefall Link" off reaches the client, a non-admin client cannot turn it on (read-only in its menu, refused at the
    server), and on again reaches it (D4d.6);
  - the server is stopped with a save through `stop-request.txt`.
- **What the two-party run cannot do:** two real clients at once, a second player with its own input, or a second human's
  judgement. A client can always change its own process (M4 reports that as INFO): ServerSync refuses the change at the
  server, which keeps every other peer on the server's value.

## Running it on Linux

Build Runic first, then the driver. Run every build and test through the RAM gate, from the mod folder:

```bash
cd ~/WubarrkCODING/MagicRunicMod
~/valheim-testbed/heavy.sh 4G runic-build bash -c "dotnet build Runic.csproj -c Release"
~/valheim-testbed/heavy.sh 4G runic-autotest bash -c "dotnet build tools/runic-autotest/RunicAutoTest.csproj -c Release"
~/valheim-testbed/heavy.sh 10G runic-client tools/runic-autotest/run-autotest.sh
```

The launcher checks these first:

- It refuses to start if a Valheim client is already running (`pgrep -x valheim.x86_64`, zombies ignored).
- It refuses to start if the Steam client is not running.

Then it sets up and starts the game:

1. Unpacks BepInExPack 5.4.2360 once, from the local `libs-Tools`.
2. Builds a fresh profile under `~/valheim-testbed/autotest-runic/profile` containing `Runic.dll` and `RunicAutoTest.dll`.
3. Makes a fresh fake HOME under `~/valheim-testbed/autotest-runic/home` (libs-Tools `fake-home.sh`). The world and character live there, and the user's saves and prefs are never touched.
4. Starts the client windowed at 1280 x 720 with the doorstop environment. It unsets `WAYLAND_DISPLAY` and takes `DISPLAY` from the environment or from the Steam process.

The launcher then waits for `done.txt`. When it is done it prints:

- the results;
- the error lines from `LogOutput.log`;
- the list of screenshots.

The exit status is 0 only for a finished run.

Options:

- `RUNIC_AUTOTEST_TIMEOUT=<s>` (default 1800): the plugin quits itself at this point, and the launcher kills the game 180 s later.
- `RUNIC_AUTOTEST_DISPLAY=:N`: use this X display.
- `RUNIC_DRY=1`: print the plan and start nothing.
- `run-autotest.sh <outdir>`: write the results to another folder.
- `RUNIC_AUTOTEST_EXTRA="<plugin dir> ..."`: copy other mods' plugin folders into the profile (a compat run). The paths
  must have no spaces, so copy Gale's `New Dawn - EndUser/...` folders out first (2026-11-18 used
  `~/valheim-testbed/compat/plugins/`: MonkeyMagicMan-QoLoLoL 1.0.4, ValheimModding-Jotunn 2.30.2, VikingOS 0.11.1).
- `RUNIC_AUTOTEST_CONFIG=<dir>`: copy that folder's contents into `BepInEx/config` (another mod's settings, or a
  `VikingOS/layout.json` that has already moved the spell bar in F10).
- `RUNIC_AUTOTEST_ONLY=K`: phase K alone (the UI layout: the Inscribe panel at 6 window sizes and GUI scales, the spell
  bar's drag, save, clamp, reset and the held-by-another-mod path). About 3 minutes.

A fresh world generates its locations on the first load, which takes a few minutes. A whole run is expected to take
about 6 to 10 minutes. It has not been timed yet.

## Where results land

Results go to `~/valheim-testbed/autotest-runic/results-<stamp>/`, and `~/valheim-testbed/autotest-runic/latest` points to the newest run.

| File | Contents |
|:--|:--|
| `results.txt` | Read this first: a summary line, then one `PASS` / `FAIL` / `WARN` / `SKIP` / `INFO` line per check, with the reason |
| `results.tsv` | The same, tab-separated |
| `done.txt` | The final counts |
| `driver.log` | Every step |
| `console.log` | Console output |
| `messages.log` | Centre/top-left messages shown to the player, such as refusal texts |
| `errors.log` | Every error or exception line logged while the driver ran |
| `img/*.png` | 1280 x 720 screenshots, HUD hidden |
| `LogOutput.log`, `Player.log` | The game's logs |
| `<world>.runic.json` | The saved progression record |
| `mem.csv` | The client's memory use |
| `game.out` | The client's stdout |

## Phases and the Runic internals each one calls

Each phase runs inside BCAutoTest's `Flat`, so an exception fails that phase and the run goes on. Each phase also
ends with a line that counts the error lines logged during it: lines that mention Runic are a `FAIL`, other lines are
`INFO`. A watchdog quits the game at the overall timeout, and a background thread kills the process 120 s after that.

- **A. Boot**
  - `Wub_Runic.Plugin.Features` holds the 9 features: AettFreyr, AettHeimdall, AettTyr, Authority, Casting, Inscriptions, Items, UI, World.
  - 24 spells are registered (`SpellRegistry.All`) and `AettSkills.Registered` is set.
  - `LogOutput.log` up to this point has the Runic load line, no `Feature Lost`, and no Runic errors or exceptions. The driver loads after Runic, so it reads Runic's own boot lines back from the file.
- **W. World**
  - Creates the character `runicautotest` with `m_firstSpawn = false` and the world `RunicAutoTest` with seed `RunicTest01`.
  - Loads into the world as FACTS section 2 describes: `ZNet.SetServer`, then `FejdStartup.LoadMainScene`.
  - Turns on god mode and ghost mode.
  - Teleports to flat, dry, open ground near the spawn.
- **B. Authority**
  - Runs Runic's own admin commands, `runic_grant me all` and `runic_setskill me all 100`, through `Console.TryRunCommand`. On the host these call `RunicServer.LearnInto` and `RunicServer.SetLevel`.
  - Waits until the client mirror shows the result: `RunicMirror.HasState`, 24 learned runes, and every level at 100.
  - Cross-checks `PlayerRunes.IsLearned` / `AettSkills.CanUse` against `RunicAuthority.ServerLearned` / `ServerLevel`.
- **C. Items**
  - The spellbook, 24 tablets, 8 shards and 36 armor pieces are in ObjectDB and ZNetScene, each with an icon.
  - The station and its 7 extensions are in ZNetScene, each with an icon and a `CraftingStation` or `StationExtension` component, and each is on the Hammer.
  - The rune stone prefab has a `RuneStoneObject`.
  - Gives the spellbook, equips it in the trinket slot, and waits for `s_trinketItem` on the character ZDO. This is what the server's `no_book` check reads.
  - Equips each class's tier-1 set and checks both `ClassBonuses.Worn` and `ClassBonuses.WornFromZdo` (the server's read), then takes the set off again.
- **D. Casting** (all 24 runes)
  1. `runic_resetcd me`.
  2. Puts the rune in loadout slot 1 (`ItemRunes.SetLoadoutSlot`).
  3. Spawns a `Greyling` 5 m ahead and aims the crosshair ray at it (`m_lookYaw`/`m_lookPitch` from the camera).
  4. Calls `CastPipeline.TryCast(player, 0)`, the method Alt+1 calls (`CastInput.Poll`).
  5. Harmony hooks on `CastPipeline.OnVerdict` and on every spell's `Cast` record the verdict, what `Cast` returned, any exception, the aim target, the mirror and server cooldowns, and the round-trip time.
  - `PASS`: approved, `Cast` returned true, and a cooldown started.
  - `WARN`: `Cast` returned false. The log line also says whether the cooldown was voided. This is expected for Gebo, which needs another player.
  - `FAIL`: refused, an exception, no verdict, or no cooldown.
  - Screenshots: Thurisaz, Hagalaz, Kenaz, Algiz, Mannaz, Sowilo.
  - Othala's recall channel is cancelled with a 3 m step (its Max Move is 2 m). This exercises the cancel-refund path and stops the test character from being teleported away.
- **E. Inscriptions**
  - Places `Runic_Station` 4 m ahead and gives a `SwordIron` plus the cost from `InscriptionCost.Cost`.
  - Opens the station with `CraftingStation.Interact`.
  - Calls `InscriptionCost.RequestInscribe`, the same call the Inscribe panel's Confirm button makes. That call goes through `RunicAuthority.RequestInscribe`, and on approval spends the cost and calls `ItemRunes.Inscribe`.
  - Equips the sword and checks `ItemRunes.GetInscription` and the `RuneBlade` (with its rune) on `VisEquipment.m_rightItemInstance`.
  - Two screenshots.
- **F. World**
  - Runs `runic_revoke me Isa`.
  - Spawns `Runic_RuneStone` and sets `wubrunic_stone_rune = Isa` in its ZDO, as `StonePlacement` does.
  - Checks the hover text, then takes a screenshot and a closeup (`F-rune-stone`, `F-rune-stone-closeup`) and logs the glyph
    material.
  - The solid-quad probe (it swapped the glyph to a magenta `Sprites/Default` quad for `F-rune-stone-solidquad`) was
    REMOVED on 2026-11-18: the glyph bug it split was fixed long ago, the closeup covers it, and the owner watching a run
    took the hot pink for a broken shader ("hot pink is bad").
  - Calls `RuneStoneObject.Interact`, the client read path into `StoneReading.RequestFromClient`.
  - Checks that the stone's ZDO and instance are gone and that Isa is learned in both the mirror and the server record.
- **P. Paired weapons** (0.3.1, ticket-0041; runs after T, needs no other phase)
  - Every inscribable weapon drawn as `attach_skin` (14 in 1.0.32; P0 fails if a game update adds one the list lacks): one rune
    emitter by each hand bone, the live runes round both hands, nothing left on the body after unequipping.
  - Control: `AxeFlint` keeps exactly one emitter. Pictures: `P-<prefab>`, and `P-AxeEarly-drip` (the look in the report).
- **G. Station**
  - Places the 7 extensions in a half circle 2.5 m from the station.
  - After the 2 s extension timer, checks that `CraftingStation.GetLevel() == 8`, and lists each extension's distance against its `m_maxStationDistance`.
  - For each of the 8 pieces (ASSET-003, `StationLook`): the `Runic_StationVisual` child with the bundled mesh drawing, the convex hull on the `piece` layer, every material `Custom/Piece` with a bilinear-copy albedo, glyph slots with the glow ramp and an HDR colour, materials shared with the template, and no donor renderer, light or solid collider left.
  - INFO: what `Material.SetColor` stores in this player (DESIGN §9 25).
  - One damage/repair cycle on the T2 extension (`WearNTear.Damage`, falling back to `ApplyDamage` if resisted, then `Repair`), with the look re-checked in the worn state.
  - Screenshots (noon, clear weather): `G-station-level8`, `G-damaged-*`, `G-lineup-day` (all 8 in a row 12 m behind the tester), `G-closeup-<piece>` x 8 (the tester's body hidden), and `G-station-dusk`.
- **I. Class armour** (ASSET-001/002; runs before H)
  - T4 stats: the Mage and Paladin T4 chest and legs (cloned from the Mistlands look donors) equal the Deep North items'
    armour (x the class multiplier), per level, weight, durability, movement, heat, equip status effect, quality, mods.
  - Each of the 12 class/tier sets in turn, given and equipped on the test player, then:
    - helmet: our `RunicArmor_<piece>` under `VisEquipment.m_helmet` at its scale, no other renderer in the helmet instance
      (the donor's visual is gone), `m_helmetHideHair` Hidden and no hair instance;
    - plates: every chest/legs piece of the manifest under the right bone, anchor offset < 0.1 mm, angle < 0.05 deg, world
      scale = bone x 0.01 within 1 % (`RunicArmorMount` worked);
    - materials: one per slot, `Custom/Creature`, the shared material built for that key, maps set;
    - no broken shader: every material on every enabled renderer under the player's visual is non-null, not
      `Hidden/InternalErrorShader`, supported, and `Custom/Creature` on our pieces (hot pink must FAIL here);
    - body: `_ChestTex`/`_LegsTex` on the body material are our repainted textures (not the tint fallback); INFO lines for
      the base extras repainted/tinted;
    - unequip: none of our pieces left under the visual, no helmet instance, the body textures are no longer ours.
  - Screenshots through the real game camera (`GameCamera` paused), camera on the sun's side 3.3 m away, morning sun
    (`m_debugTime` 0.37): `I-<Class>-T<t>-front` / `-back`. INFO lines with every repainted texture's numbers, and every
    repainted texture plus its vanilla source read back to `img/tex/` (compare with `unity/blender/out/armor/repaint/preview`
    and `extras_preview`).
  - `RUNIC_AUTOTEST_ONLY=I` (phase letters) runs only the selected phases after A and W.
- **J. Inscription combat** (Runic Charge and bursts, DESIGN §3; runs after I, before H)
  - Inputs go in where the keyboard's would: a prefix on `Player.SetControls` presses attack, holds attack (bow draw) or
    holds block. Vanilla then runs `StartAttack` -> `Attack.DoMeleeAttack` / `Projectile.OnHit` -> `Character.Damage`, and
    `UpdateBlock` -> `RPC_Damage` -> `Humanoid.BlockAttack`: the frames `RunicCharge` hooks. The driver never calls
    `AddCharge`, `Burst` or a spell's `Burst`; it only observes (hits sent, HP before/after `RPC_Damage`, `Burst` entries,
    `RunicRpc.Broadcast`, the `RuneFx` handler, `RunicAuthority.ReportXp`, `BlockAttack` results, the debug log line).
  - Inscribes a `MaceIron` (Tiwaz), a `ShieldBanded` (Thurisaz) and a `BowFineWood` (Isa) through `RequestInscribe`, and
    reuses phase E's Thurisaz sword.
  - Target: a `Greydwarf`, its `BaseAI` disabled, 100 000 HP, at a combat spot 5-24 m from the origin whose 8 m line of
    fire is clear and level and with no scenery where the camera sits (the test spot is often the spawn, inside the
    sacrificial stones, whose upper parts the physics casts miss).
  - Vanilla serializes `HitData.m_skill` as a short, so `RPC_Damage` sees an aett skill truncated; the HP observer matches
    the truncated value. Runic only reads `m_skill` on the sender's side, so this changes nothing in game.
  - Per weapon: the charge after every hit (1..4), the burst on hit 5 with the charge back at 0, hit 6 at 1. Each burst:
    one `Burst` call with the expected ItemPower and skill factor, the `Runic_RuneFx` broadcast and its local delivery, one
    aett XP report, the `burst from` log line, and the effect (Thurisaz: the lightning sent = ItemPower x share x (1 +
    skill) and the dummy's HP drop; Tiwaz / Isa: the status on the dummy).
  - SpellSword T1 set: 4 hits, burst x1.25. Shield: block, block, guard broken by no stamina (no count), guard broken
    by stagger (no count), parry (+`Charge Per Parry`), block, block -> burst; Paladin T1 set: burst x1.4; one real
    swing of the dummy's own attack blocked counts.
  - Screenshots: `J-hud-charge-3of5` (HUD on), `J-burst-Thurisaz-sword`, `J-burst-Tiwaz-mace`, `J-burst-Thurisaz-spellsword`,
    `J-burst-Thurisaz-shield`, `J-burst-Isa-bow`.
  - The charge ZDO int is reset to 0 between sub-tests (setup only). Debug Logging is on for the phase only.
- **N. Ninefall link** (0.3.0, DESIGN §4d; runs before H)
  - Without `Ninefall.Core.dll` in the profile: `NinefallCompat.Installed` is false, every answer is 0, and `WorldTiers.TierOf` still gives the eight vanilla numbers. The checks that need Ninefall are reported `SKIP` (not assessed).
  - With it (`run-autotest.ps1 -ExtraPlugins <path>\Ninefall.Core.dll`): linked with no warning; vanilla tiers unchanged; every non-vanilla biome id Ninefall answers for gets Ninefall's tier from `TierOf`; `BossDrops.BossTier` agrees with every pair in `NinefallApi.BossPrefabs()`; each of those bosses that exists as a prefab is spawned, `OnDeath` is called, and its tablets are counted (a boss not built yet is `SKIP`). Partner ids and boss names are read from Ninefall at run time and never written into the results.
  - Always: a stub type whose `ApiVersion` is 2 is refused by `NinefallCompat.Link` and nothing is bound (N6). A v1 stub bound into `NinefallCompat` is reached by `TierOf` and `BossTier` (N7), and ignored by both while the synced `Ninefall Link` is off (N8).
  - The same guard without a game is `tools/ninefall-link-test` (a net8.0 console app: S1 to S4 on stubs, R1 to R4 on a real `Ninefall.Core.dll`).
- **H. Save**
  - Runs `save` and waits for `ZNet.IsSaving()` to go false.
  - Checks that `<worlds_local>/RunicAutoTest.runic.json` exists and was written by this save.
  - Checks that the file holds this player's record under the key from `RunicAuthority.ServerKey(ZNet.GetUID())`, with 24 runes.
  - Then `Game.Logout` (which saves), `Application.Quit`, and a kill 30 s later if the game is still running.

## Test-only shortcuts (all in phase E)

- **The tester stands 4 m from the station**, so the station instance's `m_useDistance` is raised to 10 m. Runic's server range check (6 m) is not touched.
- **The open-air station's roof check** is passed with the player's `nocost` flag, which `CraftingStation.CheckUsable` honours.
- **The Inscribe panel's buttons (IMGUI) are not clicked.** The driver makes the call the Confirm button makes.

## Not automated

- Real key presses. Alt+1 itself is not pressed: TryCast is what it calls. FACTS section 8 has an xdotool route if one is ever needed.
- Multiplayer: what a second client sees (rune visuals, glows, Wunjo's cleanse) needs a dedicated server and two clients (`libs-Tools/DEDICATED-SERVER-TESTBED`).
- Gebo's ally heal, which needs a second player.
- Bursts seen by a second client (the broadcast is checked, not a remote render).
- Camp and dungeon stone placement.
- Chest tablets, boss drops and tablet use.
- Tinted armour, beyond the screenshots.
