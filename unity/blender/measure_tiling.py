# measure_tiling.py - how many metres one texture tile covers on vanilla's own pieces, per material, offline.
# For each material (name#path_id): the MeshRenderers that use it, the submesh it draws, and per triangle the
# Jacobian between the mesh's UV0 (times the material's _MainTex_ST) and the object-space positions (times the
# transform chain's scale). Prints area-weighted metres per tile along U and along V, and the share of triangles
# whose U axis runs roughly along the part's longest dimension (grain direction).
#
#   ~/valheim-testbed/heavy.sh 4G runic-unitypy <venv>/bin/python unity/blender/measure_tiling.py OUT.json KEY...
import json
import os
import sys

import numpy as np

sys.path.insert(0, os.path.expanduser("~/WubarrkCODING/libs-Tools/UNITY-ASSET-TOOLS"))
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from valheim_paths import BUNDLE

OUT = sys.argv[1]
WANT = {int(k.rsplit("#", 1)[1]): k for k in sys.argv[2:]}
env = UnityPy.load(BUNDLE)
st = {}
users = {pid: [] for pid in WANT}
go_names = {}
for obj in env.objects:
    if obj.type.name == "Material" and obj.path_id in WANT:
        d = obj.read()
        items = lambda x: x.items() if isinstance(x, dict) else x
        for k, v in items(d.m_SavedProperties.m_TexEnvs):
            if k == "_MainTex":
                st[obj.path_id] = (v.m_Scale.x, v.m_Scale.y, v.m_Offset.x, v.m_Offset.y)
    elif obj.type.name == "MeshRenderer":
        try:
            d = obj.read()
        except Exception:
            continue
        for i, m in enumerate(d.m_Materials):
            if m and m.path_id in users and len(users[m.path_id]) < 6:
                users[m.path_id].append((d, i))


def chain_scale_and_name(go):
    s = np.ones(3)
    names = []
    t = None
    for c in go.m_Component:
        try:
            co = c.component.read() if hasattr(c, "component") else c.read()
        except Exception:
            continue
        if type(co).__name__ == "Transform":
            t = co
    while t is not None:
        s *= [t.m_LocalScale.x, t.m_LocalScale.y, t.m_LocalScale.z]
        try:
            names.append(t.m_GameObject.read().m_Name)
        except Exception:
            names.append("?")
        t = t.m_Father.read() if t.m_Father and t.m_Father.path_id else None
    return s, "/".join(reversed(names))


res = {}
for pid, key in WANT.items():
    sx, sy, ox, oy = st.get(pid, (1, 1, 0, 0))
    rows = []
    for rend, sub in users[pid]:
        go = rend.m_GameObject.read()
        mf = None
        for c in go.m_Component:
            try:
                co = c.component.read() if hasattr(c, "component") else c.read()
            except Exception:
                continue
            if type(co).__name__ == "MeshFilter":
                mf = co
        if mf is None or not mf.m_Mesh or mf.m_Mesh.path_id == 0:
            continue
        try:
            mesh = mf.m_Mesh.read()
            h = MeshHandler(mesh)
            h.process()
        except Exception:
            continue
        scale, path = chain_scale_and_name(go)
        V = np.array([v[:3] for v in h.m_Vertices], float) * np.abs(scale)
        if not h.m_UV0:
            continue
        UV = np.array([u[:2] for u in h.m_UV0], float) * [sx, sy]
        tris = h.get_triangles()
        if sub >= len(tris):
            continue
        T = np.array(tris[sub], int).reshape(-1, 3)
        mu = mv = wsum = along = 0.0
        ext = np.ptp(V[np.unique(T)], axis=0)
        long_axis = int(np.argmax(ext))
        for a, b, c in T:
            e1, e2 = V[b] - V[a], V[c] - V[a]
            d1, d2 = UV[b] - UV[a], UV[c] - UV[a]
            area = np.linalg.norm(np.cross(e1, e2)) / 2
            det = d1[0] * d2[1] - d1[1] * d2[0]
            if area < 1e-8 or abs(det) < 1e-10:
                continue
            inv = np.array([[d2[1], -d2[0]], [-d1[1], d1[0]]]) / det     # [du dv] -> edge basis
            J = np.stack([e1, e2], 1) @ inv                               # 3x2: d(pos)/du, d(pos)/dv
            mu += np.linalg.norm(J[:, 0]) * area
            mv += np.linalg.norm(J[:, 1]) * area
            if abs(J[long_axis, 0]) > abs(J[long_axis, 1]):
                along += area
            wsum += area
        if wsum == 0:
            continue
        rows.append({"renderer": path, "mesh": mesh.m_Name, "submesh": sub, "m_per_tile_u": round(mu / wsum, 3),
                     "m_per_tile_v": round(mv / wsum, 3), "u_along_long_axis": round(along / wsum, 2),
                     "extent": [round(x, 2) for x in ext], "area_m2": round(wsum, 3)})
    res[key] = {"MainTex_ST": [sx, sy, ox, oy], "renderers": rows}
    print(key, "ST", (sx, sy))
    for r in rows:
        print("   ", r)
json.dump(res, open(OUT, "w"), indent=1)
