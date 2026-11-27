# Offline: list every Material with _ChestTex/_LegsTex set (armour materials), the Player body material, export
# their textures as PNG, and dump the body mesh with UV0.
import sys, os, json
sys.path.insert(0, os.path.expanduser("~/WubarrkCODING/libs-Tools/UNITY-ASSET-TOOLS"))
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from valheim_paths import BUNDLE
OUT = sys.argv[1]
os.makedirs(OUT, exist_ok=True)
env = UnityPy.load(BUNDLE)
mats = {}
want_props = ("_ChestTex", "_ChestBumpMap", "_ChestMetal", "_LegsTex", "_LegsBumpMap", "_LegsMetal", "_MainTex",
              "_SkinBumpMap", "_BumpMap", "_MetallicGlossMap")
tex_needed = {}
for obj in env.objects:
    if obj.type.name != "Material":
        continue
    try:
        m = obj.read()
    except Exception:
        continue
    envs = {}
    try:
        for k, v in m.m_SavedProperties.m_TexEnvs:
            envs[k] = v
    except Exception:
        continue
    has = any(k in envs and getattr(envs[k].m_Texture, "path_id", getattr(envs[k].m_Texture, "m_PathID", 0)) for k in ("_ChestTex", "_LegsTex"))
    if not has and m.m_Name not in ("PlayerMaterial",):
        continue
    rec = {}
    for k in want_props:
        if k in envs:
            t = envs[k].m_Texture
            pid = getattr(t, "path_id", getattr(t, "m_PathID", 0))
            if pid:
                try:
                    tex = t.read()
                    rec[k] = tex.m_Name
                    tex_needed[tex.m_Name] = t
                except Exception as e:
                    rec[k] = f"ERR {e}"
    cols = {}
    try:
        for k, v in m.m_SavedProperties.m_Colors:
            cols[k] = [round(v.r, 3), round(v.g, 3), round(v.b, 3), round(v.a, 3)]
    except Exception:
        pass
    floats = {}
    try:
        for k, v in m.m_SavedProperties.m_Floats:
            floats[k] = round(v, 3)
    except Exception:
        pass
    try:
        shader = m.m_Shader.read().m_Name
    except Exception:
        shader = None
    mats[m.m_Name] = {"tex": rec, "colors": {k: v for k, v in cols.items() if k in ("_Color", "_SkinColor", "_ChestColor")}, "shader": shader,
                      "floats": {k: v for k, v in floats.items() if "Metal" in k or "Gloss" in k or "Chest" in k or "Legs" in k}}
for name, t in tex_needed.items():
    try:
        img = t.read().image
        img.save(os.path.join(OUT, name + ".png"))
    except Exception as e:
        print("tex ERR", name, e)
json.dump(mats, open(os.path.join(OUT, "armor_materials.json"), "w"), indent=1)
for k, v in sorted(mats.items()):
    print(k, v["shader"], v["tex"])
# body mesh with UV0
for obj in env.objects:
    if obj.type.name == "Mesh":
        try:
            d = obj.read()
        except Exception:
            continue
        if d.m_Name == "body":
            h = MeshHandler(d); h.process()
            if h.m_UV0 and len(h.m_UV0) == 1010:
                json.dump({"uv0": [list(map(float, u[:2])) for u in h.m_UV0], "verts": [list(map(float, v[:3])) for v in h.m_Vertices],
                           "subs": [[list(t) for t in s] for s in h.get_triangles()]}, open(os.path.join(OUT, "body_uv.json"), "w"))
                print("body uv0", len(h.m_UV0), "submeshes", len(d.m_SubMeshes))
                break
