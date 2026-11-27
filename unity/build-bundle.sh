#!/usr/bin/env bash
# build-bundle.sh - regenerates Assets/Bundles/runic_assets (embedded in Runic.dll as Runic.Bundles.runic_assets).
#   1. Blender builds the rune stone procedurally -> unity/Assets/Runic/RuneStone.fbx
#   2. Unity 6000.0.61f1 (Valheim 1.0.21's editor) builds + verifies the bundle in batch mode -> unity/Build/runic_assets
#   3. the bundle is copied to Assets/Bundles/ where the csproj embeds it on the next dotnet build
#   The Runic station + 7 extensions (unity/Assets/Runic/Station/*.fbx) are built into the same bundle. Their FBX files come
#   from unity/blender/make_station.py (approved, locked geometry) and are NOT regenerated here.
#   The 60 chosen class-armour pieces (unity/blender/out/armor/<Class>_T<t>_<part>.fbx, approved geometry) are copied in
#   and built into the same bundle too (geometry only: the materials are built at runtime by Features/Items/ArmorModels.cs).
# Run it through the RAM gate: ~/valheim-testbed/heavy.sh 10G runic-unity unity/build-bundle.sh
# Usage: unity/build-bundle.sh            (SKIP_BLENDER=1 to reuse the existing FBX)
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(dirname "$HERE")"
VERSION="6000.0.61f1"
UNITY="${UNITY_CLI:-$(command -v unity || echo "$HOME/.local/bin/unity")}"
BLENDER="${BLENDER:-$(command -v blender || echo /usr/bin/blender)}"

if [ "${SKIP_BLENDER:-0}" != "1" ]; then
  "$BLENDER" --background --factory-startup --python "$HERE/blender/make_runestone.py" -- "$HERE/Assets/Runic/RuneStone.fbx" 2>&1 | grep -E '^\[runestone\]|Error|Traceback' || true
  [ -s "$HERE/Assets/Runic/RuneStone.fbx" ] || { echo "Blender produced no FBX"; exit 1; }
fi

# The approved class armour (ASSET-001/002): the CHOSEN pieces only (<Class>_T<t>_<part>; the _A/_B/_v1/_v2 alternates
# stay out), copied from unity/blender/out/armor (textured UVs, geometry = unity/blender/approved/armor_v1) into
# Assets/Runic/Armor, plus unity/ArmorPieces.tsv (name, slots, slot_tris from armor_attach.json) for BuildRunicBundle.
mkdir -p "$HERE/Assets/Runic/Armor"
python3 -I - "$HERE" <<'PY' || { echo "armour piece list failed"; exit 1; }
import json, os, re, shutil, sys
here = sys.argv[1]
man = json.load(open(os.path.join(here, "blender", "armor_attach.json")))
pat = re.compile(r"^(Mage|SpellSword|Paladin)_T[1-4]_(helmet|belt|gorget|(mantle|pauldron|tasset|bracer)_[lr])$")
rows = []
for name in sorted(man):
    e = man[name]
    if not pat.match(name):
        continue
    src = os.path.join(here, e["fbx"])
    dst = os.path.join(here, "Assets", "Runic", "Armor", name + ".fbx")
    if not os.path.exists(dst) or open(src, "rb").read() != open(dst, "rb").read():
        shutil.copy2(src, dst)
    rows.append("\t".join([name, ",".join(e["slots"]), ",".join(str(e["slot_tris"][s]) for s in e["slots"]),
                           e["worn_with"], e["parent"].split(" ")[0]]))
open(os.path.join(here, "ArmorPieces.tsv"), "w").write("\n".join(rows) + "\n")
print(f"[armor] {len(rows)} chosen pieces -> Assets/Runic/Armor, ArmorPieces.tsv")
if len(rows) != 60:
    sys.exit(f"expected 60 chosen armour pieces, found {len(rows)}")
PY

mkdir -p "$HERE/Logs"
LOG="$HERE/Logs/build-bundle.log"
if ! "$UNITY" run "$HERE" --editor-version "$VERSION" --log-file "$LOG" --no-tail -- -executeMethod BuildRunicBundle.Build; then
  echo "Unity failed; log: $LOG"
  grep -n -i '\[RunicBundle\]\|error\|exception' "$LOG" | tail -40
  exit 1
fi
grep '\[RunicBundle\]' "$LOG" | grep -v '^UnityEngine\|^ *at ' || true
grep -q '\[RunicBundle\] bundle verified' "$LOG" || { echo "the bundle was not verified: see $LOG"; exit 1; }

OUT="$HERE/Build/runic_assets"
[ -s "$OUT" ] || { echo "no bundle at $OUT"; exit 1; }
mkdir -p "$ROOT/Assets/Bundles"
cp "$OUT" "$ROOT/Assets/Bundles/runic_assets"
echo "bundle: $ROOT/Assets/Bundles/runic_assets ($(stat -c%s "$ROOT/Assets/Bundles/runic_assets") bytes, md5 $(md5sum "$ROOT/Assets/Bundles/runic_assets" | cut -d' ' -f1))"
