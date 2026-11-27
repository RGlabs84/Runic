# render_armor_final.py - step 3 final-look previews of the Runic armour: our pieces textured exactly as
# armor_materials.json tells the game to, on the body drawn with the class-repainted base layer.
#
#   blender --background --factory-startup --python unity/blender/render_armor_final.py -- [what] [out_dir]
#   what: all | lineups | helmets | closeups | dusk            (through heavy.sh 4G runic-blender ...)
#
# Cells go to unity/previews/armor/final/_cells; compose_armor_final.py lays out the sheets.
# What Blender cannot show that the game will: bloom (approximated with a glare pass on the dusk shot only),
# Valheim's ambient/fog/wetness/snow (Custom/Creature _AddRain/_SnowCover), the day-night light, point filtering
# at real screen size, and the per-piece _ValueNoise-like variation of vanilla. Animation is not shown (bind pose).

import json
import math
import os
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import armor_ref as R  # noqa: E402
import armor_base_tex as T  # noqa: E402
import make_armor as A  # noqa: E402

MAT = json.load(open(os.path.join(HERE, "armor_materials.json")))
TEXDIR = os.path.join(HERE, "out", "armor", "textures")
# RUNIC_REPAINT_PREVIEW=<dir>/preview renders from another repaint set (apply_armor_repaint.py's from_masks check);
# the extras are read from the sibling extras_preview folder.
REPAINT = os.environ.get("RUNIC_REPAINT_PREVIEW") or os.path.join(HERE, "out", "armor", "repaint", "preview")
BG = (0.045, 0.047, 0.052)


def clean():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    A.RIG = None
    A._DONOR_CACHE.clear()
    A.init()


def image(name, noncolor=False):
    path = os.path.join(TEXDIR, name + ".png")
    img = bpy.data.images.load(path, check_existing=True)
    if noncolor:
        img.colorspace_settings.name = "Non-Color"
    return img


def piece_material(key):
    """A Blender stand-in for the Custom/Creature material described in armor_materials.json."""
    m = bpy.data.materials.get("F_" + key)
    if m:
        return m
    spec = MAT["materials"][key]
    m = bpy.data.materials.new("F_" + key)
    m.use_nodes = True
    nt = m.node_tree
    b = nt.nodes["Principled BSDF"]
    uvn = nt.nodes.new("ShaderNodeUVMap")
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.inputs["Scale"].default_value = (spec["ST"][0], spec["ST"][1], 1.0)
    nt.links.new(uvn.outputs["UV"], mp.inputs["Vector"])

    def tex(name, noncolor=False):
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = image(name, noncolor)
        t.interpolation = "Linear"            # game: point (see tinted_texture_material)
        nt.links.new(mp.outputs["Vector"], t.inputs["Vector"])
        return t
    alb = tex(spec["albedo"])
    mul = nt.nodes.new("ShaderNodeMix")
    mul.data_type = "RGBA"
    mul.blend_type = "MULTIPLY"
    mul.inputs["Factor"].default_value = 1.0
    nt.links.new(alb.outputs["Color"], mul.inputs[6])
    mul.inputs[7].default_value = (*spec["color"], 1.0)
    nt.links.new(mul.outputs[2], b.inputs["Base Color"])
    gloss = spec.get("glossiness", 0.4)
    if spec.get("metal_mask"):
        mm = tex(spec["metal_mask"], noncolor=True)
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(mm.outputs["Color"], sep.inputs["Color"])
        met = nt.nodes.new("ShaderNodeMath")
        met.operation = "MULTIPLY"
        nt.links.new(sep.outputs[0], met.inputs[0])
        met.inputs[1].default_value = spec["metallic"]
        nt.links.new(met.outputs[0], b.inputs["Metallic"])
        rough = nt.nodes.new("ShaderNodeMath")
        rough.operation = "MULTIPLY_ADD"
        nt.links.new(mm.outputs["Alpha"], rough.inputs[0])
        rough.inputs[1].default_value = -spec.get("metal_gloss", gloss)
        rough.inputs[2].default_value = 1.0
        nt.links.new(rough.outputs[0], b.inputs["Roughness"])
    else:
        b.inputs["Metallic"].default_value = spec["metallic"]
        b.inputs["Roughness"].default_value = 1.0 - gloss
    if spec.get("normal"):
        n = tex(spec["normal"], noncolor=True)
        nm = nt.nodes.new("ShaderNodeNormalMap")
        nm.inputs["Strength"].default_value = 0.8
        nt.links.new(n.outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], b.inputs["Normal"])
    em = spec.get("emission_color", [0, 0, 0])
    if max(em) > 0 and spec.get("emission_map") and not spec["emission_map"].startswith("black"):
        e = tex(spec["emission_map"])
        emul = nt.nodes.new("ShaderNodeMix")
        emul.data_type = "RGBA"
        emul.blend_type = "MULTIPLY"
        emul.inputs["Factor"].default_value = 1.0
        nt.links.new(e.outputs["Color"], emul.inputs[6])
        emul.inputs[7].default_value = (*em, 1.0)
        nt.links.new(emul.outputs[2], b.inputs["Emission Color"])
        b.inputs["Emission Strength"].default_value = 1.0
    return m


