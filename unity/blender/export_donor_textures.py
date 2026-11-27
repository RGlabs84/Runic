# export_donor_textures.py - exports the albedo (_MainTex) and normal (_BumpMap) textures of chosen vanilla materials,
# by exact material path id (names repeat in the bundle), offline from the 1.0.21 client bundle, plus their material
# properties. REFERENCE ONLY: the PNGs are game data for the Blender previews and never ship (the mod borrows the live
# material at runtime).
#
#   ~/valheim-testbed/heavy.sh 4G runic-unitypy <venv>/bin/python unity/blender/export_donor_textures.py OUTDIR \
#       'woodwall#8290753221864760512' 'stone_mat#5367825871989542325' ...
#
# Writes OUTDIR/<material>__<slot>__<texture>.png (RGBA as decoded; normals stay AG-packed, see UNITY-ASSET-TOOLS
# TRAPS) and OUTDIR/materials.json.
import json
import os
import sys

sys.path.insert(0, os.path.expanduser("~/WubarrkCODING/libs-Tools/UNITY-ASSET-TOOLS"))
import UnityPy
from valheim_paths import BUNDLE

OUT = sys.argv[1]
WANT = {int(k.rsplit("#", 1)[1]): k.rsplit("#", 1)[0] for k in sys.argv[2:]}
os.makedirs(OUT, exist_ok=True)
env = UnityPy.load(BUNDLE)
found = {}
for obj in env.objects:
    if obj.type.name != "Material" or obj.path_id not in WANT:
        continue
    d = obj.read()
    sp = d.m_SavedProperties
    items = lambda x: x.items() if isinstance(x, dict) else x
    entry = {"textures": {}, "colors": {}, "floats": {}}
    for k, v in items(sp.m_TexEnvs):
        if not v.m_Texture or v.m_Texture.path_id == 0:
            continue
        try:
            td = v.m_Texture.read()
        except Exception as e:
            entry["textures"][k] = {"error": str(e)[:80]}
            continue
        info = {"tex": td.m_Name, "size": [td.m_Width, td.m_Height], "scale": [v.m_Scale.x, v.m_Scale.y],
                "offset": [v.m_Offset.x, v.m_Offset.y], "format": str(td.m_TextureFormat)}
        if k in ("_MainTex", "_BumpMap", "_EmissionMap", "_MetallicTex"):
            fn = f"{d.m_Name}__{k.strip('_')}__{td.m_Name}.png"
            try:
                td.image.save(os.path.join(OUT, fn))
                info["png"] = fn
            except Exception as e:
                info["error"] = str(e)[:80]
        entry["textures"][k] = info
    entry["colors"] = {k: [round(c.r, 4), round(c.g, 4), round(c.b, 4), round(c.a, 4)] for k, c in items(sp.m_Colors)}
    entry["floats"] = {k: round(f, 4) for k, f in items(sp.m_Floats)}
    found[f"{d.m_Name}#{obj.path_id}"] = entry
    print("ok", d.m_Name, {k: v.get("tex") for k, v in entry["textures"].items()})
json.dump(found, open(os.path.join(OUT, "materials.json"), "w"), indent=1)
missing = set(WANT) - {int(k.rsplit("#", 1)[1]) for k in found}
print("missing", [WANT[m] for m in missing])
