# Runic: how the code is split

Read [DESIGN.md](DESIGN.md) first: §2–§7 are the rules, §8 is the reuse map, §9 the traps.

## Layout

| Folder | Owner | What |
|:--|:--|:--|
| `Plugin.cs`, `Core/` | Integrator only | Shared contracts. **Features never edit these.** Need a change? Say so in your report |
| `Features/Casting/` | Casting | Aett skill registration (+ `AettSkills.MarkRegistered`), Alt+1–4 input, hotbar suppression, the cast pipeline as a server request (`RunicAuthority.RequestCast` / `VoidCast`), key labels into `RunicKeys`, local debug commands (`runic_slot`, `runic_status`) and aliases onto the server admin commands. Cooldowns, learned runes and skill levels live on the server (DESIGN §7b) |
| `Features/AettFreyr/` | Freyr's aett | The 8 Freyr runes: `ISpell` Cast + Burst, their status effects/projectiles |
| `Features/AettHeimdall/` | Heimdall's aett | The 8 Heimdall runes |
| `Features/AettTyr/` | Tyr's aett | The 8 Tyr runes |
| `Features/Items/` | Items | Spellbook, 24 tablets, 8 Rune Shards, Runic station + extensions + Hammer, recipes, 12 class armor sets. `StationLook.cs` owns the station's and extensions' LOOK (our models, donor materials, glow); `ArmorSpec.cs`, `ArmorModels.cs`, `ArmorRepaint.cs` and `ArmorLook.cs` own the class armour's LOOK (our helmets and plates, their materials, the base-layer repaint, icons) |
| `Features/Inscriptions/` | Inscriptions | Inscribe flow at the station, Runic Charge, burst trigger, glow for all peers, tooltip/badges, upgrade carry-over |
| `Features/World/` | World | Rune stones (new dungeons + camps), server-authoritative reading, chest loot (tablet + shard rolls on the owner's tick after the fill and inside per-player loot-table rolls with the HearthShare soft hook; never in a player-built chest, `WorldChests.cs`), boss tablet drops, starred-monster shard drops |
| `Features/UI/` | Integrator | Spellbook window (gilt IMGUI), HUD spell bar with cooldowns and charge |

## Rules

0. **Check libs-Tools FIRST, always.** Read the LOCAL mirror `~/WubarrkCODING/libs-Tools/` (same contents as the
   share); touch `~/ArchShare/...` only for sibling-mod source not mirrored locally, and sparingly: the sshfs share
   drops reads ("Operation not permitted") under heavy access. Before designing or writing anything, search
   `~/ArchShare/WubarrkCODING/ValheimMods/libs-Tools/IMPLEMENTATIONS/` (start at `MASTER_IMPLEMENTATIONS.md`), the
   `*-FACTS.md` files and the sibling mods' source for an existing solution, then port it and cite the source
   file in a comment. Shorthand: WoV = WingsoftheValkyrie (icons, VFX sharing, Jotunn-free item borrowing),
   BWH = BlightedWorldHeart in `BlightedHeart/` (item/armor tinting incl. `m_armorMaterial`), YR =
   YggdrasilsReckoning (imbues, registration, pieces), BW = BetterWorlds (dungeons), MoA = MistsofAvalor
   (blade runes). Hand-rolling something a shipped sibling already solved is a defect.
1. **Stay in your folder.** Namespace `Wub_Runic.Features.<Folder>`. Depend on `Core` only, never on another
   feature's types. Cross-feature links go through Core (`RuneCatalog`, `RunicIds`, `PlayerRunes`, `ItemRunes`,
   `SpellRegistry`, `SpellCooldowns`, `AettSkills`, `ClassBonuses`, `SpellKit`, `RunicEffects`, `RunicWords`,
   `RunicRegistry`, `PrefabCloner`) or by prefab name at runtime.
2. **Entry point:** one `public sealed class <Folder>Feature : IRunicFeature` (public parameterless constructor).
   `Plugin` finds it by reflection, calls `Init()`, then patches each type in `PatchTypes`. Patch methods sit
   directly on those types (no nested patch classes).
3. **Registration:** create items/effects/prefabs only through `RunicRegistry.AddItemStage` /
   `AddSceneStage` + `PrefabCloner`. Creation once; **re-apply config-derived values on every pass**;
   donor-transform reads the **donor**, never the clone.
4. **Config:** `RunicConfig.Synced(section, key, default, desc)` for gameplay numbers,
   `RunicConfig.Local(...)` for keybinds/visuals. Section names start with your folder name.
5. **Text:** every player-visible string is a `$runic_...` token added with `RunicWords.Add` in `Init`.
6. **Multiplayer is an acceptance criterion** (DESIGN.md §7): remote players must see effects; status effects on
   others go by hash (`SpellKit.ApplyStatus`); player-cast Aoe goes through `SpellKit.ConfigureAoeForCaster`.
7. **Verify vanilla against the 1.0.21 decompile** (`libs-Tools/1.0/DECOMPILED/assembly_valheim.decompiled.cs`,
   per-type in `libs-Tools/Decompiled_1.0.21/`). Reference-doc line numbers are pre-1.0.
8. **No Jotunn.** The publicizer is on for `assembly_valheim` and `assembly_guiutils`.

