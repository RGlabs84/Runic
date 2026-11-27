#!/bin/bash
# film.sh [shots] [outdir] : films Runic's hype-video takes INSIDE the real Valheim client, unattended (README.md here).
# Forked from tools/runic-autotest/run-autotest.sh: the Steam client with BepInEx 5.4.2360 injected by doorstop from a profile of
# its own, a fresh throwaway HOME (the owner's saves and prefs are never touched), ONE client at a time, never a client it did
# not start. The plugin is RunicFilm (bin/RunicFilm.dll) over the FROZEN Runic build (frozen/Runic.dll, md5-checked).
#
# ALWAYS through the machine's RAM gate, alone on the machine (cap over 4G = the heavy lane):
#     ~/valheim-testbed/heavy.sh 12G runic-film tools/runic-film/film.sh            # every shot
#     ~/valheim-testbed/heavy.sh 12G runic-film tools/runic-film/film.sh S08,S12    # a refilm of two shots
#
# Environment: RUNIC_FILM_W / RUNIC_FILM_H (default 2560 x 1440, the capture and encode size; 1920 x 1080 if RAM or the
# display says so), RUNIC_FILM_SETS ("SpellSword:4,Paladin:4,Mage:4": the class armor tiers), RUNIC_FILM_SEED (world seed),
# RUNIC_FILM_TIMEOUT (s, default 7200), RUNIC_FILM_DISPLAY, RUNIC_DRY=1 (print the plan, start nothing).
# Output: ~/valheim-testbed/film-runic/take-<stamp>/ (clips/<id>.mp4 + <id>.events.json, shots.tsv, driver.log, review/),
# ~/valheim-testbed/film-runic/latest points at it. Afterwards it makes every clip's 10-frame grid + luma (review.py clips).
set -u
HERE="$(cd "$(dirname "$(readlink -f "$0")")" && pwd)"
MOD="$(cd "$HERE/../.." && pwd)"
TB="$HOME/valheim-testbed"
BASE="$TB/film-runic"
LT="${LIBS_TOOLS:-$HOME/WubarrkCODING/libs-Tools}"          # the LOCAL mirror, never ~/ArchShare
PACKZIP="$LT/denikson-BepInExPack_Valheim-5.4.2360.zip"
FAKEHOME_SH="$LT/DEDICATED-SERVER-TESTBED/fake-home.sh"
GAME="$HOME/.local/share/Steam/steamapps/common/Valheim"
RUNIC_DLL="$HERE/frozen/Runic.dll"
DRIVER_DLL="$HERE/bin/RunicFilm.dll"
SHOTLIST="$HERE/shots.json"
SHOTS="${1:-all}"
LIMIT="${RUNIC_FILM_TIMEOUT:-7200}"
FW="${RUNIC_FILM_W:-2560}"; FH="${RUNIC_FILM_H:-1440}"
STAMP="$(date +%Y%m%d-%H%M%S)"
OUT="$(realpath -m "${2:-$BASE/take-$STAMP}")"
PROFILE="$BASE/profile"
FAKEHOME="$BASE/home"
PACK="$BASE/pack"

live_clients() { for p in $(pgrep -x valheim.x86_64); do [ "$(awk '{print $3}' "/proc/$p/stat" 2>/dev/null)" != Z ] && echo "$p"; done; }

