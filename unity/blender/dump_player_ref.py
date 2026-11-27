# dump_player_ref.py - extracts the vanilla reference make_armor.py fits to, from the game's own client bundle
# (read-only, offline): the Player rig (body SkinnedMeshRenderer mesh, its 53 bone names and bind poses, every
# transform incl. Helmet_attach) and the donor helmet/chest/leg meshes, as JSON in Visual space (Unity axes).
#
#   python3 -m venv /tmp/upy && /tmp/upy/bin/pip install 'UnityPy==1.25.3'
#   ~/valheim-testbed/heavy.sh 4G runic-unitypy /tmp/upy/bin/python unity/blender/dump_player_ref.py unity/blender/_ref \
#       HelmetTrollLeather ArmorTrollLeatherChest ...   (the names in make_armor.py DONORS / DONOR_HELMETS)
#
# Uses libs-Tools/UNITY-ASSET-TOOLS/valheim_paths.py for the bundle path (c4210710, 1.0.21). The output is GAME
# DATA: a dev reference only, never ship it.
import sys, os, json
sys.path.insert(0, os.path.expanduser("~/WubarrkCODING/libs-Tools/UNITY-ASSET-TOOLS"))
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from valheim_paths import BUNDLE
OUT = sys.argv[1]
WANT = set(sys.argv[2:]) | {"Player"}
os.makedirs(OUT, exist_ok=True)
env = UnityPy.load(BUNDLE)
hits = {}
for obj in env.objects:
    if obj.type.name == "GameObject":
        try: d = obj.read()
        except Exception: continue
        if d.m_Name in WANT:
            hits.setdefault(d.m_Name, []).append(d)

def comps(go):
    out = []
    for c in go.m_Component:
        try: cobj = c.component.read() if hasattr(c, "component") else c.read()
        except Exception: continue
        out.append((type(cobj).__name__, cobj))
    return out
def tr(go):
    for n, c in comps(go):
        if n == "Transform": return c
def qmat(q):
    x, y, z, w = q.x, q.y, q.z, q.w
    return np.array([[1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)],
                     [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)],
                     [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)]])
def trs(t):
    M = np.eye(4)
    M[:3,:3] = qmat(t.m_LocalRotation) @ np.diag([t.m_LocalScale.x, t.m_LocalScale.y, t.m_LocalScale.z])
    M[:3,3] = [t.m_LocalPosition.x, t.m_LocalPosition.y, t.m_LocalPosition.z]
    return M
def children(t):
    for ch in t.m_Children:
        try:
            ct = ch.read(); yield ct, ct.m_GameObject.read()
        except Exception: continue
def mesh_data(m):
    h = MeshHandler(m); h.process()
    tris = h.get_triangles()
    return {"name": m.m_Name, "verts": [list(map(float, v[:3])) for v in h.m_Vertices],
            "subs": [[list(t) for t in s] for s in tris]}

def walk(t, go, M, path, rec, reset_root=False):
    """M = matrix of this node's PARENT in the reference space; records every node's matrix."""
    L = np.eye(4) if reset_root else trs(t)
    W = M @ L
    rec["nodes"].append({"path": path, "name": go.m_Name, "m": W.tolist(),
                         "lp": [t.m_LocalPosition.x, t.m_LocalPosition.y, t.m_LocalPosition.z],
                         "lr": [t.m_LocalRotation.x, t.m_LocalRotation.y, t.m_LocalRotation.z, t.m_LocalRotation.w],
                         "ls": [t.m_LocalScale.x, t.m_LocalScale.y, t.m_LocalScale.z]})
    for n, c in comps(go):
        try:
            if n == "MeshFilter":
                md = mesh_data(c.m_Mesh.read()); md["m"] = W.tolist(); md["path"] = path; md["skinned"] = False
                rec["meshes"].append(md)
            if n == "SkinnedMeshRenderer":
                m = c.m_Mesh.read()
                md = mesh_data(m); md["m"] = W.tolist(); md["path"] = path; md["skinned"] = True
                bp = []
                for b in m.m_BindPose:
                    bp.append([[b.e00, b.e01, b.e02, b.e03], [b.e10, b.e11, b.e12, b.e13], [b.e20, b.e21, b.e22, b.e23], [b.e30, b.e31, b.e32, b.e33]])
                md["bindposes"] = bp
                names = []
                for bt in c.m_Bones:
                    try: names.append(bt.read().m_GameObject.read().m_Name)
                    except Exception: names.append(None)
                md["bones"] = names
                rec["meshes"].append(md)
        except Exception as e:
            rec.setdefault("errors", []).append(f"{path}:{n}:{e}")
    for ct, cg in children(t):
        walk(ct, cg, W, path + "/" + cg.m_Name, rec)

found = []
for name, lst in hits.items():
    for go in lst:
        t = tr(go)
        if t is None: continue
        if t.m_Father and t.m_Father.path_id: continue   # roots only
        rec = {"name": name, "nodes": [], "meshes": []}
        if name == "Player":
            for ct, cg in children(t):
                if cg.m_Name == "Visual":
                    # Visual space: walk Visual's children with Visual = identity
                    rec["visual_ls"] = [ct.m_LocalScale.x, ct.m_LocalScale.y, ct.m_LocalScale.z]
                    for c2, g2 in children(ct):
                        walk(c2, g2, np.eye(4), "Visual/" + g2.m_Name, rec)
        else:
            for ct, cg in children(t):
                if cg.m_Name == "attach":
                    walk(ct, cg, np.eye(4), "attach", rec, reset_root=True)   # AttachItem zeroes attach's own TRS
                elif cg.m_Name == "attach_skin":
                    walk(ct, cg, np.eye(4), "attach_skin", rec, reset_root=True)  # parented to Visual at zero
        json.dump(rec, open(os.path.join(OUT, name + ".json"), "w"))
        found.append(name)
        print("ok", name, "nodes", len(rec["nodes"]), "meshes", [(m["name"], len(m["verts"]), sum(len(s) for s in m["subs"]), m["skinned"]) for m in rec["meshes"]], rec.get("errors", ""))
        break
print("missing", sorted(WANT - set(found)))