## Building in parallel

**Every build, test run, Unity bundle build or dedicated server goes through the machine's heavy-job gate:**
`~/valheim-testbed/heavy.sh <cap> <label> <command...>` (memory cap + a queue shared by every Claude session; see
the header of that script). A Runic build fits the small lane:
`~/valheim-testbed/heavy.sh 4G runic-<who> bash -c "dotnet build Runic.csproj -c Release ..."`. Don't fan out
agents that all build at once.

Build only Core + your feature, into private folders, so siblings' half-written files can't break you:

```bash
cd ~/WubarrkCODING/MagicRunicMod
dotnet build Runic.csproj -c Release -p:RunicOnly=<Folder> \
  -p:BaseIntermediateOutputPath=build/<Folder>/obj/ -p:OutputPath=build/<Folder>/bin/ -p:RunicSkipDist=true
```

The integrator runs the plain `dotnet build Runic.csproj -c Release` (everything) to integrate.

## Building the asset bundle

`Assets/Bundles/runic_assets` (embedded as `Runic.Bundles.runic_assets`, opened ONCE per process by `Core/RunicBundle.cs`
for every feature: Unity refuses to load the same bundle twice) is geometry only: meshes, convex collider hulls and
prefabs of MeshFilter + MeshRenderer (EMPTY material slots) + MeshCollider. No scripts, shaders, materials or textures.
It holds:

- **the rune stone** (`Runic_RuneStoneModel`): `Features/World/RuneStoneLook.cs` dresses it from a vanilla rock material;
  `Features/World/RuneStonePrefab.cs` falls back to the cloned vanilla boss stone;
- **the Runic station and its 7 extensions** (`Runic_Station_Model`, `Runic_Station_Ext2_Model` .. `Ext8_Model`, ASSET-003,
  owner-approved 2026-11-17). `Features/Items/StationLook.cs` owns their look, called from `StationPieces` on every
  registration pass (builds once, re-entrant):
  - keeps every working part of the cloned donor (Piece, CraftingStation / StationExtension, WearNTear, ZNetView, area
    marker, EffectArea trigger, GuidePoints, roof/connection points);
  - switches the donor's look off: renderers `enabled = false` (survives WearNTear's new/worn/broken and snow toggles),
    LODGroups removed, glow/fire/smoke/light/sound FX objects deactivated, solid colliders replaced by our hull on the
    donor's `piece` layer, `WearNTear.m_fragmentRoots` cleared (a broken piece throws our mesh);
  - adds `Runic_StationVisual`: our mesh, one material per slot built from `unity/blender/station_materials.json`
    (embedded as `Runic.Data.station_materials.json`: edit the tints/tiling/glow THERE, rebuild the DLL), our convex
    hull and a LODGroup. Each material is a clone of the vanilla donor material (Custom/Piece) with tint, `_MainTex_ST`,
    a bilinear GPU copy of every sampled map (never the shared vanilla texture) and, on glyph slots, the generated glow
    ramp + HDR colour. Built once per process, shared by every instance;
  - moves the connection line onto the glyphs (station `m_connectionPoint`, extension `m_connectionOffset`) and the
    station's roof check just above its top;
  - falls back to the vanilla donor look with one warning if the bundle, the JSON, a model or a donor is missing.
    Headless (dedicated server): the same structure, no materials.
  - Build-menu icons: the station's `station.png` (painted) and `station_ext<2-8>.png`, rendered from OUR textured models
    (`make_station.py --icons unity/previews/station/icons/raw`, then `python3 -I tools/make_icons.py --station-ext`, which
    also writes `unity/previews/station/icons_sheet.png`). `StationPieces` keeps the donor icon if a file is missing.

- **the class armour** (ASSET-001 helmets + ASSET-002 plate kits, final look approved 2026-11-18; Mage in midnight blue +
  silver, owner pick A): 60 piece prefabs `<Class>_T<t>_<part>_Model` (MeshFilter + MeshRenderer, one empty slot per
  material slot, no collider). `build-bundle.sh` copies the CHOSEN pieces (`unity/blender/out/armor/<Class>_T<t>_<part>.fbx`,
  never the `_A`/`_B`/`_v1`/`_v2` alternates) into `unity/Assets/Runic/Armor/` and writes `unity/ArmorPieces.tsv` from
  `armor_attach.json`; `BuildRunicBundle.cs` orders each mesh's submeshes by the FBX material NAMES (= slot names; the
  armour FBX has no SlotTag) and fails unless every submesh's triangle count equals the manifest's `slot_tris`. Runtime:
  - `ArmorSpec.cs` reads the embedded `armor_attach.json` (bone, anchor transform, slots, `worn_with`), `armor_materials.json`
    (per slot material, textures, `class_palette`) and `out/armor/repaint/repaint.json` (repaint constants, mask format v2),
    plus our 32 textures and 35 masks (`Runic.ArmorTex.*`, `Runic.ArmorMask.*`; client-only decoding);
  - `ArmorModels.cs` puts the pieces on the item clones so VisEquipment's own attach paths draw them on every wearer: the
    helmet as the clone's `attach` child (the donor's `attach`/`attach_skin`/`equipoffset` renamed, renderers off, hair
    hidden), each plate as an inactive `attach_<Bone>` child of the chest or legs item (pauldrons, mantles, gorget,
    bracers with the chest; belt, tassets with the legs) holding the manifest anchor. `RunicArmorMount` resets the local
    scale VisEquipment's world-space instantiate leaves (DESIGN §9 27). 25 shared Custom/Creature materials (a clone of
    `helmet_bronze_mat`), black emission where a slot must not glow;
  - `ArmorRepaint.cs` (= `unity/blender/apply_armor_repaint.py`, line for line) repaints the base layer's body textures
    and extra meshes from the masks, once per class/tier/texture; `ArmorLook.cs` puts them on the items;
  - `ArmorSets.cs`: the T4 Mage/Paladin chest+legs are cloned from ArmorMageChest/Legs and ArmorCarapaceChest/Legs (the
    base the plates were fitted over) but keep every gameplay field of the Deep North items (`StatDonor`, `CopyGameplay`);
  - fallback: no bundle, data, texture or mask -> that item keeps today's tinted vanilla look, one warning. Headless: only
    the item data (hide hair, T4 stats); no textures, materials or models.
