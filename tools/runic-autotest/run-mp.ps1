# run-mp.ps1 [-Ninefall <Ninefall.Core.dll>] [-Keep] [-Dry] : Runic's TWO-PARTY test on WINDOWS (Autotester Standard v2.2 section 5).
# Copied from Njord's tools\njord-autotest\run-mp.ps1 (the standard's two-player rig), 2026-12-08.
#
# A throwaway dedicated server (port 2730, not public, its own save folder) running Runic + Ninefall.Core + the driver in its
# server role, and the real Valheim client (windowed 1920 x 1080) joining it once with Runic + Ninefall.Core + the driver:
#   M1 Ninefall linked on both sides; M2 the same tiers and boss tiers on both sides (D4d.5); M3-M5 the server's synced
#   "Ninefall Link" off reaches the client, a client cannot turn it on against the locked server, on again reaches it (D4d.6).
# The client is deliberately NOT an admin on this server (an empty adminlist.txt): an admin may change synced settings, and
# M4 tests the lock a normal player meets.
#
# Safety (the standard's section 2, for both game copies): the client is MIRRORED to autotest-runic\client-game (shared with
# run-autotest.ps1, which never runs at the same time: both refuse while any Valheim runs), the server to
# autotest-runic-mp\server-game; BepInEx only there. The client's saves go to <run>\client-saves (RUNIC_AUTOTEST_SAVEDIR), the
# server's to <run>\saves (-savedir). The registry (HKCU\Software\IronGate) is exported before and put back after (R92); every
# file under AppData\LocalLow\IronGate and Steam's userdata\*\892970 is hashed before and after (R90).
# A hidden Windows server cannot be sent Ctrl+C: the runner drops stop-request.txt; the driver saves and quits (src\Multiplayer.cs).
#
# ALWAYS through the gate (a server AND a client: one heavy job), and only on the owner's go (it opens a game window):
#     powershell -NoProfile -ExecutionPolicy Bypass -File $env:USERPROFILE\valheim-testbed\heavy.ps1 12G runic-mp powershell -NoProfile -ExecutionPolicy Bypass -File tools\runic-autotest\run-mp.ps1 -Ninefall <path>\Ninefall.Core.dll
# Exit 0 PASS, 1 FAIL, 2 setup error, 3 not safe to start, 4 NOT ASSESSED.
param([string]$Ninefall = $env:RUNIC_MP_NINEFALL, [switch]$Keep, [switch]$Dry)
$ErrorActionPreference = "Stop"

$Here = $PSScriptRoot
$Mod = (Resolve-Path "$Here\..\..").Path
$LT = if ($env:LIBS_TOOLS) { $env:LIBS_TOOLS } else { Join-Path (Split-Path -Parent $Mod) "libs-Tools" }
$BepZip = "$LT\denikson-BepInExPack_Valheim-5.4.2360.zip"
$SteamRoot = "C:\Program Files (x86)\Steam"
$SteamClient = "$SteamRoot\steamapps\common\Valheim"
$SteamServer = "$SteamRoot\steamapps\common\Valheim dedicated server"
$TB = "$env:USERPROFILE\valheim-testbed"
$Base = "$TB\autotest-runic-mp"
$ClientGame = "$TB\autotest-runic\client-game"
$ServerGame = "$Base\server-game"
$Pack = "$Base\pack"
$ModDll = "$Mod\bin\Runic.dll"
$DriverDll = "$Here\bin\RunicAutoTest.dll"
$Port = 2730; $Password = "runicmp2730"   # throwaway local test server only, not public
$Version = (Select-String "$Mod\Runic.csproj" -Pattern '<RunicVersion>([^<]+)</RunicVersion>').Matches[0].Groups[1].Value
$Ts = Get-Date -Format yyyyMMdd-HHmmss
$W = "$Base\runs\$Ts"

function Log($text) { $line = "[mp $(Get-Date -Format HH:mm:ss)] $text"; Write-Output $line; Add-Content "$W\rig.log" $line -Encoding utf8 }
function Short($path) { "sha256 $((Get-FileHash $path).Hash.Substring(0,12).ToLower()), md5 $((Get-FileHash -Algorithm MD5 $path).Hash.Substring(0,8).ToLower())" }

