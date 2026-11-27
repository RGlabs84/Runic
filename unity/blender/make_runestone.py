# make_runestone.py - builds Runic's standing rune stone procedurally and exports it as FBX for the Unity bundle project.
#
#   blender --background --factory-startup --python unity/blender/make_runestone.py -- [out.fbx]
#
# Default output: unity/Assets/Runic/RuneStone.fbx (next to this script's parent). Deterministic: the same seed gives
# byte-for-byte the same geometry, so the bundle only changes when this file does.
#
# THE MODEL (Blender axes: Z up, the carved face looks down -Y, origin = ground level at the stone's centre):
#   - a weathered Norse standing stone, ~2.0 m above ground plus 0.15 m buried, ~0.92 m wide, ~0.36 m thick at the
#     foot, tapering upward, with a rounded, lop-sided top, a slight lean, noise-weathered faces and chipped edges;
#   - on the front face a flat carved panel framed by a recessed groove channel. The glyph is NOT geometry: the
#     mod draws it from its rune atlas, so this one mesh serves all 24 runes.
#   - three material slots, which Unity imports as three submeshes IN THIS ORDER:
#       0 "Stone"  the body (and the raised rim round the panel)
#       1 "Groove" the carved channel framing the panel (the mod makes it glow in the stone's aett colour)
#       2 "Panel"  the flat inner face the glyph sits on
#   - UV0 is world-scaled (1 unit = UV_METRES) and continuous over body, groove and panel, so a tiling rock texture
#     (the mod borrows a vanilla rock material) reads the same everywhere. UV1 maps the Panel faces exactly onto the
#     unit square [0,1]^2 (everything else sits at 0,0): the glyph/decal channel.
#   - a second object, "RuneStone_Collider": a ~30-vertex convex hull of the un-weathered shape, for a MeshCollider.
#
# Budget: about 1.6k triangles for the visual mesh (limit ~3k).

import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Vector, noise

SEED = 1721
RING = 32              # points per horizontal ring (even; index 0 = front centre, RING/2 = back centre)
HEIGHT = 2.0           # above ground
BURY = 0.15            # below ground
SHOULDER = 1.70        # where the straight shaft ends and the rounded top begins
HALF_W = (0.46, 0.37)  # half width at the foot / at the shoulder
HALF_T = (0.18, 0.145) # half thickness at the foot / at the shoulder
SQUARENESS = 5.0       # superellipse exponent of the cross-section (2 = ellipse, large = box)
LEAN_X = 0.06          # sideways lean at the top (m)
LEAN_Y = 0.03          # backward lean at the top (m)
UV_METRES = 1.5

PANEL_COLS = 4         # panel spans ring points -PANEL_COLS..+PANEL_COLS around the front centre
PANEL_Z = (0.72, 1.52) # panel bottom/top (snapped to ring levels)
INSET_OUTER = 0.012    # groove's outer wall
INSET_FLOOR = 0.030    # groove floor width
INSET_INNER = 0.012    # groove's inner wall
GROOVE_DEPTH = 0.032
PANEL_DEPTH = 0.010


def out_path():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if argv:
        return os.path.abspath(argv[0])
    here = os.path.dirname(os.path.abspath(__file__))
    return os.path.join(os.path.dirname(here), "Assets", "Runic", "RuneStone.fbx")


def lerp(a, b, t):
    return a + (b - a) * t


def superellipse_ring(a, b, n=RING):
    """RING points round a superellipse of half-axes a (x) and b (y), evenly spaced by ARC LENGTH, starting at the
    front centre (0,-b) and running counter-clockwise seen from above (so faces built from it face outward)."""
    dense = []
    m = 720
    e = 2.0 / SQUARENESS
    for i in range(m):
        th = -math.pi / 2 + 2 * math.pi * i / m
        c, s = math.cos(th), math.sin(th)
        dense.append(Vector((a * math.copysign(abs(c) ** e, c), b * math.copysign(abs(s) ** e, s), 0.0)))
    cum = [0.0]
    for i in range(1, m + 1):
        cum.append(cum[-1] + (dense[i % m] - dense[i - 1]).length)
    total = cum[-1]
    pts, j = [], 0
    for k in range(n):
        target = total * k / n
        while cum[j + 1] < target:
            j += 1
        t = (target - cum[j]) / max(cum[j + 1] - cum[j], 1e-9)
        pts.append(dense[j].lerp(dense[(j + 1) % m], t))
    return pts, total


def shape_at(z):
    """Half width, half thickness and centre offset of the shaft at height z (before weathering)."""
    t = max(0.0, min(1.0, (z + BURY) / (SHOULDER + BURY)))
    bulge = 0.025 * math.sin(t * math.pi)            # a slight belly, as split stone has
    a = lerp(HALF_W[0], HALF_W[1], t) + bulge
    b = lerp(HALF_T[0], HALF_T[1], t) + bulge * 0.3
    h = max(0.0, z) / HEIGHT
    off = Vector((LEAN_X * h * h, LEAN_Y * h, 0.0))
    return a, b, off


