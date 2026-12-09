# run-autotest.ps1 [-OutDir <dir>] [-Only <phase letters>] [-TimeoutSeconds <s>] [-WaitForIdleSeconds <s>] [-Dry]
#
# The Windows twin of run-autotest.sh (2026-12-06): Runic's unattended in-game test on the Windows Steam client.
# The game is started with a BepInEx profile of its own (Runic.dll + RunicAutoTest.dll only). The game folder is not
# changed: it already holds the doorstop proxy (winhttp.dll) that Gale uses, and doorstop takes its target from the
# command line, the way Gale starts a profile.
#
# WHAT IS DIFFERENT FROM LINUX, read before running:
#   - There is no throwaway HOME on Windows. Instead the driver sends every character and world to <out>\saves
#     (RUNIC_AUTOTEST_SAVEDIR, Utils.SetSaveDataPath; BlightedHeart's bh-autotest pattern) and refuses to run otherwise:
#     each run starts with a fresh test character and world, and the owner's real saves are never read or written.
#     (Until 2026-12-08 the test character and world were kept in the real saves folder between runs; their leftovers
#     made runs depend on earlier runs: an encumbered character, stations stacked on one spot. See README.)
#   - The game's settings live in the registry (HKCU\Software\IronGate\Valheim). Starting windowed at 1280 x 720 writes
#     the window size there, so the key is exported before the run and imported back after it.
#   - One heavy job at a time on this machine (no heavy.sh here): run it only when no build, server or other client runs.
#
# -Only: phase letters to run after A (boot) and W (world), e.g. BEGLM. Phases E and L need B (it grants the runes), and
#        L also needs G (the station's extensions: armor runes need station level 6). Found the hard way, 2026-12-06.
# -WaitForIdleSeconds: queue behind other heavy jobs. Wait up to this long until no Valheim client or server and no
#        dotnet build/test has been running for a full minute, then start. Without it a running client is refused at once.
# -ExtraPlugins: other mods to load with Runic (a compat run, or one run that exercises two mods): plugin folders or
#        single DLLs, separated by ';'. Copied into the profile, never linked.
# -ExtraConfig: a folder whose contents are copied into BepInEx\config (the other mods' settings).
#        Whatever those mods write under the profile's BepInEx folder is copied to <out>\profile-BepInEx after the run.
# -Dry:  print the plan and check the prerequisites; start nothing.
# Exit: 0 PASS, 1 FAIL, 4 NOT ASSESSED, 2 a prerequisite is missing, 3 refused (a client is running, Steam is not).
param(
    [string]$OutDir = "",
    [string]$Only = $env:RUNIC_AUTOTEST_ONLY,
    [int]$TimeoutSeconds = 1800,
    [int]$WaitForIdleSeconds = 0,
    [string]$ExtraPlugins = $env:RUNIC_AUTOTEST_EXTRA,
    [string]$ExtraConfig = $env:RUNIC_AUTOTEST_CONFIG,
    [switch]$Dry
)
$ErrorActionPreference = "Stop"

$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Mod = (Resolve-Path (Join-Path $Here "..\..")).Path
$LibsTools = if ($env:LIBS_TOOLS) { $env:LIBS_TOOLS } else { Join-Path (Split-Path -Parent $Mod) "libs-Tools" }
$PackZip = Join-Path $LibsTools "denikson-BepInExPack_Valheim-5.4.2360.zip"
$Game = if ($env:RUNIC_VALHEIM_DIR) { $env:RUNIC_VALHEIM_DIR } else { "C:\Program Files (x86)\Steam\steamapps\common\Valheim" }
$GameExe = Join-Path $Game "valheim.exe"
$RunicDll = Join-Path $Mod "bin\Runic.dll"
$DriverDll = Join-Path $Here "bin\RunicAutoTest.dll"
$Base = Join-Path $env:USERPROFILE "valheim-testbed\autotest-runic"
$Stamp = Get-Date -Format "yyyyMMdd-HHmmss"
if (-not $OutDir) { $OutDir = Join-Path $Base "results-$Stamp" }
$Out = [System.IO.Path]::GetFullPath($OutDir)
$ProfileDir = Join-Path $Base "profile"
$Pack = Join-Path $Base "pack"
$Saves = Join-Path $env:USERPROFILE "AppData\LocalLow\IronGate\Valheim"
$PrefsKey = "HKCU\Software\IronGate\Valheim"