def tinted_texture_material(name, img, tint, rough=0.6, emit_img=None):
    m = bpy.data.materials.get(name)
    if m:
        return m
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    b = nt.nodes["Principled BSDF"]
    t = nt.nodes.new("ShaderNodeTexImage")
    t.image = img
    t.interpolation = "Linear"      # the game point-filters; at the in-game camera distance a texel is ~1.5 px,
    mul = nt.nodes.new("ShaderNodeMix")   # our close renders magnify ~3x, so linear is the truer look here
    mul.data_type = "RGBA"
    mul.blend_type = "MULTIPLY"
    mul.inputs["Factor"].default_value = 1.0
    nt.links.new(t.outputs["Color"], mul.inputs[6])
    mul.inputs[7].default_value = (*tint, 1.0)
    nt.links.new(mul.outputs[2], b.inputs["Base Color"])
    b.inputs["Roughness"].default_value = rough
    # alpha cutout as the game draws it (Custom/Creature _Cutoff 0.5 on e.g. FlametalArmor_Mat: the mail is see-through)
    gt = nt.nodes.new("ShaderNodeMath")
    gt.operation = "GREATER_THAN"
    gt.inputs[1].default_value = 0.5
    nt.links.new(t.outputs["Alpha"], gt.inputs[0])
    nt.links.new(gt.outputs[0], b.inputs["Alpha"])
    try:
        m.surface_render_method = "DITHERED"
    except AttributeError:
        m.blend_method = "CLIP"
    if emit_img is not None:
        e = nt.nodes.new("ShaderNodeTexImage")
        e.image = emit_img
        nt.links.new(e.outputs["Color"], b.inputs["Emission Color"])
        b.inputs["Emission Strength"].default_value = 2.0
    return m