def build_levels():
    zs = []
    shaft_steps = 15
    for i in range(shaft_steps + 1):
        zs.append(lerp(-BURY, SHOULDER, i / shaft_steps))
    return zs


def is_panel_point(k, z, margin=0):
    d = min(k, RING - k)
    return d <= PANEL_COLS + margin and PANEL_Z[0] - 0.13 * margin - 1e-6 <= z <= PANEL_Z[1] + 0.13 * margin + 1e-6


def main():
    random.seed(SEED)
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for me in list(bpy.data.meshes):
        bpy.data.meshes.remove(me)
    bpy.context.scene.unit_settings.system = 'METRIC'
    bpy.context.scene.unit_settings.scale_length = 1.0

    # Snap the panel's edges to ring levels so its boundary is a clean rectangle of quads.
    zs = build_levels()
    global PANEL_Z
    PANEL_Z = (min(zs, key=lambda z: abs(z - PANEL_Z[0])), min(zs, key=lambda z: abs(z - PANEL_Z[1])))

    # Chips: dents along the vertical edges and the top, never on the panel.
    chips = []
    for _ in range(14):
        side = random.choice((-1, 1))
        face = random.choice((-1, 1))
        z = random.uniform(-0.05, SHOULDER + 0.25)
        a, b, off = shape_at(min(z, SHOULDER))
        chips.append((Vector((side * a * 0.95, face * b * 0.9, z)) + off, random.uniform(0.08, 0.18), random.uniform(0.035, 0.08)))
    for _ in range(4):
        x = random.uniform(-0.3, 0.3)
        chips.append((Vector((x, random.uniform(-0.1, 0.1), HEIGHT - 0.05)), random.uniform(0.1, 0.18), random.uniform(0.03, 0.06)))

    def weather(p, k, z, fade):
        """Push a surface point in along its ring normal: smooth noise + chips. fade 0 = untouched (panel)."""
        if fade <= 0.0:
            return p
        a, b, off = shape_at(min(z, SHOULDER))
        local = p - off
        nrm = Vector((local.x / max(a * a, 1e-6), local.y / max(b * b, 1e-6), 0.0))
        if nrm.length < 1e-6:
            nrm = Vector((0, 0, 1))
        nrm.normalize()
        q = p * 3.1 + Vector((SEED * 0.01, 0.0, 0.0))
        n1 = noise.noise(q)                       # in [-1, 1]
        n2 = noise.noise(p * 9.0 + Vector((0, 5.3, 0)))
        d = 0.032 * n1 + 0.013 * n2
        # an irregular silhouette: each side wanders in and out on its own, slowly with height
        side = 1.0 if local.x >= 0 else -1.0
        d += 0.035 * noise.noise(Vector((z * 1.3, side * 4.0, 1.7))) * (abs(local.x) / a) ** 2
        # edges (where |x| and |y| are both near their extremes) weather harder
        edge = (abs(local.x) / a) ** 6 * (abs(local.y) / b) ** 2
        d -= 0.05 * edge * (0.6 + 0.4 * noise.noise(p * 5.0))
        for c, r, depth in chips:
            dist = (p - c).length
            if dist < r:
                d -= depth * (1.0 - dist / r) ** 2
        return p + nrm * d * fade

    bm = bmesh.new()
    ring_layer = bm.verts.layers.int.new("ring")
    level_layer = bm.verts.layers.int.new("level")

    rows = []
    for j, z in enumerate(zs):
        a, b, off = shape_at(z)
        pts, _ = superellipse_ring(a, b)
        row = []
        for k, p in enumerate(pts):
            p = Vector((p.x, p.y, z)) + off
            if is_panel_point(k, z):
                p.y = -b + off.y          # the carved face is dressed flat
                fade = 0.0
            elif is_panel_point(k, z, margin=1):
                fade = 0.35
            else:
                fade = 1.0
            if j == 0:
                fade *= 0.4               # the buried foot barely matters
            v = bm.verts.new(weather(p, k, z, fade))
            v[ring_layer] = k
            v[level_layer] = j
            row.append(v)
        rows.append(row)

    # The rounded, lop-sided top: rings that shrink and rise towards an off-centre crown.
    a_s, b_s, off_s = shape_at(SHOULDER)
    top_rings = 4
    crown_shift = 0.10
    for i in range(1, top_rings + 1):
        t = i / (top_rings + 1)
        ang = t * math.pi / 2
        s = math.cos(ang) ** 0.7
        pts, _ = superellipse_ring(a_s * s, b_s * (0.6 + 0.4 * s))
        row = []
        for k, p in enumerate(pts):
            base_z = SHOULDER + (HEIGHT - SHOULDER) * math.sin(ang)
            z = base_z + 0.06 * (p.x / a_s)          # one shoulder higher than the other
            q = Vector((p.x + crown_shift * t * 0.5, p.y, z)) + off_s + Vector((LEAN_X * t * 0.3, 0, 0))
            v = bm.verts.new(weather(q, k, SHOULDER, 1.0))
            v[ring_layer] = k
            v[level_layer] = len(rows)
            row.append(v)
        rows.append(row)
    crown = bm.verts.new(weather(Vector((crown_shift * 0.5 + LEAN_X * 0.3, 0.0, HEIGHT + 0.02)) + off_s, 0, SHOULDER, 0.6))
    crown[ring_layer] = -1
    crown[level_layer] = len(rows)
    a0, b0, off0 = shape_at(-BURY)
    foot = bm.verts.new(Vector((0.0, 0.0, -BURY)) + off0)
    foot[ring_layer] = -1
    foot[level_layer] = -1

    for j in range(len(rows) - 1):
        lo, hi = rows[j], rows[j + 1]
        for k in range(RING):
            k1 = (k + 1) % RING
            bm.faces.new((lo[k], lo[k1], hi[k1], hi[k]))
    top = rows[-1]
    for k in range(RING):
        bm.faces.new((top[k], top[(k + 1) % RING], crown))
    bottom = rows[0]
    for k in range(RING):
        bm.faces.new((bottom[(k + 1) % RING], bottom[k], foot))
    bm.faces.ensure_lookup_table()

    # ---- the carved panel: three insets (outer wall, groove floor, inner wall), then push in ----
    def panel_face(f):
        vs = f.verts
        if any(v[ring_layer] < 0 for v in vs):
            return False
        return all(is_panel_point(v[ring_layer], zs[v[level_layer]] if v[level_layer] < len(zs) else 99) for v in vs)

    region = [f for f in bm.faces if panel_face(f)]
    if not region:
        raise RuntimeError("no panel faces selected")
    w1 = bmesh.ops.inset_region(bm, faces=region, thickness=INSET_OUTER, depth=0.0, use_even_offset=True)["faces"]
    w2 = bmesh.ops.inset_region(bm, faces=region, thickness=INSET_FLOOR, depth=0.0, use_even_offset=True)["faces"]
    w3 = bmesh.ops.inset_region(bm, faces=region, thickness=INSET_INNER, depth=0.0, use_even_offset=True)["faces"]
    vw1 = {v for f in w1 for v in f.verts}
    vw2 = {v for f in w2 for v in f.verts}
    vw3 = {v for f in w3 for v in f.verts}
    vpanel = {v for f in region for v in f.verts}
    inward = Vector((0.0, 1.0, 0.0))
    for v in (vw1 & vw2) | (vw2 & vw3):
        v.co += inward * GROOVE_DEPTH
    for v in vpanel:
        v.co += inward * PANEL_DEPTH
    for f in bm.faces:
        f.material_index = 0
    for f in w1 + w2 + w3:
        f.material_index = 1
    for f in region:
        f.material_index = 2

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])

    # ---- UVs ----
    uv0 = bm.loops.layers.uv.new("UVMap")
    uv1 = bm.loops.layers.uv.new("PanelUV")
    # Arc length per ring point, measured from the BACK centre so the wrap seam hides at the back.
    arc_frac = [((k - RING // 2) % RING) / RING for k in range(RING)]
    perim_at = {}
    for j, z in enumerate(zs):
        a, b, _ = shape_at(z)
        perim_at[j] = superellipse_ring(a, b)[1]
    mean_perim = sum(perim_at.values()) / len(perim_at)

    px = [v.co.x for v in vpanel]
    pz = [v.co.z for v in vpanel]
    pminx, pmaxx, pminz, pmaxz = min(px), max(px), min(pz), max(pz)

    for f in bm.faces:
        if f.material_index != 0:
            # groove + panel: planar projection on the front plane, same world scale as the body's front
            for loop in f.loops:
                co = loop.vert.co
                loop[uv0].uv = (0.5 + co.x / UV_METRES, co.z / UV_METRES)
                if f.material_index == 2:
                    loop[uv1].uv = ((co.x - pminx) / (pmaxx - pminx), (co.z - pminz) / (pmaxz - pminz))
                else:
                    loop[uv1].uv = (0.0, 0.0)
            continue
        is_cap = any(l.vert[ring_layer] < 0 for l in f.loops)
        if is_cap:
            for loop in f.loops:
                co = loop.vert.co
                loop[uv0].uv = (co.x / UV_METRES + 0.5, co.y / UV_METRES + 0.5 + (2.0 if co.z > 1 else -2.0))
                loop[uv1].uv = (0.0, 0.0)
            continue
        us = []
        for loop in f.loops:
            k = loop.vert[ring_layer]
            us.append(arc_frac[k] if k >= 0 else 0.0)
        if max(us) - min(us) > 0.5:
            us = [u + 1.0 if u < 0.5 else u for u in us]
        for loop, u in zip(f.loops, us):
            co = loop.vert.co
            # body faces that ring-index wrap still get world scale: u * perimeter, v = height
            loop[uv0].uv = (u * mean_perim / UV_METRES, (co.z + BURY) / UV_METRES)
            loop[uv1].uv = (0.0, 0.0)
        # front faces read the front-plane projection, so body and panel textures line up across the rim
        if all(min(l.vert[ring_layer], RING - l.vert[ring_layer]) <= PANEL_COLS + 2 for l in f.loops):
            for loop in f.loops:
                co = loop.vert.co
                loop[uv0].uv = (0.5 + co.x / UV_METRES, co.z / UV_METRES)

    mesh = bpy.data.meshes.new("RuneStone")
    bm.to_mesh(mesh)
    tris = sum(len(f.verts) - 2 for f in bm.faces)
    counts = [0, 0, 0]
    for f in bm.faces:
        counts[f.material_index] += len(f.verts) - 2
    bm.free()
    for name in ("Stone", "Groove", "Panel"):
        mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
        mesh.materials.append(mat)
    obj = bpy.data.objects.new("RuneStone", mesh)
    bpy.context.scene.collection.objects.link(obj)
    for p in mesh.polygons:
        p.use_smooth = True

    # ---- collider: convex hull of the un-weathered shape ----
    cbm = bmesh.new()
    for z in (-BURY, 0.5, 1.2, SHOULDER):
        a, b, off = shape_at(z)
        pts, _ = superellipse_ring(a, b, 16)
        for p in pts[::2]:
            cbm.verts.new(Vector((p.x, p.y, z)) + off)
    cbm.verts.new(Vector((crown_shift * 0.5 + LEAN_X * 0.3, 0.0, HEIGHT)) + off_s)
    for x in (-0.5, 0.5):
        cbm.verts.new(Vector((a_s * 0.7 * x * 2 * 0.5, 0.0, SHOULDER + 0.2 + 0.06 * x)) + off_s)
    bmesh.ops.convex_hull(cbm, input=cbm.verts[:])
    for v in [v for v in cbm.verts if not v.link_faces]:
        cbm.verts.remove(v)
    bmesh.ops.recalc_face_normals(cbm, faces=cbm.faces[:])
    cmesh = bpy.data.meshes.new("RuneStone_Collider")
    cbm.to_mesh(cmesh)
    ctris = sum(len(f.verts) - 2 for f in cbm.faces)
    cverts = len(cbm.verts)
    cbm.free()
    cobj = bpy.data.objects.new("RuneStone_Collider", cmesh)
    bpy.context.scene.collection.objects.link(cobj)

    # ---- report + export ----
    lo = Vector((min(v.co.x for v in mesh.vertices), min(v.co.y for v in mesh.vertices), min(v.co.z for v in mesh.vertices)))
    hi = Vector((max(v.co.x for v in mesh.vertices), max(v.co.y for v in mesh.vertices), max(v.co.z for v in mesh.vertices)))
    size = hi - lo
    print(f"[runestone] verts {len(mesh.vertices)}, tris {tris} (stone {counts[0]}, groove {counts[1]}, panel {counts[2]}), "
          f"size W {size.x:.3f} x T {size.y:.3f} x H {size.z:.3f} m (above ground {hi.z:.3f}), "
          f"panel x {pminx:.3f}..{pmaxx:.3f} z {pminz:.3f}..{pmaxz:.3f}; collider {cverts} verts {ctris} tris")
    if tris > 3000:
        raise RuntimeError(f"triangle budget exceeded: {tris}")
    if min(counts) == 0:
        raise RuntimeError(f"an empty material slot: {counts}")

    path = out_path()
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    cobj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={'MESH'},
        apply_unit_scale=True,
        apply_scale_options='FBX_SCALE_ALL',   # Unity reads 1 unit = 1 m, root scale 1 (not 100)
        axis_forward='-Z',
        axis_up='Y',
        bake_space_transform=True,              # bake the Z-up -> Y-up turn INTO the vertices: no -90 deg root
        mesh_smooth_type='FACE',
        use_mesh_modifiers=False,
        use_tspace=False,
        use_custom_props=False,
        add_leaf_bones=False,
        bake_anim=False,
        path_mode='STRIP',
        embed_textures=False,
    )
    print(f"[runestone] exported {path} ({os.path.getsize(path)} bytes)")


main()