- **Changing a class colour** (no code change): edit `class_palette.<Class>` in `unity/blender/armor_materials.json` (cloth,
  leather, trim, accent, fur, glyph, tint), then
  `~/valheim-testbed/heavy.sh 4G runic-tex bash -c "python3 unity/blender/make_armor_repaint.py && python3 unity/blender/make_armor_materials.py"`,
  re-render the previews (`render_armor_final.py -- all`, `compose_armor_final.py`) and rebuild the DLL. The masks do not
  change (labels are colour-free).
- **Checking the repaint against the approved previews:** `python3 unity/blender/apply_armor_repaint.py` rebuilds every
  preview from the masks and prints the difference (36 images, worst 1/255 on 2026-11-18).

To regenerate (Linux, Blender 5.x, Unity 6000.0.61f1 with Windows Build Support), always through the RAM gate:

```bash
cd ~/WubarrkCODING/MagicRunicMod
~/valheim-testbed/heavy.sh 10G runic-unity unity/build-bundle.sh                # rune stone FBX from Blender, then Unity
SKIP_BLENDER=1 ~/valheim-testbed/heavy.sh 10G runic-unity unity/build-bundle.sh # rebuild from the existing FBX files
~/valheim-testbed/heavy.sh 4G runic-build bash -c "dotnet build Runic.csproj -c Release"   # re-embed it
```

- The station FBX files (`unity/Assets/Runic/Station/<Name>.fbx`, mesh + `<Name>_Collider`) are NOT rebuilt by
  `build-bundle.sh`. They come from `unity/blender/make_station.py`, which pins the approved geometry
  (`unity/blender/approved/v2/`) and only regenerates UVs. Never change their geometry without the owner's approval
  (art-pipeline).
- The rune stone by hand: `blender --background --factory-startup --python unity/blender/make_runestone.py -- unity/Assets/Runic/RuneStone.fbx`,
  then `unity run unity --editor-version 6000.0.61f1 --log-file unity/Logs/build-bundle.log -- -executeMethod BuildRunicBundle.Build`
  (never with `-nographics`), then copy `unity/Build/runic_assets` to `Assets/Bundles/`.
- The build opens the finished bundle and checks every prefab; look for `[RunicBundle] bundle verified` in the log.
- Model notes are at the top of the scripts:
  - rune stone: submesh order 0 Stone / 1 Groove / 2 Panel, UV1 = panel square, +Z = carved face;
  - armour: submesh i = slot i of the piece's `slots` in armor_attach.json (ordered by material name at build time); helmets
    are modelled in Helmet_attach space, plates centred on their own bounds in anchor space (x0.01 under the bone);
  - station: submesh i = slot i of the model's slot list (= the key order in `station_materials.json`), re-ordered at
    build time by the UV1.x SlotTag, because Unity reorders submeshes on import. UV0 is world-scaled (1 UV = 1.5 m;
    on glyph faces it holds the depth in the cut). +Z = the carved front.

## 0.2.0 Core contracts (DESIGN.md §2b–4c, added 2026-11-27 by the integrator)

The integrator made these Core changes; features use them and never edit Core. Need a Core change? Say so in your report.