case "$OUT" in "$GAME"|"$GAME"/*|"$HOME/.config/unity3d"*|*com.kesomannen.gale*|"$HOME/ArchShare"*) echo "refusing an output folder in $OUT"; exit 2 ;; esac

DISP="${RUNIC_FILM_DISPLAY:-${DISPLAY:-}}"
XAUTH="${XAUTHORITY:-}"
SPID="$(pgrep -x steam | head -1)"
if [ -n "$SPID" ] && { [ -z "$DISP" ] || [ -z "$XAUTH" ]; }; then
  [ -z "$DISP" ] && DISP="$(tr '\0' '\n' < "/proc/$SPID/environ" 2>/dev/null | sed -n 's/^DISPLAY=//p' | head -1)"
  [ -z "$XAUTH" ] && XAUTH="$(tr '\0' '\n' < "/proc/$SPID/environ" 2>/dev/null | sed -n 's/^XAUTHORITY=//p' | head -1)"
fi

echo "film.sh: Runic $(md5sum "$RUNIC_DLL" 2>/dev/null | cut -c1-12) (frozen), driver $(md5sum "$DRIVER_DLL" 2>/dev/null | cut -c1-8), shots $SHOTS"
echo "  out $OUT; ${FW}x${FH}; display ${DISP:-none}; time limit $LIMIT s; sets ${RUNIC_FILM_SETS:-from shots.json}"
if [ "${RUNIC_DRY:-}" = 1 ]; then
  for f in "$RUNIC_DLL" "$DRIVER_DLL" "$SHOTLIST" "$PACKZIP" "$FAKEHOME_SH" "$GAME/valheim.x86_64"; do [ -e "$f" ] && echo "  ok      $f" || echo "  MISSING $f"; done
  command -v ffmpeg >/dev/null && echo "  ffmpeg ok" || echo "  MISSING ffmpeg"
  [ -n "$SPID" ] && echo "  steam is running (pid $SPID)" || echo "  the Steam client is NOT running: it would refuse"
  [ -n "$(live_clients)" ] && echo "  a Valheim client is running: it would refuse" || echo "  no Valheim client is running"
  [ "$(md5sum "$RUNIC_DLL" | cut -d' ' -f1)" = "$(md5sum "$MOD/bin/Runic.dll" | cut -d' ' -f1)" ] \
    && echo "  the frozen DLL is the current bin/Runic.dll" || echo "  NOTE: the frozen DLL differs from bin/Runic.dll (re-freeze when told to: README)"
  echo "(RUNIC_DRY: nothing started)"; exit 0
fi

[ -n "$(live_clients)" ] && { echo "a Valheim client is already running (pid $(live_clients | tr '\n' ' ')): not starting another (never kill one we did not start)"; exit 3; }
[ -n "$SPID" ] || { echo "the Steam client is not running: start Steam first"; exit 3; }
[ -n "$DISP" ] || { echo "no X display (set RUNIC_FILM_DISPLAY)"; exit 3; }
command -v ffmpeg >/dev/null || { echo "no ffmpeg"; exit 2; }
for f in "$RUNIC_DLL" "$DRIVER_DLL" "$SHOTLIST" "$PACKZIP" "$FAKEHOME_SH" "$GAME/valheim.x86_64"; do [ -e "$f" ] || { echo "missing $f"; exit 2; }; done
mkdir -p "$OUT/clips" "$BASE"
ln -sfn "$OUT" "$BASE/latest"
cp "$SHOTLIST" "$OUT/shots.json"

if [ ! -f "$PACK/BepInExPack_Valheim/BepInEx/core/BepInEx.Preloader.dll" ]; then
  rm -rf "$PACK"; mkdir -p "$PACK"
  (cd "$PACK" && unzip -q -o "$PACKZIP") || { echo "cannot unpack $PACKZIP"; exit 2; }
fi
DOORSTOP="$PACK/BepInExPack_Valheim/doorstop_libs"
rm -rf "${PROFILE:?}" "${FAKEHOME:?}"
mkdir -p "$PROFILE/BepInEx/plugins/Wubarrk-Runic" "$PROFILE/BepInEx/plugins/RunicFilm" "$PROFILE/BepInEx/patchers" "$PROFILE/BepInEx/config"
cp -r "$PACK/BepInExPack_Valheim/BepInEx/core" "$PROFILE/BepInEx/"
cp "$PACK/BepInExPack_Valheim/BepInEx/config/BepInEx.cfg" "$PROFILE/BepInEx/config/"
cp "$RUNIC_DLL" "$PROFILE/BepInEx/plugins/Wubarrk-Runic/"
cp "$DRIVER_DLL" "$PROFILE/BepInEx/plugins/RunicFilm/"
md5sum "$PROFILE/BepInEx/plugins/Wubarrk-Runic/Runic.dll" "$PROFILE/BepInEx/plugins/RunicFilm/RunicFilm.dll" | tee "$OUT/dlls.md5"
# shellcheck source=/dev/null
source "$FAKEHOME_SH"
fake_home "$FAKEHOME"
SAVEDATA="$FAKEHOME/.config/unity3d/IronGate/Valheim"

rm -f "$OUT/done.txt"
export RUNIC_FILM_OUT="$OUT" RUNIC_FILM_TIMEOUT="$LIMIT" RUNIC_FILM_SHOTS="$SHOTS" RUNIC_FILM_SHOTLIST="$OUT/shots.json"
(
  cd "$GAME" || exit 1
  unset WAYLAND_DISPLAY
  export DISPLAY="$DISP"
  [ -n "$XAUTH" ] && export XAUTHORITY="$XAUTH"
  export DOORSTOP_ENABLED=1 DOORSTOP_TARGET_ASSEMBLY="$PROFILE/BepInEx/core/BepInEx.Preloader.dll"
  export LD_LIBRARY_PATH="$DOORSTOP:${LD_LIBRARY_PATH:-}" LD_PRELOAD="libdoorstop_x64.so${LD_PRELOAD:+:$LD_PRELOAD}" SteamAppId=892970
  fake_home_env
  # borderless (-popupwindow) at the capture size: the back buffer IS the take's frame size
  exec ./valheim.x86_64 -screen-fullscreen 0 -popupwindow -screen-width "$FW" -screen-height "$FH" > "$OUT/game.out" 2>&1 < /dev/null
) &
PID=$!
echo "$PID" > "$OUT/pid"
echo "game started (pid $PID); waiting for $OUT/done.txt (up to $((LIMIT + 240)) s)"

END=$((SECONDS + LIMIT + 240))
DONE_AT=""
echo "t_s,rss_kb" > "$OUT/mem.csv"
while kill -0 "$PID" 2>/dev/null && [ $SECONDS -lt $END ]; do
  GP="$(live_clients | head -1)"
  [ -n "$GP" ] && echo "$SECONDS,$(awk '/^VmRSS:/{print $2}' "/proc/$GP/status" 2>/dev/null)" >> "$OUT/mem.csv"
  if [ -f "$OUT/done.txt" ] && [ -z "$DONE_AT" ]; then DONE_AT=$SECONDS; echo "takes finished after ${SECONDS} s; letting the game log out and quit"; fi
  if [ -n "$DONE_AT" ] && [ $((SECONDS - DONE_AT)) -gt 120 ]; then echo "the game did not quit 120 s after its takes: stopping it"; break; fi
  sleep 2
done
if kill -0 "$PID" 2>/dev/null; then
  [ -z "$DONE_AT" ] && echo "no done.txt after $((LIMIT + 240)) s: stopping the game"
  kill -TERM "$PID" 2>/dev/null; sleep 10; kill -9 "$PID" 2>/dev/null
fi
wait "$PID" 2>/dev/null
pkill -P "$PID" ffmpeg 2>/dev/null   # an encoder the game left behind (normally it closes each take itself)
cp -p "$PROFILE/BepInEx/LogOutput.log" "$OUT/" 2>/dev/null
cp -p "$SAVEDATA/Player.log" "$OUT/" 2>/dev/null
fake_home_verdict | tee "$OUT/prefs-check.txt"

echo
echo "==== $(cat "$OUT/done.txt" 2>/dev/null || echo "NO done.txt: the run did not finish (see $OUT/driver.log, game.out)")"
echo "==== shots ($OUT/shots.tsv)"
column -t -s $'\t' "$OUT/shots.tsv" 2>/dev/null | cut -c1-220 || echo "(none)"
echo
echo "==== Runic error lines in LogOutput.log"
grep -a -n -E "\[(Error|Fatal)|Exception|Feature Lost" "$OUT/LogOutput.log" 2>/dev/null | grep -i runic | head -30 || true
echo
echo "==== review: 10-frame grids and luma"
python3 "$HERE/review.py" clips "$OUT" || echo "review failed"
NOK=$(grep -c $'\tOK\t' "$OUT/shots.tsv" 2>/dev/null); NALL=$(($(wc -l < "$OUT/shots.tsv" 2>/dev/null || echo 1) - 1))
echo "==== ${NOK:-0} of ${NALL} takes OK; output $OUT (latest: $BASE/latest). Look at every review/<id>.jpg before the edit."
[ "${NOK:-0}" -gt 0 ] && [ "${NOK:-0}" -eq "$NALL" ] && exit 0 || exit 1
