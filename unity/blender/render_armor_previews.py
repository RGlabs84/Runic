# render_armor_previews.py - renders the stage-1 (form) previews of make_armor.py's pieces on the vanilla rig.
#
#   blender --background --factory-startup --python unity/blender/render_armor_previews.py -- [what] [out_dir]
#   what: all | helmets | matcap | lineup | lineup:<Class>      (through heavy.sh 4G runic-blender ...)
#
# Writes single cells to <out_dir>/_cells/ (default unity/previews/armor/); compose_armor_previews.py (system
# python + Pillow) lays them out into the labelled sheets. Clay/flat placeholder colours per material slot with a
# per-tier tone shift; the Glyph slot glows in the class colour, the Crystal slot in the tier's glow. The mannequin
# is the vanilla Player body mesh in its bind pose (1.905 m in game); the vanilla base layer (the class/tier's donor
# chest + legs, which stays under the plates) is drawn in a muted grey.

import math
import os
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import armor_ref as R  # noqa: E402
import make_armor as A  # noqa: E402
import armor_base_tex as T  # noqa: E402

GLYPH_COL = {"Mage": (0.55, 0.45, 1.0), "SpellSword": (0.25, 1.0, 0.72), "Paladin": (1.0, 0.76, 0.32)}
METAL_COL = {1: (0.60, 0.40, 0.20), 2: (0.52, 0.53, 0.55), 3: (0.075, 0.072, 0.08), 4: (0.62, 0.74, 0.86)}
LEATHER_COL = {1: (0.36, 0.23, 0.14), 2: (0.30, 0.21, 0.15), 3: (0.20, 0.15, 0.12), 4: (0.30, 0.27, 0.27)}
# Fur reads as a flat white blob in light tones; a mid-grey clay keeps its form readable (preview colour only).
FUR_COL = {1: (0.44, 0.41, 0.37), 2: (0.47, 0.46, 0.44), 3: (0.40, 0.39, 0.38), 4: (0.60, 0.62, 0.66)}
MAIL_NOTE = "Mail = the tier metal, darker"
CRYSTAL_COL = {1: (0.95, 0.62, 0.25), 2: (0.70, 0.86, 1.0), 3: (1.0, 0.38, 0.08), 4: (0.45, 0.85, 1.0)}
CRYSTAL_GLOW = {1: 0.35, 2: 0.55, 3: 1.1, 4: 1.3}
BODY_COL = (0.33, 0.33, 0.34)
BASE_COL = (0.205, 0.180, 0.160)
BG = (0.045, 0.047, 0.052)


def clean():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    A.RIG = None
    A._DONOR_CACHE.clear()
    A.init()


def mat(name, col, emit=0.0, rough=0.62, metal=0.0):
    m = bpy.data.materials.get(name)
    if m:
        return m
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*col, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if emit > 0:
        b.inputs["Emission Color"].default_value = (*col, 1)
        b.inputs["Emission Strength"].default_value = emit
    m.diffuse_color = (*col, 1)
    return m


def slot_mat(slot, cls, tier):
    if slot == "Metal":
        return mat(f"Metal{tier}", METAL_COL[tier], rough=0.30 if tier == 3 else 0.42, metal=0.0)
    if slot == "Leather":
        return mat(f"Leather{tier}", LEATHER_COL[tier], rough=0.8)
    if slot == "Fur":
        return mat(f"Fur{tier}", FUR_COL[tier], rough=0.95)
    if slot == "Gilt":
        return mat("GiltC", (0.86, 0.63, 0.24), rough=0.32)
    if slot == "Bone":
        return mat("BoneC", (0.84, 0.80, 0.68), rough=0.7)
    if slot == "Wood":
        return mat("WoodC", (0.38, 0.27, 0.17), rough=0.85)
    if slot == "Mail":
        return mat(f"Mail{tier}", tuple(c * 0.45 + 0.04 for c in METAL_COL[tier]), rough=0.75)
    if slot == "Glyph":
        return mat(f"Glyph{cls}", GLYPH_COL[cls], emit=1.25, rough=0.4)
    return mat(f"Crystal{tier}", CRYSTAL_COL[tier], emit=CRYSTAL_GLOW[tier], rough=0.2)