def mesh_obj(name, vs, fs, mat):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in vs], [], fs)
    me.update()
    for p in me.polygons:
        p.use_smooth = True
    me.materials.append(mat)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def figure(cls, tier, parts, x=0.0, body=True, base=True, repaint=True):
    """Body (class-repainted base composite) + vanilla extras (TintFor) + our textured pieces, at x."""
    objs = []
    donors = A.donors_for(cls, tier)
    tint = MAT["body_repaint"]["extras_tint"]["TintFor"][cls]
    comp = None
    if body:
        vs, fs = A.RIG.body_tris_b()
        cp = os.path.join(REPAINT, f"{cls}_T{tier}_chest.png") if repaint and base else None
        lp = os.path.join(REPAINT, f"{cls}_T{tier}_legs.png") if repaint and base else None
        comp, _ = T.body_composite(donors[0] if base else None, donors[1] if base else None,
                                   name=f"Body_{cls}_{tier}_{int(base)}_{int(repaint)}", chest_png=cp, legs_png=lp)
        b = mesh_obj("body", vs, fs, T.textured_material(f"BodyMat_{cls}_{tier}_{int(base)}_{int(repaint)}", comp, rough=0.6))
        T.apply_uv(b.data, T.body_uvs())
        b.location.x = x
        objs.append(b)
    if base:
        for n in donors:
            extras = {e[0]: e for e in T.extras_for(n)}
            for (mname, _, v, f) in R.donor_meshes_b(n):
                e = extras.get(mname)
                if e and len(e[1]) == len(v):
                    baked = os.path.join(os.path.dirname(REPAINT), "extras_preview", f"{cls}_{e[2]}.png") if e[2] else None
                    emit = None
                    if repaint and baked and os.path.exists(baked):
                        img = bpy.data.images.load(baked, check_existing=True)     # the class recolour, baked
                        tt = (1.0, 1.0, 1.0)
                        ep = baked[:-4] + "_emit.png"
                        if os.path.exists(ep):
                            emit = bpy.data.images.load(ep, check_existing=True)
                    else:
                        img = T.tex_image(e[2]) if e[2] else comp
                        tt = tint
                    o = mesh_obj(n, v, f, tinted_texture_material(f"X_{n}_{mname}_{cls}_{int(repaint)}", img, tt,
                                                                  emit_img=emit))
                    T.apply_uv(o.data, e[1])
                    o.location.x = x
                    objs.append(o)
    pieces = []
    for p in parts:
        ob = A.build(cls, tier, p)
        spec = MAT["pieces"].get(ob.name)
        slots = json.loads(ob["slots"])
        for i, s in enumerate(slots):
            key = spec["slots"][s] if spec else (f"{s}_{cls}" if s == "Glyph" else f"{s}_t{tier}")
            ob.data.materials[i] = piece_material(key)
        ob.location.x = x
        pieces.append(ob)
    return objs, pieces


def lights(dusk=False):
    sc = bpy.context.scene
    w = bpy.data.worlds.new("w")
    sc.world = w
    w.use_nodes = True
    bgc = (0.012, 0.016, 0.032) if dusk else BG
    w.node_tree.nodes["Background"].inputs[0].default_value = (*bgc, 1)
    w.node_tree.nodes["Background"].inputs[1].default_value = 1.0

    def area(name, loc, energy, size, colr):
        L = bpy.data.lights.new(name, "AREA")
        L.energy, L.size, L.color = energy, size, colr
        o = bpy.data.objects.new(name, L)
        sc.collection.objects.link(o)
        o.location = loc
        tc = o.constraints.new("TRACK_TO")
        tgt = bpy.data.objects.get("aim") or bpy.data.objects.new("aim", None)
        if not tgt.users_collection:
            sc.collection.objects.link(tgt)
        tgt.location = (0, 0, 1.3)
        tc.target = tgt
    if dusk:
        area("key", (-3.5, -1.5, 1.6), 90, 2.0, (1.0, 0.62, 0.38))
        area("fill", (3.0, -2.5, 2.0), 25, 3.0, (0.45, 0.55, 1.0))
        area("rim", (0.5, 3.5, 2.6), 140, 1.5, (0.55, 0.65, 1.0))
    else:
        area("key", (-2.2, -2.6, 3.0), 240, 1.6, (1.0, 0.97, 0.92))
        area("fill", (2.6, -2.0, 1.6), 55, 2.5, (0.88, 0.92, 1.0))
        area("rim", (0.6, 3.0, 2.8), 260, 1.2, (0.95, 0.97, 1.0))


def camera(target, dist, az_deg, el_deg, lens=85):
    sc = bpy.context.scene
    cam = sc.camera
    if cam is None:
        cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
        sc.collection.objects.link(cam)
        sc.camera = cam
    az, el = math.radians(az_deg), math.radians(el_deg)
    d = Vector((math.sin(az) * math.cos(el), -math.cos(az) * math.cos(el), math.sin(el)))
    cam.location = Vector(target) + d * dist
    cam.rotation_euler = (Vector(target) - cam.location).to_track_quat("-Z", "Y").to_euler()
    cam.data.lens = lens