| API | What |
|:--|:--|
| `RuneDef.BindOf`, `IsBind`, `Label` | Bind-runes: the two parents; `Label` = "Thurisaz+Fehu" or the plain id |
| `RuneDef.ArmorOk` | May go on armor (14 runes) |
| `RuneDef.WastesOnly`, `RuneCatalog.WastesTier` (7) | Wastes spell; its `Tier` is 7 for skill and station gates |
| `RuneCatalog.Available(r)` | False for a Wastes spell when The Wastes isn't installed |
| `RuneCatalog.OfAett` | Now yields only AVAILABLE runes |
| `RuneCatalog.AtOrBelowTier` | Now EXCLUDES Wastes spells (the general loot pool) |
| `RuneCatalog.WastesRunes()` | The 3 Wastes spells, or none |
| `RuneCatalog.All` | 36 runes. The 12 new ones are APPENDED at indexes 24–35, so the order stays append-only |
| `WastesCompat` | `Installed`, `IsWastes(biome)`, `IsWastesAt(point)`, `IsSandstorm()`, `IsWastesDay(point)`, `HeatResistHash` (apply by hash), `PluginGuid` |
| `RunicIds.ShardWastes`, `RunicIds.ShardFor(rune)` | The Wastes shard prefab; the shard a rune's inscription costs |
| `RunicIds.ZdoInscribed2` | Weapon-slot inscriptions, 6 bits per slot (replaces the 5-bit `ZdoInscribed`, which is no longer written) |
| `RunicIds.ZdoArmorInscribed`, `RunicIds.ZdoArmorCharge` | Armor runes (helmet, chest, legs) + hits needed; armor charge |
| `RunicIds.ZdoGlowColor`, `RunicIds.PlayerGlowColor` | The player's glow colour (ZDO int / m_customData hex) |
| `RunicGlowColor` | `For(character)` (draw this), `Saved(player)`, `Set(player, color)`, `Reset(player)`, `Publish(player)` (owner, on spawn/equip), `Swatches` (12), `Default` (gold), `TryParseHex` |
| `RunicCasting.CastRuneHandler`, `RunicCasting.TryCastRune(player, runeId)` | Casting registers the handler; UI calls it for the book's right-click cast |
| `ItemRunes.IsArmor`, `ItemRunes.CanInscribeWith(item, rune)` | Helmet/chest/legs; whether this item may take this rune |
| `ItemRunes.CanBeInscribed` | Now ALSO true for helmet/chest/legs. Weapon-only code must check `!IsArmor` |
| `ItemRunes.Inscribe` | Now refuses attack runes on armor and unavailable runes |
| `BurstContext.FromArmor` | Armor burst: Owner = wearer, Target = last attacker (may be null), ItemPower = armor value |
| `RunicUiLayout` | `Publish(key, valid, rect)` / `TryRead(key, out rect)`: screen rects shared between features (Inscribe panel ↔ spell bar) |
| `RuneGlyphs` / `RuneRaster` | 36 glyphs, 6×6 atlas; bind-rune glyphs are built from their parents (`RuneGlyphs.Binds`) |

## Authority API (server-owned progression, DESIGN.md §7b)

`using Wub_Runic.Core.Authority;` The server owns learned runes, aett skills and cooldowns. Clients read a mirror
and ask. Callbacks run on the main thread, **never synchronously** (next frame at the earliest, including single
player), exactly once, with a timeout verdict after about 6 s. Show a refusal with
`"$runic_refuse_" + verdict.Reason` (Core registers the text). Reason tokens are in `RefuseReason`.

**Reads (local player, unchanged signatures, now from the mirror):** `PlayerRunes.GetLearned/IsLearned`,
`SpellCooldowns.Get/IsReady`, `AettSkills.Level/Factor/CanUse`, plus `AettSkills.LevelProgress(aett)`,
`RunicAuthority.HasState` and the `RunicAuthority.StateChanged` event. `PlayerRunes.Learned` still fires on the
client when a push adds a rune (not for the first state after joining). Other players' values read as empty/0.

**Casting:**
```csharp
RunicAuthority.RequestCast(rune.Id, v => {
    if (!v.Approved) { Message("$runic_refuse_" + v.Reason); return; }   // v.Cooldown = seconds left on "cooldown"
    ctx.SkillFactor = v.SkillFactor;                                      // the SERVER's factor
    if (!spell.Cast(ctx)) RunicAuthority.VoidCast(v.Seq);                 // refund, within Cast Void Window (5 s)
});
```
- The server starts the cooldown on approval and grants cast XP when the void window passes. **Don't** call
  `SpellCooldowns.Start/Set` or `AettSkills.Raise` for casts (Start/Set/Clear/Tick/LoadFrom/SaveTo are
  `[Obsolete]`; Clear/Tick/LoadFrom are no-ops, SaveTo only deletes the legacy key).
- Build the aim context when the reply arrives (one round trip later), or re-aim then.
- Casting: call `AettSkills.MarkRegistered()` right after building the SkillDefs, and set
  `ServerRules.CastXp = rune => …` and `ServerRules.LearnXp = rune => …` from your synced config in `Init`.
  Drop the `PlayerRunes.Learned` → `Raise` handler (the server grants learn XP). Debug commands that wrote local
  state should go away; admins use the Core commands below.

**Cancel refund (Othala):** in `Init`, `ServerRules.DeclareCancelCooldown("Othala", () => cancelCfg.Value,
() => channelCfg.Value + 3f)`. On a cancelled or failed recall, `RunicAuthority.RequestCancelRefund("Othala")`.
One per approved cast, inside the window; the server applies the multipliers and pushes the cooldown.

**Learning:**
- Tablet (client): `RunicAuthority.RequestLearnFromTablet(runeId, v => …)`. `v.Outcome`:
  - `Learned`: consume the tablet.
  - `AlreadyKnown`: apply the duplicate rule (shards).
  - Anything else (`NotReady`, `RateLimited`, `Timeout`): keep the tablet.