def mesh_obj(name, vs, fs, m, smooth=True):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in vs], [], fs)
    me.update()
    for p in me.polygons:
        p.use_smooth = smooth
    me.materials.append(m)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def figure(cls, tier, parts, x=0.0, base=True, body=True, textured=False, donors=None):
    """The mannequin + base layer + the pieces, standing at x. textured: the base layer as the game draws it
    (armor_base_tex: body texture composite + the extras' own textures); otherwise flat clay."""
    objs = []
    donors = donors or (A.donors_for(cls, tier) if base else (None, None))
    comp = None
    if body:
        vs, fs = A.RIG.body_tris_b()
        if textured:
            comp, _ = T.body_composite(donors[0] if base else None, donors[1] if base else None,
                                       name=f"Body_{donors[0]}_{donors[1]}")
            b = mesh_obj("body", vs, fs, T.textured_material(f"BodyMat_{donors[0]}_{donors[1]}", comp, rough=0.6))
            T.apply_uv(b.data, T.body_uvs())
        else:
            b = mesh_obj("body", vs, fs, mat("Body", BODY_COL, rough=0.7))
        b.location.x = x
        objs.append(b)
    if base:
        for n in donors:
            extras = {e[0]: e for e in T.extras_for(n)} if textured else {}
            for (mname, _, v, f) in R.donor_meshes_b(n):
                e = extras.get(mname)
                if textured and e and len(e[1]) == len(v):
                    img = T.tex_image(e[2]) if e[2] else comp
                    o = mesh_obj(n, v, f, T.textured_material(f"X_{n}_{mname}", img, rough=0.6))
                    T.apply_uv(o.data, e[1])
                else:
                    o = mesh_obj(n, v, f, mat("Base", BASE_COL, rough=0.85))
                o.location.x = x
                objs.append(o)
    pieces = []
    for p in parts:
        ob = A.build(cls, tier, p)
        slots = eval(ob["slots"])
        for i, s in enumerate(slots):
            ob.data.materials[i] = slot_mat(s, cls, tier)
        ob.location.x = x
        pieces.append(ob)
    return objs, pieces


def lights_and_world():
    sc = bpy.context.scene
    w = bpy.data.worlds.new("w")
    sc.world = w
    w.use_nodes = True
    w.node_tree.nodes["Background"].inputs[0].default_value = (*BG, 1)
    w.node_tree.nodes["Background"].inputs[1].default_value = 1.0

    def area(name, loc, energy, size, col=(1, 1, 1)):
        L = bpy.data.lights.new(name, 'AREA')
        L.energy = energy
        L.size = size
        L.color = col
        o = bpy.data.objects.new(name, L)
        sc.collection.objects.link(o)
        o.location = loc
        return o
    rig = bpy.data.objects.new("lightrig", None)
    sc.collection.objects.link(rig)
    for o in (area("key", (-2.2, -2.6, 3.0), 240, 1.6, (1.0, 0.97, 0.92)),
              area("fill", (2.6, -2.0, 1.6), 55, 2.5, (0.88, 0.92, 1.0)),
              area("rim", (0.6, 3.0, 2.8), 260, 1.2, (0.95, 0.97, 1.0))):
        o.parent = rig
        tc = o.constraints.new('TRACK_TO')
        tgt = bpy.data.objects.get("aim") or bpy.data.objects.new("aim", None)
        if not tgt.users_collection:
            sc.collection.objects.link(tgt)
        tgt.location = (0, 0, 1.3)
        tc.target = tgt
    return rig


def camera(target, dist, az_deg, el_deg, lens=85, ortho=None):
    sc = bpy.context.scene
    cam = sc.camera
    if cam is None:
        cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
        sc.collection.objects.link(cam)
        sc.camera = cam
    az, el = math.radians(az_deg), math.radians(el_deg)
    # az 0 = in front of the figure (which faces -Y), positive = toward the figure's left (+X)
    d = Vector((math.sin(az) * math.cos(el), -math.cos(az) * math.cos(el), math.sin(el)))
    cam.location = Vector(target) + d * dist
    look = (Vector(target) - cam.location).normalized()
    cam.rotation_euler = look.to_track_quat('-Z', 'Y').to_euler()
    if ortho:
        cam.data.type = 'ORTHO'
        cam.data.ortho_scale = ortho
    else:
        cam.data.type = 'PERSP'
        cam.data.lens = lens
    return cam


def setup_render(w, h, engine='BLENDER_EEVEE'):
    sc = bpy.context.scene
    sc.render.engine = engine
    sc.render.resolution_x, sc.render.resolution_y = w, h
    sc.render.film_transparent = False
    sc.view_settings.view_transform = 'Standard'
    sc.view_settings.look = 'None'
    if engine == 'BLENDER_EEVEE':
        try:
            sc.eevee.taa_render_samples = 32
            sc.eevee.use_shadows = True
        except AttributeError:
            pass