# ---- preflight (nothing changes before these pass) ------------------------------------------------------------------------------------------------
foreach ($f in @($ModDll, $DriverDll, $BepZip, "$SteamServer\valheim_server.exe", "$SteamClient\valheim.exe")) { if (-not (Test-Path $f)) { Write-Output "missing $f"; exit 2 } }
if (-not $Ninefall -or -not (Test-Path $Ninefall)) { Write-Output "missing Ninefall.Core.dll (-Ninefall <path>): the two-party checks are about the Ninefall link"; exit 2 }
$newer = @(Get-ChildItem "$Mod\Core", "$Mod\Features" -Recurse -Filter *.cs -File | Where-Object { $_.LastWriteTime -gt (Get-Item $ModDll).LastWriteTime })
if ($newer.Count -gt 0) { Write-Output "the mod source is newer than $ModDll ($($newer[0].Name)): rebuild first"; exit 2 }
$newerDrv = @(Get-ChildItem "$Here\src" -Filter *.cs -File | Where-Object { $_.LastWriteTime -gt (Get-Item $DriverDll).LastWriteTime })
if ((Get-Item $ModDll).LastWriteTime -gt (Get-Item $DriverDll).LastWriteTime) { $newerDrv += Get-Item $ModDll }
if ($newerDrv.Count -gt 0) { Write-Output "the driver is older than $($newerDrv[0].Name): rebuild the driver first"; exit 2 }
if (-not (Get-Process steam -ErrorAction SilentlyContinue)) { Write-Output "REFUSING: Steam is not running"; exit 3 }
$foreign = @(Get-Process valheim, valheim_server -ErrorAction SilentlyContinue)
if ($foreign.Count -gt 0) { Write-Output "REFUSING: a Valheim client or server is already running (pid $($foreign.Id -join ', ')): the owner may be playing, or another job is running"; exit 3 }
$used = @(Get-NetUDPEndpoint -ErrorAction SilentlyContinue | ForEach-Object LocalPort)
if ($used -contains $Port -or $used -contains ($Port + 1)) { Write-Output "REFUSING: UDP $Port or $($Port + 1) is in use"; exit 3 }
$freeMb = [int]((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1024)
if ($freeMb -lt 9000) { Write-Output "REFUSING: only $freeMb MB of RAM free (a server and a client need about 6 GB, plus the desktop)"; exit 3 }
Write-Output "Runic $Version ($(Short $ModDll)), driver $(Short $DriverDll), Ninefall.Core $(Short $Ninefall), port $Port, $freeMb MB free"
if ($Dry) { exit 0 }

New-Item -ItemType Directory -Force $W, "$W\saves", "$W\client-saves", "$W\server-out", "$W\client-1" | Out-Null
Log "run $Ts"

# ---- private game copies, BepInEx, the mods -------------------------------------------------------------------------------------------------------
if (-not (Test-Path "$Pack\BepInExPack_Valheim")) { Expand-Archive $BepZip $Pack -Force }
$bp = "$Pack\BepInExPack_Valheim"
function Install-Profile($game) {
    Copy-Item "$bp\winhttp.dll", "$bp\doorstop_config.ini" $game -Force
    if (Test-Path "$game\BepInEx") { Remove-Item "$game\BepInEx" -Recurse -Force }
    New-Item -ItemType Directory -Force "$game\BepInEx\config", "$game\BepInEx\plugins\Wubarrk-Runic", "$game\BepInEx\plugins\RunicAutoTest", "$game\BepInEx\plugins\Ninefall.Core" | Out-Null
    Copy-Item "$bp\BepInEx\core" "$game\BepInEx\" -Recurse -Force
    Copy-Item "$bp\BepInEx\config\BepInEx.cfg" "$game\BepInEx\config\" -Force
    Copy-Item $ModDll "$game\BepInEx\plugins\Wubarrk-Runic\" -Force
    Copy-Item $DriverDll "$game\BepInEx\plugins\RunicAutoTest\" -Force
    Copy-Item $Ninefall "$game\BepInEx\plugins\Ninefall.Core\" -Force
}
foreach ($pair in @(@($SteamClient, $ClientGame), @($SteamServer, $ServerGame))) {
    Log "mirroring $($pair[0]) into $($pair[1]) (first time: a few GB; afterwards only what changed)"
    robocopy $pair[0] $pair[1] /MIR /XD BepInEx /XF winhttp.dll doorstop_config.ini /R:2 /W:5 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { Log "copying failed (robocopy $LASTEXITCODE)"; exit 2 }
    Install-Profile $pair[1]
}
Get-ChildItem "$ClientGame\BepInEx\plugins", "$ServerGame\BepInEx\plugins" -Recurse -Filter *.dll | Get-FileHash | ForEach-Object { "$($_.Hash)  $($_.Path)" } | Set-Content "$W\dll.sha256"
# No admins on this throwaway server: the client must meet the lock a normal player meets (M4).
Set-Content "$W\saves\adminlist.txt" "" -Encoding ascii

# ---- safety baseline: the real game data and the registry -----------------------------------------------------------------------------------------
$RealData = @("$env:USERPROFILE\AppData\LocalLow\IronGate") + @(Get-ChildItem "$SteamRoot\userdata" -Directory -ErrorAction SilentlyContinue | ForEach-Object { "$($_.FullName)\892970" } | Where-Object { Test-Path $_ })
function Hash-Real { $rows = foreach ($d in $RealData) { if (Test-Path $d) { Get-ChildItem $d -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object { "$((Get-FileHash $_.FullName -ErrorAction SilentlyContinue).Hash)  $($_.FullName)" } } }; @($rows | Sort-Object) }
$realBefore = Hash-Real
$realBefore | Set-Content "$W\real-data-before.txt"
$RegKey = "HKCU\Software\IronGate"
$hadReg = $false
cmd /c "reg query `"$RegKey`" >nul 2>&1"
if ($LASTEXITCODE -eq 0) { cmd /c "reg export `"$RegKey`" `"$W\registry-before.reg`" /y >nul 2>&1"; $hadReg = $true }
Log "safety baseline: $($realBefore.Count) real game-data file(s) hashed; registry $RegKey $(if ($hadReg) { 'exported' } else { 'absent' })"

