# (second pass) Offline: per donor prefab, the attach_skin SMR meshes' UV0 and their materials (_MainTex, _Color, _BumpMap, metal),
# textures exported as PNG. Also the skin colour of PlayerMaterial.
import sys, os, json
sys.path.insert(0, os.path.expanduser("~/WubarrkCODING/libs-Tools/UNITY-ASSET-TOOLS"))
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from valheim_paths import BUNDLE
OUT = sys.argv[1]
WANT = set(sys.argv[2:])
env = UnityPy.load(BUNDLE)
gos = {}
for obj in env.objects:
    if obj.type.name == "GameObject":
        try:
            d = obj.read()
        except Exception:
            continue
        if d.m_Name in WANT:
            gos.setdefault(d.m_Name, []).append(d)
def comps(go):
    out = []
    for c in go.m_Component:
        try:
            cobj = c.component.read() if hasattr(c, "component") else c.read()
        except Exception:
            continue
        out.append((type(cobj).__name__, cobj))
    return out
def tr(go):
    for n, c in comps(go):
        if n == "Transform":
            return c
def matinfo(m):
    rec = {"name": m.m_Name, "tex": {}, "color": None}
    try:
        for k, v in m.m_SavedProperties.m_TexEnvs:
            if k in ("_MainTex", "_BumpMap", "_MetallicGlossMap", "_EmissionMap", "_MetalTex"):
                t = v.m_Texture
                if getattr(t, "path_id", 0):
                    tex = t.read()
                    rec["tex"][k] = tex.m_Name
                    p = os.path.join(OUT, tex.m_Name + ".png")
                    if not os.path.exists(p):
                        tex.image.save(p)
        for k, v in m.m_SavedProperties.m_Colors:
            if k == "_Color":
                rec["color"] = [v.r, v.g, v.b, v.a]
    except Exception as e:
        rec["err"] = str(e)
    return rec
res = {}
def walk(t, go, rec):
    for n, c in comps(go):
        if n == "SkinnedMeshRenderer":
            try:
                me = c.m_Mesh.read()
                h = MeshHandler(me); h.process()
                rec.append({"mesh": me.m_Name, "uv0": [list(map(float, u[:2])) for u in (h.m_UV0 or [])],
                            "materials": [matinfo(mm.read()) for mm in c.m_Materials]})
            except Exception as e:
                rec.append({"err": str(e)})
    for ch in t.m_Children:
        try:
            ct = ch.read(); cg = ct.m_GameObject.read()
        except Exception:
            continue
        walk(ct, cg, rec)
for name, lst in gos.items():
    for go in lst:
        t = tr(go)
        if t is None or (t.m_Father and t.m_Father.path_id):
            continue
        rec = []
        for ch in t.m_Children:
            ct = ch.read(); cg = ct.m_GameObject.read()
            if cg.m_Name == "attach_skin":
                walk(ct, cg, rec)
        res[name] = rec
        print(name, [(r.get("mesh"), len(r.get("uv0", [])), [m["name"] + ":" + str(m["tex"].get("_MainTex")) for m in r.get("materials", [])]) for r in rec])
        break
json.dump(res, open(os.path.join(OUT, "donor_extras.json"), "w"))