def render(path):
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


def helmets(out, matcap=False):
    for cls in A.CLASSES:
        for tier in A.TIERS:
            clean()
            setup_render(640, 640, 'BLENDER_WORKBENCH' if matcap else 'BLENDER_EEVEE')
            if not matcap:
                lights_and_world()
            objs, pieces = figure(cls, tier, ["helmet"], base=False)
            head = R.u2b(A.RIG.helmet_attach_u.translation) + Vector((0, 0, 0.0))
            tall = any(max(v.co.z for v in ob.data.vertices) > head.z + 0.20 for ob in pieces)
            if matcap:
                sc = bpy.context.scene
                sh = sc.display.shading
                sh.light = 'MATCAP'
                try:
                    sh.studio_light = 'basic_1.exr'
                except TypeError:
                    pass
                sh.color_type = 'OBJECT'
                sh.background_type = 'VIEWPORT'
                sh.background_color = BG
                sh.show_cavity = True
                for o in objs:
                    o.color = (0.42, 0.42, 0.43, 1)
                for ob in pieces:
                    ob.color = (0.82, 0.78, 0.72, 1)
                    wire = ob.copy()
                    wire.data = ob.data
                    bpy.context.scene.collection.objects.link(wire)
                    m = wire.modifiers.new("wire", 'WIREFRAME')
                    m.thickness = 0.0007
                    m.use_replace = True
                    m.use_even_offset = False
                    wire.color = (0.05, 0.05, 0.06, 1)
            camera(head + Vector((0, 0.01, 0.045 if tall else 0.02)), 1.42 if tall else 1.25, 30, 10, lens=85)
            render(os.path.join(out, "_cells", f"{'matcap' if matcap else 'helm'}_{cls}_T{tier}.png"))


def helmets_redo(out, matcap=False, only=None):
    """The redone helmet slots, variants A and B: cells redo_<Class>_T<t>_<A|B>.png (and redomatcap_...)."""
    for (cls, tier) in sorted(A.REDO, key=lambda ct: (ct[0] != "Mage", ct[1])):
        for var in ("A", "B"):
            if only and f"{cls}_T{tier}_{var}" not in only:
                continue
            clean()
            setup_render(640, 640, 'BLENDER_WORKBENCH' if matcap else 'BLENDER_EEVEE')
            if not matcap:
                lights_and_world()
            objs, pieces = figure(cls, tier, [f"helmet_{var}"], base=False)
            head = R.u2b(A.RIG.helmet_attach_u.translation)
            if matcap:
                matcap_setup(objs, pieces)
            tall = any(max(v.co.z for v in ob.data.vertices) > head.z + 0.20 for ob in pieces)
            camera(head + Vector((0, 0.01, 0.045 if tall else 0.02)), 1.42 if tall else 1.25, 30, 10, lens=85)
            render(os.path.join(out, "_cells", f"{'redomatcap' if matcap else 'redo'}_{cls}_T{tier}_{var}.png"))


def matcap_setup(objs, pieces):
    sc = bpy.context.scene
    sh = sc.display.shading
    sh.light = 'MATCAP'
    sh.color_type = 'OBJECT'
    sh.background_type = 'VIEWPORT'
    sh.background_color = BG
    sh.show_cavity = True
    for o in objs:
        o.color = (0.42, 0.42, 0.43, 1)
    for ob in pieces:
        ob.color = (0.82, 0.78, 0.72, 1)
        wire = ob.copy()
        wire.data = ob.data
        bpy.context.scene.collection.objects.link(wire)
        m = wire.modifiers.new("wire", 'WIREFRAME')
        m.thickness = 0.0007
        m.use_replace = True
        m.use_even_offset = False
        wire.color = (0.05, 0.05, 0.06, 1)


