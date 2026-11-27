import os, sys, json
sys.path.insert(0, os.path.expanduser("~/WubarrkCODING/libs-Tools/UNITY-ASSET-TOOLS"))
import UnityPy
from UnityPy.helpers.TypeTreeGenerator import TypeTreeGenerator
from valheim_paths import BUNDLE, VALHEIM_DIR, UNITY_VERSION, sibling_bundle
WANT = set(sys.argv[2:])
gen = TypeTreeGenerator(UNITY_VERSION)
gen.load_local_game(VALHEIM_DIR)
env = UnityPy.load(BUNDLE, sibling_bundle("86c3d76e"), sibling_bundle("2c2cce25"))
env.typetree_generator = gen
out = {}
for obj in env.objects:
    if obj.type.name != "MonoBehaviour":
        continue
    try:
        d = obj.read()
        cn = d.m_Script.read().m_ClassName
    except Exception:
        continue
    if cn != "ItemDrop":
        continue
    try:
        go = d.m_GameObject.read()
    except Exception:
        continue
    if go.m_Name not in WANT:
        continue
    sh = d.m_itemData.m_shared
    try:
        mat = sh.m_armorMaterial.read().m_Name if sh.m_armorMaterial.path_id else None
    except Exception as e:
        mat = f"ERR {e}"
    out[go.m_Name] = {"armorMaterial": mat, "armor": sh.m_armor, "itemType": sh.m_itemType,
                      "helmetHideHair": getattr(sh, "m_helmetHideHair", None)}
    print(go.m_Name, out[go.m_Name])
json.dump(out, open(sys.argv[1], "w"), indent=1)
