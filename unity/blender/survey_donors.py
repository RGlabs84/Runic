# survey_donors.py - lists the material slots of candidate vanilla donor pieces, offline, from the 1.0.21 client bundle.
# For each root prefab whose name matches REGEX: every MeshRenderer's path under the root and its materials, then every
# one of those materials: shader, texture slots (+ scale/offset = _MainTex_ST), colours, floats. -> OUT.json
#
#   ~/valheim-testbed/heavy.sh 4G runic-unitypy <venv>/bin/python unity/blender/survey_donors.py OUT.json REGEX
#
# venv: python3 -m venv <dir> && <dir>/bin/pip install 'UnityPy==1.25.3' Pillow numpy (libs-Tools/UNITY-ASSET-TOOLS).
# Read-only; the output is GAME DATA for reference, never ship it.
import json
import os
import re
import sys
import time

sys.path.insert(0, os.path.expanduser("~/WubarrkCODING/libs-Tools/UNITY-ASSET-TOOLS"))
import UnityPy
from valheim_paths import BUNDLE

OUT = sys.argv[1]
WANT = re.compile(sys.argv[2], re.I)
t0 = time.time()
env = UnityPy.load(BUNDLE)
go_name, tr_of_go, father, go_of_tr, renderers = {}, {}, {}, {}, []
for obj in env.objects:
    tn = obj.type.name
    if tn == "GameObject":
        try:
            d = obj.read()
        except Exception:
            continue
        go_name[obj.path_id] = d.m_Name
    elif tn == "Transform":
        try:
            d = obj.read()
        except Exception:
            continue
        go_of_tr[obj.path_id] = d.m_GameObject.path_id
        tr_of_go[d.m_GameObject.path_id] = obj.path_id
        father[obj.path_id] = d.m_Father.path_id if d.m_Father else 0
    elif tn in ("MeshRenderer", "SkinnedMeshRenderer"):
        renderers.append(obj)
print("indexed", round(time.time() - t0), "s", len(go_name), "gos", len(renderers), "renderers", file=sys.stderr)


def path_of(go_pid):
    parts = []
    tr = tr_of_go.get(go_pid)
    while tr:
        parts.append(go_name.get(go_of_tr.get(tr), "?"))
        tr = father.get(tr, 0)
    return list(reversed(parts))


slots = {}
mat_ptrs = {}
for obj in renderers:
    try:
        d = obj.read()
    except Exception:
        continue
    p = path_of(d.m_GameObject.path_id)
    if not p or not WANT.search(p[0]):
        continue
    names = []
    for m in d.m_Materials:
        if not m or m.path_id == 0:
            names.append(None)
            continue
        try:
            md = m.read()
            names.append(f"{md.m_Name}#{m.path_id}")
            mat_ptrs[f"{md.m_Name}#{m.path_id}"] = md
        except Exception as e:
            names.append("ERR")
    enabled = getattr(d, "m_Enabled", None)
    slots.setdefault(p[0], []).append({"path": "/".join(p[1:]), "type": obj.type.name, "enabled": enabled,
                                       "materials": names})


def tex_info(v):
    tex = v.m_Texture
    name, size = None, None
    if tex and tex.path_id != 0:
        try:
            td = tex.read()
            name, size = td.m_Name, [td.m_Width, td.m_Height]
        except Exception:
            name = "ERR"
    return {"tex": name, "size": size, "scale": [v.m_Scale.x, v.m_Scale.y], "offset": [v.m_Offset.x, v.m_Offset.y]}


mats = {}
for key, d in mat_ptrs.items():
    e = {}
    try:
        sh = d.m_Shader.read()
        e["shader"] = sh.m_ParsedForm.m_Name if hasattr(sh, "m_ParsedForm") else sh.m_Name
    except Exception as ex:
        e["shader"] = "ERR:" + str(ex)[:60]
    sp = d.m_SavedProperties
    items = lambda x: x.items() if isinstance(x, dict) else x
    e["textures"] = {k: tex_info(v) for k, v in items(sp.m_TexEnvs) if v.m_Texture and v.m_Texture.path_id}
    e["colors"] = {k: [round(c.r, 3), round(c.g, 3), round(c.b, 3), round(c.a, 3)] for k, c in items(sp.m_Colors)}
    e["floats"] = {k: round(f, 3) for k, f in items(sp.m_Floats)}
    e["keywords"] = getattr(d, "m_ValidKeywords", None) or getattr(d, "m_ShaderKeywords", None)
    mats[key] = e
json.dump({"prefabs": slots, "materials": mats}, open(OUT, "w"), indent=1, default=str)
print("prefabs", len(slots), "materials", len(mats), "in", round(time.time() - t0), "s", file=sys.stderr)
