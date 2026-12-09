# server-smoke.ps1 [-WaitSeconds <s>] [-ExtraPlugins <dll or folder;...>]
#
# The Windows twin of server-smoke.sh (2026-12-06): boot a headless dedicated server with Runic alone, wait for the world
# to come up, stop it, and judge the BepInEx log. Run it through the heavy-job gate:
#   powershell -NoProfile -ExecutionPolicy Bypass -File C:\Users\rglmo\valheim-testbed\heavy.ps1 6G runic-server tools\server-smoke.ps1
#
# The server is the testbed's isolated copy (valheim-testbed\autotest-letitgrow\server-game, which holds the doorstop
# proxy winhttp.dll), never the Steam install; BepInEx's root is this run's own profile through doorstop's command line
# (the pattern of autotest-wonderland-spawns\run.ps1). The world and saves live in the run's own folder (-savedir).
# Different from Linux: Windows has no SIGTERM for a windowless process, so the server is killed and the throwaway
# world's shutdown save is not seen.
# -ExtraPlugins: other mods to load beside Runic (a compat smoke, e.g. Ninefall.Core.dll), separated by ';'. Copied, never linked.
#   Any Runic warning about the Ninefall link fails the run (DESIGN.md 4d).
# Exit: 0 PASS, 1 FAIL, 4 NOT ASSESSED, 2 a prerequisite is missing.
param([int]$WaitSeconds = 240, [string]$ExtraPlugins = $env:RUNIC_SMOKE_EXTRA)
$ErrorActionPreference = "Stop"

