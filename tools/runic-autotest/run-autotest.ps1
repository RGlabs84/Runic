# run-autotest.ps1 [-OutDir <dir>] [-Only <phase letters>] [-TimeoutSeconds <s>] [-WaitForIdleSeconds <s>]
#                  [-ExtraPlugins <dll or folder;...>] [-ExtraConfig <folder>] [-Keep] [-Dry]
#
# Runic's unattended in-game test on WINDOWS, to the Autotester Standard v2.2 (libs-Tools\AUTOTESTER-STANDARD-v2.md).
# Rebuilt 2026-12-08 on AwayFromHome's tools\afh-autotest\run-autotest.ps1 (the standard's reference rig); Runic's own
# extras kept: -ExtraPlugins / -ExtraConfig (a compat run), -WaitForIdleSeconds, -OutDir.
# The real Valheim client, WINDOWED 1920 x 1080 (v2.2), single-player world, BepInEx 5.4.2360 + Runic + the RunicAutoTest driver.
#
# IT IS ONE HEAVY JOB (a game client): through heavy.ps1 (6G or more), one at a time, and only with the owner's go.
#
# What it never touches (the standard's rules 2 to 4):
#   - the Steam install: the client is MIRRORED to %USERPROFILE%\valheim-testbed\autotest-runic\client-game, and BepInEx
#     (winhttp.dll) goes only there;
#   - any Gale profile, any real save: the driver sends every character and world to <out>\saves (RUNIC_AUTOTEST_SAVEDIR ->
#     Utils.SetSaveDataPath) and refuses to run otherwise, so every run starts with a fresh character and world. (Until
#     2026-12-08 the test character and world were kept in the real saves folder; their leftovers made runs depend on
#     earlier runs: an encumbered character, stations stacked on one spot. libs-Tools VALHEIM-CLIENT-TEST-DRIVER-FACTS.md.)
#   - the game's settings in the registry (HKCU\Software\IronGate): exported before, put back after, then compared (R92);
#   - checked independently: every file under AppData\LocalLow\IronGate and Steam's userdata\*\892970 is hashed before and
#     after (R90).
#
# -Only: phase letters to run after A (boot) and W (world), e.g. BEGLM. E and L need B (it grants the runes); L also needs G
#        (the station's extensions: armor runes need station level 6).
# -ExtraPlugins: other mods to load with Runic (a compat run), plugin folders or single DLLs separated by ';', copied into the
#        private copy, never linked. Phase L6 runs only with QoLoLoL (CraftyBoxes on, its default); phase N1-N5 only with
#        Ninefall.Core.dll.
# -ExtraConfig: a folder whose contents go into BepInEx\config (the other mods' settings).
# -WaitForIdleSeconds: wait up to this long for no Valheim and no dotnet build to run for a minute, then start.
# -Keep: keep <out>\saves (the throwaway character and world) after the run.
# Exit: 0 PASS, 1 FAIL, 2 setup error (nothing run), 3 not safe to start, 4 NOT ASSESSED (did not finish, or checks skipped).
param(
    [string]$OutDir = "",
    [string]$Only = $env:RUNIC_AUTOTEST_ONLY,
    [int]$TimeoutSeconds = 1800,
    [int]$WaitForIdleSeconds = 0,
    [string]$ExtraPlugins = $env:RUNIC_AUTOTEST_EXTRA,
    [string]$ExtraConfig = $env:RUNIC_AUTOTEST_CONFIG,
    [switch]$Keep,
    [switch]$Dry
)
$ErrorActionPreference = "Stop"

$Here = $PSScriptRoot
$Mod = (Resolve-Path "$Here\..\..").Path
$LT = if ($env:LIBS_TOOLS) { $env:LIBS_TOOLS } else { Join-Path (Split-Path -Parent $Mod) "libs-Tools" }
$BepZip = "$LT\denikson-BepInExPack_Valheim-5.4.2360.zip"
$SteamClient = if ($env:RUNIC_VALHEIM_DIR) { $env:RUNIC_VALHEIM_DIR } else { "C:\Program Files (x86)\Steam\steamapps\common\Valheim" }
$Base = "$env:USERPROFILE\valheim-testbed\autotest-runic"
$ClientGame = "$Base\client-game"
$Pack = "$Base\pack"
$ModDll = "$Mod\bin\Runic.dll"
$DriverDll = "$Here\bin\RunicAutoTest.dll"
$Version = (Select-String "$Mod\Runic.csproj" -Pattern '<RunicVersion>([^<]+)</RunicVersion>').Matches[0].Groups[1].Value
$Ts = Get-Date -Format yyyyMMdd-HHmmss
$Run = if ($OutDir) { [System.IO.Path]::GetFullPath($OutDir) } else { "$Base\results-$Ts" }
$Results = "$Run\results-rig.txt"
$onlyText = if ($Only) { "A W $Only" } else { "all" }

