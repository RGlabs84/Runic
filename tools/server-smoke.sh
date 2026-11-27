#!/bin/bash
# Headless dedicated-server smoke test for Runic, on the studio rig (~/valheim-testbed, see
# libs-Tools/DEDICATED-SERVER-TESTBED/run-linux-1.0-server.sh). Boots the Steam 1.0 dedicated server in place with
# BepInEx 5.4.2360 from ~/valheim-testbed/profile-runic, waits for the world to come up, stops it with SIGTERM (never
# -9: that skips the world save), then prints the Runic lines, errors and exceptions from the logs.
#
# ALWAYS run through the machine's heavy-job gate:
#   ~/valheim-testbed/heavy.sh 6G runic-server tools/server-smoke.sh [seconds]
set -u
TB="$HOME/valheim-testbed"
export PROFILE="$TB/profile-runic" SAVES="$TB/saves-runic" DOORSTOP="$TB/doorstop_libs-5.4.2360"
export LOG="$TB/runic-server-console.log" NAME="RunicSmoke" PORT=2530 WORLD="RunicDedi" PASSWORD="runic123"
WAIT="${1:-240}"
BEPLOG="$PROFILE/BepInEx/LogOutput.log"

MOD="$(cd "$(dirname "$0")/.." && pwd)"
cp "$MOD/bin/Runic.dll" "$PROFILE/BepInEx/plugins/Wubarrk-Runic/Runic.dll"
: > "$LOG"; rm -f "$BEPLOG"

"$TB/run-runic-server.sh" &
PID=$!
echo "smoke: server pid $PID, waiting up to ${WAIT}s"

ready=0
for ((i = 0; i < WAIT; i += 5)); do
  sleep 5
  kill -0 "$PID" 2>/dev/null || { echo "smoke: server exited early"; break; }
  if grep -q -E "Game server connected|Done generating locations|Opened Steam server" "$LOG" 2>/dev/null; then
    ready=1; echo "smoke: server up after ~${i}s; letting zones settle 30 s"; sleep 30; break
  fi
done

if kill -0 "$PID" 2>/dev/null; then
  SRV=$(pgrep -f "valheim_server.x86_64.*-port $PORT" | head -1)
  [ -n "$SRV" ] && kill -TERM "$SRV"
  for ((i = 0; i < 60; i++)); do kill -0 "$PID" 2>/dev/null || break; sleep 1; done
  kill -0 "$PID" 2>/dev/null && { echo "smoke: still running after 60 s, SIGTERM again"; kill -TERM "$SRV" 2>/dev/null; sleep 10; }
fi

echo "==== ready=$ready"
echo "==== Runic lines (BepInEx log)"
grep -a -E "Runic|runic" "$BEPLOG" 2>/dev/null | head -60
echo "==== errors / exceptions (BepInEx log)"
grep -a -n -E "\[Error|Exception|Feature Lost|NullReference" "$BEPLOG" 2>/dev/null | head -40
echo "==== server console: key lines"
grep -a -E "Game server connected|World saved|Done generating|Opened Steam|exception|Exception" "$LOG" 2>/dev/null | head -20
ls -la "$SAVES/worlds_local/" 2>/dev/null | head

# ---- the verdict: PASS, FAIL or NOT ASSESSED, never a silent pass (studio rule, 2026-11-17). Exit 0 / 1 / 4.
NRUNIC=$(grep -a -c -E "Runic|runic" "$BEPLOG" 2>/dev/null); NERR=$(grep -a -c -E "\[Error|Exception|Feature Lost|NullReference" "$BEPLOG" 2>/dev/null)
WHY=""
[ -f "$BEPLOG" ] || WHY="no BepInEx log: BepInEx never started"
[ -z "$WHY" ] && [ "$ready" = 0 ] && WHY="the world never came up within ${WAIT}s"
[ -z "$WHY" ] && [ "${NRUNIC:-0}" -eq 0 ] && WHY="no Runic line in the log: the plugin never loaded"
grep -a -q "World saved" "$LOG" 2>/dev/null || SAVENOTE="     note: no 'World saved' line, so the shutdown save was not seen"
NEWER=$(find "$MOD/Core" "$MOD/Features" -name '*.cs' -newer "$MOD/bin/Runic.dll" 2>/dev/null | head -3 | tr '\n' ' ')
if [ "${NERR:-0}" -gt 0 ]; then V=FAIL; elif [ -n "$WHY" ]; then V="NOT ASSESSED"; else V=PASS; fi
echo "==== VERDICT: $V  (${NRUNIC:-0} Runic lines, ${NERR:-0} error lines in the BepInEx log; ready=$ready)"
[ -n "$WHY" ] && echo "     not assessed because: $WHY"
[ -n "${SAVENOTE:-}" ] && echo "$SAVENOTE"
[ -n "$NEWER" ] && echo "     WARNING: source is newer than bin/Runic.dll (e.g. $NEWER): this run did not test the current code"
case "$V" in PASS) exit 0 ;; FAIL) exit 1 ;; *) exit 4 ;; esac
