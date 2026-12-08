#!/usr/bin/env python3
"""Check Runic's Translations/<Language>/runic.json files (9L schema, libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md; after
Njord's and BlightedHeart's tools/check_translations.py, token prefix runic_).

Runic builds much of its English at run time (spell lines from the rune catalog, tablet texts per rune), so the English
source is the TEMPLATE-English.json that Runic writes into BepInEx/config/Runic/Translations/ when it loads (the server
smoke keeps one). Translations/English/runic.json must equal it.

Every check ends PASS or FAIL with a denominator. A missing key is not an error (English shows), only reported.
  python -I tools/check_translations.py                       check
  python -I tools/check_translations.py --english TEMPLATE    (re)write Translations/English/runic.json from a template first
  python -I tools/check_translations.py --template TEMPLATE   also check the English file equals that template
"""
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
LANGS = ["English", "German", "French", "Spanish", "Portuguese_Brazilian", "Russian", "Polish", "Chinese", "Korean", "Japanese"]
FORBIDDEN = set(" (){}[]+-!?/\\&%,.:-=<>\n")      # Valheim's Localization word ends, for token names
PLACE = re.compile(r"\$\d+|\{\d+\}")               # $1 (Localize arguments) and {0} (the spellbook footer's Replace)
OTHER_DOLLAR = re.compile(r"\$(?!\d)")


def arg(name):
    if name in sys.argv:
        i = sys.argv.index(name)
        if i + 1 < len(sys.argv):
            return pathlib.Path(sys.argv[i + 1])
    return None


def load(path):
    raw = path.read_bytes()
    if raw.startswith(b"\xef\xbb\xbf"):
        raise ValueError("starts with a BOM")
    data = json.loads(raw.decode("utf-8"))
    if not isinstance(data, dict) or not all(isinstance(k, str) and isinstance(v, str) for k, v in data.items()):
        raise ValueError("not a flat object of strings")
    return data


english_path = ROOT / "Translations" / "English" / "runic.json"
tpl = arg("--english")
if tpl:
    words = load(tpl)
    english_path.parent.mkdir(parents=True, exist_ok=True)
    english_path.write_text(json.dumps(dict(sorted(words.items())), ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {english_path.relative_to(ROOT)} ({len(words)} keys) from {tpl}")

checks, fails, notes = 0, [], []


def need(ok, msg):
    global checks
    checks += 1
    if not ok:
        fails.append(msg)


try:
    english = load(english_path)
except Exception as e:  # noqa: BLE001
    print(f"FAIL  Translations/English/runic.json: {e}")
    sys.exit(1)

need(len(english) > 0, "the English file is empty")
for key in english:
    need(key.startswith("runic_") or key.startswith("skill_"), f"English key {key} has neither the runic_ nor the skill_ prefix")
    need(not (set(key) & FORBIDDEN), f"token {key} holds a character Valheim's Localization ends a word on")

check_tpl = arg("--template") or tpl
if check_tpl:
    t = load(check_tpl)
    need(t == english, f"Translations/English/runic.json differs from {check_tpl}: "
                       f"{len(set(t) - set(english))} key(s) only in the template, {len(set(english) - set(t))} only in the file, "
                       f"{sum(1 for k in t if k in english and t[k] != english[k])} with other text")

# Every complete $runic_ token written in the code has English (a word ending in '_' is a prefix the code builds on).
code_files = [p for p in ROOT.rglob("*.cs") if not ({"tools", "obj", "bin", "unity"} & set(p.relative_to(ROOT).parts))]
used = set()
for p in code_files:
    # a $runic_ word anywhere in the code (Valheim translates "$" words); console command names such as runic_grant are not tokens
    # (not in a comment, and not a prefix the code adds to: "$runic_shard_t" + tier)
    code = "\n".join(l for l in p.read_text(encoding="utf-8").splitlines() if not l.lstrip().startswith("//"))
    for tok in re.findall(r'\$(runic_[a-z0-9_]+)(?![a-z0-9_])(?!"\s*\+)', code):
        if not tok.endswith("_"):
            used.add(tok)
missing_en = sorted(t for t in used if t not in english)
need(not missing_en, f"{len(missing_en)} token(s) in the code have no English: {', '.join(missing_en[:12])}")

counts = {}
for lang in LANGS[1:]:
    path = ROOT / "Translations" / lang / "runic.json"
    need(path.exists(), f"{lang}: Translations/{lang}/runic.json is missing")
    if not path.exists():
        continue
    try:
        words = load(path)
    except Exception as e:  # noqa: BLE001
        need(False, f"{lang}: {e}")
        continue
    unknown = sorted(k for k in words if k not in english)
    need(not unknown, f"{lang}: {len(unknown)} key(s) the English does not have: {', '.join(unknown[:8])}")
    for k, v in words.items():
        if k not in english:
            continue
        need(v.strip() != "", f"{lang}: {k} is empty")
        need(sorted(PLACE.findall(v)) == sorted(PLACE.findall(english[k])),
             f"{lang}: {k} does not keep the placeholders {sorted(set(PLACE.findall(english[k])))} exactly (has {sorted(set(PLACE.findall(v)))})")
        need(len(OTHER_DOLLAR.findall(v)) == len(OTHER_DOLLAR.findall(english[k])), f"{lang}: {k} adds or drops a '$' that is not a placeholder")
        need(v.count("\n") == english[k].count("\n"), f"{lang}: {k} has {v.count(chr(10))} line breaks, English {english[k].count(chr(10))}")
        need(not re.search(r"\[[A-Za-z0-9_]+\]", v), f"{lang}: {k} holds a [word] in square brackets (reads as a missing token in tests)")
    missing = [k for k in english if k not in words]
    counts[lang] = len(words) - len(unknown)
    if missing:
        notes.append(f"{lang}: {len(missing)} of {len(english)} keys not translated (English shows): {', '.join(missing[:6])}")

print(f"English: {len(english)} keys; tokens named in the code: {len(used)}")
for lang in LANGS[1:]:
    if lang in counts:
        print(f"  {lang:22} {counts[lang]} of {len(english)}")
for n in notes:
    print("NOTE  " + n)
for f in fails:
    print("FAIL  " + f)
print(f"VERDICT: {'FAIL' if fails else 'PASS'}  ({len(fails)} failed of {checks} checks)")
sys.exit(1 if fails else 0)