def t4fix(out):
    """T4 plate fix previews: per class, option A (DN base, strict fit) and option B (slimmer base, strict fit)."""
    for cls in A.CLASSES:
        for opt in ("A", "B"):
            for view, az in (("front", 32), ("back", 180 - 40)):
                clean()
                A.FIT["strict"] = True
                A.DONOR_OVERRIDE.clear()
                if opt == "B":
                    A.DONOR_OVERRIDE[(cls, 4)] = A.T4_BASE_B[cls]
                setup_render(560, 1000)
                lights_and_world()
                helm = "helmet" if (cls, 4) not in A.REDO or (cls, 4) in A.CHOSEN else "helmet_A"
                parts = [p for p in A.parts_for(cls, 4) if not p.startswith("helmet")] + [helm]
                figure(cls, 4, parts)
                camera((0, 0, 1.0), 5.1, az, 6, lens=85)
                render(os.path.join(out, "_cells", f"t4fix_{cls}_{opt}_{view}.png"))
    A.FIT["strict"] = False
    A.DONOR_OVERRIDE.clear()


def vanilla_check(out):
    """The plain vanilla Bronze set (chest + legs) on the body, textured as the game composites it: the method check."""
    for view, az in (("front", 25), ("back", 180 - 30), ("side", 90)):
        clean()
        setup_render(560, 1000)
        lights_and_world()
        figure("Paladin", 1, [], textured=True, donors=("ArmorBronzeChest", "ArmorBronzeLegs"))
        camera((0, 0, 1.0), 5.1, az, 6, lens=85)
        render(os.path.join(out, "_cells", f"vanilla_bronze_{view}.png"))
    clean()
    setup_render(560, 1000)
    lights_and_world()
    figure("Paladin", 1, [], textured=False, donors=("ArmorBronzeChest", "ArmorBronzeLegs"))
    camera((0, 0, 1.0), 5.1, 25, 6, lens=85)
    render(os.path.join(out, "_cells", "vanilla_bronze_clay.png"))


def bracers(out):
    """SpellSword T4: the blocky option-B bracers (bracer_*_v2) next to the bracer fix, full figure and forearm close-up."""
    A.init()
    fa, hd = A.RIG.bone_pos_b("LeftForeArm"), A.RIG.bone_pos_b("LeftHand")
    mid = fa.lerp(hd, 0.6)
    for ver, br in (("old", ["bracer_l_v2", "bracer_r_v2"]), ("new", ["bracer_l", "bracer_r"])):
        for view, az in (("front", 32), ("back", 150)):
            for shot in ("full", "close"):
                clean()
                setup_render(560, 1000 if shot == "full" else 560)
                lights_and_world()
                figure("SpellSword", 4, ["helmet", "pauldron_l", "belt"] + br, textured=True)
                if shot == "full":
                    camera((0, 0, 1.0), 5.1, az, 6, lens=85)
                else:
                    camera(mid, 1.05, az + (40 if view == "front" else -20), 12, lens=85)
                render(os.path.join(out, "_cells", f"ssbracer_{ver}_{view}_{shot}.png"))


def lineup(out, classes, textured=False):
    for cls in classes:
        for tier in A.TIERS:
            for view, az in (("front", 32), ("back", 180 - 40)):
                clean()
                setup_render(560, 1000)
                lights_and_world()
                objs, pieces = figure(cls, tier, [p for p in A.parts_for(cls, tier)
                                                  if not p.startswith("helmet_") and not p.endswith("_v1")],
                                      textured=textured)
                camera((0, 0, 1.0), 5.1, az, 6, lens=85)
                render(os.path.join(out, "_cells", f"lineup_{cls}_T{tier}_{view}.png"))


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    what = argv[0] if argv else "all"
    out = os.path.abspath(argv[1]) if len(argv) > 1 else os.path.join(os.path.dirname(HERE), "previews", "armor")
    os.makedirs(os.path.join(out, "_cells"), exist_ok=True)
    if what in ("all", "helmets"):
        helmets(out)
    if what in ("all", "matcap"):
        helmets(out, matcap=True)
    if what in ("redo", "redo_all"):
        helmets_redo(out)
    if what in ("redo_matcap", "redo_all"):
        helmets_redo(out, matcap=True)
    if what.startswith("redo:"):
        helmets_redo(out, only=set(what.split(":", 1)[1].split(",")))
    if what.startswith("redomc:"):
        helmets_redo(out, matcap=True, only=set(what.split(":", 1)[1].split(",")))
    if what == "t4fix":
        t4fix(out)
    if what == "bracers":
        bracers(out)
    if what == "vanilla_check":
        vanilla_check(out)
    if what == "lineup_tex":
        lineup(out, A.CLASSES, textured=True)
    if what == "all" or what == "lineup":
        lineup(out, A.CLASSES)
    elif what.startswith("lineup:"):
        lineup(out, [what.split(":", 1)[1]])


main()