function Get-Md5Short([string]$path) {
    if (-not (Test-Path $path)) { return "missing" }
    return (Get-FileHash -Algorithm MD5 -Path $path).Hash.Substring(0, 8).ToLower()
}

if ($Out.StartsWith($Game, [System.StringComparison]::OrdinalIgnoreCase) -or $Out.StartsWith($Saves, [System.StringComparison]::OrdinalIgnoreCase)) {
    Write-Output "refusing an output folder in $Out"
    exit 2
}

$steam = @(Get-Process -Name "steam" -ErrorAction SilentlyContinue)
$clients = @(Get-Process -Name "valheim" -ErrorAction SilentlyContinue)
$onlyText = if ($Only) { $Only } else { "(all phases)" }

Write-Output "run-autotest.ps1: Runic $(Get-Md5Short $RunicDll) ($RunicDll), driver $(Get-Md5Short $DriverDll) ($DriverDll)"
Write-Output "  out $Out; profile $ProfileDir (fresh); phases $onlyText; time limit $TimeoutSeconds s"
Write-Output "  saves: the run's own folder $Out\saves (a fresh test character and world; the real saves are not touched)"

$missing = @()
foreach ($f in @($RunicDll, $DriverDll, $PackZip, $GameExe, (Join-Path $Game "winhttp.dll"))) {
    if (-not (Test-Path $f)) { $missing += $f }
}
$extras = @()
if ($ExtraPlugins) { $extras = @($ExtraPlugins -split ';' | Where-Object { $_ } | ForEach-Object { $_.Trim() }) }
foreach ($x in $extras) {
    if (Test-Path $x) { Write-Output "  extra plugin: $x ($(if (Test-Path $x -PathType Leaf) { Get-Md5Short $x } else { 'folder' }))" } else { $missing += $x }
}
if ($ExtraConfig) { if (Test-Path $ExtraConfig -PathType Container) { Write-Output "  extra config: $ExtraConfig" } else { $missing += $ExtraConfig } }

if ($Dry) {
    foreach ($f in @($RunicDll, $DriverDll, $PackZip, $GameExe, (Join-Path $Game "winhttp.dll"))) {
        if (Test-Path $f) { Write-Output "  ok       $f" } else { Write-Output "  MISSING  $f" }
    }
    if ($steam.Count -gt 0) { Write-Output "  steam is running (pid $($steam[0].Id))" } else { Write-Output "  the Steam client is NOT running: it would refuse" }
    if ($clients.Count -gt 0) { Write-Output "  a Valheim client is running (pid $($clients[0].Id)): it would refuse" } else { Write-Output "  no Valheim client is running" }
    $newer = @(Get-ChildItem -Path (Join-Path $Mod "Core"), (Join-Path $Mod "Features") -Recurse -Filter *.cs |
        Where-Object { (Test-Path $RunicDll) -and $_.LastWriteTimeUtc -gt (Get-Item $RunicDll).LastWriteTimeUtc })
    if ($newer.Count -gt 0) { Write-Output "  WARNING: $($newer.Count) source file(s) newer than Runic.dll (e.g. $($newer[0].Name)): rebuild first" }
    else { Write-Output "  Runic.dll is newer than every source file" }
    Write-Output "(-Dry: nothing started)"
    exit 0
}

# ---- the queue: one heavy job at a time on this machine
function Get-HeavyJobs {
    $jobs = @(Get-Process -Name "valheim", "valheim_server" -ErrorAction SilentlyContinue | ForEach-Object { "$($_.ProcessName) (pid $($_.Id))" })
    $builds = @(Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandLine -match '\s(build|test|msbuild|publish)(\s|$)' } | ForEach-Object { "dotnet build/test (pid $($_.ProcessId))" })
    return @($jobs + $builds)
}
if ($WaitForIdleSeconds -gt 0) {
    $queue = [System.Diagnostics.Stopwatch]::StartNew()
    $quiet = 0
    $last = ""
    while ($quiet -lt 60 -and $queue.Elapsed.TotalSeconds -lt $WaitForIdleSeconds) {
        $busy = Get-HeavyJobs
        if ($busy.Count -eq 0) { $quiet += 10 } else {
            $quiet = 0
            $now = $busy -join ", "
            if ($now -ne $last) { Write-Output "queued behind: $now (waited $([int]$queue.Elapsed.TotalSeconds) s)"; $last = $now }
        }
        Start-Sleep -Seconds 10
    }
    if ($quiet -ge 60) { Write-Output "the machine has been free for a minute after $([int]$queue.Elapsed.TotalSeconds) s: starting" }
    else { Write-Output "still busy after $WaitForIdleSeconds s: giving up the queue" }
    $clients = @(Get-Process -Name "valheim" -ErrorAction SilentlyContinue)
    $steam = @(Get-Process -Name "steam" -ErrorAction SilentlyContinue)
}

