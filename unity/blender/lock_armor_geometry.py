# lock_armor_geometry.py - pins the owner-approved armour geometry (step 2 approved 2026-11-17: "all armor approved to
# texture phase"). Copies every approved piece's FBX into approved/armor_v1/ and records its exact geometry (vertex
# positions in anchor space, polygon count, slot order) in approved/armor_v1/geometry.json. make_armor.py then
# verifies every build against it and refuses a geometry change unless run with --free-geometry (an approved re-model).
#
#   heavy.sh 4G runic-blender blender --background --factory-startup --python unity/blender/lock_armor_geometry.py
import bpy, json, os, shutil, hashlib

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "approved", "armor_v1")
man = json.load(open(os.path.join(HERE, "armor_attach.json")))
geo = {}
for name, e in sorted(man.items()):
    if name.startswith("_") or "part" not in e:
        continue
    if e["part"].startswith("helmet_") or e["part"].endswith(("_v1", "_v2")):
        continue
    src = os.path.join(os.path.dirname(HERE), e["fbx"])
    dst = os.path.join(OUT, os.path.basename(src))
    shutil.copy2(src, dst)
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    bpy.ops.import_scene.fbx(filepath=dst)
    ob = [o for o in bpy.data.objects if o.type == 'MESH'][0]
    co = sorted(tuple(round(c, 5) for c in (ob.matrix_world @ v.co)) for v in ob.data.vertices)
    geo[name] = {"fbx": os.path.basename(dst), "verts": len(co), "polys": len(ob.data.polygons),
                 "slots": [m.name.split(".")[0] for m in ob.data.materials],
                 "sha1": hashlib.sha1(json.dumps(co).encode()).hexdigest()}
json.dump({"_about": "approved armour geometry (step 2, 2026-11-17); sha1 over the sorted anchor-space vertex positions "
                     "(Blender axes, rounded 1e-5) as the FBX re-imports", **geo},
          open(os.path.join(OUT, "geometry.json"), "w"), indent=1, sort_keys=True)
print(f"[lock] {len(geo)} pieces locked in {OUT}")