- Stone (World, **on the server**, after approving a read): `RunicAuthority.ServerIsLearned(peerUid, runeId)` to
  choose learn or break, then `RunicAuthority.ServerLearn(peerUid, runeId, "stone")`, which returns a
  `LearnOutcome`, grants XP and pushes the state before your reply. `peerUid` is `ZNetPeer.m_uid`, or
  `ZNet.GetUID()` for the host's own player. The client no longer calls `PlayerRunes.Learn`; it only shows the
  result.
- `PlayerRunes.Learn/Forget(Player, id)` work only on the server (they map the Player to a peer) and return false
  on a client.

**Inscribing:** `RunicAuthority.RequestInscribe(runeId, v => { if (v.Approved) { spend items; ItemRunes.Inscribe(…); } })`.
The server checks the rune is learned and a `Runic_Station` is within `Inscribe Station Range` (6 m) of the player.

**Minor XP (bursts):** `RunicAuthority.ReportXp(aett, amount)`, or the legacy `AettSkills.Raise(localPlayer, aett,
amount)`, which now does the same. It is batched and capped per aett per minute on the server. A vanilla
`RaiseSkill` on an aett skill type (projectile `m_skill`) is reported the same way automatically.

**Server-side reads/writes (IsServer only):** `RunicAuthority.IsServerReady`, `ServerLearned(uid)`,
`ServerLevel(uid, aett)`, `ServerRaiseXp(uid, aett, xp)`, `ServerKey(uid)`.