if ($clients.Count -gt 0) { Write-Output "a Valheim client is already running (pid $($clients[0].Id)): not starting another"; exit 3 }
if ($steam.Count -eq 0) { Write-Output "the Steam client is not running: start Steam first (the game logs in through it)"; exit 3 }
if ($missing.Count -gt 0) { Write-Output ("missing: " + ($missing -join "; ")); exit 2 }

New-Item -ItemType Directory -Force -Path $Out | Out-Null
New-Item -ItemType Directory -Force -Path $Base | Out-Null

# ---- the BepInEx pack (unpacked once) and a fresh profile
$packCore = Join-Path $Pack "BepInExPack_Valheim\BepInEx\core"
if (-not (Test-Path (Join-Path $packCore "BepInEx.Preloader.dll"))) {
    if (Test-Path $Pack) { Remove-Item -Recurse -Force -Path $Pack -Confirm:$false }
    New-Item -ItemType Directory -Force -Path $Pack | Out-Null
    Expand-Archive -Path $PackZip -DestinationPath $Pack -Force
}
if (Test-Path $ProfileDir) { Remove-Item -Recurse -Force -Path $ProfileDir -Confirm:$false }
foreach ($d in @("BepInEx\plugins\Wubarrk-Runic", "BepInEx\plugins\RunicAutoTest", "BepInEx\patchers", "BepInEx\config")) {
    New-Item -ItemType Directory -Force -Path (Join-Path $ProfileDir $d) | Out-Null
}
Copy-Item -Recurse -Path $packCore -Destination (Join-Path $ProfileDir "BepInEx")
Copy-Item -Path (Join-Path $Pack "BepInExPack_Valheim\BepInEx\config\BepInEx.cfg") -Destination (Join-Path $ProfileDir "BepInEx\config")
Copy-Item -Path $RunicDll -Destination (Join-Path $ProfileDir "BepInEx\plugins\Wubarrk-Runic")
Copy-Item -Path $DriverDll -Destination (Join-Path $ProfileDir "BepInEx\plugins\RunicAutoTest")
foreach ($x in $extras) {
    if (Test-Path $x -PathType Leaf) {
        $dest = Join-Path $ProfileDir ("BepInEx\plugins\" + [System.IO.Path]::GetFileNameWithoutExtension($x))
        New-Item -ItemType Directory -Force -Path $dest | Out-Null
        Copy-Item -Path $x -Destination $dest
    } else { Copy-Item -Recurse -Path $x -Destination (Join-Path $ProfileDir "BepInEx\plugins") }
    "extra plugin: $x" | Out-File -Append -Encoding utf8 -FilePath (Join-Path $Out "extra.txt")
}
if ($ExtraConfig) {
    Copy-Item -Recurse -Force -Path (Join-Path $ExtraConfig "*") -Destination (Join-Path $ProfileDir "BepInEx\config")
    "extra config: $ExtraConfig" | Out-File -Append -Encoding utf8 -FilePath (Join-Path $Out "extra.txt")
}
$Preloader = Join-Path $ProfileDir "BepInEx\core\BepInEx.Preloader.dll"
"Runic.dll $(Get-Md5Short (Join-Path $ProfileDir 'BepInEx\plugins\Wubarrk-Runic\Runic.dll'))`r`nRunicAutoTest.dll $(Get-Md5Short (Join-Path $ProfileDir 'BepInEx\plugins\RunicAutoTest\RunicAutoTest.dll'))" |
    Out-File -Encoding utf8 -FilePath (Join-Path $Out "dlls.md5")
Get-Content (Join-Path $Out "dlls.md5")

# ---- the game's registry settings: kept, and put back after the run
$prefsFile = Join-Path $Out "prefs-before.reg"
$prefsSaved = $false
& reg.exe export $PrefsKey $prefsFile /y | Out-Null
if ($LASTEXITCODE -eq 0 -and (Test-Path $prefsFile)) { $prefsSaved = $true; Write-Output "settings saved to $prefsFile" }
else { Write-Output "no settings key to save ($PrefsKey): nothing will be put back" }

# ---- the game
$doneFile = Join-Path $Out "done.txt"
if (Test-Path $doneFile) { Remove-Item -Force -Path $doneFile -Confirm:$false }   # a stale flag would end the wait at once
$env:RUNIC_AUTOTEST_OUT = $Out
$env:RUNIC_AUTOTEST_TIMEOUT = "$TimeoutSeconds"
$env:RUNIC_AUTOTEST_SAVEDIR = Join-Path $Out "saves"
if ($Only) { $env:RUNIC_AUTOTEST_ONLY = $Only } else { Remove-Item Env:\RUNIC_AUTOTEST_ONLY -ErrorAction SilentlyContinue }
$env:SteamAppId = "892970"
# Doorstop 4 names first, the doorstop 3 names after them: whichever proxy the game folder holds reads its own.
$gameArgs = @(
    "-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720",
    "--doorstop-enabled", "true", "--doorstop-target-assembly", "`"$Preloader`"",
    "--doorstop-enable", "true", "--doorstop-target", "`"$Preloader`""
)
$proc = Start-Process -FilePath $GameExe -ArgumentList $gameArgs -WorkingDirectory $Game -PassThru
"$($proc.Id)" | Out-File -Encoding ascii -FilePath (Join-Path $Out "pid")
Write-Output "game started (pid $($proc.Id)); waiting for $doneFile (up to $($TimeoutSeconds + 180) s)"

$watch = [System.Diagnostics.Stopwatch]::StartNew()
$doneAt = -1
"t_s,working_set_mb" | Out-File -Encoding ascii -FilePath (Join-Path $Out "mem.csv")
while (-not $proc.HasExited -and $watch.Elapsed.TotalSeconds -lt ($TimeoutSeconds + 180)) {
    try { $proc.Refresh(); "$([int]$watch.Elapsed.TotalSeconds),$([int]($proc.WorkingSet64 / 1MB))" | Out-File -Append -Encoding ascii -FilePath (Join-Path $Out "mem.csv") } catch { }
    if ((Test-Path $doneFile) -and $doneAt -lt 0) {
        $doneAt = $watch.Elapsed.TotalSeconds
        Write-Output "results written after $([int]$doneAt) s; letting the game log out and quit"
    }
    # After done.txt the plugin logs out, quits, and kills itself 30 s after Quit: give it 120 s in all.
    if ($doneAt -ge 0 -and ($watch.Elapsed.TotalSeconds - $doneAt) -gt 120) { Write-Output "the game did not quit 120 s after its results: stopping it"; break }
    Start-Sleep -Seconds 2
}
if (-not $proc.HasExited) {
    if ($doneAt -lt 0) { Write-Output "no results after $($TimeoutSeconds + 180) s: stopping the game" }
    try { Stop-Process -Id $proc.Id -Force -Confirm:$false } catch { }
    Start-Sleep -Seconds 5
}
# The process we started is gone with no results, yet a client runs: the game relaunched itself through Steam, without
# our arguments. That one is not ours to stop; say so.
$strays = @(Get-Process -Name "valheim" -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $proc.Id })
if ($strays.Count -gt 0 -and -not (Test-Path $doneFile)) {
    Write-Output "NOTE: a Valheim client is running that this script did not start (pid $($strays[0].Id)): the game may have relaunched itself through Steam. It was left alone."
}