# ---- server and client ----------------------------------------------------------------------------------------------------------------------------
$Console = "$W\server-console.log"
$script:server = $null
$script:client = $null
$MpVars = "SteamAppId", "RUNIC_AUTOTEST_OUT", "RUNIC_AUTOTEST_TIMEOUT", "RUNIC_AUTOTEST_SAVEDIR", "RUNIC_MP_ROLE", "RUNIC_MP_TARGET", "RUNIC_MP_PASSWORD"
function Clear-MpEnv { foreach ($v in $MpVars) { Remove-Item "Env:\$v" -ErrorAction SilentlyContinue } }

function Start-Server {
    Clear-MpEnv
    $env:SteamAppId = "892970"; $env:RUNIC_AUTOTEST_OUT = "$W\server-out"; $env:RUNIC_MP_ROLE = "server"; $env:RUNIC_AUTOTEST_TIMEOUT = "3000"
    $logFile = "$W\server-console-$(Get-Date -Format HHmmss).log"
    $script:server = Start-Process "$ServerGame\valheim_server.exe" -WorkingDirectory $ServerGame -PassThru -WindowStyle Hidden -ArgumentList @(
        "--doorstop-enabled", "true", "--doorstop-target-assembly", "`"$ServerGame\BepInEx\core\BepInEx.Preloader.dll`"",
        "-nographics", "-batchmode", "-name", "RunicMP", "-port", "$Port", "-world", "RunicMP", "-password", $Password,
        "-public", "0", "-savedir", "`"$W\saves`"", "-saveinterval", "1800", "-logFile", "`"$logFile`"")
    Clear-MpEnv
    $t0 = Get-Date
    while (-not $script:server.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt 400) {
        Start-Sleep -Seconds 2
        if (Select-String -Path $logFile -Pattern "Opened Steam server" -Quiet -ErrorAction SilentlyContinue) {
            Get-Content $logFile | Add-Content $Console
            Start-Sleep -Seconds 5
            Log "server up, pid $($script:server.Id), after $([int]((Get-Date) - $t0).TotalSeconds) s"
            return $true
        }
    }
    Log "server did not open for joins; see $logFile"
    return $false
}