function Log($text) { $line = "[rig $(Get-Date -Format HH:mm:ss)] $text"; Write-Output $line; Add-Content "$Run\rig.log" $line -Encoding utf8 }
function Check($id, $what, [bool]$ok, $why = "") {
    $line = if ($ok) { "PASS`trig`t$id $what`t" } else { "FAIL`trig`t$id $what`t$why" }
    Write-Output ($line -replace "`t", "  "); Add-Content $Results $line -Encoding utf8
}
function Short($path) { if (Test-Path $path) { "sha256 $((Get-FileHash $path).Hash.Substring(0,12).ToLower()), md5 $((Get-FileHash -Algorithm MD5 $path).Hash.Substring(0,8).ToLower())" } else { "missing" } }

# ---- preflight (nothing changes before these pass) ------------------------------------------------------------------------------------------------
$extras = @(); if ($ExtraPlugins) { $extras = @($ExtraPlugins -split ';' | Where-Object { $_ } | ForEach-Object { $_.Trim() }) }
$need = @($BepZip, "$SteamClient\valheim.exe", $ModDll, $DriverDll) + $extras
if ($ExtraConfig) { $need += $ExtraConfig }
foreach ($f in $need) { if (-not (Test-Path $f)) { Write-Output "missing $f"; exit 2 } }
foreach ($forbidden in @($SteamClient, "$env:USERPROFILE\AppData\LocalLow\IronGate")) {
    if ($Run.StartsWith($forbidden, [System.StringComparison]::OrdinalIgnoreCase)) { Write-Output "refusing an output folder inside $forbidden"; exit 2 }
}
$newer = @(Get-ChildItem "$Mod\Core", "$Mod\Features" -Recurse -Filter *.cs -File | Where-Object { $_.LastWriteTime -gt (Get-Item $ModDll).LastWriteTime })
$newer += @(Get-ChildItem "$Mod\Translations" -Recurse -Filter *.json -File -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -gt (Get-Item $ModDll).LastWriteTime })
if ($newer.Count -gt 0) { Write-Output "the mod source is newer than $ModDll ($($newer[0].Name)): rebuild first"; exit 2 }
$newerDrv = @(Get-ChildItem "$Here\src" -Filter *.cs -File | Where-Object { $_.LastWriteTime -gt (Get-Item $DriverDll).LastWriteTime })
if ((Get-Item $ModDll).LastWriteTime -gt (Get-Item $DriverDll).LastWriteTime) { $newerDrv += Get-Item $ModDll }
if ($newerDrv.Count -gt 0) { Write-Output "the driver is older than $($newerDrv[0].Name) (it compiles against Runic.dll): rebuild the driver first"; exit 2 }