**Your own messages (`RunicRpc`, Core/Authority/RunicRpc.cs).** Every Runic message goes over each connection's
own `ZRpc`, registered per connection by Core (DESIGN.md §7b "Transport"). **Never use `ZRoutedRpc` in a feature**:
its sender id is forgeable, an `Everybody` is relayed client-to-client, and Wonderland's ModEnforcement kicks a
non-admin for an unknown routed hash. Register **once, in `Init`** (no `Game.Start` patch, no per-world
re-registration: Core attaches every name to every connection as it opens). Names must be unique
(`Runic_<Folder>_<What>`). Every payload is one `ZPackage`; read it inside a try/catch (Core catches too, and drops a
handler's exception with a log line). Keep messages small (a broadcast is capped at 4 KiB).

```csharp
public static void RegisterToServer(string name, Action<RunicSender, ZPackage> handler);   // server runs handler
public static void RegisterToClient(string name, Action<ZPackage> handler);               // client runs handler
public static void RegisterBroadcast(string name, Action<ZPackage> handler,
                                     Func<RunicSender, ZPackage, bool> relayFilter = null);
public static bool SendToServer(string name, ZPackage pkg);                 // false: not connected
public static bool SendToClient(long peerUid, string name, ZPackage pkg);   // server only; false: no such peer
public static bool Broadcast(string name, ZPackage pkg);                    // false: not a registered broadcast
public static bool CanReachServer { get; }
public static RunicSender ResolveUid(long uid);   // server: a peer by uid (ZNet.GetUID() = the host's own player)
```

- **Request (client -> server):** `RegisterToServer`. The handler runs only on the server. `RunicSender who` is built
  from the CONNECTION, never the payload: `who.Uid` (peer uid), `who.HostName`/`who.PlatformId` (socket account),
  `who.IsAdmin` (server's adminlist verdict; true for the host's own player), `who.CharacterId`/`who.Character`
  (character ZDOID/ZDO, None/null right after a join), `who.PlayerId`, `who.Name`, `who.Key`,
  `who.TryGetPosition(out pos)`, `who.IsLocal`. A peer before PeerInfo is ignored.
- **Reply / push (server -> one client):** `RegisterToClient` on every machine, then on the server
  `RunicRpc.SendToClient(who.Uid, name, pkg)`. A client only ever receives it from its server connection; a client
  that sends a to-client name to the server is dropped by vanilla (no handler there).
- **Broadcast (everyone sees it, cosmetic):** `RegisterBroadcast`, then `RunicRpc.Broadcast(name, pkg)` from anywhere.
  From a client it goes up to the server, which re-sends it to every other player in the world (and the listen
  host's own player) after a 4 KiB cap, a 20/s (burst 40) per-client limit and your `relayFilter`; the sender's own
  copy runs next frame. From the server it goes to every player. Receivers still clamp everything they read. Use the
  filter to drop malformed or out-of-range packages (return false; an exception counts as false).
- **Message to ONE other player** (e.g. Wunjo's cleanse of an ally): a client can't reach another client. Send a
  request to the server with the target (a ZDOID or peer uid); the server checks it (range from
  `who.TryGetPosition`, the target character ZDO's position) and `SendToClient(targetUid, …)`.
- **Single player / listen host:** the host's own player has no peer. `SendToServer`, `SendToClient(ZNet.GetUID(), …)`
  and the sender's own broadcast copy are queued and run **next frame**, so a reply is never synchronous. A
  dedicated server gets no local broadcast copy.
- **Don't send what the server already refused** (TS rule): a non-admin client should not keep sending admin
  requests after the server said no. Vanilla clients and servers without Runic simply drop these hashes.

```csharp
// Init (every machine):
RunicRpc.RegisterToServer("Runic_World_Read", (who, p) => {           // SERVER: who = the connection
    ZDOID stone = p.ReadZDOID();
    var r = new ZPackage(); r.Write(stone); r.Write(Approve(who, stone));
    RunicRpc.SendToClient(who.Uid, "Runic_World_ReadResult", r); });
RunicRpc.RegisterToClient("Runic_World_ReadResult", p => ShowResult(p.ReadZDOID(), p.ReadBool()));
RunicRpc.RegisterBroadcast("Runic_Tyr_Fx", p => Spawn(p.ReadInt(), p.ReadVector3()), (who, p) => p.ReadInt() != 0);
// Client: var q = new ZPackage(); q.Write(stoneId); RunicRpc.SendToServer("Runic_World_Read", q);
// Anyone: var fx = new ZPackage(); fx.Write(hash); fx.Write(pos); RunicRpc.Broadcast("Runic_Tyr_Fx", fx);
```

Every Runic message uses this API: `Core.Vfx.RuneFx.Play`, `Core.Spells.SpellFx` tinted effects, World's
`StoneReading`, Freyr's Wunjo cleanse. Nothing in the mod uses `ZRoutedRpc` any more (World's `RpcGuard` and Tyr's
`TyrFx` are deleted).

**Admin (Core, any admin, works on dedicated servers):** `runic_grant <player|me> <RuneId|all>`,
`runic_revoke …`, `runic_setskill <player|me> <FreyrsAett|HeimdallsAett|TyrsAett|all> <0-100>`,
`runic_resetcd <player|me>`, `runic_who [player]`.

## Spell kit (`Core/Spells/`, namespace `Wub_Runic.Core.Spells`)

ONE helper kit for all three aetts, ported from YR (Rule 0). It replaces `AettFreyr/FreyrKit` + `RunicScaledStats`,
`AettHeimdall/HeimdallKit` + `HeimdallStats`, `AettTyr/TyrKit` + `TyrEffects` + `TyrFx`. The Rule-0 audit
(2026-11-17) found those kits leaking networked effects, using three status encodings (one unclamped), and building
HitData four different ways. **Call `SpellCore.Init()` from your feature's `Init`** (idempotent). It binds the clamp
config, adds the tooltip tokens and registers the effect broadcast.

| File | Ported from | API |
|:--|:--|:--|
| `SpellScaling.cs` | the three kits (identical) | `SpellScaling.SpellPower(SpellContext)` = (1+skill)×`ClassBonuses.SpellPowerMultiplier`; `BurstScale(BurstContext)` = 1+skill; `BurstAmount(BurstContext, share)` = ItemPower×share×(1+skill) (class bonus already in ItemPower, DESIGN §9 6d); `AllyRadius(Humanoid, r)` |
| `SpellScaling.cs` | — (pattern 32) | `SpellMessages.Tell(Character, token)` / `Tell(Character, params lines)`: **Center**, local player only, one combined message per action |
| `SpellTargets.cs` | FreyrKit, HeimdallKit, Ansuz/Laguz cones, Hagalaz | `IsLiveFoe(caster, c)` (`SpellKit.IsFoe` + not dead); `FoesInRange(caster, center, r, max=0)`; `FoesInCone(caster, origin, fwd, range, halfAngleDeg, pointBlank=1.5)`; `NearestFoe`; `BurstTarget(BurstContext, fallback=5)`; `AlliesInRange(caster, center, r, includeCaster=true)`; `NearestAlly`; `SolidMask`; `GroundPoint(p, lift=1.5, depth=60)` (dungeon-safe raycast); `HasRoof(ground, h, out roof)` |
| `SpellHits.cs` | YR `Bosses/VariantBehaviour.cs:190-204` | `Make(attacker, target, Aett, dir, damage=default, push=0)` (m_skill = aett skill, m_hitType Player/EnemyHit, attacker, not blockable/dodgeable); `Send(attacker, target, hit)`; `Deal(attacker, target, Aett, damage, push=0, dir=default)`; `Stagger(attacker, target, Aett, from)` (m_staggerMultiplier 100); `Knockback(attacker, target, Aett, dir, push, stagger=false)`. All return false and send nothing unless the target is a live foe. A forced stagger skips RPC_Damage's PvP check, so this gate is required |
| `SpellStatus.cs` | YR `VariantBehaviour.cs:180-188`, TyrKit.Apply | **The one encoding: itemLevel = duration in tenths of a second (0 = the effect's base), skillLevel = magnitude (≤0 = 1).** `Apply(target, hash, seconds, magnitude)`, `ApplyBaseDuration(target, hash, magnitude=1)`, `Apply(target, StatusEffect, seconds, magnitude)`. Receiver side: `DurationOf(itemLevel, fallback, max=0)`, `MagnitudeOf(skillLevel, max=0)` |
| `ScaledStats.cs` | RunicScaledStats + HeimdallStats + SE_TyrStats | `ScaledStats : SE_Stats`. Set `BaseDuration`, `MaxDuration`, `MaxMagnitude` and the `Base*` fields per magnitude 1.0: HealthOverTime(+Duration), HealthPerTick, StaminaOverTime(+Duration), Health/Stamina/EitrRegenBonus, Speed, Jump, RunStaminaDrain, JumpStamina, AddArmor, ArmorMultiplier, DamageDealt, DamageTaken (Tyr's Mark), TakenReduction (+`MaxTakenReduction`). `SetLevel` clamps both values, recomputes everything from Base* (never compounds) and re-derives heal-over-time ticks. Override `ApplyMagnitude(float)` to add your own fields |
| `SpellEffects.cs` | YR `Registration/StatusEffects.cs:115-153` | `Ensure<T>(assetName, configure)` (.name first, HideAndDontSave, registered via `RunicEffects.Ensure` every pass); `Get(name)`; `Hash(name)`; `VanillaEffectsReady`; `FindIcon(names…)` (vanilla SE first, then item); `BorrowIcon(se, names…)`; `BorrowEffects(se, vanillaSe)`; `NetworkedEffects(prefabs…)` (ZNetView prefabs only); `HasEffects` |
| `SpellFx.cs` | YR `Bosses/Elements/ElementVfx.cs:224-383` | `FindPrefab(names…)` (fallbacks, warns once); `Play(pos, rot, names…)` / `Spawn(pos, rot, lifetime, scale, names…)`: a networked prefab is spawned once, here, and **always** removed (`EnsureLifetime`); a local-only prefab is broadcast. `PlayTinted(pos, rot, Aett, names…)` / `PlayTinted(pos, rot, Color, lifetime, strength, names…)`: every peer draws a local recoloured copy. Also `CloneLocal`, `CloneLocalChild`, `StripGameplay`, `RecolourParticles` (start colour, colour over lifetime, trails, TwoGradients, lights), `Recolour`, `RandomYaw`, `Headless` |
| `SpellFx.cs` | RuneFx's transport | `SpellFxNet` uses the `Runic_Spell_Fx` broadcast over `RunicRpc.Broadcast`. The server relays only known prefabs within 150 m of the sender, and receivers clamp lifetime (30 s), scale (6) and colour |
| `SpellRunes.cs` | the three kits' rune layer | `CastGlyph(caster, runeId, scale=1, facing=default)`, `Glyph`, `Burst`, `Ring(ground, runeId, radius)`, `Aura(who, runeId, seconds, scale=1)`, `AuraScaleFor`, `Proc(BurstContext, runeId, at=null)` (scale `ProcScale` 0.6) |
| `SpellCore.cs` | — | `Init()`. Synced config in `1 - Spells`: `Max Status Duration` (3600 s, TyrKit's 36000 tenths) and `Max Status Magnitude` (5, SE_TyrStats' clamp). An effect's own `MaxDuration`/`MaxMagnitude` override these. Set them when the magnitude is an amount (a heal in HP) |

**Rules the kit enforces**
- Apply status effects only by hash, through `SpellStatus`. Never put a `ScaledStats` hash on a projectile's or Aoe's
  `m_statusEffectHash`: vanilla fills `m_skillLevel` with the owner's 0–100 skill and `m_itemLevel` with item quality there.
- Effects: `Play` for networked vanilla prefabs, `PlayTinted` for aett colour. Never instantiate effect prefabs by hand.
  A tint applied to a networked instance shows only on the machine that applied it.
- `SpellHits` refuses non-foes. Build every spell hit with `Make`. Projectiles can reuse it: set `m_blockable`/`m_dodgeable`
  and `m_skillRaiseAmount`, then pass it to `Projectile.Setup`.

**Coverage (each old helper → its replacement)**

| Old | New |
|:--|:--|
| `FreyrKit.SpellPower`, `HeimdallKit.SpellScale`, `TyrKit.SpellPower` | `SpellScaling.SpellPower` |
| `*.BurstScale`, `FreyrKit.BurstPower`, `HeimdallKit/TyrKit.BurstAmount` | `SpellScaling.BurstScale` / `BurstAmount` |
| `FreyrKit/TyrKit.AllyRadius` | `SpellScaling.AllyRadius` |
| `FreyrKit/HeimdallKit/TyrKit.IsFoe` | `SpellTargets.IsLiveFoe` (= `SpellKit.IsFoe` + not dead) |
| `FreyrKit.IsAlly`, `SpellKit.PlayersInRange` loops | `SpellTargets.AlliesInRange(…, includeCaster)` / `NearestAlly` |
| `HeimdallKit/TyrKit.FoesInRange` | `SpellTargets.FoesInRange` (`max` keeps the nearest) |
| Ansuz/Laguz cone loops | `SpellTargets.FoesInCone` |
| `FreyrKit.NearestFoe`, `FreyrKit.BurstTarget` | `SpellTargets.NearestFoe`, `BurstTarget` |
| `FreyrKit.GroundPoint`, `HailDriver.Ground/SolidMask`, Hagalaz roof ray | `SpellTargets.GroundPoint` / `SolidMask` / `HasRoof` |
| `HeimdallKit.Hit`, `TyrKit.MakeHit`, Uruz/Kenaz/Ansuz `new HitData` | `SpellHits.Make` / `Deal` / `Send` |
| `TyrKit.Stagger`, Ansuz `Stagger`, Uruz knockback | `SpellHits.Stagger` / `Knockback` |
| `TyrKit.Apply`, `SpellKit.ApplyStatus(…, power)` for scaled SEs | `SpellStatus.Apply` / `ApplyBaseDuration` |
| `RunicScaledStats`, `HeimdallStats`, `SE_TyrStats` (+`TyrScale`) | `ScaledStats` (DamageDealt / DamageTaken / Speed are Base* fields) |
| `SE_TyrBlind`, `SE_TyrRecall`, `AnsuzFearEffect` duration code | `SpellStatus.DurationOf` / `MagnitudeOf` (or derive from `ScaledStats`) |
| `TyrEffects.Ensure`, `HeimdallKit.GetOrCreateStats`, `RunicScaledStats.Template` | `SpellEffects.Ensure<T>` |
| `TyrEffects.AddBuilder/RunStage` | one `RunicRegistry.AddItemStage` per feature calling `SpellEffects.Ensure` |
| `FreyrKit.ItemIcon`, `TyrKit.BorrowIcon`, `HeimdallKit.BorrowSeIcon/BorrowItemIcon` | `SpellEffects.FindIcon` / `BorrowIcon` |
| `HeimdallKit.BorrowSeEffects` | `SpellEffects.BorrowEffects` |
| `FreyrKit.NetworkedEffects`, `HeimdallKit.EffectsOf/HasEffects` | `SpellEffects.NetworkedEffects` / `HasEffects` |
| `FreyrKit.FindPrefab`, `TyrFx.Resolve` | `SpellFx.FindPrefab` |
| `FreyrKit.Fx`, `HeimdallKit.Fx`, `TyrFx.Play` | `SpellFx.Play` / `Spawn` |
| `TyrFx.PlayTinted` (+ its routed RPCs `Runic_Tyr_Fx/FxT`) | `SpellFx.PlayTinted` (`Runic_Spell_Fx` broadcast) |
| `FreyrKit.RandomYaw` | `SpellFx.RandomYaw` |
| `*.CastGlyph` | `SpellRunes.CastGlyph` |
| `FreyrKit.AreaRing`, `HeimdallKit/TyrFx.RuneRing` | `SpellRunes.Ring` |
| `FreyrKit.BuffAura`, `HeimdallKit/TyrFx.RuneAura`, `TyrFx.AuraScaleFor` | `SpellRunes.Aura` / `AuraScaleFor` |
| `FreyrKit.ImpactBurst`, `HeimdallKit/TyrFx.RuneBurst`, `TyrFx.RuneGlyph` | `SpellRunes.Burst` / `Glyph` |
| `FreyrKit.ProcBurst`, `HeimdallKit.BurstFx`, `TyrFx.ProcBurst` | `SpellRunes.Proc` |
| `FreyrKit.Say` (TopLeft), `HeimdallKit.Tell`, `TyrKit.Message` (Center) | `SpellMessages.Tell` (Center) |
| `*.SectionPrefix`, `HeimdallKit.Skill` | stay feature-local / `AettSkills.For(aett)` |

**Migration notes (next wave)**
- **All aetts:** `SpellCore.Init()` in `Init`. Delete the kit files once nothing references them. Callers that passed a
  "power" in skillLevel now pass `magnitude` and a duration in seconds, or use `ApplyBaseDuration`. An effect whose
  magnitude is an amount must set `MaxMagnitude` from its config.
- **Freyr:** `RunicScaledStats` → `ScaledStats`. Rename fields: `BaseHealthRegenBonus`, `BaseDamageBonus` →
  `BaseDamageDealt`, `MaxPower` → `MaxMagnitude`. `Template(ref …)` → `SpellEffects.Ensure<T>`. Fehu's burst heal and
  Gebo-style amounts need `MaxMagnitude`. `UruzChargeEffect` and `AnsuzFearEffect` derive from `ScaledStats`; Ansuz's
  fear duration becomes the itemLevel seconds instead of `_baseTtl × power`. `Say`'s TopLeft becomes Center
  (`Tell`). Wunjo's cleanse "you were cleansed" stays its own TopLeft notice on the target's machine.
- **Heimdall:** `HeimdallStats` → `ScaledStats`. `m_baseX` → `BaseX`. `m_baseRegenBonus` sets both
  `BaseHealthRegenBonus` and `BaseStaminaRegenBonus`. `m_scaleTtl` becomes "the caster sends seconds". Isa's root
  (`BaseSpeed = -1`, `BaseJump = -1`) is now clamped. Tooltip token `$runic_heimdall_tt_reduction` →
  `ScaledStats.TokenReduction`. `HailDriver.Ground` → `SpellTargets.GroundPoint(aim, 1f)`.
- **Tyr:** `SE_TyrStats` → `ScaledStats`. `TyrScale.DamageTaken/DamageDealt/Speed` become `BaseDamageTaken/
  BaseDamageDealt/BaseSpeed = 1` (magnitude = the fraction, as before). `TyrKit.Apply` → `SpellStatus.Apply` (same
  encoding). `SE_TyrBlind`/`SE_TyrRecall`: `m_ttl = SpellStatus.DurationOf(itemLevel, m_ttl)`. Drop TyrFx's
  `Game.Start` RPC registration. Berkano's `vfx_Potion_health_medium` and Mannaz's `vfx_MeadStrength` go through
  `SpellFx.Play`, so they are now removed after their lifetime.