$Mod = (Resolve-Path (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) "..")).Path
$Testbed = Join-Path $env:USERPROFILE "valheim-testbed"
$Game = if ($env:RUNIC_SERVER_DIR) { $env:RUNIC_SERVER_DIR } else { Join-Path $Testbed "autotest-letitgrow\server-game" }
$LibsTools = if ($env:LIBS_TOOLS) { $env:LIBS_TOOLS } else { Join-Path (Split-Path -Parent $Mod) "libs-Tools" }
$PackZip = Join-Path $LibsTools "denikson-BepInExPack_Valheim-5.4.2360.zip"
$Pack = Join-Path $Testbed "autotest-runic\pack"
$RunicDll = Join-Path $Mod "bin\Runic.dll"
$Out = Join-Path $Testbed ("smoke-runic\results-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
$Prof = Join-Path $Out "profile"

foreach ($f in @($RunicDll, $PackZip, (Join-Path $Game "valheim_server.exe"), (Join-Path $Game "winhttp.dll"))) {
    if (-not (Test-Path $f)) { Write-Output "smoke: missing $f"; exit 2 }
}
$packCore = Join-Path $Pack "BepInExPack_Valheim\BepInEx\core"
if (-not (Test-Path (Join-Path $packCore "BepInEx.Preloader.dll"))) {
    New-Item -ItemType Directory -Force -Path $Pack | Out-Null
    Expand-Archive -Path $PackZip -DestinationPath $Pack -Force
}
foreach ($d in @("BepInEx\plugins\Wubarrk-Runic", "BepInEx\config", "BepInEx\patchers", "saves")) {
    New-Item -ItemType Directory -Force -Path (Join-Path $(if ($d -eq "saves") { $Out } else { $Prof }) $d) | Out-Null
}
Copy-Item -Recurse -Path $packCore -Destination (Join-Path $Prof "BepInEx")
Copy-Item -Path (Join-Path $Pack "BepInExPack_Valheim\BepInEx\config\BepInEx.cfg") -Destination (Join-Path $Prof "BepInEx\config")
Copy-Item -Path $RunicDll -Destination (Join-Path $Prof "BepInEx\plugins\Wubarrk-Runic")
$extras = @(); if ($ExtraPlugins) { $extras = @($ExtraPlugins -split ';' | Where-Object { $_ } | ForEach-Object { $_.Trim() }) }
foreach ($x in $extras) {
    if (-not (Test-Path $x)) { Write-Output "smoke: missing extra plugin $x"; exit 2 }
    Copy-Item -Recurse -Force -Path $x -Destination (Join-Path $Prof "BepInEx\plugins")
    Write-Output "smoke: extra plugin $x"
}
# 9L (0.3.0): a test override (a language Runic does not ship, one key) and a broken file beside it. The override must
# load and count as an 11th language; the broken file must be skipped with a warning, never an error.
$trDir = Join-Path $Prof "BepInEx\config\Runic\Translations\Swedish"
New-Item -ItemType Directory -Force -Path $trDir | Out-Null
[System.IO.File]::WriteAllText((Join-Path $trDir "smoke-override.json"), "{`n  ""runic_spellbook"": ""Runisk trollbok""`n}`n", (New-Object System.Text.UTF8Encoding($false)))
[System.IO.File]::WriteAllText((Join-Path $trDir "smoke-broken.json"), "{ ""runic_spellbook"": ", (New-Object System.Text.UTF8Encoding($false)))

$used = @(Get-NetUDPEndpoint -ErrorAction SilentlyContinue | ForEach-Object LocalPort)
$Port = @(2530, 2532, 2534, 2536) | Where-Object { $used -notcontains $_ -and $used -notcontains ($_ + 1) } | Select-Object -First 1
if (-not $Port) { Write-Output "smoke: ports 2530-2537 are all in use"; exit 2 }

$md5 = (Get-FileHash -Algorithm MD5 -Path $RunicDll).Hash.Substring(0, 8).ToLower()
$srv = (Get-FileHash -Algorithm MD5 -Path (Join-Path $Game "valheim_server_Data\Managed\assembly_valheim.dll")).Hash.Substring(0, 8).ToLower()
Write-Output "smoke: Runic $md5; server copy $Game (assembly_valheim $srv); port $Port; out $Out"

$console = Join-Path $Out "console.log"
$bepLog = Join-Path $Prof "BepInEx\LogOutput.log"
$env:SteamAppId = "892970"
$p = Start-Process -FilePath (Join-Path $Game "valheim_server.exe") -WorkingDirectory $Game -PassThru -WindowStyle Hidden -ArgumentList @(
    "--doorstop-enabled", "true", "--doorstop-target-assembly", "`"$(Join-Path $Prof 'BepInEx\core\BepInEx.Preloader.dll')`"",
    "-nographics", "-batchmode", "-name", "RunicSmoke", "-port", "$Port", "-world", "RunicDedi", "-password", "runic123",
    "-public", "0", "-savedir", "`"$(Join-Path $Out 'saves')`"", "-saveinterval", "1800", "-logFile", "`"$console`"")
Write-Output "smoke: server pid $($p.Id), waiting up to $WaitSeconds s"

$ready = $false
$watch = [System.Diagnostics.Stopwatch]::StartNew()
while (-not $p.HasExited -and $watch.Elapsed.TotalSeconds -lt $WaitSeconds) {
    Start-Sleep -Seconds 5
    if ((Test-Path $console) -and (Select-String -Path $console -Pattern "Game server connected|Done generating locations|Opened Steam server" -Quiet)) {
        $ready = $true
        Write-Output "smoke: server up after $([int]$watch.Elapsed.TotalSeconds) s; letting it run 30 s"
        Start-Sleep -Seconds 30
        break
    }
}
if ($p.HasExited) { Write-Output "smoke: the server exited by itself (exit code $($p.ExitCode))" }
else { Stop-Process -Id $p.Id -Force -Confirm:$false; Start-Sleep -Seconds 3; Write-Output "smoke: server stopped (killed: throwaway world, no shutdown save)" }
if (Test-Path $bepLog) { Copy-Item -Force -Path $bepLog -Destination (Join-Path $Out "LogOutput.log") }

# The Windows headless server prints 14 [Error] lines of its own on every boot, with or without mods: no GPU, so the
# engine cannot upload textures or find its video shaders. Measured 2026-12-06 in logs with NO Runic line in them:
# autotest-wonderland-spawns/results-20261206-064713-* and autotest-letitgrow/results-20261204-100247-v052 (14 each).
# They are counted and shown apart, never as Runic's errors; anything else still fails the run.
$engineNoise = "AsyncResourceUpload failed|custom render path shader needs to have at least|Could not find material Hidden/Video|Could not find video decode shader pass"
$runicLines = @(); $errLines = @(); $engineLines = @()
if (Test-Path $bepLog) {
    $runicLines = @(Select-String -Path $bepLog -Pattern "Runic|runic")
    $all = @(Select-String -Path $bepLog -Pattern "\[Error|\[Fatal|Exception|Feature Lost|NullReference")
    $engineLines = @($all | Where-Object { $_.Line -match $engineNoise -and $_.Line -notmatch "Runic|runic" })
    $errLines = @($all | Where-Object { -not ($_.Line -match $engineNoise -and $_.Line -notmatch "Runic|runic") })
    # A refused or broken Ninefall link is a warning, not an error: count it as one (DESIGN.md 4d).
    $errLines += @(Select-String -Path $bepLog -Pattern "Runic: (.*Ninefall.*(not found|not the supported|missing)|could not link to Ninefall)")
}
Write-Output "==== ready=$ready"
Write-Output "==== Runic lines (BepInEx log), first 40 of $($runicLines.Count)"
$runicLines | Select-Object -First 40 | ForEach-Object { $_.Line }
Write-Output "==== engine lines of the headless Windows server itself (not counted): $($engineLines.Count), 14 expected"
Write-Output "==== errors / exceptions (BepInEx log)"
$errLines | Select-Object -First 40 | ForEach-Object { "$($_.LineNumber): $($_.Line)" }
Write-Output "==== server console: key lines"
if (Test-Path $console) { Select-String -Path $console -Pattern "Game server connected|Done generating|Opened Steam|Exception|Crash" | Select-Object -First 20 | ForEach-Object { $_.Line } }

# ---- the verdict: PASS, FAIL or NOT ASSESSED, never a silent pass
$why = ""
if (-not (Test-Path $bepLog)) { $why = "no BepInEx log: BepInEx never started" }
elseif (-not $ready) { $why = "the world never came up within $WaitSeconds s" }
elseif ($runicLines.Count -eq 0) { $why = "no Runic line in the log: the plugin never loaded" }
# 9L lines (0.3.0): the language count, the override, the broken file, and the template for translators.
$locLine = if (Test-Path $bepLog) { @(Select-String -Path $bepLog -Pattern ":\s+Runic\] Localization: \d+ languages") | Select-Object -First 1 } else { $null }
$template = Join-Path $Prof "BepInEx\config\Runic\Translations\TEMPLATE-English.json"
$l10n = @(
    @{ ok = ($locLine -ne $null -and $locLine.Line -match "Localization: 11 languages"); what = "log says 11 languages (English, 9 built in, the test override): $(if ($locLine) { $locLine.Line.Trim() } else { 'no Localization line' })" },
    @{ ok = (Test-Path $bepLog) -and [bool](Select-String -Path $bepLog -Pattern "translation override loaded: Swedish/smoke-override.json" -Quiet); what = "the test override loaded" },
    @{ ok = (Test-Path $bepLog) -and [bool](Select-String -Path $bepLog -Pattern "\[Warning.*translation override .*smoke-broken.json skipped" -Quiet); what = "the broken file skipped with a warning" },
    @{ ok = (Test-Path $template); what = "TEMPLATE-English.json written ($template)" }
)
$l10nFail = @($l10n | Where-Object { -not $_.ok })
Write-Output "==== 9L: $($l10n.Count - $l10nFail.Count) of $($l10n.Count) pass"
$l10n | ForEach-Object { Write-Output "     $(if ($_.ok) { 'PASS' } else { 'FAIL' })  $($_.what)" }
if (Test-Path $template) { Copy-Item -Force -Path $template -Destination (Join-Path $Out "TEMPLATE-English.json") }
$newer = @(Get-ChildItem -Path (Join-Path $Mod "Core"), (Join-Path $Mod "Features") -Recurse -Filter *.cs |
    Where-Object { $_.LastWriteTimeUtc -gt (Get-Item $RunicDll).LastWriteTimeUtc })
if ($errLines.Count -gt 0 -or ($ready -and $l10nFail.Count -gt 0)) { $verdict = "FAIL" } elseif ($why) { $verdict = "NOT ASSESSED" } else { $verdict = "PASS" }
Write-Output "==== VERDICT: $verdict  ($($runicLines.Count) Runic lines, $($errLines.Count) error lines in the BepInEx log, $($engineLines.Count) engine lines set aside; ready=$ready)"
if ($why) { Write-Output "     not assessed because: $why" }
if ($newer.Count -gt 0) { Write-Output "     WARNING: source is newer than bin\Runic.dll (e.g. $($newer[0].Name)): this run did not test the current code" }
switch ($verdict) { "PASS" { exit 0 } "FAIL" { exit 1 } default { exit 4 } }