function Get-HeavyJobs {
    $jobs = @(Get-Process -Name "valheim", "valheim_server" -ErrorAction SilentlyContinue | ForEach-Object { "$($_.ProcessName) (pid $($_.Id))" })
    $builds = @(Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandLine -match '\s(build|test|msbuild|publish)(\s|$)' } | ForEach-Object { "dotnet build/test (pid $($_.ProcessId))" })
    return @($jobs + $builds)
}
if ($WaitForIdleSeconds -gt 0 -and -not $Dry) {
    $queue = [System.Diagnostics.Stopwatch]::StartNew(); $quiet = 0; $last = ""
    while ($quiet -lt 60 -and $queue.Elapsed.TotalSeconds -lt $WaitForIdleSeconds) {
        $busy = Get-HeavyJobs
        if ($busy.Count -eq 0) { $quiet += 10 } else { $quiet = 0; $now = $busy -join ", "; if ($now -ne $last) { Write-Output "queued behind: $now"; $last = $now } }
        Start-Sleep -Seconds 10
    }
}
$steamUp = [bool](Get-Process steam -ErrorAction SilentlyContinue)
$foreign = @(Get-Process valheim, valheim_server -ErrorAction SilentlyContinue)
$freeMb = [int]((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1024)
Write-Output "Runic $Version ($ModDll, $(Short $ModDll)), driver $(Short $DriverDll), phases $onlyText, timeout ${TimeoutSeconds}s, $freeMb MB free"
foreach ($x in $extras) { Write-Output "  extra plugin: $x ($(if (Test-Path $x -PathType Leaf) { Short $x } else { 'folder' }))" }
Write-Output "  game: a private mirror in $ClientGame, window 1920 x 1080; saves: $Run\saves (fresh; the real saves are not touched)"
if ($Dry) {
    Write-Output "  Steam running: $steamUp; Valheim running: $(if ($foreign.Count) { $foreign.Id -join ', ' } else { 'no' }); the sources are older than the DLLs"
    Write-Output "(-Dry: nothing started)"
    exit 0
}
if (-not $steamUp) { Write-Output "REFUSING: Steam is not running (the game cannot start SteamAPI without it)"; exit 3 }
if ($foreign.Count -gt 0) { Write-Output "REFUSING: a Valheim client or server is already running (pid $($foreign.Id -join ', ')): the owner may be playing, or another job is running"; exit 3 }
if ($freeMb -lt 6000) { Write-Output "REFUSING: only $freeMb MB of RAM free (the client needs about 3 GB, plus room for the desktop)"; exit 3 }

New-Item -ItemType Directory -Force $Run, "$Run\saves" | Out-Null
New-Item -ItemType File -Force $Results | Out-Null
Log "run $Ts -> $Run"

# ---- private game copy, BepInEx, the mods ---------------------------------------------------------------------------------------------------------
Log "mirroring the client into $ClientGame (first time: a few GB; afterwards only what changed)"
robocopy $SteamClient $ClientGame /MIR /XD BepInEx /XF winhttp.dll doorstop_config.ini /R:2 /W:5 /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { Log "copying the client failed (robocopy $LASTEXITCODE)"; exit 2 }
if (-not (Test-Path "$Pack\BepInExPack_Valheim")) { Expand-Archive $BepZip $Pack -Force }
$bp = "$Pack\BepInExPack_Valheim"
Copy-Item "$bp\winhttp.dll", "$bp\doorstop_config.ini" $ClientGame -Force
if (Test-Path "$ClientGame\BepInEx") { Remove-Item "$ClientGame\BepInEx" -Recurse -Force }
New-Item -ItemType Directory -Force "$ClientGame\BepInEx\config", "$ClientGame\BepInEx\plugins\Wubarrk-Runic", "$ClientGame\BepInEx\plugins\RunicAutoTest" | Out-Null
Copy-Item "$bp\BepInEx\core" "$ClientGame\BepInEx\" -Recurse -Force
Copy-Item "$bp\BepInEx\config\BepInEx.cfg" "$ClientGame\BepInEx\config\" -Force
Copy-Item $ModDll "$ClientGame\BepInEx\plugins\Wubarrk-Runic\" -Force
Copy-Item $DriverDll "$ClientGame\BepInEx\plugins\RunicAutoTest\" -Force
foreach ($x in $extras) {
    if (Test-Path $x -PathType Leaf) {
        $dest = "$ClientGame\BepInEx\plugins\$([System.IO.Path]::GetFileNameWithoutExtension($x))"
        New-Item -ItemType Directory -Force $dest | Out-Null
        Copy-Item $x $dest -Force
    } else { Copy-Item $x "$ClientGame\BepInEx\plugins\" -Recurse -Force }
    Add-Content "$Run\extra.txt" "extra plugin: $x" -Encoding utf8
}
if ($ExtraConfig) { Copy-Item "$ExtraConfig\*" "$ClientGame\BepInEx\config\" -Recurse -Force; Add-Content "$Run\extra.txt" "extra config: $ExtraConfig" -Encoding utf8 }
Get-ChildItem "$ClientGame\BepInEx\plugins" -Recurse -Filter *.dll | Get-FileHash | ForEach-Object { "$($_.Hash)  $($_.Path)" } | Set-Content "$Run\dll.sha256"
"Runic.dll $((Get-FileHash -Algorithm MD5 $ModDll).Hash.Substring(0,8).ToLower())`r`nRunicAutoTest.dll $((Get-FileHash -Algorithm MD5 $DriverDll).Hash.Substring(0,8).ToLower())" | Set-Content "$Run\dlls.md5"

# ---- safety baseline: the real game data and the registry -----------------------------------------------------------------------------------------
$RealData = @("$env:USERPROFILE\AppData\LocalLow\IronGate") + @(Get-ChildItem "C:\Program Files (x86)\Steam\userdata" -Directory -ErrorAction SilentlyContinue | ForEach-Object { "$($_.FullName)\892970" } | Where-Object { Test-Path $_ })
function Hash-Real { $rows = foreach ($d in $RealData) { if (Test-Path $d) { Get-ChildItem $d -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object { "$((Get-FileHash $_.FullName -ErrorAction SilentlyContinue).Hash)  $($_.FullName)" } } }; @($rows | Sort-Object) }
$realBefore = Hash-Real
$realBefore | Set-Content "$Run\real-data-before.txt"
$RegKey = "HKCU\Software\IronGate"
$hadReg = $false
cmd /c "reg query `"$RegKey`" >nul 2>&1"
if ($LASTEXITCODE -eq 0) { cmd /c "reg export `"$RegKey`" `"$Run\registry-before.reg`" /y >nul 2>&1"; $hadReg = $true }
Log "safety baseline: $($realBefore.Count) real game-data file(s) hashed in $($RealData.Count) folder(s); registry $RegKey $(if ($hadReg) { 'exported' } else { 'absent' })"

# ---- the run --------------------------------------------------------------------------------------------------------------------------------------
$client = $null; $finished = $false
try {
    $env:SteamAppId = "892970"
    $env:RUNIC_AUTOTEST_OUT = $Run
    $env:RUNIC_AUTOTEST_TIMEOUT = "$TimeoutSeconds"
    $env:RUNIC_AUTOTEST_SAVEDIR = "$Run\saves"
    if ($Only) { $env:RUNIC_AUTOTEST_ONLY = $Only } else { Remove-Item Env:\RUNIC_AUTOTEST_ONLY -ErrorAction SilentlyContinue }
    $cliArgs = @("--doorstop-enabled", "true", "--doorstop-target-assembly", "`"$ClientGame\BepInEx\core\BepInEx.Preloader.dll`"",
        "-screen-fullscreen", "0", "-screen-width", "1920", "-screen-height", "1080", "-logFile", "`"$Run\Player.log`"")
    $client = Start-Process "$ClientGame\valheim.exe" -ArgumentList $cliArgs -WorkingDirectory $ClientGame -PassThru
    "$($client.Id)" | Set-Content "$Run\pid"
    Log "started the client (pid $($client.Id)); waiting for $Run\done.txt (up to $($TimeoutSeconds + 180) s)"
    "t_s,working_set_mb" | Set-Content "$Run\mem.csv"
    $t0 = Get-Date
    $doneAt = $null
    while (-not $client.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt ($TimeoutSeconds + 180)) {
        try { $client.Refresh(); Add-Content "$Run\mem.csv" "$([int]((Get-Date) - $t0).TotalSeconds),$([int]($client.WorkingSet64 / 1MB))" } catch { }
        if (-not $doneAt -and (Test-Path "$Run\done.txt")) { $doneAt = Get-Date; $finished = $true; Log "results written after $([int]((Get-Date) - $t0).TotalSeconds) s; letting the game log out and quit" }
        if ($doneAt -and ((Get-Date) - $doneAt).TotalSeconds -gt 120) { Log "the game did not quit 120 s after its results: stopping it"; break }
        Start-Sleep -Seconds 2
    }
    if (-not $finished -and (Test-Path "$Run\done.txt")) { $finished = $true }
    if (-not $client.HasExited) {
        if (-not $doneAt) { Log "no results after $($TimeoutSeconds + 180) s: stopping the game" }
        $client.CloseMainWindow() | Out-Null
        if (-not $client.WaitForExit(20000)) { $client.Kill(); $client.WaitForExit(10000) | Out-Null }
    }
    Log "the client exited"
}
finally {
    $ErrorActionPreference = "Continue"
    if ($client -and -not $client.HasExited) { $client.Kill() }
    foreach ($v in "SteamAppId", "RUNIC_AUTOTEST_OUT", "RUNIC_AUTOTEST_TIMEOUT", "RUNIC_AUTOTEST_ONLY", "RUNIC_AUTOTEST_SAVEDIR") { Remove-Item "Env:\$v" -ErrorAction SilentlyContinue }
    Copy-Item "$ClientGame\BepInEx\LogOutput.log" "$Run\LogOutput.log" -ErrorAction SilentlyContinue
    Copy-Item "$Run\saves\worlds_local\RunicAutoTest.runic.json" "$Run\RunicAutoTest.runic.json" -ErrorAction SilentlyContinue
    if ($extras.Count -gt 0 -or $ExtraConfig) {
        New-Item -ItemType Directory -Force "$Run\profile-BepInEx" | Out-Null
        Get-ChildItem "$ClientGame\BepInEx" | Where-Object { $_.Name -notin @("core", "plugins", "patchers", "cache", "LogOutput.log") } | ForEach-Object { Copy-Item $_.FullName "$Run\profile-BepInEx" -Recurse -Force }
    }
    if ($hadReg) {
        cmd /c "reg export `"$RegKey`" `"$Run\registry-after-run.reg`" /y >nul 2>&1"
        $changed = [bool](Compare-Object (Get-Content "$Run\registry-before.reg") (Get-Content "$Run\registry-after-run.reg" -ErrorAction SilentlyContinue))
        cmd /c "reg delete `"$RegKey`" /f >nul 2>&1"
        cmd /c "reg import `"$Run\registry-before.reg`" >nul 2>&1"
        cmd /c "reg export `"$RegKey`" `"$Run\registry-restored.reg`" /y >nul 2>&1"
        $same = -not (Compare-Object (Get-Content "$Run\registry-before.reg") (Get-Content "$Run\registry-restored.reg"))
        Check "R92-registry" "the game's registry settings ($RegKey) are exactly as before ($(if ($changed) { 'the run wrote to them; put back from the export' } else { 'untouched' }))" $same "the restored export differs; see $Run\registry-*.reg"
    } else {
        $exists = $false; cmd /c "reg query `"$RegKey`" >nul 2>&1"; if ($LASTEXITCODE -eq 0) { $exists = $true; cmd /c "reg export `"$RegKey`" `"$Run\registry-created.reg`" /y >nul 2>&1"; cmd /c "reg delete `"$RegKey`" /f >nul 2>&1" }
        Check "R92-registry" "the game's registry settings ($RegKey) did not exist before and do not now$(if ($exists) { ' (the run created them; removed)' })" $true
    }
    $realAfter = Hash-Real
    $realAfter | Set-Content "$Run\real-data-after.txt"
    $diff = @(Compare-Object $realBefore $realAfter | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
    Check "R90-real-data" "the real game data ($($realBefore.Count) file(s) under AppData\LocalLow\IronGate and Steam Cloud's 892970) is byte-identical before and after" ($diff.Count -eq 0) ("SAFETY VIOLATION: " + (($diff | Select-Object -First 5) -join " | "))
}

# ---- report ---------------------------------------------------------------------------------------------------------------------------------------
$errs = @(Select-String -Path "$Run\LogOutput.log" -Pattern "\[(Error|Fatal)|Exception|Feature Lost" -ErrorAction SilentlyContinue | Where-Object { $_.Line -notmatch "RESULT" } | ForEach-Object { $_.Line })
if (-not $Keep) { Remove-Item "$Run\saves" -Recurse -Force -ErrorAction SilentlyContinue }
$rows = @()
if (Test-Path "$Run\results.tsv") { $rows += @(Get-Content "$Run\results.tsv" -Encoding utf8 | Select-Object -Skip 1) }
$rows += @(Get-Content $Results -Encoding utf8)
$p = @($rows | Where-Object { $_ -match "^PASS`t" }).Count
$f = @($rows | Where-Object { $_ -match "^FAIL`t" }).Count
$s = @($rows | Where-Object { $_ -match "^SKIP`t" -and $_ -notmatch "not selected" }).Count
$why = ""
if (-not $finished) { $why = "no done.txt: the run never finished" }
elseif ((Get-Content "$Run\done.txt" -Raw) -match "overall timeout|safety refusal") { $why = (Get-Content "$Run\done.txt" -Raw).Trim() }
elseif ($p + $f -eq 0) { $why = "0 checks reported a result" }
elseif ($s -gt 0) { $why = "$s check(s) were skipped: " + (($rows | Where-Object { $_ -match "^SKIP`t" -and $_ -notmatch "not selected" } | ForEach-Object { ($_ -split "`t")[2] }) -join "; ") }
Write-Output ""
Write-Output "==== results ($Run\results.txt)"
if (Test-Path "$Run\results.txt") { Get-Content "$Run\results.txt" -Encoding utf8 }
Get-Content $Results -Encoding utf8 | ForEach-Object { $_ -replace "`t", "  " }
Write-Output ""
Write-Output "==== $($errs.Count) error line(s) in LogOutput.log"
$errs | Select-Object -First 30
$verdict = if ($f -gt 0) { "FAIL" } elseif ($why) { "NOT ASSESSED" } else { "PASS" }
Write-Output ""
Write-Output "==== VERDICT: $verdict  ($p pass, $f fail, $s skipped of $($p + $f + $s) checks; $($errs.Count) error lines; phases $onlyText; Runic $(Short $ModDll))"
if ($why) { Write-Output "     not assessed because: $why" }
Write-Output "all output: $Run"
Add-Content "$Run\results.txt" "VERDICT: $verdict" -Encoding utf8
exit $(if ($f -gt 0) { 1 } elseif ($why) { 4 } else { 0 })
