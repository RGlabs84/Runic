# ninefall-link-test

Offline test of Runic's Ninefall link (`Core/NinefallCompat.cs`, DESIGN.md §4d). No game and no window: it loads
`bin/Runic.dll` and the game's managed DLLs from libs-Tools and calls `NinefallCompat.Link` directly. Never ships
(`Runic.csproj` leaves `tools/**` out). net8.0, because .NET Framework refuses one of Unity's CoreModule interfaces.

| Check | What |
|:--|:--|
| S1 | A stub whose `ApiVersion` is 2: refused, nothing bound, exactly one warning naming version 2 (claim D4d.4) |
| S2 | A stub with no `ApiVersion`: refused with one warning |
| S3 | No API type: refused with one warning |
| S4 | A stub whose `ApiVersion` is 1 (the control): bound, and the delegates answer the stub's values |
| W1, W2 | A v1 stub bound into `NinefallCompat` is reached through `WorldTiers.TierOf` and `BossDrops.BossTier` (the fallback path) |
| W3 | The synced `Ninefall Link` entry (a real BepInEx ConfigEntry in a throwaway folder) off: both answer as without Ninefall; on again: back at once |
| R1 | The real `Ninefall.Core.dll`: bound, no warning |
| R2 | The eight vanilla biomes: Ninefall's tier is 0 or the vanilla number |
| R3 | Every other single-bit biome id Ninefall answers for gets a tier from 1 to 8 (counts only; ids are never printed). NOT ASSESSED when Ninefall answers for none: since Ninefall 63656c8 a partner id is answered only when the game registered that partner biome (Expand World Data and the partner installed) |
| R4 | Every pair in `NinefallApi.BossPrefabs()`: `BossTierByHash` gives that tier (counts only) |

Build Runic first, then run both through the RAM gate:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File C:\Users\rglmo\valheim-testbed\heavy.ps1 4G runic-linktest-build dotnet build tools\ninefall-link-test\NinefallLinkTest.csproj -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File C:\Users\rglmo\valheim-testbed\heavy.ps1 4G runic-linktest tools\ninefall-link-test\bin\NinefallLinkTest.exe <libs-Tools> [<Ninefall.Core.dll>]
```

Exit: 0 PASS, 1 FAIL, 4 NOT ASSESSED (no `Ninefall.Core.dll` given: S1 to S4 only), 2 could not run.