function Stop-Server {
    if (-not $script:server -or $script:server.HasExited) { return }
    Remove-Item "$W\server-out\stop-saved.txt" -ErrorAction SilentlyContinue
    Set-Content "$W\server-out\stop-request.txt" "stop" -Encoding ascii
    Log "asked the server to save and quit (stop-request.txt)"
    $t0 = Get-Date
    while (-not $script:server.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt 90) { Start-Sleep -Seconds 1 }
    $saved = if (Test-Path "$W\server-out\stop-saved.txt") { (Get-Content "$W\server-out\stop-saved.txt" -Raw).Trim() } else { "no stop-saved.txt" }
    if (-not $script:server.HasExited) { Log "server did not quit in 90 s ($saved): killing it"; Stop-Process -Id $script:server.Id -Force; Start-Sleep -Seconds 5 }
    else { Log "server quit: $saved" }
    Copy-Item "$ServerGame\BepInEx\LogOutput.log" "$W\server-out\LogOutput.log" -ErrorAction SilentlyContinue
}

function Run-Client {
    $O = "$W\client-1"
    Clear-MpEnv
    $env:SteamAppId = "892970"; $env:RUNIC_AUTOTEST_OUT = $O; $env:RUNIC_AUTOTEST_TIMEOUT = "900"; $env:RUNIC_AUTOTEST_SAVEDIR = "$W\client-saves"
    $env:RUNIC_MP_TARGET = "127.0.0.1:$Port"; $env:RUNIC_MP_PASSWORD = $Password
    $script:client = Start-Process "$ClientGame\valheim.exe" -WorkingDirectory $ClientGame -PassThru -ArgumentList @(
        "--doorstop-enabled", "true", "--doorstop-target-assembly", "`"$ClientGame\BepInEx\core\BepInEx.Preloader.dll`"",
        "-screen-fullscreen", "0", "-screen-width", "1920", "-screen-height", "1080", "-logFile", "`"$O\Player.log`"")
    Clear-MpEnv
    Log "client (pid $($script:client.Id); a Valheim window opens)"
    $t0 = Get-Date; $doneAt = $null
    while (-not $script:client.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt 1100) {
        if (-not $doneAt -and (Test-Path "$O\done.txt")) { $doneAt = Get-Date }
        if ($doneAt -and ((Get-Date) - $doneAt).TotalSeconds -gt 120) { break }
        Start-Sleep -Seconds 2
    }
    if (-not $script:client.HasExited) {
        Log "client still up: stopping it"
        $script:client.CloseMainWindow() | Out-Null
        if (-not $script:client.WaitForExit(20000)) { $script:client.Kill(); $script:client.WaitForExit(10000) | Out-Null }
    }
    $script:client = $null
    for ($i = 0; $i -lt 6 -and @(Get-Process valheim -ErrorAction SilentlyContinue).Count -gt 0; $i++) { Start-Sleep -Seconds 5 }
    Copy-Item "$ClientGame\BepInEx\LogOutput.log" "$O\" -ErrorAction SilentlyContinue
    $first = if (Test-Path "$O\results.txt") { (Get-Content "$O\results.txt" -TotalCount 1) } else { "no results" }
    Log "    $first"
}

$ranToEnd = $false
try {
    if (-not (Start-Server)) { throw "server did not start" }
    Run-Client
    Stop-Server
    $ranToEnd = $true
}
catch { Log "stopped early: $($_.Exception.Message)" }
finally {
    $ErrorActionPreference = "Continue"
    if ($script:client -and -not $script:client.HasExited) { $script:client.Kill() }
    if ($script:server -and -not $script:server.HasExited) { Stop-Server }
    Clear-MpEnv
    if ($hadReg) {
        cmd /c "reg export `"$RegKey`" `"$W\registry-after-run.reg`" /y >nul 2>&1"
        cmd /c "reg delete `"$RegKey`" /f >nul 2>&1"
        cmd /c "reg import `"$W\registry-before.reg`" >nul 2>&1"
        cmd /c "reg export `"$RegKey`" `"$W\registry-restored.reg`" /y >nul 2>&1"
        $regOk = -not (Compare-Object (Get-Content "$W\registry-before.reg") (Get-Content "$W\registry-restored.reg"))
    } else {
        cmd /c "reg query `"$RegKey`" >nul 2>&1"; if ($LASTEXITCODE -eq 0) { cmd /c "reg delete `"$RegKey`" /f >nul 2>&1" }
        $regOk = $true
    }
    $realAfter = Hash-Real
    $realAfter | Set-Content "$W\real-data-after.txt"
    $realDiff = @(Compare-Object $realBefore $realAfter | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
}

# ---- the verdict: FAIL > NOT ASSESSED > PASS, with the denominator ---------------------------------------------------------------------------------
$Res = "$W\results.txt"
$rows = foreach ($s in "server-out", "client-1") {
    if (Test-Path "$W\$s\results.txt") { Get-Content "$W\$s\results.txt" -Encoding utf8 | Where-Object { $_ -match '^(PASS|FAIL|INFO|WARN|SKIP)' } | ForEach-Object { "[$s] $_" } }
}
$rows += "[rig] $(if ($regOk) { 'PASS' } else { 'FAIL' })  R92 the game's registry settings ($RegKey) are exactly as before"
$rows += "[rig] $(if ($realDiff.Count -eq 0) { 'PASS' } else { 'FAIL' })  R90 the real game data ($($realBefore.Count) file(s)) is byte-identical before and after$(if ($realDiff.Count) { ': SAFETY VIOLATION ' + (($realDiff | Select-Object -First 3) -join ' | ') })"
$rows | Set-Content $Res -Encoding utf8
$nPass = @($rows | Where-Object { $_ -match '\] PASS' }).Count
$nFail = @($rows | Where-Object { $_ -match '\] FAIL' }).Count
$nSkip = @($rows | Where-Object { $_ -match '\] SKIP' -and $_ -notmatch 'not selected' }).Count
$why = ""
function Has($file, $text) { (Test-Path $file) -and (Select-String -Path $file -SimpleMatch $text -Quiet) }
if (-not $ranToEnd) { $why = "the run stopped early (see rig.log)" }
elseif (-not (Has "$W\server-out\results.txt" "server up")) { $why = "the server role never reported" }
elseif (-not (Has "$W\client-1\results.txt" "two-party run complete")) { $why = "the client never reached its last check" }
elseif ($nSkip -gt 0) { $why = "$nSkip check(s) were skipped" }
$nErr = 0
foreach ($f in @(Get-ChildItem "$W\client-1\LogOutput.log", "$W\server-out\LogOutput.log" -ErrorAction SilentlyContinue)) {
    $hits = @(Select-String -Path $f.FullName -Pattern '\[(Error|Fatal)|Exception' | Where-Object { $_.Line -notmatch 'RESULT' -and $_.Line -match '(?i)runic' })
    $nErr += $hits.Count
    $hits | Select-Object -First 5 | ForEach-Object { "    $($f.Directory.Name)\$($f.Name): $($_.Line)" }
}
Get-Content $Res -Encoding utf8
$v = if ($nFail -gt 0 -or $nErr -gt 0) { "FAIL" } elseif ($why) { "NOT ASSESSED" } else { "PASS" }
Write-Output ""
Write-Output "==== VERDICT: $v  ($nPass pass, $nFail fail, $nSkip skipped of $($nPass + $nFail + $nSkip) checks; $nErr Runic error lines across the client and server logs; Runic $(Short $ModDll))"
if ($why) { Write-Output "     not assessed because: $why" }
Write-Output "all output: $W"
Add-Content $Res "VERDICT: $v" -Encoding utf8
if (-not $Keep) { Remove-Item "$W\client-saves" -Recurse -Force -ErrorAction SilentlyContinue }
exit $(switch ($v) { "PASS" { 0 } "FAIL" { 1 } default { 4 } })
