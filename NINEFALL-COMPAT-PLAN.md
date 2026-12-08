# Runic and Ninefall: the compatibility plan

**Status: plan only, nothing built.** This is a draft PR, assigned to the owner to fill in later. When it is built, this page folds into DESIGN.md
as section 4d and is deleted.

Ninefall is an upcoming Valheim overhaul from the same studio. It adds no player magic of its own: Runic is its magic system. Ninefall
publishes a small read-only API, `Ninefall.Core.NinefallApi` (API version 1), so other mods can ask it questions without
referencing its assembly. This plan is Runic's half of the link. The details of Ninefall's own realms stay in Ninefall's design
and are not repeated here.

## 1. What breaks today on a Ninefall world

| # | Where in Runic | What Ninefall changes | What the player sees |
|---|---|---|---|
| R1 | `Features/World/BossDrops.cs`: the boss table matches the vanilla eight by prefab hash | Some realm bosses are new prefabs, not the vanilla eight | Those bosses drop no tablets |
| R2 | `Features/World/WorldTiers.cs` `TierOf`: unknown biomes fall to the default arm, `return 1` | A realm can be a partner mod's own Expand World Data biome with its own id | That realm's stones, chests and shards roll Meadows-tier runes (the bug 0.2.0 fixed for The Wastes) |

Not in this plan:
- A boss that belongs to a partner mod (not to Ninefall) needs Runic's own soft link to that mod, like the Ragnaros line. Each one
  is a separate change.
- Nothing else in Runic is affected. Ninefall keeps the vanilla `Crystal` prefab and the vanilla biome ids, and its names never clash
  with `Runic_*` or `runic_`.

## 2. The change

### 2.1 `Core/NinefallCompat.cs` (new, shaped like `Core/WastesCompat.cs`)

There is no reference to Ninefall's assembly and no Jotunn: everything goes by GUID, reflection and delegates.

```csharp
public static class NinefallCompat
{
    public const string PluginGuid = "wubarrk.ninefall.core";
    public const int SupportedApi = 1;                        // NinefallApi.ApiVersion this file was written for
    const string ApiType = "Ninefall.Core.NinefallApi, Ninefall.Core";

    public static bool Installed { get; }                     // Chainloader.PluginInfos.ContainsKey(PluginGuid), cached once
                                                              // ZNet/ObjectDB exist (the same rule as WastesCompat.Installed)
    public static int RealmTier(Heightmap.Biome biome);       // 0 when not installed, not linked, or Ninefall says 0
    public static int BossTierByHash(int prefabHash);         // 0 likewise
}
```

- **Linking happens once,** on the first call after the chainloader finishes:
  1. `Type.GetType(ApiType, false)`.
  2. Read `ApiVersion` with `GetField("ApiVersion").GetRawConstantValue()`. If it is not 1, log one warning, link nothing and
     answer 0. The version goes up only when a signature changes, so 1 is the only version this file can call safely.
  3. Bind `RealmTier(Heightmap.Biome)` to a `Func<Heightmap.Biome,int>` and `BossTierByHash(int)` to a `Func<int,int>` with
     `Delegate.CreateDelegate`, so no call after the first goes through reflection.
  4. A missing type or method logs one warning, the same way WastesCompat does.
- **Every call** is wrapped in try/catch and answers 0 on any error. Runic then behaves as it does without Ninefall.
- **The same on every peer:** Ninefall's answers are static data, so the server and every client agree, with nothing sent over
  the network.

### 2.2 `WorldTiers.TierOf` (R2)

The checks run in this order:
1. `WastesCompat.IsWastes(biome)` → `RuneCatalog.WastesTier` (unchanged). This one stays first because it also decides the Wastes
   pool through `IsWastesSpot`.
2. **New:** `int t = NinefallCompat.RealmTier(biome); if (t > 0) return t;`
3. The vanilla switch (unchanged).