# ---- put the settings back, collect, report
if ($prefsSaved) {
    # Through cmd with its own redirect: reg prints its success line on stderr, and PowerShell 5.1 turns a native
    # program's stderr into an error record whenever the caller redirects this script's output.
    & cmd.exe /c "reg.exe import `"$prefsFile`" >nul 2>&1"
    $prefsNote = if ($LASTEXITCODE -eq 0) { "settings put back from prefs-before.reg" } else { "SETTINGS NOT PUT BACK: reg import failed; the saved copy is $prefsFile" }
    Write-Output $prefsNote
    $prefsNote | Out-File -Encoding utf8 -FilePath (Join-Path $Out "prefs-check.txt")
}
foreach ($pair in @(
        @((Join-Path $ProfileDir "BepInEx\LogOutput.log"), "LogOutput.log"),
        @((Join-Path $Saves "Player.log"), "Player.log"),
        @((Join-Path $Out "saves\worlds_local\RunicAutoTest.runic.json"), "RunicAutoTest.runic.json"))) {
    if (Test-Path $pair[0]) { Copy-Item -Force -Path $pair[0] -Destination (Join-Path $Out $pair[1]) }
}

# What the loaded mods wrote under the profile (their own logs and the final config files), for whoever owns those mods.
if ($extras.Count -gt 0 -or $ExtraConfig) {
    $keep = Join-Path $Out "profile-BepInEx"
    New-Item -ItemType Directory -Force -Path $keep | Out-Null
    Get-ChildItem -Path (Join-Path $ProfileDir "BepInEx") | Where-Object { $_.Name -notin @("core", "plugins", "patchers", "cache", "LogOutput.log") } |
        ForEach-Object { Copy-Item -Recurse -Force -Path $_.FullName -Destination $keep }
}

$resultsFile = Join-Path $Out "results.txt"
$logFile = Join-Path $Out "LogOutput.log"
Write-Output ""
if (Test-Path $doneFile) { Write-Output "==== $(Get-Content $doneFile -Raw)" } else { Write-Output "==== NO done.txt: the run did not finish (see $Out\driver.log)" }
Write-Output "==== results ($resultsFile)"
if (Test-Path $resultsFile) { Get-Content $resultsFile } else { Write-Output "(none)" }
Write-Output ""
Write-Output "==== error lines in LogOutput.log"
$errLines = @()
if (Test-Path $logFile) { $errLines = @(Select-String -Path $logFile -Pattern "\[(Error|Fatal)|Exception|Feature Lost" | Where-Object { $_.Line -notmatch "RESULT" }) }
$errLines | Select-Object -First 60 | ForEach-Object { "$($_.LineNumber): $($_.Line)" }
Write-Output ""
$shots = if (Test-Path (Join-Path $Out "img")) { @(Get-ChildItem (Join-Path $Out "img")).Count } else { 0 }
Write-Output "screenshots: $shots in $Out\img"
Write-Output "this run's test character and world: $Out\saves (thrown away with the run; the real saves were not touched)"
Remove-Item Env:\RUNIC_AUTOTEST_SAVEDIR -ErrorAction SilentlyContinue

# ---- the verdict: PASS, FAIL or NOT ASSESSED, never a silent pass. Ranked FAIL > NOT ASSESSED > PASS.
$nPass = 0; $nFail = 0
if (Test-Path $resultsFile) {
    $nPass = @(Select-String -Path $resultsFile -Pattern "^PASS").Count
    $nFail = @(Select-String -Path $resultsFile -Pattern "^FAIL").Count
}
$why = ""
if (-not (Test-Path $doneFile)) { $why = "no done.txt: the run never finished" }
elseif ((Get-Content $doneFile -Raw) -match "overall timeout") { $why = "the run hit its overall timeout" }
elseif (($nPass + $nFail) -eq 0) { $why = "0 tests reported a result" }
$newer = @(Get-ChildItem -Path (Join-Path $Mod "Core"), (Join-Path $Mod "Features") -Recurse -Filter *.cs |
    Where-Object { $_.LastWriteTimeUtc -gt (Get-Item $RunicDll).LastWriteTimeUtc })
if ($nFail -gt 0) { $verdict = "FAIL" } elseif ($why) { $verdict = "NOT ASSESSED" } else { $verdict = "PASS" }
Write-Output ""
Write-Output "==== VERDICT: $verdict  ($nPass pass, $nFail fail of $($nPass + $nFail) tests; $($errLines.Count) error lines in LogOutput.log; phases $onlyText)"
if ($why) { Write-Output "     not assessed because: $why" }
if ($newer.Count -gt 0) { Write-Output "     WARNING: source is newer than the tested Runic.dll (e.g. $($newer[0].Name)): this run did not test the current code" }
if (Test-Path $resultsFile) { "VERDICT: $verdict" | Out-File -Append -Encoding utf8 -FilePath $resultsFile }
switch ($verdict) { "PASS" { exit 0 } "FAIL" { exit 1 } default { exit 4 } }