def setup(w, h, glare=False):
    sc = bpy.context.scene
    sc.render.engine = "BLENDER_EEVEE"
    sc.render.resolution_x, sc.render.resolution_y = w, h
    sc.view_settings.view_transform = "Standard"
    try:
        sc.eevee.taa_render_samples = 32
    except AttributeError:
        pass
    if glare:
        sc.use_nodes = True
        tree = sc.node_tree if hasattr(sc, "node_tree") and sc.node_tree else None
        if tree is None:
            try:
                tree = bpy.data.node_groups.new("comp", "CompositorNodeTree")
                sc.compositing_node_group = tree
            except Exception:
                tree = None
        if tree is not None:
            for n in list(tree.nodes):
                tree.nodes.remove(n)
            rl = tree.nodes.new("CompositorNodeRLayers")
            gl = tree.nodes.new("CompositorNodeGlare")
            try:
                gl.glare_type = "FOG_GLOW"
                gl.threshold = 0.9
                gl.size = 7
            except Exception:
                try:
                    gl.inputs["Type"].default_value = "Fog Glow"
                    gl.inputs["Threshold"].default_value = 0.9
                except Exception:
                    pass
            out = tree.nodes.new("CompositorNodeComposite") if "CompositorNodeComposite" in dir(bpy.types) else tree.nodes.new("NodeGroupOutput")
            try:
                tree.links.new(rl.outputs["Image"], gl.inputs["Image"])
                tree.links.new(gl.outputs["Image"], out.inputs[0])
            except Exception:
                pass


def render(path):
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


def chosen_parts(cls, tier):
    return [p for p in A.parts_for(cls, tier) if not p.startswith("helmet_") and not p.endswith(("_v1", "_v2"))]


def lineups(out):
    for cls in A.CLASSES:
        for tier in A.TIERS:
            for view, az in (("front", 32), ("back", 140)):
                clean()
                setup(560, 1000)
                lights()
                figure(cls, tier, chosen_parts(cls, tier))
                camera((0, 0, 1.0), 5.1, az, 6)
                render(os.path.join(out, "_cells", f"final_{cls}_T{tier}_{view}.png"))


def helmets(out):
    for cls in A.CLASSES:
        for tier in A.TIERS:
            clean()
            setup(640, 640)
            lights()
            objs, pieces = figure(cls, tier, ["helmet"], base=False)
            head = R.u2b(A.RIG.helmet_attach_u.translation)
            tall = any(max(v.co.z for v in ob.data.vertices) > head.z + 0.20 for ob in pieces)
            camera(head + Vector((0, 0.01, 0.045 if tall else 0.02)), 1.42 if tall else 1.25, 30, 10)
            render(os.path.join(out, "_cells", f"fhelm_{cls}_T{tier}.png"))


def closeups(out):
    for cls in A.CLASSES:
        for view, az in (("front", 22), ("side", 70)):
            clean()
            setup(900, 900)
            lights()
            objs, pieces = figure(cls, 4, chosen_parts(cls, 4))
            head = R.u2b(A.RIG.helmet_attach_u.translation)
            camera(head + Vector((0, 0, 0.0)), 1.05, az, 8)
            render(os.path.join(out, "_cells", f"fclose_{cls}_T4_{view}.png"))


def dusk(out):
    clean()
    setup(1800, 1000, glare=True)
    lights(dusk=True)
    for i, cls in enumerate(A.CLASSES):
        figure(cls, 4, chosen_parts(cls, 4), x=(i - 1) * 1.15)
    camera((0, 0, 1.05), 6.4, 18, 5, lens=55)
    render(os.path.join(out, "_cells", "fdusk_T4.png"))


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    what = argv[0] if argv else "all"
    out = os.path.abspath(argv[1]) if len(argv) > 1 else os.path.join(os.path.dirname(HERE), "previews", "armor", "final")
    os.makedirs(os.path.join(out, "_cells"), exist_ok=True)
    if what in ("all", "lineups"):
        lineups(out)
    if what in ("all", "helmets"):
        helmets(out)
    if what in ("all", "closeups"):
        closeups(out)
    if what in ("all", "dusk"):
        dusk(out)


main()