Ninefall keeps every vanilla id at the vanilla tier number, so step 2 changes nothing for vanilla biomes. It only gives the right tier to
the realms that are partner biomes. The ocean never reaches `TierOf`, because `TierAt` walks to the nearest land first, so
Ninefall's 0 for the sea does not matter. `TierAt` feeds stones (`StonePlacement.cs:65`, `:199`), chests (`ChestLoot.cs:198`) and
shards (`ShardDrops.cs:58`), so this one line fixes all three.

### 2.3 `BossDrops.BossTier` (R1)

After the vanilla and Ragnaros lookup misses, call `NinefallCompat.BossTierByHash(zdo.GetPrefab())`. A tier above 0 is that boss's
tier. The existing loop then drops every ordinary rune of that tier, so a Ninefall boss drops the same set as the vanilla boss of
its tier.
- Do not cache a miss in `_tierByPrefabHash`: Ninefall's bosses register one by one as they are built, and the call is cheap.
- Who drops, where and when stay the same: the boss's owner, inside vanilla's own gate (`OnDeath` 3104).

### 2.4 What does not change

- **Server authority (DESIGN §7b).** Tablets still drop only on the boss's owner. Tiers come from static data every peer agrees on,
  so there is nothing for a client to claim.
- **ServerSync.** No new config entry: the link turns on by itself when Ninefall is installed, like The Wastes link.
  - If an off switch is wanted, it is one synced, server-locked bool, "Ninefall Link", in the World section, with 9L words in all ten
    languages.
  - Either way, raise `RunicSyncFloor` to the release that carries this file. A boss's owner can be a client, and an older client
    that owns a Ninefall boss would drop nothing.
- **Menus v2:** no new window.
- **9L:** no new player text, only log lines (unless the switch above is chosen).

## 3. Docs, standards, release

- **DESIGN.md:** a new section 4d "Ninefall" (this page, folded in), and a line in the §8 reuse map.
- **DESIGN-CHECK.tsv:** claims D4d.1 to D4d.5, all `not_assessed` until the tests below run:
  1. Without Ninefall, nothing changes (the autotest still passes in full).
  2. With Ninefall, a partner-realm point gets Ninefall's tier.
  3. With Ninefall, a Ninefall boss drops its tier's set.
  4. An API version other than 1 is refused with a warning, and nothing is linked.
  5. The server and a client compute the same tier for the same point.
- **README.src.md (schema v3.1):** a Ninefall row in the compatibility table, written once Ninefall is public. Then re-forge it
  and run the badge check.
- **CHANGELOG:** a 0.2.3 entry (or 0.3.0 if it ships with other work).

## 4. Tests

1. **Build:** 0 warnings and 0 errors through the RAM gate (4G), then refcheck on the client and the server.
2. **Autotest without Ninefall:** still 95 of 95 PASS (or the new total), with no regressions.
3. **New autotest phase N, with `Ninefall.Core.dll` in the test profile:**
   - `NinefallCompat.Installed` is true.
   - `TierOf` gives Ninefall's tier for each partner-realm id.
   - Every vanilla biome still gives its vanilla tier.
   - For every `prefab=tier` pair in `NinefallApi.BossPrefabs()`, `BossTier` gives that tier.
   - A boss kill is tested only for the bosses that exist as prefabs at the time. Any boss not built yet stays NOT ASSESSED.
4. **Server smoke:** a headless server with Runic and Ninefall.Core starts clean, with no link warning in the log.
5. **API version guard:** a stub type whose `ApiVersion` is 2 must log the warning and answer 0.

## 5. Order and dependencies

1. Nothing blocks the code: NinefallApi v1 is merged on Ninefall's side.
2. Partner biome ids are not hard-coded here: Ninefall answers for them. The tests read them from Ninefall too, so they don't
   copy any number.
3. Release through Runic's own `mod-release` gate. Then Ninefall marks its side of the link as done.

## 6. Questions for the owner when this is picked up

- An off switch ("Ninefall Link", synced)? Proposed: no, as with The Wastes.
- Ship as 0.2.3 on its own, or with the next feature release?
