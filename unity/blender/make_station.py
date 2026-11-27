# make_station.py - builds the Runic station and its 7 biome extensions procedurally and exports one FBX per model
# for the Unity bundle project (same conventions as make_runestone.py).
#
#   blender --background --factory-startup --python unity/blender/make_station.py -- [MODELS...] [--out DIR]
#           [--previews DIR] [--no-export]
#
#   MODELS     all (default) | station | ext2 .. ext8   (several allowed)
#   --out      FBX folder (default unity/Assets/Runic/Station)
#   --previews also render previews into DIR: <model>.png (3/4 view, placeholder clay colours), <model>_form.png
#              (flat-shaded with a wireframe overlay) and, when every model is built, lineup.png (all 8 with a 1.8 m
#              human silhouette). STAGE 1 (form) renders: the colours are slot markers, not the final look.
#   --no-export skip the FBX export (previews only)
#
#   --final DIR  render the stage-3 FINAL-LOOK previews into DIR: every slot dressed from station_materials.json
#              (vanilla donor albedo x tint, uv0 x _MainTex_ST, point filtering, donor normal map, emission), from the
#              reference textures in _ref/textures: <model>.png, station_slab_closeup.png, lineup.png, dusk.png
#   --icons DIR  render build-menu icon sources into DIR: <Name>.png per model, final look, transparent, 512 px
#              (tools/make_icons.py --station-ext makes the 128 px icons from them)
#   --free-geometry  do not pin the approved geometry (only for an approved re-model, see APPROVED GEOMETRY)
#
# APPROVED GEOMETRY: the owner approved the shapes as the FBX files in approved/v2 (2026-11-17). Every build adopts
# that geometry exactly (positions, polygons, slot per polygon, colliders) and only regenerates UV0 / SlotTag, so UV and
# material work can never move a vertex. The rebuilt mesh is matched polygon by polygon; boolean-carved polygons that
# came out differently are re-projected with their part's own box projection. Each model's line in the log says so.
# Why: mathutils.noise.noise_vector is not reproducible across Blender 5.3 processes (measured), so the approved run's
# jitter and slab weathering cannot be regenerated; this script now uses a deterministic noise_vec (noise.noise only).
#
# Run it through the RAM gate:  ~/valheim-testbed/heavy.sh 4G runic-blender blender --background --factory-startup \
#                                 --python unity/blender/make_station.py -- all --previews unity/previews/station
#
# CONVENTIONS (identical to make_runestone.py, so integration is the same path):
#   - Blender axes: Z up, the FRONT of every model faces -Y (the player stands at -Y), origin = ground level at the
#     footprint centre. The FBX export bakes the Z-up -> Y-up turn into the vertices (no -90 deg root), 1 unit = 1 m.
#   - Deterministic: fixed seed per model, noise.noise only (noise_vec); the approved geometry is pinned (see above).
#   - Material SLOTS, no textures, no shaders: the mod dresses each slot at runtime from a vanilla donor material
#     (VANILLA-PIECE-INTEROP-FACTS §8/§11):  Wood, Stone, Metal (iron), Cloth (hide/linen/leather/cord), Bone (antler,
#     wax), and the emissive glyph slot(s): "Glyph" on the extensions, "Glyph_Freyr" / "Glyph_Heimdall" / "Glyph_Tyr"
#     on the station (its slab has three aett-coloured bands of runes). A model only carries the slots it uses.
#   - Unity does NOT keep Blender's slot order for submeshes (BuildRunicBundle.cs, measured on the rune stone). So
#     every vertex carries its slot in UV1: UV1 = (slot index in this model's SLOTS list, 0). The bundle builder can
#     re-order submeshes by that tag (all vertices of a submesh carry the same value) instead of guessing by size.
#   - UV0 is world-scaled (1 UV unit = UV_METRES m), projected per part in the part's own frame so wood grain runs
#     along each plank/beam's long axis; cylinders and tubes unwrap round their axis. Tiles any vanilla texture.
#   - Rune glyphs are REAL carved V/U grooves (boolean cut from Core/Vfx/RuneGlyphs.cs strokes, parsed at run time)
#     on stone and wood; on cloth/hide they are thin raised "painted" strips. Both go in the Glyph slot.
#   - A second object "<Name>_Collider": a convex hull (< 255 tris) of the main volumes, for a convex MeshCollider.

import json
import math
import os
import random
import re
import sys

import bmesh
import bpy
from mathutils import Euler, Matrix, Vector, noise

UV_METRES = 1.5
HERE = os.path.dirname(os.path.abspath(__file__))
UNITY = os.path.dirname(HERE)
ROOT = os.path.dirname(UNITY)
GLYPH_SOURCE = os.path.join(ROOT, "Core", "Vfx", "RuneGlyphs.cs")

# ------------------------------------------------------------------------------------------------ glyph data

def load_runes():
    """Parse the 24 glyphs from RuneGlyphs.cs, so this script never drifts from the mod's own atlas."""
    runes = {}
    with open(GLYPH_SOURCE, encoding="utf-8") as fh:
        for line in fh:
            m = re.match(r"\s*/\*\s*(\w+)\s.*?\*/\s*new\[\]\s*\{(.*)\},?\s*$", line)
            if not m:
                continue
            strokes = []
            for inner in re.findall(r"new\[\]\s*\{\s*([0-9.f,\s]+?)\s*\}", m.group(2)):
                nums = [float(t.strip().rstrip("f")) for t in inner.split(",") if t.strip()]
                strokes.append([(nums[i], nums[i + 1]) for i in range(0, len(nums) - 1, 2)])
            runes[m.group(1)] = strokes
    if len(runes) != 24:
        raise RuntimeError(f"parsed {len(runes)} runes from {GLYPH_SOURCE}, expected 24")
    return runes


RUNES = load_runes()


def glyph_segments(name, cu, cv, cw, ch, ang=0.0):
    """2D segments of a rune drawn in a cw x ch cell centred at (cu, cv), rotated by ang (radians)."""
    ca, sa = math.cos(ang), math.sin(ang)
    out = []
    for line in RUNES[name]:
        pts = []
        for x, y in line:
            lu, lv = (x - 0.5) * cw, (0.5 - y) * ch
            pts.append((cu + lu * ca - lv * sa, cv + lu * sa + lv * ca))
        out.extend(zip(pts, pts[1:]))
    return out


# ------------------------------------------------------------------------------------------------ math helpers

def noise_vec(p):
    """A deterministic 3D noise vector. mathutils.noise.noise_vector is NOT reproducible across Blender 5.3 processes
    (measured: the same input returned different vectors in different runs); noise.noise is."""
    p = Vector(p)
    return Vector((noise.noise(p), noise.noise(p + Vector((31.7, 0.0, 0.0))), noise.noise(p + Vector((0.0, 57.3, 0.0)))))


def V(*a):
    return Vector(a if len(a) == 3 else a[0])


def mat_trs(loc=(0, 0, 0), rot=(0, 0, 0), order="XYZ"):
    m = Euler([math.radians(r) for r in rot], order).to_matrix().to_4x4()
    m.translation = Vector(loc)
    return m


def frame(origin, u, v):
    """Matrix whose local X=u, Y=v, Z=u x v (the outward normal), at origin."""
    u = Vector(u).normalized()
    v = Vector(v).normalized()
    n = u.cross(v).normalized()
    v = n.cross(u)
    m = Matrix((u, v, n)).transposed().to_4x4()
    m.translation = Vector(origin)
    return m


def beam_matrix(p0, p1, up=(0, 0, 1)):
    """Local X along p0->p1 (centred), local Z as close to `up` as possible. Returns (matrix, length)."""
    p0, p1, up = Vector(p0), Vector(p1), Vector(up)
    d = p1 - p0
    length = d.length
    x = d / length
    if abs(x.dot(up.normalized())) > 0.95:
        up = Vector((0, 1, 0)) if abs(x.y) < 0.9 else Vector((1, 0, 0))
    y = up.cross(x).normalized()
    z = x.cross(y)
    m = Matrix((x, y, z)).transposed().to_4x4()
    m.translation = (p0 + p1) / 2
    return m, length


def basis_x(x_axis, origin):
    """Local X along x_axis, local Y horizontal, at origin."""
    x = Vector(x_axis).normalized()
    y = Vector((0, 0, 1)).cross(x)
    y = y.normalized() if y.length > 1e-6 else Vector((0, 1, 0))
    z = x.cross(y)
    m = Matrix((x, y, z)).transposed().to_4x4()
    m.translation = Vector(origin)
    return m


def axis_matrix(p0, p1):
    """Local Z along p0->p1, origin at p0 (for lathe parts, which run along +Z). Returns (matrix, length)."""
    p0, p1 = Vector(p0), Vector(p1)
    d = p1 - p0
    q = Vector((0, 0, 1)).rotation_difference(d.normalized())
    m = q.to_matrix().to_4x4()
    m.translation = p0
    return m, d.length


# ------------------------------------------------------------------------------------------------ primitives
# Every primitive returns a fresh bmesh in LOCAL coordinates. Lathe/tube/torus fill their own "UVMap" (uv='keep');
# boxes, rocks and carved solids get a box projection in Model.add (uv='box').

def box(sx, sy, sz, bevel=0.012):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts:
        v.co = Vector((v.co.x * sx, v.co.y * sy, v.co.z * sz))
    b = min(bevel, 0.45 * min(sx, sy, sz))
    if b > 0.0005:
        bmesh.ops.bevel(bm, geom=bm.edges[:], offset=b, offset_type='OFFSET', segments=1, profile=0.5,
                        affect='EDGES', clamp_overlap=True)
    return bm


def prism(outline, z0, z1, bevel=0.0):
    """Extrude a 2D outline (counter-clockwise, in XY) from z0 to z1."""
    bm = bmesh.new()
    lo = [bm.verts.new((x, y, z0)) for x, y in outline]
    hi = [bm.verts.new((x, y, z1)) for x, y in outline]
    n = len(outline)
    bm.faces.new(list(reversed(lo)))
    bm.faces.new(hi)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((lo[i], lo[j], hi[j], hi[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    if bevel > 0:
        bmesh.ops.bevel(bm, geom=bm.edges[:], offset=bevel, offset_type='OFFSET', segments=1, profile=0.5,
                        affect='EDGES', clamp_overlap=True)
    return bm


def lathe(profile, segs, cap0=True, cap1=True, phase=0.0, rfun=None):
    """Revolve [(r, z), ...] round +Z. r == 0 makes a pole. rfun(i, k) may scale a ring point (irregular stumps)."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    rings = []
    for i, (r, z) in enumerate(profile):
        if r <= 1e-6:
            rings.append([bm.verts.new((0, 0, z))])
            continue
        ring = []
        for k in range(segs):
            a = phase + 2 * math.pi * k / segs
            s = rfun(i, k) if rfun else 1.0
            ring.append(bm.verts.new((r * s * math.cos(a), r * s * math.sin(a), z)))
        rings.append(ring)
    arc = []
    acc = 0.0
    for i in range(len(profile)):
        if i:
            dr = profile[i][0] - profile[i - 1][0]
            dz = profile[i][1] - profile[i - 1][1]
            acc += math.hypot(dr, dz)
        arc.append(acc)
    for i in range(len(rings) - 1):
        a, b = rings[i], rings[i + 1]
        rr = max(profile[i][0], profile[i + 1][0], 0.01)
        for k in range(segs):
            k1 = (k + 1) % segs
            if len(a) == 1:
                f = bm.faces.new((a[0], b[k], b[k1]))
                us = [((k + 0.5) / segs), k / segs, (k + 1) / segs]
                vs = [arc[i], arc[i + 1], arc[i + 1]]
            elif len(b) == 1:
                f = bm.faces.new((a[k], a[k1], b[0]))
                us = [k / segs, (k + 1) / segs, (k + 0.5) / segs]
                vs = [arc[i], arc[i], arc[i + 1]]
            else:
                f = bm.faces.new((a[k], a[k1], b[k1], b[k]))
                us = [k / segs, (k + 1) / segs, (k + 1) / segs, k / segs]
                vs = [arc[i], arc[i], arc[i + 1], arc[i + 1]]
            for loop, u, v in zip(f.loops, us, vs):
                loop[uv].uv = (v / UV_METRES, u * 2 * math.pi * rr / UV_METRES)   # U along the axis (grain), V round it
    if cap0 and len(rings[0]) > 1:
        f = bm.faces.new(list(reversed(rings[0])))
        for loop in f.loops:
            loop[uv].uv = (loop.vert.co.x / UV_METRES, loop.vert.co.y / UV_METRES)
    if cap1 and len(rings[-1]) > 1:
        f = bm.faces.new(rings[-1])
        for loop in f.loops:
            loop[uv].uv = (loop.vert.co.x / UV_METRES, loop.vert.co.y / UV_METRES + 0.37)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return bm


def cyl(r0, r1, h, segs, bevel=0.0, z0=0.0, cap0=True, cap1=True, phase=None, rfun=None):
    if phase is None:
        phase = math.pi / segs
    if bevel > 0:
        prof = [(r0 - bevel, z0), (r0, z0 + bevel), (r1, z0 + h - bevel), (r1 - bevel, z0 + h)]
    else:
        prof = [(r0, z0), (r1, z0 + h)]
    return lathe(prof, segs, cap0, cap1, phase, rfun)


def tube(points, radii, segs, cap0=True, cap1=True):
    """A swept tube through points with per-point radii (parallel-transport frames). radius 0 at an end = a point."""
    pts = [Vector(p) for p in points]
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    tangents = []
    for i in range(len(pts)):
        a = pts[max(i - 1, 0)]
        b = pts[min(i + 1, len(pts) - 1)]
        tangents.append((b - a).normalized())
    ref = Vector((0, 0, 1)) if abs(tangents[0].z) < 0.9 else Vector((1, 0, 0))
    nrm = tangents[0].cross(ref).normalized()
    rings, arcs, acc = [], [], 0.0
    for i, p in enumerate(pts):
        t = tangents[i]
        if i:
            acc += (p - pts[i - 1]).length
            nrm = (nrm - t * nrm.dot(t)).normalized()
        bnm = t.cross(nrm)
        r = radii[i]
        arcs.append(acc)
        if r <= 1e-6:
            rings.append([bm.verts.new(p)])
            continue
        ring = []
        for k in range(segs):
            a = 2 * math.pi * k / segs
            ring.append(bm.verts.new(p + (nrm * math.cos(a) + bnm * math.sin(a)) * r))
        rings.append(ring)
    rmax = max(radii)
    for i in range(len(rings) - 1):
        a, b = rings[i], rings[i + 1]
        for k in range(segs):
            k1 = (k + 1) % segs
            if len(a) == 1:
                f = bm.faces.new((a[0], b[k], b[k1]))
                us, vs = [k + 0.5, k, k + 1], [arcs[i], arcs[i + 1], arcs[i + 1]]
            elif len(b) == 1:
                f = bm.faces.new((a[k], a[k1], b[0]))
                us, vs = [k, k + 1, k + 0.5], [arcs[i], arcs[i], arcs[i + 1]]
            else:
                f = bm.faces.new((a[k], a[k1], b[k1], b[k]))
                us, vs = [k, k + 1, k + 1, k], [arcs[i], arcs[i], arcs[i + 1], arcs[i + 1]]
            for loop, u, v in zip(f.loops, us, vs):
                loop[uv].uv = (v / UV_METRES, u / segs * 2 * math.pi * rmax / UV_METRES)
    for ring, want in ((rings[0], cap0), (rings[-1], cap1)):
        if want and len(ring) > 2:
            f = bm.faces.new(ring)
            for loop in f.loops:
                loop[uv].uv = (0.1, 0.1)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return bm


def torus(R, r, n_major, n_minor, arc=2 * math.pi, squash=1.0):
    """Ring round +Z in the XY plane. squash scales the minor section along Z (flat bands)."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    closed = arc >= 2 * math.pi - 1e-6
    nm = n_major if closed else n_major + 1
    rings = []
    for i in range(nm):
        th = arc * i / n_major
        c, s = math.cos(th), math.sin(th)
        ring = []
        for k in range(n_minor):
            ph = 2 * math.pi * k / n_minor
            rr = R + r * math.cos(ph)
            ring.append(bm.verts.new((rr * c, rr * s, r * math.sin(ph) * squash)))
        rings.append(ring)
    for i in range(n_major if closed else n_major):
        a, b = rings[i], rings[(i + 1) % nm]
        for k in range(n_minor):
            k1 = (k + 1) % n_minor
            f = bm.faces.new((a[k], b[k], b[k1], a[k1]))
            for loop, (ii, kk) in zip(f.loops, ((i, k), (i + 1, k), (i + 1, k + 1), (i, k + 1))):
                loop[uv].uv = (arc * ii / n_major * R / UV_METRES, 2 * math.pi * kk / n_minor * r / UV_METRES)
    if not closed:
        bm.faces.new(list(reversed(rings[0])))
        bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return bm


def rock(sx, sy, sz, rng, subdiv=1, rough=0.25):
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=1.0)
    off = Vector((rng.uniform(-50, 50), rng.uniform(-50, 50), rng.uniform(-50, 50)))
    for v in bm.verts:
        d = 1.0 + rough * noise.noise(v.co * 1.7 + off)
        v.co = Vector((v.co.x * sx * d, v.co.y * sy * d, v.co.z * sz * d))
    return bm


def polar_disc(radius_fn, rings, sectors, thickness, wobble=0.0, seed_off=Vector()):
    """A thin closed sheet in the XY plane (front +Z), outline radius_fn(angle). wobble = out-of-plane noise."""
    bm = bmesh.new()
    t = thickness / 2
    def layer(z_sign):
        centre = bm.verts.new((0, 0, z_sign * t))
        grid = []
        for i in range(1, rings + 1):
            row = []
            for k in range(sectors):
                a = 2 * math.pi * k / sectors
                r = radius_fn(a) * i / rings
                p = Vector((r * math.cos(a), r * math.sin(a), 0))
                w = wobble * noise.noise(p * 3.0 + seed_off) * (i / rings)
                row.append(bm.verts.new((p.x, p.y, z_sign * t + w)))
            grid.append(row)
        return centre, grid
    cf, gf = layer(1)
    cb, gb = layer(-1)
    for c, g, flip in ((cf, gf, False), (cb, gb, True)):
        for k in range(sectors):
            k1 = (k + 1) % sectors
            vs = (c, g[0][k], g[0][k1])
            bm.faces.new(tuple(reversed(vs)) if flip else vs)
            for i in range(rings - 1):
                vs = (g[i][k], g[i + 1][k], g[i + 1][k1], g[i][k1])
                bm.faces.new(tuple(reversed(vs)) if flip else vs)
    for k in range(sectors):
        k1 = (k + 1) % sectors
        bm.faces.new((gf[-1][k], gb[-1][k], gb[-1][k1], gf[-1][k1]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return bm


# ------------------------------------------------------------------------------------------------ glyph geometry

# Carved-glyph bookkeeping for the "carved glow" UVs (see glyph_uvs): carve() and strips_into() register, per output
# bmesh, the surface planes and cut depths (carved) or the strip height (painted); Model.add picks them up.
GLOW_INFO = {}


def groove_cutter_into(bm, segs, width, depth, mat_index, lift=0.012):
    """Trapezoid-section prisms (one per segment) in a local frame whose +Z is the surface's outward normal and
    whose surface is z = 0. They are the boolean cutters of a carved rune: walls splay out like a chisel cut."""
    hw_s = width / 2
    hw_f = width * 0.2
    hw_t = hw_s + (hw_s - hw_f) * lift / depth
    for (u0, v0), (u1, v1) in segs:
        a, b = Vector((u0, v0, 0)), Vector((u1, v1, 0))
        d = b - a
        if d.length < 1e-6:
            continue
        d.normalize()
        n = Vector((-d.y, d.x, 0))
        ext = width * 0.45
        a2, b2 = a - d * ext, b + d * ext
        vs = []
        for p in (a2, b2):
            vs.append(bm.verts.new(p - n * hw_f + Vector((0, 0, -depth))))
            vs.append(bm.verts.new(p + n * hw_f + Vector((0, 0, -depth))))
            vs.append(bm.verts.new(p + n * hw_t + Vector((0, 0, lift))))
            vs.append(bm.verts.new(p - n * hw_t + Vector((0, 0, lift))))
        A, B = vs[:4], vs[4:]
        faces = [A[::-1], B]
        for i in range(4):
            j = (i + 1) % 4
            faces.append((A[i], A[j], B[j], B[i]))
        for fv in faces:
            f = bm.faces.new(fv)
            f.material_index = mat_index


def strips_into(bm, segs, width, thickness, embed=0.001):
    """Raised 'painted' rune strips on a surface z = 0 (local frame, +Z outward)."""
    prev = GLOW_INFO.get(id(bm))
    GLOW_INFO[id(bm)] = {"kind": "strip", "h": max(thickness, prev["h"]) if prev else thickness, "embed": embed}
    for (u0, v0), (u1, v1) in segs:
        a, b = Vector((u0, v0, 0)), Vector((u1, v1, 0))
        d = b - a
        if d.length < 1e-6:
            continue
        part = box(d.length + width, width, thickness, bevel=0.0)
        m = Matrix.Rotation(math.atan2(d.y, d.x), 4, 'Z')
        m.translation = (a + b) / 2 + Vector((0, 0, thickness / 2 - embed))
        bmesh.ops.transform(part, matrix=m, verts=part.verts[:])
        tmp = bpy.data.meshes.new("_strip")
        part.to_mesh(tmp)
        bm.from_mesh(tmp)
        bpy.data.meshes.remove(tmp)
        part.free()


def carve(solid, base_slot, cuts):
    """Boolean-carve rune grooves into `solid` (a closed bmesh, freed here).
    cuts: [(frame_matrix_in_solid_local, segments, width, depth, slot_name), ...].
    Returns (bmesh, [slot name per material index])."""
    glyph_slots = []
    cutter = bmesh.new()
    for fm, segs, width, depth, slot in cuts:
        if slot not in glyph_slots:
            glyph_slots.append(slot)
        tmp = bmesh.new()
        groove_cutter_into(tmp, segs, width, depth, glyph_slots.index(slot))
        bmesh.ops.transform(tmp, matrix=fm, verts=tmp.verts[:])
        me = bpy.data.meshes.new("_cut")
        tmp.to_mesh(me)
        cutter.from_mesh(me)
        bpy.data.meshes.remove(me)
        tmp.free()
    bmesh.ops.recalc_face_normals(cutter, faces=cutter.faces[:])

    me_s = bpy.data.meshes.new("_solid")
    solid.to_mesh(me_s)
    solid.free()
    me_s.materials.append(slot_material(base_slot))
    me_c = bpy.data.meshes.new("_cutter")
    cutter.to_mesh(me_c)
    cutter.free()
    for s in glyph_slots:
        me_c.materials.append(slot_material(s))
    o_s = bpy.data.objects.new("_solid", me_s)
    o_c = bpy.data.objects.new("_cutter", me_c)
    bpy.context.scene.collection.objects.link(o_s)
    bpy.context.scene.collection.objects.link(o_c)
    mod = o_s.modifiers.new("carve", 'BOOLEAN')
    mod.operation = 'DIFFERENCE'
    mod.object = o_c
    mod.solver = 'EXACT'
    mod.use_self = True
    mod.use_hole_tolerant = False
    mod.material_mode = 'TRANSFER'
    dg = bpy.context.evaluated_depsgraph_get()
    ev = o_s.evaluated_get(dg)
    me = ev.to_mesh()
    out = bmesh.new()
    out.from_mesh(me)
    names = [m.name if m else base_slot for m in me.materials]
    ev.to_mesh_clear()
    bpy.data.objects.remove(o_s)
    bpy.data.objects.remove(o_c)
    bpy.data.meshes.remove(me_s)
    bpy.data.meshes.remove(me_c)
    for l in list(out.loops.layers.uv):
        out.loops.layers.uv.remove(l)
    glyph_cuts = [(fm, depth) for fm, segs, width, depth, slot in cuts if slot.startswith("Glyph")]
    if glyph_cuts:
        GLOW_INFO[id(out)] = {"kind": "carve", "cuts": glyph_cuts}
    return out, names


# ------------------------------------------------------------------------------------------------ materials

SLOT_COLOURS = {   # STAGE-1 placeholder clay tones: slot markers only (stage 3 dresses them from vanilla donors)
    "Wood": (0.30, 0.18, 0.10), "Stone": (0.21, 0.21, 0.23), "Metal": (0.13, 0.13, 0.15),
    "Cloth": (0.70, 0.60, 0.44), "Bone": (0.82, 0.78, 0.66),
}
AETT_GLOW = {"Glyph_Freyr": (1.0, 0.70, 0.22), "Glyph_Heimdall": (0.30, 0.72, 1.0), "Glyph_Tyr": (0.95, 0.10, 0.18)}


def slot_material(name):
    mat = bpy.data.materials.get(name)
    if mat is None:
        mat = bpy.data.materials.new(name)
    return mat


# ------------------------------------------------------------------------------------------------ model builder

# The owner-approved geometry is pinned: shapes are approved as exported FBX files (approved/v2). A build copies every
# vertex position from that FBX onto the freshly built mesh after checking the topology is identical (same vertex
# count, the same polygons over the same vertex indices, the same slot per polygon). UVs, slots and the SlotTag channel
# are rebuilt by this script, so UV fixes never move a vertex. --free-geometry turns the lock off (for a re-model).
LOCK = {"dir": os.path.join(HERE, "approved", "v2"), "on": True}


def _strip_suffix(n):
    head, _, tail = n.rpartition(".")
    return head if head and tail.isdigit() else n


def approved_geometry(name):
    path = os.path.join(LOCK["dir"], name + ".fbx")
    if not LOCK["on"] or not os.path.exists(path):
        return None
    before_o, before_m, before_mat = set(bpy.data.objects), set(bpy.data.meshes), set(bpy.data.materials)
    bpy.ops.import_scene.fbx(filepath=path, axis_forward='-Z', axis_up='Y')
    bpy.context.view_layer.update()
    got = {}
    for o in [o for o in bpy.data.objects if o not in before_o]:
        if o.type == 'MESH':
            mw = o.matrix_world
            me = o.data
            got[_strip_suffix(o.name)] = {
                "co": [mw @ v.co for v in me.vertices],
                "polys": [tuple(pl.vertices) for pl in me.polygons],
                "slots": [_strip_suffix(me.materials[pl.material_index].name) if me.materials else "" for pl in me.polygons]}
        bpy.data.objects.remove(o, do_unlink=True)
    for me in [m for m in bpy.data.meshes if m not in before_m]:
        bpy.data.meshes.remove(me)
    for mat in [m for m in bpy.data.materials if m not in before_mat]:
        bpy.data.materials.remove(mat)
    return got


def adopt_approved(md, built, ref):
    """The approved FBX mesh (exact positions, polygons and slots) with this build's UV0 and SlotTag: UVs are copied
    polygon by polygon where the rebuilt polygon is identical, and re-projected with the part's own box projection
    where a boolean cut came out different (the carved slab / blank). Returns (mesh, polygons re-projected)."""
    if ref is None:
        raise RuntimeError(f"{md.name}: missing from the approved FBX")
    slot_ix = {n: i for i, n in enumerate(md.slots)}
    unknown = set(ref["slots"]) - set(slot_ix)
    if unknown or len(ref["co"]) != len(built.vertices):
        raise RuntimeError(f"{md.name}: the approved FBX does not fit this build (slots {unknown}, verts "
                           f"{len(ref['co'])} vs {len(built.vertices)}); use --free-geometry only for an approved re-model")
    me = bpy.data.meshes.new(md.name + "_approved")
    me.from_pydata([tuple(c) for c in ref["co"]], [], ref["polys"])
    for s_ in md.slots:
        me.materials.append(slot_material(s_))
    for pl, sn in zip(me.polygons, ref["slots"]):
        pl.material_index = slot_ix[sn]
    uv0 = me.uv_layers.new(name="UVMap")
    tag = me.uv_layers.new(name="SlotTag")
    buv = built.uv_layers["UVMap"].data
    bpolys = built.polygons
    parts = md.parts
    def part_of(vi):
        lo, hi = 0, len(parts) - 1
        while lo < hi:
            mid = (lo + hi + 1) // 2
            if parts[mid]["v0"] <= vi:
                lo = mid
            else:
                hi = mid - 1
        return parts[lo]
    redone = 0
    for i, pl in enumerate(me.polygons):
        same = i < len(bpolys) and tuple(bpolys[i].vertices) == tuple(pl.vertices)
        if same:
            for k in range(pl.loop_total):
                uv0.data[pl.loop_start + k].uv = buv[bpolys[i].loop_start + k].uv
        else:
            redone += 1
            prt = part_of(pl.vertices[0])
            inv = prt["m"].inverted()
            loc = [inv @ me.vertices[v].co for v in pl.vertices]
            nrm = (loc[1] - loc[0]).cross(loc[2] - loc[0])
            ax = max(range(3), key=lambda j: abs(nrm[j]))
            ua, va = sorted([j for j in range(3) if j != ax], key=lambda j: -prt["ext"][j])
            for k, c in enumerate(loc):
                uv0.data[pl.loop_start + k].uv = (c[ua] / UV_METRES + prt["uoff"].x, c[va] / UV_METRES + prt["uoff"].y)
        for k in range(pl.loop_total):
            tag.data[pl.loop_start + k].uv = (pl.material_index, 0.0)
    me.update()
    name = built.name
    bpy.data.meshes.remove(built)
    me.name = name
    return me, redone


def glyph_u(prt, co):
    """Carved-glow coordinate of a glyph vertex: 0 at the stone/wood face (the rim of the cut), 1 at the groove floor;
    for painted strips 0 at the cloth, 1 on the strip's top; 1 for solid emissive parts (crystals, coals, lens)."""
    g = prt.get("glow")
    if not g:
        return 1.0
    local = prt["m"].inverted() @ co
    if g["kind"] == "strip":
        return max(0.0, min(1.0, (local.z + g["embed"]) / g["h"]))
    best = None                      # the shallowest cut that is still deep enough for this vertex
    for fm, depth in g["cuts"]:
        d = -(fm.inverted() @ local).z
        if -0.003 <= d <= depth + 0.002 and (best is None or depth < best[1]):
            best = (max(0.0, min(1.0, d / depth)), depth)
    return best[0] if best else 1.0


def glyph_uvs(md, mesh):
    """UV0 of every Glyph-slot polygon = (carved-glow coordinate, 0.5). The glyph material samples its emission ramp
    with it (Custom/Piece reads _EmissionMap at uv0 x _MainTex_ST, ST = 1): a dark rim and walls, the light down in
    the cut. Only glyph-slot UVs change; no vertex moves."""
    parts = md.parts
    starts = [p["v0"] for p in parts]
    import bisect
    uv0 = mesh.uv_layers["UVMap"].data
    n = 0
    for pl in mesh.polygons:
        if not md.slots[pl.material_index].startswith("Glyph"):
            continue
        for li in range(pl.loop_start, pl.loop_start + pl.loop_total):
            vi = mesh.loops[li].vertex_index
            prt = parts[bisect.bisect_right(starts, vi) - 1]
            uv0[li].uv = (glyph_u(prt, mesh.vertices[vi].co), 0.5)
            n += 1
    if os.environ.get("STATION_COST"):
        us = [uv0[li].uv[0] for pl in mesh.polygons if md.slots[pl.material_index].startswith("Glyph")
              for li in range(pl.loop_start, pl.loop_start + pl.loop_total)]
        hist = [sum(1 for u in us if lo <= u < lo + 0.2 or (lo == 0.8 and u == 1.0)) for lo in (0, 0.2, 0.4, 0.6, 0.8)]
        print(f"[glyph-u] {md.name} loops {len(us)} histogram 0-0.2-0.4-0.6-0.8-1: {hist}")
    return n


class Model:
    def __init__(self, name, slots, seed, glow=(1.0, 0.7, 0.2)):
        self.name = name
        self.slots = list(slots)
        self.rng = random.Random(seed)
        self.noff = Vector((seed * 0.013, seed * 0.007, seed * 0.011))
        self.glow = glow
        self.bm = bmesh.new()
        self.uv = self.bm.loops.layers.uv.new("UVMap")
        self.tag = self.bm.loops.layers.uv.new("SlotTag")
        self.hull = []
        self.parts = []
        self.cost = {}

    def add(self, part, slot, m=None, uv=None, jitter=0.0, jfreq=3.0, hull=False, free=True):
        """Append a local-space part through matrix m. slot: a name, or a list of names per material_index."""
        m = m if m is not None else Matrix.Identity(4)
        names = [slot] if isinstance(slot, str) else list(slot)
        for n in names:
            if n not in self.slots:
                raise RuntimeError(f"{self.name}: slot {n} not declared")
        puv = part.loops.layers.uv.get("UVMap")
        if uv is None:
            uv = 'keep' if puv is not None else 'box'
        part.normal_update()
        cos = [v.co for v in part.verts]
        lo = Vector((min(c.x for c in cos), min(c.y for c in cos), min(c.z for c in cos)))
        hi = Vector((max(c.x for c in cos), max(c.y for c in cos), max(c.z for c in cos)))
        ext = hi - lo
        uoff = Vector((self.rng.random(), self.rng.random()))
        self.parts.append({"v0": len(self.bm.verts), "v1": len(self.bm.verts) + len(part.verts), "m": m.copy(),
                           "mode": uv, "ext": ext.copy(), "uoff": uoff.copy(), "glow": GLOW_INFO.pop(id(part), None)})
        vmap = {}
        for v in part.verts:
            p = m @ v.co
            if jitter > 0:
                d = noise_vec(p * jfreq + self.noff) * jitter
                if p.z < 0.004:
                    d.z = 0.0
                p = p + d
            if p.z < 0.0:
                p.z = 0.0          # nothing is buried: cut oblique beam ends at the ground
            vmap[v] = self.bm.verts.new(p)
        for f in part.faces:
            try:
                nf = self.bm.faces.new([vmap[v] for v in f.verts])
            except ValueError:
                continue
            nf.material_index = self.slots.index(names[min(f.material_index, len(names) - 1)])
            if uv == 'box':
                nrm = f.normal
                ax = max(range(3), key=lambda i: abs(nrm[i]))
                others = [i for i in range(3) if i != ax]
                others.sort(key=lambda i: -ext[i])
                ua, va = others
            for l, nl in zip(f.loops, nf.loops):
                if uv == 'keep':
                    nl[self.uv].uv = l[puv].uv + uoff
                else:
                    c = l.vert.co
                    nl[self.uv].uv = (c[ua] / UV_METRES + uoff.x, c[va] / UV_METRES + uoff.y)
                nl[self.tag].uv = (nf.material_index, 0.0)
        if os.environ.get("STATION_COST"):
            import inspect
            fr_ = inspect.stack()[1:4]
            where = ">".join(f"{f.function}:{f.lineno}" for f in fr_)
            self.cost[where] = self.cost.get(where, 0) + sum(len(f.verts) - 2 for f in part.faces)
        if hull:
            for x in (lo.x, hi.x):
                for y in (lo.y, hi.y):
                    for z in (lo.z, hi.z):
                        self.hull.append(m @ Vector((x, y, z)))
        if free:
            part.free()

    # ---- convenience parts ----
    def beam(self, p0, p1, w, h, slot="Wood", bevel=0.012, up=(0, 0, 1), jitter=0.004, hull=False):
        m, length = beam_matrix(p0, p1, up)
        self.add(box(length, w, h, bevel), slot, m, jitter=jitter, hull=hull)

    def block(self, centre, size, slot="Wood", rot=(0, 0, 0), bevel=0.012, jitter=0.004, hull=False):
        self.add(box(*size, bevel=bevel), slot, mat_trs(centre, rot), jitter=jitter, hull=hull)

    def rod(self, p0, p1, r0, r1=None, segs=8, slot="Wood", bevel=0.0, jitter=0.0, hull=False, caps=(True, True)):
        m, length = axis_matrix(p0, p1)
        self.add(cyl(r0, r0 if r1 is None else r1, length, segs, bevel=bevel, cap0=caps[0], cap1=caps[1]),
                 slot, m, jitter=jitter, hull=hull)

    def finish(self):
        bm = self.bm
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
        counts = [0] * len(self.slots)
        for f in bm.faces:
            counts[f.material_index] += len(f.verts) - 2
        tris = sum(counts)
        approved = approved_geometry(self.name)
        mesh = bpy.data.meshes.new(self.name)
        bm.to_mesh(mesh)
        bm.free()
        for s in self.slots:
            mesh.materials.append(slot_material(s))
        self.locked = None
        if approved is not None:
            mesh, self.locked = adopt_approved(self, mesh, approved.get(self.name))
            counts = [0] * len(self.slots)
            for pl in mesh.polygons:
                counts[pl.material_index] += pl.loop_total - 2
            tris = sum(counts)
        self.glyph_loops = glyph_uvs(self, mesh)
        for p in mesh.polygons:
            p.use_smooth = True
        mesh.set_sharp_from_angle(angle=math.radians(50))
        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.scene.collection.objects.link(obj)
        obj["glow"] = self.glow

        cbm = bmesh.new()
        for p in self.hull:
            cbm.verts.new(p)
        bmesh.ops.remove_doubles(cbm, verts=cbm.verts[:], dist=0.01)
        bmesh.ops.convex_hull(cbm, input=cbm.verts[:])
        for v in [v for v in cbm.verts if not v.link_faces]:
            cbm.verts.remove(v)
        bmesh.ops.dissolve_limit(cbm, angle_limit=math.radians(1.0), verts=cbm.verts[:], edges=cbm.edges[:])
        bmesh.ops.triangulate(cbm, faces=cbm.faces[:])
        bmesh.ops.recalc_face_normals(cbm, faces=cbm.faces[:])
        ctris = len(cbm.faces)
        cmesh = bpy.data.meshes.new(self.name + "_Collider")
        cbm.to_mesh(cmesh)
        cbm.free()
        if approved is not None and approved.get(self.name + "_Collider"):
            ref = approved[self.name + "_Collider"]
            bpy.data.meshes.remove(cmesh)
            cmesh = bpy.data.meshes.new(self.name + "_Collider")
            cmesh.from_pydata([tuple(c) for c in ref["co"]], [], ref["polys"])
            cmesh.update()
        cobj = bpy.data.objects.new(self.name + "_Collider", cmesh)
        bpy.context.scene.collection.objects.link(cobj)
        cobj.hide_render = True

        import hashlib
        geo = hashlib.md5()
        for v in mesh.vertices:
            geo.update(("%.5f %.5f %.5f;" % tuple(v.co)).encode())
        for poly in mesh.polygons:
            geo.update((" ".join(map(str, poly.vertices)) + "|%d;" % poly.material_index).encode())
        lk = "free (not locked)" if self.locked is None else f"= approved FBX geometry ({self.locked} carved polygons re-projected)"
        print(f"[geometry] {self.name} {geo.hexdigest()} verts {len(mesh.vertices)} polys {len(mesh.polygons)} {lk}")
        vs = mesh.vertices
        lo = Vector((min(v.co.x for v in vs), min(v.co.y for v in vs), min(v.co.z for v in vs)))
        hi = Vector((max(v.co.x for v in vs), max(v.co.y for v in vs), max(v.co.z for v in vs)))
        size = hi - lo
        info = {"name": self.name, "tris": tris, "verts": len(vs), "slots": dict(zip(self.slots, counts)),
                "size": (size.x, size.y, size.z), "min_z": lo.z, "collider_tris": ctris, "obj": obj, "col": cobj}
        print(f"[station] {self.name}: verts {len(vs)}, tris {tris} " +
              ", ".join(f"{s} {c}" for s, c in zip(self.slots, counts)) +
              f"; size W {size.x:.2f} x D {size.y:.2f} x H {size.z:.2f} m (min z {lo.z:.3f}); collider {ctris} tris")
        if os.environ.get("STATION_COST"):
            for k_, v_ in sorted(self.cost.items(), key=lambda kv: -kv[1])[:14]:
                print(f"[cost] {self.name} {v_:5d} {k_}")
        if 0 in counts:
            raise RuntimeError(f"{self.name}: an empty material slot: {dict(zip(self.slots, counts))}")
        if ctris > 255:
            raise RuntimeError(f"{self.name}: collider has {ctris} tris (> 255, Unity's convex limit)")
        return info


# ------------------------------------------------------------------------------------------------ shared props

def chisel(md, m, blade_len=0.13, handle_len=0.11, r=0.017, gouge=False):
    """A chisel along local +X: handle 0..handle_len (Wood), ferrule, blade (Metal). Axis at local z = 0."""
    md.add(cyl(r * 0.85, r, handle_len, 8, bevel=0.004), "Wood", m @ mat_trs((0, 0, 0), (0, 90, 0)))
    md.add(cyl(r * 1.08, r * 1.08, 0.018, 8), "Metal", m @ mat_trs((handle_len - 0.004, 0, 0), (0, 90, 0)))
    if gouge:
        md.add(cyl(r * 0.55, r * 0.45, blade_len, 6, cap1=True), "Metal",
               m @ mat_trs((handle_len + 0.012, 0, 0), (0, 90, 0)))
    else:
        md.add(box(blade_len, r * 1.6, 0.007, bevel=0.002), "Metal",
               m @ mat_trs((handle_len + 0.012 + blade_len / 2, 0, 0)))


def mallet(md, m, head_r=0.062, head_len=0.2, handle_len=0.36):
    """Mallet: head centred at local origin along local Y, handle along local -X. Leather grip near the end."""
    md.add(cyl(head_r, head_r * 0.96, head_len, 10, bevel=0.012, z0=-head_len / 2), "Wood",
           m @ mat_trs((0, 0, 0), (90, 0, 0)))
    md.add(cyl(0.021, 0.018, handle_len, 7, bevel=0.003), "Wood", m @ mat_trs((0, 0, 0), (0, -90, 0)))
    md.add(cyl(0.025, 0.025, 0.09, 7), "Cloth", m @ mat_trs((-handle_len + 0.11, 0, 0), (0, -90, 0)))


ANTLER_BEAM = [(0, 0, 0), (0.17, 0, 0.025), (0.36, 0.0, 0.085), (0.53, 0.0, 0.17), (0.66, 0, 0.28), (0.74, 0, 0.40)]
ANTLER_R = [0.034, 0.031, 0.027, 0.023, 0.018, 0.0]
ANTLER_TINES = [   # (beam point, path, base radius): brow, bez, trez, and the crown fork
    (0, [(0.05, -0.03, 0.07), (0.12, -0.05, 0.15), (0.22, -0.05, 0.19)], 0.020),
    (1, [(0.20, -0.01, 0.13), (0.25, -0.02, 0.22), (0.32, -0.02, 0.27)], 0.018),
    (3, [(0.56, 0.0, 0.29), (0.62, 0.01, 0.38), (0.69, 0.02, 0.43)], 0.016),
    (4, [(0.74, 0.0, 0.31), (0.82, 0.0, 0.33), (0.88, 0.0, 0.37)], 0.015),
]


def antler(md, m, scale=1.0):
    """A red-deer antler in its own frame (beam along local +X, tines rising along +Z), placed by matrix m."""
    sm = m @ Matrix.Diagonal((scale, scale, scale, 1.0))
    md.add(tube(ANTLER_BEAM, ANTLER_R, 7, cap0=True, cap1=False), "Bone", sm)
    for idx, pts, r0 in ANTLER_TINES:
        path = [Vector(ANTLER_BEAM[idx])] + [Vector(p) for p in pts]
        radii = [r0, r0 * 0.75, r0 * 0.5, 0.0][:len(path)]
        md.add(tube(path, radii, 5, cap0=False), "Bone", sm)
    md.add(torus(0.040, 0.012, 9, 4), "Bone", sm @ mat_trs((0.012, 0, 0), (0, 90, 0)))   # the burr


def antler_point(m, t, scale=1.0):
    """World point a fraction t (0..1) along the antler beam."""
    f = t * (len(ANTLER_BEAM) - 1)
    i = min(int(f), len(ANTLER_BEAM) - 2)
    p = Vector(ANTLER_BEAM[i]).lerp(Vector(ANTLER_BEAM[i + 1]), f - i)
    return m @ (p * scale)


def lashing(md, centre, axis, r, minor=0.007, turns=2, slot="Cloth"):
    m, _ = axis_matrix(centre, Vector(centre) + Vector(axis))
    for i in range(turns):
        md.add(torus(r, minor, 8, 3), slot, m @ mat_trs((0, 0, (i - (turns - 1) / 2) * minor * 2.0)))


# ------------------------------------------------------------------------------------------------ the station

# ------------------------------------------------------------------------------------------------ detail kit (v2)
# The pieces that make a model look hand-made instead of primitive: hewn timbers with uneven saw cuts and end-grain
# rings, rivets and nails, carved curl finials, knotwork bands, and the small props that give each model a silhouette.

def end_grain(bm, face, step, rings=2, depth=0.004):
    """Inset a cut end face into concentric rings (end grain). The original face stays as the heart."""
    for i in range(rings):
        bmesh.ops.inset_individual(bm, faces=[face], thickness=step, depth=-depth if i % 2 == 0 else depth * 0.5,
                                   use_even_offset=True)


def cap_faces(bm, min_verts=5):
    return [f for f in bm.faces if len(f.verts) >= min_verts]


def timber(length, w, h, rng, rings=4, warp=0.0, taper=0.0, facet=0.0, end_skew=0.0, grain=(False, False),
           chamfer=0.2):
    """A hand-hewn timber along local X (centred): chamfered 8-sided section, bowed by `warp`, narrowing by `taper`,
    adze facets (`facet` = per-vertex in/out fraction), skewed saw cuts at the ends (`end_skew` m) and optional
    end-grain rings on either end."""
    bm = bmesh.new()
    c = min(w, h) * chamfer
    sec = [(w / 2, h / 2 - c), (w / 2 - c, h / 2), (-(w / 2 - c), h / 2), (-w / 2, h / 2 - c),
           (-w / 2, -(h / 2 - c)), (-(w / 2 - c), -h / 2), (w / 2 - c, -h / 2), (w / 2, -(h / 2 - c))]
    planes = [(rng.uniform(-1, 1) * end_skew / max(w, 1e-3), rng.uniform(-1, 1) * end_skew / max(h, 1e-3))
              for _ in range(2)]
    wy, wz = rng.uniform(-0.5, 0.5) * warp, warp * rng.choice((-1, 1))
    rows = []
    for i in range(rings):
        t = i / (rings - 1)
        x = -length / 2 + length * t
        s = 1 - taper * t
        by, bz = wy * math.sin(math.pi * t), wz * math.sin(math.pi * t)
        row = []
        end = i in (0, rings - 1)
        for (y, z) in sec:
            f = 1 + rng.uniform(-facet, facet)
            yy, zz = y * s * f + by, z * s * f + bz
            if end:
                a, b = planes[0 if i == 0 else 1]
                xx = x + a * (yy - by) + b * (zz - bz)
            else:
                xx = x + rng.uniform(-0.03, 0.03) * length / (rings - 1)
            row.append(bm.verts.new((xx, yy, zz)))
        rows.append(row)
    for i in range(rings - 1):
        for k in range(8):
            k1 = (k + 1) % 8
            bm.faces.new((rows[i][k], rows[i][k1], rows[i + 1][k1], rows[i + 1][k]))
    caps = [bm.faces.new(list(reversed(rows[0]))), bm.faces.new(rows[-1])]
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    for cap, g in zip(caps, grain):
        if g:
            end_grain(bm, cap, min(w, h) * 0.15, 2, min(w, h) * 0.04)
    return bm


def log_part(r, length, segs=8, grain=(True, True), rfun=None):
    bm = cyl(r, r * 0.96, length, segs, rfun=rfun)
    caps = sorted(cap_faces(bm), key=lambda f: f.calc_center_median().z)
    for cap, g in zip(caps, grain):
        if g:
            end_grain(bm, cap, r * 0.28, 2, r * 0.08)
    return bm


def rivet(md, pos, normal, r=0.009, slot="Metal"):
    m, _ = axis_matrix(pos, Vector(pos) + Vector(normal))
    md.add(lathe([(r, -0.002), (r * 0.8, r * 0.45), (0, r * 0.7)], 5, cap0=False), slot, m)


def curl(md, base, fwd, up, size, r, slot="Wood", turns=1.15, segs=6, n=10, jitter=0.0):
    """A carved scroll/crook end: starts along `fwd` at `base`, rolls over towards `up` and spirals in."""
    base, fwd, up = Vector(base), Vector(fwd).normalized(), Vector(up).normalized()
    pts, radii = [], []
    for i in range(n):
        t = i / (n - 1)
        th = turns * 2 * math.pi * t
        R = size * (1 - 0.55 * t)
        pts.append(base + fwd * (R * math.sin(th)) + up * (R * (1 - math.cos(th))))
        radii.append(r * (1 - 0.45 * t))
    md.add(tube(pts, radii, segs, cap0=False, cap1=True), slot, jitter=jitter)


def knot_segments(u0, u1, v, hgt, period, border=True):
    """A two-strand plait (zigzags in opposite phase) between two border lines: Norse interlace at game distance."""
    n = max(2, round((u1 - u0) / period))
    per = (u1 - u0) / n
    segs = []
    for phase in (0, 1):
        pts = []
        for i in range(2 * n + 1):
            u = u0 + per * i / 2
            s = 1 if (i + phase) % 2 == 0 else -1
            pts.append((u, v + s * hgt * 0.32))
        segs += list(zip(pts, pts[1:]))
    if border:
        segs += [((u0, v + hgt / 2), (u1, v + hgt / 2)), ((u0, v - hgt / 2), (u1, v - hgt / 2))]
    return segs


def relief(md, m, segs, width, height, slot):
    """Raised relief carving (knotwork, borders) on a surface: frame m has +Z outward, the surface at z = 0."""
    sb = bmesh.new()
    strips_into(sb, segs, width, height, embed=0.002)
    md.add(sb, slot, m)


def rect_segments(u0, v0, u1, v1):
    return [((u0, v0), (u1, v0)), ((u1, v0), (u1, v1)), ((u1, v1), (u0, v1)), ((u0, v1), (u0, v0))]


def pouch(md, m, s=0.06, seed=3):
    md.add(rock(s, s * 0.85, s * 1.05, random.Random(seed), 2, 0.12), "Cloth", m)
    md.add(lathe([(s * 0.38, s * 0.8), (s * 0.24, s * 1.15), (s * 0.42, s * 1.4), (0, s * 1.35)], 6, cap0=False),
           "Cloth", m)
    md.add(torus(s * 0.27, s * 0.06, 8, 3), "Cloth", m @ mat_trs((0, 0, s * 1.12)))


def bucket(md, m, r=0.13, h=0.24, fill=None, fill_slot="Stone", handle=True):
    md.add(lathe([(r * 0.84, 0.0), (r, h), (r * 0.9, h), (r * 0.75, 0.03), (0, 0.03)], 10, cap0=True, cap1=False),
           "Wood", m)
    for z in (0.045, h - 0.04):
        rr = r * 0.84 + (r - r * 0.84) * z / h + 0.004
        md.add(cyl(rr, rr + 0.002, 0.022, 10, z0=z - 0.011, cap0=False, cap1=False), "Metal", m)
    if fill is not None:
        rr = r * 0.75 + (r * 0.9 - r * 0.75) * (fill - 0.03) / (h - 0.03)
        md.add(cyl(rr, rr, 0.01, 10, z0=fill - 0.01), fill_slot, m)
    if handle:
        pts = [(r + 0.005, 0, h - 0.04), (r * 0.9, 0, h + 0.08), (0, 0, h + 0.13), (-r * 0.9, 0, h + 0.08),
               (-r - 0.005, 0, h - 0.04)]
        md.add(tube([m @ Vector(p) for p in pts], [0.006] * 5, 4), "Metal")


def rope_coil(md, m, R=0.11, r=0.012, turns=3):
    for i in range(turns):
        md.add(torus(R - i * 0.004, r, 12, 3), "Cloth", m @ mat_trs((0, 0, i * r * 1.6), (0, 0, i * 25)))


def chain(md, top, n=6, link=0.028, r=0.005):
    for i in range(n):
        md.add(torus(link * 0.5, r, 6, 3, squash=1.0), "Metal",
               mat_trs(Vector(top) + Vector((0, 0, -i * link * 0.82)), (90, 0, 90 * (i % 2))))


def bone(md, p0, p1, r=0.018, slot="Bone"):
    p0, p1 = Vector(p0), Vector(p1)
    md.add(tube([p0, p0.lerp(p1, 0.5), p1], [r, r * 0.75, r], 6), slot)
    rng = random.Random(int(p0.x * 1000) + 7)
    for p in (p0, p1):
        md.add(rock(r * 1.7, r * 1.4, r * 1.3, rng, 1, 0.15), slot, mat_trs(p))


def candle(md, pos, h=0.10, r=0.024, flame="Glyph"):
    md.add(cyl(r, r * 0.95, h, 8, bevel=0.004), "Bone", mat_trs(pos))
    md.add(torus(r * 0.8, r * 0.3, 6, 3), "Bone", mat_trs(Vector(pos) + Vector((0, 0, h - 0.004))))   # wax lip
    md.add(lathe([(0, 0), (r * 0.5, 0.014), (r * 0.28, 0.03), (0, 0.05)], 6), flame,
           mat_trs(Vector(pos) + Vector((0, 0, h + 0.008))))


def chips(md, rng, centre, spread, n, size=(0.010, 0.022), z=0.0, slot="Stone", flat=0.45):
    for _ in range(n):
        a = rng.uniform(0, 2 * math.pi)
        d = spread * math.sqrt(rng.random())
        s = rng.uniform(*size)
        p = Vector(centre) + Vector((math.cos(a) * d * 1.3, math.sin(a) * d, z + s * flat * 0.4))
        md.add(rock(s * 1.3, s, s * flat, rng, 1, 0.3), slot, mat_trs(p, (0, 0, rng.uniform(0, 180))))


def wood_chips(md, rng, centre, spread, n, z=0.0):
    for _ in range(n):
        a = rng.uniform(0, 2 * math.pi)
        d = spread * math.sqrt(rng.random())
        p = Vector(centre) + Vector((math.cos(a) * d * 1.2, math.sin(a) * d, z + 0.003))
        md.add(box(rng.uniform(0.03, 0.06), rng.uniform(0.012, 0.022), 0.006, bevel=0.0), "Wood",
               mat_trs(p, (rng.uniform(-8, 8), rng.uniform(-8, 8), rng.uniform(0, 180))))


def strap(md, p0, p1, w=0.04, t=0.006, normal=(0, 0, 1), rivets=2, slot="Metal"):
    """A flat iron strap from p0 to p1 lying on a surface whose outward normal is `normal`, with rivets."""
    p0, p1, nrm = Vector(p0), Vector(p1), Vector(normal).normalized()
    m, length = beam_matrix(p0 + nrm * (t / 2), p1 + nrm * (t / 2), up=nrm)
    md.add(box(length, w, t, bevel=0.0), slot, m)
    for i in range(rivets):
        f = (i + 0.5) / rivets
        rivet(md, p0.lerp(p1, f) + nrm * t, nrm, r=w * 0.22)


# ------------------------------------------------------------------------------------------------ the station

STATION_SLOTS = ["Wood", "Stone", "Metal", "Cloth", "Bone", "Glyph_Freyr", "Glyph_Heimdall", "Glyph_Tyr"]
TOP_Z = 0.92


def rough_slab(outline, y0, y1, chips_, noise_amp, seed_off, bevel=0.03, z_keep=0.62, bands=3):
    """A stone slab from an XZ outline: flat dressed front at y0, rough split back and sides."""
    dense = []
    for i, (x0, z0) in enumerate(outline):
        x1, z1 = outline[(i + 1) % len(outline)]
        n = max(1, int(math.hypot(x1 - x0, z1 - z0) / 0.085))
        for k in range(n):
            dense.append((x0 + (x1 - x0) * k / n, z0 + (z1 - z0) * k / n))
    cx_ = sum(p[0] for p in outline) / len(outline)
    cz_ = sum(p[1] for p in outline) / len(outline)
    pts = []
    for x, z in dense:
        if z > z_keep:
            q = Vector((x * 2.4, z * 2.4, seed_off))
            dx, dz = x - cx_, z - cz_
            ln = math.hypot(dx, dz)
            d = noise_amp * noise.noise(q) + noise_amp * 0.45 * noise.noise(q * 3.3 + Vector((5, 0, 0)))
            for chx, chz, chr_, depth in chips_:
                dd = math.hypot(x - chx, z - chz)
                if dd < chr_:
                    d -= depth * (1 - dd / chr_) ** 0.7
            x += dx / ln * d
            z += dz / ln * d
        pts.append((x, z))
    bm = bmesh.new()
    layers = []
    for j in range(bands + 1):
        y = y0 + (y1 - y0) * j / bands
        layers.append([bm.verts.new((x, y, z)) for x, z in pts])
    bm.faces.new(layers[0])
    bm.faces.new(list(reversed(layers[-1])))
    n = len(pts)
    for j in range(bands):
        a, b = layers[j], layers[j + 1]
        for i in range(n):
            i1 = (i + 1) % n
            bm.faces.new((a[i], b[i], b[i1], a[i1]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bmesh.ops.bevel(bm, geom=[e for e in bm.edges if all(abs(v.co.y - y0) < 1e-6 for v in e.verts)],
                    offset=bevel, offset_type='OFFSET', segments=1, profile=0.5, affect='EDGES', clamp_overlap=True)
    for v in bm.verts:
        if abs(v.co.y - y0) < 1e-5 or v.co.z < z_keep:
            continue
        p = v.co
        d = noise_vec(p * 3.2 + Vector((3.1, seed_off, 0))) * noise_amp
        back = 1.0 if p.y > y1 - 0.01 else 0.4
        v.co = p + Vector((d.x, abs(d.y) * 1.4 * back, d.z))
    return bm


def build_station():
    md = Model("Runic_Station", STATION_SLOTS, 5101)
    rng = md.rng
    TZ = TOP_Z
    pt = 0.10

    # ---- the slab: tall, heavy, a broken rough top, three bold aett bands in a carved frame ----
    SX, SY0, SY1 = 0.10, 0.246, 0.446
    HW = 0.56
    outline = [(-HW, 0.58), (HW, 0.58), (HW + 0.012, 1.15), (HW - 0.004, 1.55), (HW - 0.01, 1.80), (HW - 0.05, 1.91),
               (HW - 0.13, 1.97), (0.30, 1.99), (0.17, 2.04), (0.02, 2.00), (-0.12, 2.06), (-0.27, 2.03),
               (-0.40, 1.98), (-0.49, 1.92), (-HW + 0.005, 1.84), (-HW - 0.012, 1.40)]
    outline = [(SX + x, z) for x, z in outline]
    chips_ = [(SX + 0.50, 1.95, 0.10, 0.06), (SX - 0.57, 1.32, 0.09, 0.035), (SX - 0.24, 2.06, 0.10, 0.045),
              (SX + 0.58, 0.95, 0.07, 0.03), (SX + 0.14, 2.04, 0.07, 0.035), (SX - 0.50, 1.95, 0.07, 0.04)]
    sbm = rough_slab(outline, SY0, SY1, chips_, 0.03, 0.7, bands=2)
    face = frame((SX, SY0, 0.0), (1, 0, 0), (0, 0, 1))      # u = +X, v = +Z, normal = -Y
    cols = [(-0.33, "Glyph_Freyr", ["Fehu", "Thurisaz", "Kenaz", "Uruz", "Raidho"]),
            (0.0, "Glyph_Heimdall", ["Isa", "Eihwaz", "Nauthiz", "Hagalaz", "Jera"]),
            (0.33, "Glyph_Tyr", ["Tiwaz", "Berkano", "Laguz", "Ehwaz", "Mannaz"])]
    rows = [1.67, 1.51, 1.35, 1.19, 1.03]
    cuts = []
    for cu, slot, names in cols:
        segs = []
        for name, cv in zip(names, rows):
            segs += glyph_segments(name, cu, cv, 0.115, 0.14)
        cuts.append((face, segs, 0.026, 0.020, slot))
    cuts.append((face, [((-0.165, 0.97), (-0.165, 1.74))], 0.016, 0.012, "Glyph_Freyr"))
    cuts.append((face, [((0.165, 0.97), (0.165, 1.74))], 0.016, 0.012, "Glyph_Tyr"))
    frame_segs = [((-0.47, 0.95), (-0.47, 1.77)), ((0.47, 0.95), (0.47, 1.77)), ((-0.47, 1.77), (0.47, 1.77))]
    cuts.append((face, frame_segs, 0.013, 0.009, "Stone"))
    carved, names = carve(sbm, "Stone", cuts)
    md.add(carved, names, hull=True)
    relief(md, face, knot_segments(-0.40, 0.40, 1.825, 0.05, 0.10), 0.014, 0.006, "Stone")

    # ---- bench top: thick irregular planks, the back one split round the slab's slot ----
    def plank(x0, x1, y0, y1, grain=(True, True), skew=0.03):
        th = pt + rng.uniform(-0.008, 0.004)
        md.add(timber(x1 - x0, y1 - y0, th, rng, rings=5, warp=0.006, facet=0.015, end_skew=skew, grain=grain,
                      chamfer=0.14), "Wood", mat_trs(((x0 + x1) / 2, (y0 + y1) / 2, TZ - th / 2),
                                                     (rng.uniform(-0.4, 0.4), 0, rng.uniform(-0.4, 0.4))),
               jitter=0.004, hull=True)
    plank(-1.02 + rng.uniform(0, 0.03), 1.0 + rng.uniform(0, 0.03), -0.50, -0.17)
    plank(-1.0 - rng.uniform(0, 0.03), 1.02 - rng.uniform(0, 0.03), -0.163, 0.160)
    by0, by1 = 0.167, 0.50
    slot_l, slot_r = SX - HW - 0.015, SX + HW + 0.015
    plank(-1.01, slot_l, by0, by1, grain=(True, False), skew=0.0)
    plank(slot_r, 1.01, by0, by1, grain=(False, True), skew=0.0)
    md.add(timber(slot_r - slot_l, SY0 - 0.006 - by0, pt, rng, rings=3, chamfer=0.12), "Wood",
           mat_trs((SX, (by0 + SY0 - 0.006) / 2, TZ - pt / 2)))
    md.add(timber(slot_r - slot_l, by1 - SY1 - 0.006, pt, rng, rings=3, chamfer=0.12), "Wood",
           mat_trs((SX, (SY1 + 0.006 + by1) / 2, TZ - pt / 2)))
    for x in (-0.80, 0.80):          # nails over the legs
        for y in (-0.42, -0.25, -0.08, 0.08, 0.24, 0.42):
            rivet(md, (x + rng.uniform(-0.02, 0.02), y, TZ - 0.001), (0, 0, 1), r=0.010)

    # ---- splayed legs, aprons, pegged stretchers with through-tenons ----
    leg_top = TZ - pt
    for sx in (-1, 1):
        for sy in (-1, 1):
            top = Vector((sx * 0.80, sy * 0.33, leg_top + 0.01))
            foot = Vector((sx * 0.885, sy * 0.395, 0.0))
            md.add(timber((top - foot).length, 0.16, 0.15, rng, rings=4, facet=0.05, warp=0.012, taper=-0.08,
                          chamfer=0.22), "Wood", beam_matrix(foot, top, up=(1, 0, 0))[0], jitter=0.004)
    md.add(timber(1.46, 0.06, 0.14, rng, rings=3, chamfer=0.12), "Wood", mat_trs((0, -0.34, leg_top - 0.07)))
    relief(md, frame((0, -0.37, leg_top - 0.07), (1, 0, 0), (0, 0, 1)), knot_segments(-0.66, 0.66, 0.0, 0.10, 0.13),
           0.016, 0.006, "Wood")
    for sx in (-1, 1):
        md.add(timber(0.62, 0.06, 0.13, rng, rings=3, chamfer=0.15), "Wood",
               mat_trs((sx * 0.80, 0, leg_top - 0.065), (0, 0, 90)))
        x = sx * 0.862
        md.add(timber(0.98, 0.07, 0.09, rng, rings=4, facet=0.04, end_skew=0.02, grain=(True, True)), "Wood",
               mat_trs((x, 0, 0.22), (0, 0, 90)), jitter=0.003)
        for sy in (-1, 1):
            md.rod((x, sy * 0.45, 0.17), (x, sy * 0.45, 0.285), 0.013, segs=6)          # pegs through tenons
    md.add(timber(1.92, 0.075, 0.09, rng, rings=5, facet=0.04, warp=0.01, end_skew=0.02, grain=(True, True)),
           "Wood", mat_trs((0, 0, 0.31)), jitter=0.003)
    for sx in (-1, 1):
        md.rod((sx * 0.92, 0, 0.255), (sx * 0.92, 0, 0.375), 0.012, segs=6)
    md.add(timber(1.66, 0.14, 0.10, rng, rings=4, facet=0.03, chamfer=0.15), "Wood",
           mat_trs((0, (SY0 + SY1) / 2, 0.53)))                                            # slab cradle
    # iron: corner straps folded over the front edge, cleats holding the slab
    for sx in (-1, 1):
        x = sx * 0.95
        strap(md, (x, -0.50, TZ), (x, -0.36, TZ), normal=(0, 0, 1), rivets=2)
        strap(md, (x, -0.50, TZ - 0.01), (x, -0.50, TZ - 0.09), normal=(0, -1, 0), rivets=1)
    for x in (SX - HW + 0.10, SX + HW - 0.10):
        md.block((x, SY0 - 0.004, TZ + 0.06), (0.05, 0.012, 0.13), "Metal", bevel=0.0, jitter=0)
        md.block((x, SY0 - 0.04, TZ + 0.004), (0.05, 0.08, 0.01), "Metal", bevel=0.0, jitter=0)
        rivet(md, (x, SY0 - 0.01, TZ + 0.10), (0, -1, 0))
        rivet(md, (x, SY0 - 0.06, TZ + 0.009), (0, 0, 1))

    # ---- tools and clutter on the top ----
    mallet(md, mat_trs((-0.76, -0.04, TZ + 0.058), (0, -6, 105)))
    # a rasp
    md.add(box(0.22, 0.028, 0.008, bevel=0.0), "Metal", mat_trs((-0.42, -0.40, TZ + 0.004), (0, 0, 14)))
    md.add(cyl(0.016, 0.014, 0.11, 7), "Wood", mat_trs((-0.42, -0.40, TZ + 0.016), (0, 0, 14)) @
           mat_trs((-0.11, 0, 0), (0, -90, 0)))
    chisel(md, mat_trs((-0.30, -0.18, TZ + 0.015), (0, 3, 40)))
    # leather tool roll, unrolled, three tools in its pockets, the rolled end and a tie
    rm = mat_trs((0.05, -0.31, TZ), (0, 0, -6))
    md.add(box(0.42, 0.21, 0.006, bevel=0.0), "Cloth", rm @ mat_trs((0, 0, 0.003)), jitter=0.002)
    md.add(cyl(0.03, 0.03, 0.21, 8, z0=-0.105), "Cloth", rm @ mat_trs((0.23, 0, 0.028), (90, 0, 0)))
    for i, xo in enumerate((-0.14, -0.06, 0.02, 0.10)):
        md.add(box(0.06, 0.09, 0.014, bevel=0.003), "Cloth", rm @ mat_trs((xo, 0.05, 0.010)))
        if i < 3:
            chisel(md, rm @ mat_trs((xo, -0.08, 0.02), (0, 0, 90)), blade_len=0.08 + 0.02 * i, gouge=(i == 1))
    md.add(box(0.03, 0.18, 0.004, bevel=0.0), "Cloth", rm @ mat_trs((-0.17, -0.18, 0.002), (0, 0, 25)))
    # stone chips and flakes in front of the slab and across the top
    chips(md, rng, (SX, 0.12, TZ), 0.38, 22)
    # candles on an iron dish
    cx, cy = 0.86, 0.17
    md.add(cyl(0.075, 0.072, 0.014, 10, bevel=0.004), "Metal", mat_trs((cx, cy, TZ - 0.002)))
    md.add(torus(0.025, 0.006, 8, 4), "Metal", mat_trs((cx + 0.095, cy, TZ + 0.008), (90, 0, 0)))
    candle(md, (cx - 0.02, cy + 0.01, TZ + 0.010), 0.13, 0.026, "Glyph_Freyr")
    candle(md, (cx + 0.035, cy - 0.025, TZ + 0.010), 0.07, 0.02, "Glyph_Freyr")
    # slate tablets
    for i in range(3):
        md.add(rock(0.12, 0.08, 0.011, rng, 1, 0.05), "Stone",
               mat_trs((0.50 + rng.uniform(-0.01, 0.01), -0.27 + rng.uniform(-0.01, 0.01), TZ + 0.010 + i * 0.022),
                       (0, 0, rng.uniform(-12, 12))))
    # deer antler lying along the right end, lashed down over the edge with visible wraps
    am = Matrix(((0, -1, 0, 0.935), (1, 0, 0, -0.42), (0, 0, 1, TZ + 0.03), (0, 0, 0, 1))) @ mat_trs((0, 0, 0), (0, 13, 0))
    antler(md, am)
    for t in (0.10, 0.40):
        p = antler_point(am, t)
        q = antler_point(am, t + 0.05)
        lashing(md, p, q - p, 0.037, 0.008, 3)
        md.block(((p.x + 1.0) / 2, p.y, TZ + 0.004), (1.0 - p.x + 0.01, 0.022, 0.008), "Cloth", bevel=0.0, jitter=0)
        md.block((1.006, p.y, TZ - 0.04), (0.008, 0.022, 0.08), "Cloth", bevel=0.0, jitter=0)

    # ---- ground clutter: a bucket of chips, an offcut log, chips ----
    # The split blank that leaned on the front-left leg was removed at the owner's review (2026-11-17: "looks good
    # except this"). Its rock() call is kept and discarded so the random stream, and every other approved prop, stays
    # exactly as approved.
    rock(0.20, 0.035, 0.26, rng, 2, 0.12).free()
    bucket(md, mat_trs((0.48, 0.17, 0.0)), r=0.12, h=0.22, fill=0.19, fill_slot="Stone", handle=False)
    chips(md, rng, (0.48, 0.17, 0.19), 0.06, 5, size=(0.015, 0.025), z=0.0)
    md.add(log_part(0.065, 0.42), "Wood", mat_trs((-0.42, 0.18, 0.065), (0, 90, 8)))
    chips(md, rng, (0.0, -0.62, 0.0), 0.30, 9, size=(0.012, 0.025))
    md.hull += [Vector((1.12, -0.5, 0)), Vector((1.12, 0.45, 1.3)), Vector((-1.1, 0, 0)), Vector((-1.1, 0.2, 0.5))]
    return md.finish()


# ------------------------------------------------------------------------------------------------ extensions

def ext_model(tier, seed, glow, slots):
    return Model(f"Runic_Station_Ext{tier}", slots, seed, glow)


def post_with_curl(md, rng, x, y, z_top, w=0.085, fwd_up=(0, -1, 0), curl_size=0.06, base=0.0, facet=0.05):
    """An adzed post from `base` to z_top with a carved crook curling towards fwd_up."""
    md.add(timber(z_top - base, w, w, rng, rings=4, facet=facet, warp=0.008, taper=0.08), "Wood",
           beam_matrix((x, y, base), (x, y, z_top))[0], jitter=0.003, hull=True)
    curl(md, (x, y, z_top - 0.01), (0, 0, 1), fwd_up, curl_size, w * 0.42)


def build_ext2():
    """T2 Black Forest - Carving Block."""
    md = ext_model(2, 5202, AETT_GLOW["Glyph_Freyr"], ["Wood", "Stone", "Metal", "Cloth", "Bone", "Glyph"])
    rng = md.rng
    sc = Vector((0.0, -0.16, 0))
    H = 0.62
    rfun = lambda i, k: 1.0 + 0.05 * math.sin(k * 2.3) + 0.03 * math.cos(k * 1.1)
    stump = lathe([(0.40, 0.0), (0.345, 0.07), (0.315, 0.25), (0.305, H - 0.025), (0.285, H)], 12, rfun=rfun,
                  cap0=False)
    top = max(cap_faces(stump), key=lambda f: f.calc_center_median().z)
    end_grain(stump, top, 0.045, 3, 0.006)
    md.add(stump, "Wood", mat_trs(sc), jitter=0.005, hull=True)
    bz0, bz1 = 0.43, 0.48
    md.add(lathe([(0.300, bz0), (0.318, bz0 + 0.008), (0.316, bz1 - 0.008), (0.298, bz1)], 12, rfun=rfun,
                 cap0=False, cap1=False), "Metal", mat_trs(sc), jitter=0.005)
    for k in range(6):
        a = 2 * math.pi * (k + 0.5) / 6
        rr = 0.318 * rfun(0, int((k + 0.5) * 2)) + 0.002
        rivet(md, sc + V(rr * math.cos(a), rr * math.sin(a), (bz0 + bz1) / 2), (math.cos(a), math.sin(a), 0))
    for k in range(5):
        a = math.radians(20 + 72 * k + rng.uniform(-12, 12))
        d = V(math.cos(a), math.sin(a), 0)
        md.add(tube([sc + d * 0.24 + V(0, 0, 0.20), sc + d * 0.36 + V(0, 0, 0.07), sc + d * 0.44 + V(0, 0, 0.025),
                     sc + d * 0.47 + V(0, 0, 0.0)], [0.07, 0.055, 0.04, 0.03], 7, cap0=False), "Wood", jitter=0.004)
    # the rune blank, bold runes in a carved frame
    blank = box(0.42, 0.28, 0.08, bevel=0.014)
    for v in blank.verts:
        if v.co.z < 0.03:
            v.co += noise_vec(v.co * 4 + V(1, 2, 3)) * 0.01
    tf = frame((0, 0.0, 0.04), (1, 0, 0), (0, 1, 0))
    segs = []
    for name, cu in (("Kenaz", -0.12), ("Eihwaz", 0.0), ("Berkano", 0.12)):
        segs += glyph_segments(name, cu, 0.0, 0.10, 0.17)
    carved, names = carve(blank, "Stone", [(tf, segs, 0.022, 0.016, "Glyph"),
                                           (tf, rect_segments(-0.185, -0.115, 0.185, 0.115), 0.010, 0.006, "Stone")])
    md.add(carved, names, mat_trs(sc + V(0.0, -0.04, H + 0.036), (0, 0, 9)))
    chisel(md, mat_trs(sc + V(0.26, 0.17, H + 0.10), (0, 62, 200)))
    chips(md, rng, sc + V(0.0, -0.04, H), 0.20, 8, size=(0.008, 0.016))
    dirn = V(-0.80, -0.60, 0).normalized()
    head = sc + dirn * 0.40 + V(0, 0, 0.36)
    foot = sc + dirn * 0.76 + V(0, 0, 0.022)
    mallet(md, basis_x(head - foot, head), handle_len=(head - foot).length)

    # the tool rack: adzed posts with carved crooks, knotwork top rail through-tenoned and pegged
    ry = 0.42
    for x in (-0.46, 0.46):
        post_with_curl(md, rng, x, ry, 1.34, 0.09, (0, -1, 0), 0.065)
        md.add(timber(0.56, 0.10, 0.08, rng, rings=3, facet=0.04, end_skew=0.02, grain=(True, True)), "Wood",
               mat_trs((x, ry, 0.04), (0, 0, 90)), hull=True)
        for sy in (-1, 1):
            md.add(timber(0.30, 0.05, 0.045, rng, rings=3, facet=0.04), "Wood",
                   beam_matrix((x, ry + sy * 0.22, 0.07), (x, ry + sy * 0.03, 0.34))[0])
            md.rod((x - 0.06, ry + sy * 0.20, 0.06), (x + 0.06, ry + sy * 0.20, 0.06), 0.011, segs=6)
    md.add(timber(1.20, 0.065, 0.09, rng, rings=4, facet=0.03, grain=(True, True)), "Wood", mat_trs((0, ry - 0.005, 1.22)))
    relief(md, frame((0, ry - 0.0375, 1.22), (1, 0, 0), (0, 0, 1)), knot_segments(-0.40, 0.40, 0.0, 0.065, 0.10),
           0.012, 0.005, "Wood")
    for x in (-0.55, 0.55):
        md.rod((x, ry - 0.005, 1.16), (x, ry - 0.005, 1.29), 0.012, segs=6)
    md.add(timber(1.04, 0.05, 0.06, rng, rings=4, facet=0.04), "Wood", mat_trs((0, ry, 0.52)))
    for x in (-0.46, 0.46):
        lashing(md, (x, ry, 0.52), (0, 0, 1), 0.065, 0.008, 3)
    pegs = [-0.33, -0.17, 0.0, 0.17, 0.33]
    for x in pegs:
        md.rod((x, ry - 0.03, 1.19), (x, ry - 0.11, 1.205), 0.012, segs=6)
    for x, g, bl in ((-0.33, False, 0.15), (-0.17, True, 0.13), (0.17, False, 0.11)):
        tz = 1.14
        md.rod((x, ry - 0.09, 1.195), (x, ry - 0.09, tz), 0.004, segs=4, slot="Cloth")
        chisel(md, mat_trs((x, ry - 0.09, tz), (0, 90, 0)), blade_len=bl, gouge=g)
    md.rod((0.0, ry - 0.09, 1.195), (0.0, ry - 0.09, 1.13), 0.005, segs=4, slot="Cloth")
    am = Matrix(((0, 0, 1, -0.02), (0, 1, 0, ry - 0.09), (-1, 0, 0, 1.14), (0, 0, 0, 1))) @ mat_trs((0, 0, 0), (0, 12, 0))
    antler(md, am, 0.6)
    md.rod((0.33, ry - 0.09, 1.195), (0.33, ry - 0.09, 1.11), 0.004, segs=4, slot="Cloth")
    pouch(md, mat_trs((0.33, ry - 0.09, 1.03), (180, 0, 0)) @ mat_trs((0, 0, -0.085)), 0.055)
    md.rod((-0.51, ry, 0.95), (-0.60, ry, 0.96), 0.012, segs=6)
    rope_coil(md, mat_trs((-0.585, ry, 0.86), (0, 90, 0)), R=0.09, r=0.011, turns=3)
    # ground: wood chips, an offcut log, a split blank and its flakes
    wood_chips(md, rng, sc, 0.55, 16)
    md.add(log_part(0.06, 0.40), "Wood", mat_trs((0.46, -0.40, 0.06), (0, 90, 30)))
    md.add(rock(0.17, 0.035, 0.21, rng, 2, 0.12), "Stone", mat_trs((-0.25, ry - 0.08, 0.205), (-12, 0, 4)))
    chips(md, rng, (-0.25, ry - 0.20, 0), 0.10, 5, size=(0.012, 0.02))
    return md.finish()


def build_ext3():
    """T3 Swamp - Hide Stretcher."""
    md = ext_model(3, 5303, (0.45, 1.0, 0.35), ["Wood", "Stone", "Metal", "Cloth", "Bone", "Glyph"])
    rng = md.rng
    R, hz = 0.52, 0.80
    hoop_m = mat_trs((0, 0, hz), (90, 0, 0))
    md.add(torus(R, 0.036, 20, 6), "Wood", hoop_m, jitter=0.006, hull=True)
    for k in range(6):                                   # rawhide wraps round the hoop
        a = 2 * math.pi * (k + 0.25) / 6
        p = Vector((R * math.cos(a), 0, hz + R * math.sin(a)))
        t = Vector((-math.sin(a), 0, math.cos(a)))
        lashing(md, p, t, 0.042, 0.007, 2)
    for sx in (-1, 1):
        x = sx * (R + 0.035 + 0.045)
        post_with_curl(md, rng, x, 0, 1.14, 0.09, (0, -1, 0), 0.06)
        md.add(timber(0.78, 0.10, 0.08, rng, rings=3, facet=0.04, end_skew=0.02, grain=(True, True)), "Wood",
               mat_trs((x, 0, 0.04), (0, 0, 90)), hull=True)
        for sy in (-1, 1):
            md.add(timber(0.44, 0.05, 0.045, rng, rings=3, facet=0.04), "Wood",
                   beam_matrix((x, sy * 0.32, 0.07), (x, sy * 0.03, 0.42))[0])
            md.rod((x - 0.06, sy * 0.30, 0.06), (x + 0.06, sy * 0.30, 0.06), 0.011, segs=6)
        md.rod((sx * (R - 0.01), 0, hz), (sx * (R + 0.15), 0, hz), 0.017, segs=6, slot="Metal")
        md.add(cyl(0.034, 0.034, 0.012, 8), "Metal", mat_trs((sx * (R + 0.135), 0, hz), (0, 90 * sx, 0)))
        for dz in (-0.09, 0.09):
            rivet(md, (x - sx * 0.0, -0.046, hz + dz), (0, -1, 0))
    md.add(timber(2 * R + 0.30, 0.06, 0.065, rng, rings=4, facet=0.04, end_skew=0.02, grain=(True, True)), "Wood",
           mat_trs((0, 0.12, 0.16)))
    for sx in (-1, 1):
        md.rod((sx * (R + 0.13), 0.12, 0.11), (sx * (R + 0.13), 0.12, 0.21), 0.011, segs=6)
    # the hide, laced
    def hide_r(a):
        base = 0.37 + 0.025 * noise.noise(Vector((math.cos(a) * 2, math.sin(a) * 2, 0.3)))
        legs = sum(0.055 * max(0.0, math.cos(a - c)) ** 60 for c in (0.8, 2.35, 3.9, 5.5))
        return base + legs
    hide_m = mat_trs((0, 0.0, hz), (90, 0, 0))
    md.add(polar_disc(hide_r, 4, 24, 0.008, wobble=0.002, seed_off=V(2, 1, 0)), "Cloth", hide_m)
    for k in range(16):
        a = 2 * math.pi * (k + 0.5) / 16
        r0 = hide_r(a) * 0.95
        p0 = Vector((r0 * math.cos(a), 0.0, hz + r0 * math.sin(a)))
        p1 = Vector(((R - 0.02) * math.cos(a), 0.0, hz + (R - 0.02) * math.sin(a)))
        md.rod(p0, p1, 0.0055, segs=4, slot="Cloth")
    fm = hide_m @ mat_trs((0, 0, 0.004))
    sb = bmesh.new()
    strips_into(sb, glyph_segments("Hagalaz", 0, 0.05, 0.22, 0.32), 0.036, 0.005)
    strips_into(sb, glyph_segments("Uruz", -0.11, -0.21, 0.09, 0.11), 0.018, 0.005)
    strips_into(sb, glyph_segments("Ehwaz", 0.11, -0.21, 0.09, 0.11), 0.018, 0.005)
    md.add(sb, "Glyph", fm)
    # drying peg on the left post: hide strips and a bone
    xl = -(R + 0.08)
    md.rod((xl - 0.04, 0, 1.0), (xl - 0.15, 0, 1.01), 0.013, segs=6)
    for i, (dx, ln) in enumerate(((-0.08, 0.36), (-0.11, 0.28), (-0.135, 0.42))):
        md.add(box(0.035, 0.004, ln, bevel=0.0), "Cloth", mat_trs((xl + dx, -0.01 * i, 1.0 - ln / 2), (0, 0, 10 * i)),
               jitter=0.004, jfreq=5)
    md.rod((xl - 0.12, 0.01, 1.0), (xl - 0.12, 0.01, 0.88), 0.004, segs=4, slot="Cloth")
    bone(md, (xl - 0.12, 0.01, 0.87), (xl - 0.10, 0.02, 0.63), 0.016)
    # bog-iron brazier, riveted, curled feet
    bc = V(0.50, -0.50, 0.0)
    bz = 0.40
    for k in range(3):
        a = math.radians(90 + 120 * k)
        d = V(math.cos(a), math.sin(a), 0)
        top = bc + d * 0.13 + V(0, 0, bz + 0.02)
        foot = bc + d * 0.21 + V(0, 0, 0.05)
        md.add(tube([top, (foot + top) / 2 + V(0, 0, 0.03), foot], [0.014, 0.013, 0.013], 5), "Metal", hull=True)
        curl(md, foot, -V(0, 0, 1), d, 0.03, 0.013, slot="Metal", turns=0.8, segs=5, n=6)
    md.add(lathe([(0.04, 0.0), (0.13, 0.02), (0.19, 0.10), (0.20, 0.13), (0.175, 0.125), (0.155, 0.06), (0.0, 0.05)],
                 12, cap0=True, cap1=False), "Metal", mat_trs(bc + V(0, 0, bz)), hull=True)
    for k in range(10):
        a = 2 * math.pi * k / 10
        rivet(md, bc + V(0.197 * math.cos(a), 0.197 * math.sin(a), bz + 0.105), (math.cos(a), math.sin(a), 0.3), 0.008)
    for i in range(12):
        a = 2 * math.pi * i / 12 + rng.uniform(-0.2, 0.2)
        r = 0.0 if i == 0 else rng.uniform(0.05, 0.11)
        s = rng.uniform(0.035, 0.05)
        md.add(rock(s, s * 0.9, s * 0.6, rng, 1, 0.3), "Glyph" if i % 2 == 0 else "Stone",
               mat_trs(bc + V(r * math.cos(a), r * math.sin(a), bz + 0.09 + s * 0.2)))
    # ground: a bucket of glowing guck, bones, a fleshing knife
    bucket(md, mat_trs((-0.52, -0.46, 0.0), (0, 0, 20)), r=0.13, h=0.24, fill=0.20, fill_slot="Glyph")
    bone(md, (0.20, -0.62, 0.02), (0.50, -0.78, 0.02), 0.018)
    bone(md, (0.05, -0.50, 0.018), (0.22, -0.72, 0.016), 0.014)
    md.add(box(0.30, 0.04, 0.008, bevel=0.0), "Metal", mat_trs((-0.12, -0.40, 0.006), (0, 0, -20)))
    for sx in (-1, 1):
        md.add(cyl(0.015, 0.013, 0.09, 6), "Wood",
               mat_trs((-0.12, -0.40, 0.012), (0, 0, -20)) @ mat_trs((sx * 0.15, 0, 0), (0, 90 * sx, 0)))
    chips(md, rng, (0.0, -0.3, 0), 0.5, 7, size=(0.02, 0.035))
    return md.finish()


def guard_arc(R_in, thick, half_w, a0, a1, n):
    """A curved board round local +X (in the YZ plane) from angle a0 to a1 (radians, 0 = +Y, pi/2 = +Z)."""
    bm = bmesh.new()
    rings = []
    for i in range(n + 1):
        a = a0 + (a1 - a0) * i / n
        c, s = math.cos(a), math.sin(a)
        ring = [bm.verts.new((x, r * c, r * s)) for x, r in
                ((-half_w, R_in), (half_w, R_in), (half_w, R_in + thick), (-half_w, R_in + thick))]
        rings.append(ring)
    for i in range(n):
        a, b = rings[i], rings[i + 1]
        for k in range(4):
            k1 = (k + 1) % 4
            bm.faces.new((a[k], a[k1], b[k1], b[k]))
    bm.faces.new(list(reversed(rings[0])))
    bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return bm


def build_ext4():
    """T4 Mountains - Frost Whetstone."""
    md = ext_model(4, 5404, AETT_GLOW["Glyph_Heimdall"], ["Wood", "Stone", "Metal", "Cloth", "Glyph"])
    rng = md.rng
    WR, WT, WZ = 0.40, 0.14, 0.70
    wheel = cyl(WR, WR, WT, 24, bevel=0.024, z0=-WT / 2)
    for l in list(wheel.loops.layers.uv):
        wheel.loops.layers.uv.remove(l)
    for v in wheel.verts:
        k = 1.0 + 0.025 * noise.noise(V(v.co.x * 4, v.co.y * 4, 0.3)) + 0.012 * noise.noise(v.co * 11)
        v.co.x *= k
        v.co.y *= k
    fz = WT / 2
    face = frame((0, 0, fz), (1, 0, 0), (0, 1, 0))
    segs = []
    n = 24
    ring = [(0.325 * math.cos(2 * math.pi * k / n), 0.325 * math.sin(2 * math.pi * k / n)) for k in range(n + 1)]
    ring2 = [(0.115 * math.cos(2 * math.pi * k / 16), 0.115 * math.sin(2 * math.pi * k / 16)) for k in range(17)]
    for name, ang in (("Raidho", 90), ("Jera", 210), ("Mannaz", 330)):
        a = math.radians(ang)
        segs += glyph_segments(name, 0.215 * math.cos(a), 0.215 * math.sin(a), 0.095, 0.13, a - math.pi / 2)
    carved, names = carve(wheel, "Stone", [(face, segs, 0.022, 0.016, "Glyph"),
                                           (face, list(zip(ring, ring[1:])), 0.016, 0.012, "Glyph")])
    wm = mat_trs((0, 0, WZ)) @ Matrix.Rotation(math.radians(-90), 4, 'Y')
    md.add(carved, names, wm, hull=True)
    for sx in (-1, 1):
        x = sx * (WT / 2 - 0.002)
        md.add(cyl(0.085, 0.08, 0.016, 8, bevel=0.004), "Metal", mat_trs((x, 0, WZ), (0, sx * 90, 0)))
        for k in range(6):
            a = 2 * math.pi * k / 6
            rivet(md, (x + sx * 0.016, 0.062 * math.cos(a), WZ + 0.062 * math.sin(a)), (sx, 0, 0), 0.008)
    md.rod((-0.32, 0, WZ), (0.40, 0, WZ), 0.024, segs=8, slot="Metal")
    md.block((0.40, 0, WZ - 0.11), (0.03, 0.05, 0.26), "Metal", bevel=0.006, jitter=0)
    md.rod((0.40, 0, WZ - 0.22), (0.54, 0, WZ - 0.22), 0.022, 0.02, segs=7, slot="Wood", bevel=0.005)
    # A-frame trestles on sled runners with curled noses
    for sx in (-1, 1):
        x = sx * 0.20
        for sy in (-1, 1):
            md.add(timber(0.80, 0.07, 0.075, rng, rings=4, facet=0.05, warp=0.008), "Wood",
                   beam_matrix((x, sy * 0.36, 0.0), (x, sy * 0.05, WZ + 0.03))[0], jitter=0.003, hull=True)
        md.add(timber(0.22, 0.09, 0.10, rng, rings=3, facet=0.04, grain=(True, True)), "Wood",
               mat_trs((x, 0, WZ + 0.02), (0, 0, 90)))
        strap(md, (x, -0.09, WZ + 0.072), (x, 0.09, WZ + 0.072), w=0.05, normal=(0, 0, 1), rivets=2)
        md.rod((x - 0.07, 0.0, WZ - 0.03), (x + 0.07, 0.0, WZ - 0.03), 0.011, segs=6)
        md.add(timber(0.80, 0.09, 0.07, rng, rings=4, facet=0.04, grain=(False, True)), "Wood",
               mat_trs((x, 0.01, 0.035), (0, 0, 90)), hull=True)
        curl(md, (x, -0.38, 0.035), (0, -1, 0), (0, 0, 1), 0.05, 0.034)
        md.add(timber(0.50, 0.05, 0.05, rng, rings=3, facet=0.04), "Wood", mat_trs((x, 0, 0.30), (0, 0, 90)))
        lashing(md, (x, 0.0, WZ - 0.05), (0, 0, 1), 0.07, 0.008, 2)
    for sy in (-1, 1):
        md.add(timber(0.60, 0.05, 0.07, rng, rings=3, facet=0.04, grain=(True, True)), "Wood",
               mat_trs((0, sy * 0.22, 0.105)))
        for sx in (-1, 1):
            md.rod((sx * 0.27, sy * 0.22, 0.06), (sx * 0.27, sy * 0.22, 0.16), 0.01, segs=6)
    # splash guard: a curved board over the back and top of the wheel, nailed to two struts
    gm = mat_trs((0, 0, WZ))
    md.add(guard_arc(WR + 0.06, 0.02, 0.11, math.radians(15), math.radians(118), 12), "Wood", gm, jitter=0.002)
    for a in (20, 66, 112):
        ar = math.radians(a)
        for x in (-0.07, 0.07):
            rivet(md, gm @ Vector((x, (WR + 0.081) * math.cos(ar), (WR + 0.081) * math.sin(ar))),
                  (0, math.cos(ar), math.sin(ar)), 0.008)
    for sx in (-1, 1):
        p_top = gm @ Vector((sx * 0.10, (WR + 0.07) * math.cos(math.radians(20)), (WR + 0.07) * math.sin(math.radians(20))))
        md.add(timber((p_top - Vector((sx * 0.20, 0.10, WZ + 0.06))).length, 0.04, 0.04, rng, rings=3), "Wood",
               beam_matrix((sx * 0.20, 0.10, WZ + 0.06), p_top)[0])
    # trough with ice
    tz0, tz1 = 0.14, 0.38
    tl = 0.30
    md.block((0, 0, tz0 + 0.015), (0.26, 2 * tl, 0.03), bevel=0.008)
    for sx in (-1, 1):
        md.add(timber(2 * tl, 0.03, tz1 - tz0, rng, rings=3, chamfer=0.1, facet=0.02), "Wood",
               mat_trs((sx * 0.115, 0, (tz0 + tz1) / 2), (0, 0, 90)))
    for sy in (-1, 1):
        md.block((0, sy * (tl - 0.015), (tz0 + tz1) / 2), (0.20, 0.03, tz1 - tz0), bevel=0.008, jitter=0.003)
        for dz in (-0.06, 0.06):
            rivet(md, (0.0 + 0.0, sy * tl, (tz0 + tz1) / 2 + dz), (0, sy, 0), 0.008)
    md.block((0, 0, tz0 + 0.12), (0.19, 2 * tl - 0.04, 0.012), "Stone", bevel=0.0, jitter=0)
    for i in range(4):
        md.add(rock(0.035, 0.03, 0.02, rng, 1, 0.3), "Stone",
               mat_trs((rng.uniform(-0.06, 0.06), rng.choice((-1, 1)) * rng.uniform(0.15, 0.25), tz0 + 0.13)))
    # a sword leaning on the front-left leg, a water bucket, a rag over the trough
    sw = basis_x(V(0.12, 0.30, 0.95), V(-0.34, -0.60, 0.0))
    md.add(box(0.66, 0.045, 0.008, bevel=0.0), "Metal", sw @ mat_trs((0.33, 0, 0)))
    md.add(box(0.03, 0.15, 0.022, bevel=0.004), "Metal", sw @ mat_trs((0.675, 0, 0)))
    md.add(cyl(0.016, 0.016, 0.11, 7), "Cloth", sw @ mat_trs((0.69, 0, 0), (0, 90, 0)))
    md.add(rock(0.026, 0.026, 0.026, rng, 1, 0.05), "Metal", sw @ mat_trs((0.815, 0, 0)))
    bucket(md, mat_trs((0.40, -0.42, 0.0), (0, 0, 30)), r=0.12, h=0.24, fill=0.19, fill_slot="Stone")
    md.add(box(0.12, 0.004, 0.16, bevel=0.0), "Cloth", mat_trs((0.13, -0.23, 0.32), (0, 0, 0)), jitter=0.004, jfreq=6)
    md.add(box(0.12, 0.08, 0.004, bevel=0.0), "Cloth", mat_trs((0.13, -0.19, 0.392), (0, 0, 0)), jitter=0.002)
    chips(md, rng, (0.0, -0.1, 0), 0.45, 7, size=(0.02, 0.04))
    return md.finish()


def scroll(md, rng, centre, length, r, axis_rot, knobs=True, tie=True, segs=9):
    m = mat_trs(centre, axis_rot)
    md.add(cyl(r, r, length, segs, z0=-length / 2), "Cloth", m)
    if knobs:
        for s in (-1, 1):
            md.add(lathe([(r * 0.3, 0), (r * 0.45, 0.02), (0, 0.035)], 6, cap0=False), "Wood",
                   m @ mat_trs((0, 0, s * length / 2), (0 if s > 0 else 180, 0, 0)))
    if tie:
        md.add(torus(r + 0.002, 0.004, 8, 3), "Cloth", m @ mat_trs((0, 0, rng.uniform(-0.05, 0.05))))


def build_ext5():
    """T5 Plains - Linen Scroll Rack."""
    md = ext_model(5, 5505, AETT_GLOW["Glyph_Freyr"], ["Wood", "Metal", "Cloth", "Glyph"])
    rng = md.rng
    HW, D, H = 0.56, 0.19, 1.50
    shelves = [0.10, 0.47, 0.84, 1.21]
    for sx in (-1, 1):
        for sy in (-1, 1):
            x, y = sx * (HW - 0.035), sy * (D - 0.035)
            if sy < 0:
                post_with_curl(md, rng, x, y, H + 0.13, 0.07, (sx * 0.0, -1, 0), 0.05)
            else:
                md.add(timber(H, 0.07, 0.07, rng, rings=4, facet=0.04, grain=(False, True)), "Wood",
                       beam_matrix((x, y, 0), (x, y, H))[0], hull=True)
    for z in shelves:
        md.block((0, 0, z), (2 * HW - 0.02, 2 * D - 0.03, 0.035), bevel=0.0, jitter=0.003)
    md.add(timber(2 * HW + 0.08, 2 * D + 0.04, 0.045, rng, rings=4, facet=0.02, end_skew=0.02, grain=(True, True),
                  chamfer=0.12), "Wood", mat_trs((0, 0, H + 0.015)), hull=True)
    for i, x in enumerate((-0.36, -0.12, 0.12, 0.36)):
        md.block((x, D - 0.012, (shelves[0] + H) / 2), (0.235, 0.018, H - shelves[0]), bevel=0.0, jitter=0.003)
    for z0, z1 in zip(shelves, shelves[1:] + [H]):
        for x in (-0.185, 0.185):
            md.block((x, -0.005, (z0 + z1) / 2), (0.025, 2 * D - 0.06, z1 - z0 - 0.035), bevel=0.0, jitter=0.002)
    for sx in (-1, 1):
        for z in (0.30, 1.05):
            md.beam((sx * (HW - 0.035), -D + 0.035, z), (sx * (HW - 0.035), D - 0.035, z), 0.045, 0.05, bevel=0.0, jitter=0.002)
    for sx in (-1, 1):
        for z in shelves[1:]:
            md.block((sx * (HW - 0.035), -D - 0.001, z - 0.04), (0.08, 0.008, 0.09), "Metal", bevel=0.0, jitter=0)
            rivet(md, (sx * (HW - 0.035), -D - 0.005, z - 0.015), (0, -1, 0), 0.008)
            rivet(md, (sx * (HW - 0.035), -D - 0.005, z - 0.065), (0, -1, 0), 0.008)
    crest = prism([(-HW - 0.02, 0.0), (HW + 0.02, 0.0), (HW + 0.02, 0.10), (0.18, 0.18), (0.0, 0.22), (-0.18, 0.18),
                   (-HW - 0.02, 0.10)], -0.022, 0.022, bevel=0.008)
    fr = frame((0, 0, 0.022), (1, 0, 0), (0, 1, 0))
    segs = []
    for name, cu in (("Ansuz", -0.20), ("Perthro", 0.0), ("Ingwaz", 0.20)):
        segs += glyph_segments(name, cu, 0.115, 0.08, 0.12)
    carved, names = carve(crest, "Wood", [(fr, segs, 0.018, 0.013, "Glyph")])
    cm_ = mat_trs((0, -D + 0.01, H + 0.037), (90, 0, 0))
    md.add(carved, names, cm_, hull=True)
    relief(md, cm_ @ fr, knot_segments(-0.50, 0.50, 0.035, 0.045, 0.125), 0.012, 0.005, "Wood")
    # round scrolls: knobbed rods, ties, varied lengths; some unrolled over the shelf edge
    cols = [(-0.345, 0.29), (0.0, 0.32), (0.345, 0.29)]
    hang = {(1, 0), (2, 2), (0, 1)}
    for zi, (z0, z1) in enumerate(zip(shelves, shelves[1:] + [H])):
        for ci, (cx, wd) in enumerate(cols):
            if zi == 3 and ci == 1:
                continue
            n = rng.choice((2, 2, 3))
            r = rng.uniform(0.032, 0.040)
            xs = [cx + (i - (n - 1) / 2) * (2 * r + 0.012) for i in range(n)]
            for i, x in enumerate(xs):
                ln = rng.uniform(0.22, 0.34)
                scroll(md, rng, (x + rng.uniform(-0.004, 0.004), -0.05 + rng.uniform(-0.02, 0.02), z0 + 0.0175 + r),
                       ln, r, (90, 0, rng.uniform(-6, 6)), knobs=(i == 0), tie=(i == 1))
            if (zi, ci) not in hang and rng.random() < 0.4:
                r2 = rng.uniform(0.03, 0.036)
                scroll(md, rng, (cx + rng.uniform(-0.03, 0.03), -0.06, z0 + 0.0175 + 2 * r + r2 + 0.002),
                       rng.uniform(0.2, 0.3), r2, (90, 0, 90 + rng.uniform(-10, 10)), knobs=False, tie=True)
            if (zi, ci) in hang:
                # a scroll at the front edge with its linen hanging down over the shelf front
                hx = cx + 0.09
                hz = z0 + 0.0175 + 0.03
                md.add(cyl(0.03, 0.03, 0.12, 9, z0=-0.06), "Cloth", mat_trs((hx, -D + 0.03, hz), (0, 90, 0)))
                hl = rng.uniform(0.14, 0.24)
                md.add(box(0.11, 0.004, hl, bevel=0.0), "Cloth", mat_trs((hx, -D - 0.008, hz - hl / 2)),
                       jitter=0.003, jfreq=6)
    # the hanging linen sheet painted with Fehu
    sx0, sx1 = -0.15, 0.15
    sheet_top, sheet_bot = H - 0.01, 1.25
    sy = -D - 0.012
    sm = mat_trs((0, sy, (sheet_top + sheet_bot) / 2), (90, 0, 0))
    md.add(box(sx1 - sx0, sheet_top - sheet_bot, 0.006, bevel=0.0), "Cloth", sm, jitter=0.003, jfreq=4)
    md.block((0, sy + 0.02, H - 0.012), (sx1 - sx0 + 0.04, 0.05, 0.014), "Wood", bevel=0.004, jitter=0)
    for x in (sx0 + 0.03, sx1 - 0.03):
        md.add(cyl(0.012, 0.012, 0.01, 6), "Metal", mat_trs((x, sy - 0.004, sheet_top - 0.025), (90, 0, 0)))
    md.add(cyl(0.022, 0.022, sx1 - sx0 + 0.03, 8, z0=-(sx1 - sx0 + 0.03) / 2), "Cloth",
           mat_trs((0, sy - 0.012, sheet_bot), (0, 90, 0)), jitter=0.002)
    sb = bmesh.new()
    strips_into(sb, glyph_segments("Fehu", 0, 0.005, 0.13, 0.18), 0.020, 0.003)
    md.add(sb, "Glyph", sm @ mat_trs((0, 0, 0.003)), jitter=0.003, jfreq=4)
    # ground: a tied bundle leaning on the side, a half-unrolled scroll, a pouch
    for i, (dx, dz) in enumerate(((-0.034, 0.032), (0.034, 0.032), (0.0, 0.088))):   # a tied bundle on the ground
        scroll(md, rng, (0.28 + dx, -0.42, dz), 0.44, 0.032, (0, 90, 4), knobs=False, tie=False, segs=8)
    for x in (-0.12, 0.12):
        md.add(torus(0.075, 0.008, 8, 3), "Cloth", mat_trs((0.28 + x, -0.42 + x * 0.07, 0.06), (0, 90, 4)) @
               Matrix.Diagonal((1.0, 1.0, 1.0, 1)))
    scroll(md, rng, (-0.30, -0.36, 0.03), 0.30, 0.03, (0, 90, 15), knobs=True, tie=False)
    md.add(box(0.30, 0.20, 0.004, bevel=0.0), "Cloth", mat_trs((-0.32, -0.25, 0.003), (0, 0, 15)), jitter=0.002)
    pouch(md, mat_trs((-0.02, -0.40, 0.055)), 0.055, seed=9)
    return md.finish()


def build_ext6():
    """T6 Mistlands - Galdr Lectern with a seer's glass on a lashed tripod beside it."""
    md = ext_model(6, 5606, (0.78, 0.9, 1.0), ["Wood", "Stone", "Metal", "Cloth", "Bone", "Glyph"])
    rng = md.rng
    LX = -0.24
    L = V(LX, 0.0, 0.0)
    ph = math.pi / 8
    rf1 = lambda i, k: 1.0 + 0.06 * noise.noise(Vector((k * 0.9, i * 1.3, 0.2)))
    md.add(cyl(0.44, 0.41, 0.10, 9, bevel=0.025, phase=0.3, rfun=rf1), "Stone", mat_trs(L), jitter=0.01, hull=True)
    md.add(cyl(0.33, 0.31, 0.09, 8, bevel=0.018, z0=0.10, phase=ph), "Stone", mat_trs(L), jitter=0.005)
    md.add(lathe([(0.20, 0.19), (0.20, 0.215), (0.175, 0.235), (0.16, 0.26), (0.14, 0.27)], 8, phase=ph, cap0=False),
           "Stone", mat_trs(L))
    col = cyl(0.13, 0.105, 0.74, 8, z0=0.27, phase=ph)
    for l in list(col.loops.layers.uv):
        col.loops.layers.uv.remove(l)
    segs = []
    for name, z in (("Algiz", 0.86), ("Gebo", 0.67), ("Dagaz", 0.48)):
        segs += glyph_segments(name, 0.0, z, 0.08, 0.14)
    a0 = Vector((0, -0.13 * math.cos(ph), 0.27))
    a1 = Vector((0, -0.105 * math.cos(ph), 1.01))
    up = (a1 - a0).normalized()
    fr = frame(a0 - up * (0.27 / up.z), (1, 0, 0), up)
    carved, names = carve(col, "Stone", [(fr, segs, 0.020, 0.014, "Glyph"),
                                         (fr, rect_segments(-0.05, 0.37, 0.05, 0.96), 0.008, 0.005, "Stone")])
    md.add(carved, names, mat_trs(L), hull=True)
    for z in (0.33, 0.97):
        rr = 0.135 - (z - 0.27) * 0.034
        md.add(cyl(rr, rr, 0.04, 8, bevel=0.006, z0=-0.02, phase=ph), "Metal", mat_trs(L + V(0, 0, z)))
        for k in range(4):
            a = ph + math.pi / 4 + k * math.pi / 2
            rivet(md, L + V(rr * math.cos(a), rr * math.sin(a), z), (math.cos(a), math.sin(a), 0), 0.008)
    # carved capital: a flared, banded block with four scrolled corbels under the book rest
    md.add(lathe([(0.105, 1.0), (0.13, 1.015), (0.13, 1.04), (0.11, 1.05), (0.16, 1.09), (0.21, 1.12), (0.21, 1.15),
                  (0.0, 1.15)], 8, phase=ph, cap0=False), "Stone", mat_trs(L))
    for k in range(4):
        a = math.pi / 4 + k * math.pi / 2
        d = V(math.cos(a), math.sin(a), 0)
        curl(md, L + d * 0.11 + V(0, 0, 1.02), d, -V(0, 0, 1) * -1, 0.045, 0.02, slot="Stone", turns=0.9)
    tilt = 24
    rest = mat_trs(L + V(0, -0.02, 1.20), (tilt, 0, 0))
    md.add(timber(0.60, 0.44, 0.045, rng, rings=3, facet=0.01, chamfer=0.12), "Wood", rest, hull=True)
    md.add(box(0.60, 0.03, 0.05, bevel=0.008), "Wood", rest @ mat_trs((0, -0.21, 0.035)))
    for sx in (-1, 1):
        curl(md, rest @ Vector((sx * 0.30, -0.21, 0.03)), (sx, 0, 0), (0, 0, 1), 0.035, 0.018)
    md.add(box(0.14, 0.14, 0.08, bevel=0.01), "Wood", mat_trs(L + V(0, 0.0, 1.17)))
    for sx in (-1, 1):
        pm = rest @ mat_trs((sx * 0.125, 0.0, 0.026), (0, -sx * 6, 0))
        md.add(box(0.25, 0.32, 0.012, bevel=0.003), "Cloth", pm @ mat_trs((0, 0, -0.004)))
        md.add(box(0.235, 0.30, 0.03, bevel=0.006), "Cloth", pm @ mat_trs((0, 0, 0.016)))
        sb = bmesh.new()
        name = "Algiz" if sx < 0 else "Gebo"
        strips_into(sb, glyph_segments(name, 0, 0.02, 0.13, 0.19), 0.020, 0.003)
        md.add(sb, "Glyph", pm @ mat_trs((0, 0, 0.031)))
    md.add(box(0.012, 0.20, 0.003, bevel=0.0), "Cloth", rest @ mat_trs((0.01, -0.05, 0.048), (0, 0, 8)))   # ribbon
    md.add(box(0.012, 0.004, 0.10, bevel=0.0), "Cloth", rest @ mat_trs((0.02, -0.21, -0.01)))
    for sx in (-1, 1):
        p = rest @ Vector((sx * 0.26, 0.16, 0.02))
        md.add(cyl(0.032, 0.03, 0.012, 8), "Metal", mat_trs(p))
        candle(md, p + V(0, 0, 0.012), 0.08 if sx < 0 else 0.12, 0.018)
    chain(md, rest @ Vector((0.28, -0.20, -0.02)), 6, 0.03, 0.005)
    md.add(cyl(0.04, 0.04, 0.008, 10, z0=-0.004), "Metal",
           mat_trs(rest @ Vector((0.28, -0.20, -0.02)) + V(0, 0, -0.20), (90, 0, 0)))
    md.add(cyl(0.022, 0.022, 0.004, 8, z0=-0.002), "Glyph",
           mat_trs(rest @ Vector((0.28, -0.20, -0.02)) + V(0, -0.006, -0.20), (90, 0, 0)))
    # the seer's glass on a lashed tripod
    T = V(0.46, 0.04, 0.0)
    apex = T + V(0, 0, 1.40)
    for k in range(3):
        a = math.radians(-90 + 120 * k + 30)
        foot = T + V(0.33 * math.cos(a), 0.33 * math.sin(a), 0.0)
        tip = apex + (apex - foot).normalized() * 0.10
        md.add(timber((tip - foot).length, 0.045, 0.045, rng, rings=4, facet=0.06, warp=0.012, grain=(False, True)),
               "Wood", beam_matrix(foot, tip)[0], hull=True)
    lashing(md, apex + V(0, 0, -0.01), (0, 0, 1), 0.05, 0.009, 3)
    md.rod(apex + V(0, 0, -0.03), apex + V(0, 0, -0.16), 0.012, segs=6, slot="Metal")
    lc = apex + V(-0.02, -0.04, -0.36)
    lm = mat_trs(lc, (82, 0, -28))
    yoke = [lm @ Vector((-0.19, 0, 0)), lm @ Vector((-0.20, 0.14, 0)), lm @ Vector((0, 0.24, 0)),
            lm @ Vector((0.20, 0.14, 0)), lm @ Vector((0.19, 0, 0))]
    md.add(tube(yoke, [0.011] * 5, 5), "Metal")
    md.rod(apex + V(0, 0, -0.16), lm @ Vector((0, 0.24, 0)), 0.011, segs=5, slot="Metal")
    md.add(torus(0.16, 0.02, 18, 5), "Metal", lm)
    md.add(cyl(0.145, 0.145, 0.014, 18, z0=-0.007), "Glyph", lm)
    for k in range(8):
        a = 2 * math.pi * k / 8
        md.add(box(0.02, 0.02, 0.03, bevel=0.0), "Metal", lm @ mat_trs((0.182 * math.cos(a), 0.182 * math.sin(a), 0), (0, 0, math.degrees(a))))
    for sx in (-1, 1):
        md.add(cyl(0.02, 0.02, 0.03, 6, z0=-0.015), "Metal", lm @ mat_trs((sx * 0.185, 0, 0), (0, 90, 0)))
    # ground: stacked books, a crystal cluster, stones
    for i in range(3):
        md.add(box(0.22 - 0.02 * i, 0.16, 0.045, bevel=0.006), "Cloth",
               mat_trs((0.10, -0.46, 0.0225 + i * 0.045), (0, 0, rng.uniform(-14, 14))))
    for (dx, dy, h, r, tl) in ((0.0, 0.0, 0.22, 0.035, (0, 0, 0)), (0.05, 0.02, 0.13, 0.025, (0, 25, 20)),
                               (-0.04, 0.03, 0.10, 0.02, (20, -25, 0))):
        md.add(lathe([(0, 0), (r, 0.03), (r * 0.9, h * 0.78), (0, h)], 6), "Glyph",
               mat_trs(T + V(0.10 + dx, -0.30 + dy, 0.0), tl))
    chips(md, rng, (0.0, -0.2, 0), 0.6, 8, size=(0.02, 0.04))
    return md.finish()


def build_ext7():
    """T7 Ashlands - Ember Reliquary: a footed, iron-bound brazier shrine on a charred stump, at table height."""
    md = ext_model(7, 5707, (1.0, 0.30, 0.10), ["Wood", "Stone", "Metal", "Cloth", "Glyph"])
    rng = md.rng
    SH = 0.40
    rfun = lambda i, k: 1.0 + 0.06 * math.sin(k * 2.7 + i * 0.7) + 0.035 * math.cos(k * 1.3)
    stump = lathe([(0.47, 0.0), (0.42, 0.06), (0.39, SH - 0.03), (0.37, SH)], 12, rfun=rfun, cap0=False)
    md.add(stump, "Wood", jitter=0.010, hull=True)
    for k in range(5):
        a = math.radians(30 + 72 * k + rng.uniform(-12, 12))
        d = V(math.cos(a), math.sin(a), 0)
        md.add(tube([d * 0.32 + V(0, 0, 0.20), d * 0.45 + V(0, 0, 0.07), d * 0.53 + V(0, 0, 0.025),
                     d * 0.56 + V(0, 0, 0.0)], [0.085, 0.065, 0.045, 0.036], 7, cap0=False), "Wood", jitter=0.005)
    # footed shrine
    bw, bd, bh = 0.76, 0.46, 0.40
    LZ = SH + 0.17                     # underside of the body: it stands on four curled iron legs
    for sx in (-1, 1):
        for sy in (-1, 1):
            p = V(sx * (bw / 2 - 0.09), sy * (bd / 2 - 0.07), 0)
            md.add(tube([p + V(0, 0, LZ + 0.02), p + V(sx * 0.01, sy * 0.01, SH + 0.04)], [0.025, 0.02], 6),
                   "Metal")
            curl(md, p + V(sx * 0.01, sy * 0.01, SH + 0.04), (0, 0, -1), (sx * 0.7, sy * 0.7, 0), 0.03, 0.02,
                 slot="Metal", turns=0.75, segs=5, n=6)
    cbox = box(bw, bd, bh, bevel=0.016)
    ffr = frame((0, -bd / 2, 0), (1, 0, 0), (0, 0, 1))
    segs = glyph_segments("Wunjo", 0.0, -0.01, 0.17, 0.25)
    carved, names = carve(cbox, "Wood", [(ffr, segs, 0.034, 0.026, "Glyph")])
    bz = LZ + bh / 2
    md.add(carved, names, mat_trs((0, 0, bz)), hull=True)
    relief(md, mat_trs((0, 0, bz)) @ ffr, knot_segments(-0.20, 0.20, 0.155, 0.045, 0.10), 0.011, 0.005, "Wood")
    md.add(box(bw + 0.04, bd + 0.04, 0.03, bevel=0.008), "Metal", mat_trs((0, 0, LZ - 0.005)))      # iron base plate
    for sx in (-1, 1):              # corner irons with rivets
        for sy in (-1, 1):
            c = V(sx * (bw / 2 + 0.004), sy * (bd / 2 + 0.004), bz)
            md.block(c, (0.05, 0.05, bh + 0.01), "Metal", bevel=0.004, jitter=0)
            for dz in (-0.13, 0.0, 0.13):
                rivet(md, c + V(0, sy * 0.026, dz), (0, sy, 0), 0.008)
    for x in (-0.26, 0.26):
        strap(md, (x, -bd / 2, LZ + 0.02), (x, -bd / 2, LZ + bh - 0.02), w=0.045, normal=(0, -1, 0), rivets=3)
    # ember grates on both ends and the back
    def grate(centre, nrm, w, h):
        nrm = Vector(nrm)
        up = Vector((0, 0, 1))
        along = up.cross(nrm).normalized()
        m = Matrix((along, up, nrm)).transposed().to_4x4()
        m.translation = Vector(centre)
        md.add(box(w, h, 0.006, bevel=0.0), "Glyph", m @ mat_trs((0, 0, 0.002)))
        for i in range(4):
            md.add(box(0.016, h + 0.02, 0.014, bevel=0.003), "Metal", m @ mat_trs((-w / 2 + w * (i + 0.5) / 4, 0, 0.011)))
        for s in (-1, 1):
            md.add(box(w + 0.03, 0.018, 0.016, bevel=0.003), "Metal", m @ mat_trs((0, s * (h / 2 + 0.005), 0.011)))
    for sx in (-1, 1):
        grate((sx * (bw / 2 + 0.001), 0, bz), (sx, 0, 0), 0.26, 0.20)
    grate((0, bd / 2 + 0.001, bz), (0, 1, 0), 0.44, 0.20)
    # glowing seam under the lid, then the pitched lid with an iron ridge ending in curls
    ez = LZ + bh
    md.add(box(bw - 0.03, bd - 0.03, 0.025, bevel=0.0), "Glyph", mat_trs((0, 0, ez + 0.006)))
    lz = ez + 0.018
    lid = prism([(-bd / 2 - 0.04, 0.0), (bd / 2 + 0.04, 0.0), (bd / 2 + 0.04, 0.035), (0.0, 0.25),
                 (-bd / 2 - 0.04, 0.035)], -(bw / 2 + 0.04), bw / 2 + 0.04, bevel=0.012)
    md.add(lid, "Wood", mat_trs((0, 0, lz)) @ Matrix(((0, 0, 1, 0), (1, 0, 0, 0), (0, 1, 0, 0), (0, 0, 0, 1))),
           jitter=0.003, hull=True)
    rz = lz + 0.258
    md.add(tube([(-bw / 2 - 0.04, 0, rz), (0, 0, rz + 0.008), (bw / 2 + 0.04, 0, rz)], [0.03, 0.032, 0.03], 7), "Metal",
           hull=True)
    for sx in (-1, 1):
        curl(md, (sx * (bw / 2 + 0.035), 0, rz), (sx, 0, 0.35), (0, 0, 1), 0.07, 0.028, slot="Metal", turns=1.0)
    slope = math.degrees(math.atan2(0.215, bd / 2 + 0.04))
    sl = math.hypot(0.215, bd / 2 + 0.04)
    for x in (-0.26, 0.26):
        for sy in (-1, 1):
            md.block((x, sy * (bd / 2 + 0.04) / 2, lz + 0.035 + 0.1075 + 0.006), (0.05, sl, 0.008), "Metal",
                     rot=(-sy * slope, 0, 0), bevel=0.0, jitter=0)
    md.add(torus(0.035, 0.008, 10, 4), "Metal", mat_trs((0, -bd / 2 - 0.06, lz + 0.03), (90, 0, 0)))  # ring pull
    md.rod((0, -bd / 2 - 0.035, lz + 0.065), (0, -bd / 2 - 0.035, lz + 0.03), 0.008, segs=5, slot="Metal")
    # tongs leaning on the stump, bellows on the ground, ash heaps with live coals, sulfur
    tb = V(-0.40, -0.46, 0.0)
    tt = V(-0.30, -0.33, 0.62)
    for s in (-1, 1):
        off = V(s * 0.03, 0, 0)
        md.add(tube([tb + off * 1.5, (tb + tt) / 2 + off * 0.3, tt - off * 0.5], [0.010, 0.010, 0.009], 5), "Metal")
    rivet(md, (tb + tt) / 2 + V(0, -0.012, 0), (0, -1, 0), 0.012)
    bm_ = mat_trs((0.50, -0.42, 0.0), (0, 0, 35))
    blw = prism([(-0.17, -0.10), (0.10, -0.12), (0.17, -0.04), (0.17, 0.04), (0.10, 0.12), (-0.17, 0.10)], 0, 0.02,
                bevel=0.004)
    md.add(blw, "Wood", bm_ @ mat_trs((0, 0, 0.0)))
    blw2 = prism([(-0.17, -0.10), (0.10, -0.12), (0.17, -0.04), (0.17, 0.04), (0.10, 0.12), (-0.17, 0.10)], 0, 0.02,
                 bevel=0.004)
    md.add(blw2, "Wood", bm_ @ mat_trs((0, 0, 0.09), (0, -6, 0)))
    md.add(prism([(-0.15, -0.09), (0.12, -0.10), (0.15, 0.0), (0.12, 0.10), (-0.15, 0.09)], 0.02, 0.09), "Cloth",
           bm_, jitter=0.004, jfreq=7)
    md.add(lathe([(0.03, 0), (0.018, 0.12), (0.01, 0.14), (0, 0.14)], 6), "Metal", bm_ @ mat_trs((-0.16, 0, 0.05), (0, -90, 0)))
    for sy in (-1, 1):
        md.add(cyl(0.012, 0.012, 0.12, 6), "Wood", bm_ @ mat_trs((0.17, 0, 0.0 if sy < 0 else 0.09), (0, 90, 0)))
    for k in range(5):
        a = math.radians(150 + 40 * k + rng.uniform(-10, 10))
        r = rng.uniform(0.46, 0.58)
        c = V(r * math.cos(a), r * math.sin(a), 0)
        md.add(rock(0.12, 0.09, 0.035, rng, 2, 0.2), "Stone", mat_trs(c, (0, 0, rng.uniform(0, 180))))
        for j in range(2):
            s = rng.uniform(0.02, 0.032)
            md.add(rock(s, s * 0.9, s * 0.6, rng, 1, 0.3), "Glyph",
                   mat_trs(c + V(rng.uniform(-0.06, 0.06), rng.uniform(-0.04, 0.04), 0.03), (0, 0, rng.uniform(0, 90))))
    for i in range(3):
        s = rng.uniform(0.04, 0.06)
        a = math.radians(rng.uniform(-40, 40))
        md.add(rock(s * 1.2, s, s * 0.7, rng, 1, 0.35), "Stone",
               mat_trs((0.55 * math.cos(a), 0.55 * math.sin(a), s * 0.4)))
    return md.finish()


def build_ext8():
    """T8 Deep North - Northern Rune Loom."""
    md = ext_model(8, 5808, (0.35, 0.80, 1.0), ["Wood", "Stone", "Metal", "Cloth", "Glyph"])
    rng = md.rng
    X = 0.64
    y0, top_y, top_z = -0.06, 0.30, 1.86
    d = Vector((0, top_y - y0, top_z)).normalized()
    n = Vector((1, 0, 0)).cross(d)
    def on(t, off=0.0):
        return Vector((0, y0, 0)) + d * t + n * off
    L = Vector((0, top_y - y0, top_z)).length
    for sx in (-1, 1):
        p0, p1 = on(0) + V(sx * X, 0, 0), on(L) + V(sx * X, 0, 0)
        md.add(timber(L, 0.08, 0.09, rng, rings=5, facet=0.05, warp=0.012), "Wood", beam_matrix(p0, p1, up=(0, 1, 0))[0],
               jitter=0.003, hull=True)
        curl(md, p1 - d * 0.01, d, -n, 0.07, 0.038)
        q0 = on(L * 0.78) + V(sx * X, 0.02, 0)
        q1 = V(sx * X, 0.80, 0.0)
        md.add(timber((q1 - q0).length, 0.065, 0.06, rng, rings=4, facet=0.05), "Wood", beam_matrix(q0, q1, up=(1, 0, 0))[0],
               hull=True)
        md.rod(q0 + V(-sx * 0.05, 0, 0), q0 + V(sx * 0.06, 0, 0), 0.012, segs=6)
        md.add(timber(0.95, 0.09, 0.06, rng, rings=4, facet=0.04, end_skew=0.02, grain=(True, True)), "Wood",
               mat_trs(V(sx * X, 0.38, 0.03), (0, 0, 90)), hull=True)
    beam_c = on(L - 0.10, 0.075)
    md.add(log_part(0.06, 2 * X + 0.24, 10), "Wood", mat_trs(beam_c + V(-X - 0.12, 0, 0), (0, 90, 0)), jitter=0.002)
    for sx in (-1, 1):
        md.rod(beam_c + V(sx * (X + 0.08), 0, -0.10), beam_c + V(sx * (X + 0.08), 0, 0.10), 0.012, segs=6)  # crank pegs
    hz_t = L * 0.56
    for sx in (-1, 1):
        md.add(timber(0.15, 0.04, 0.05, rng, rings=3), "Wood",
               beam_matrix(on(hz_t, 0.04) + V(sx * X, 0, 0), on(hz_t, 0.18) + V(sx * X, 0, 0))[0])
        lashing(md, on(hz_t, 0.06) + V(sx * X, 0, 0), d, 0.065, 0.008, 2)
    md.rod(on(hz_t, 0.16) + V(-X - 0.04, 0, 0), on(hz_t, 0.16) + V(X + 0.04, 0, 0), 0.02, segs=7)
    shed_t = L * 0.30
    md.rod(on(shed_t, 0.06) + V(-X - 0.05, 0, 0), on(shed_t, 0.06) + V(X + 0.05, 0, 0), 0.03, segs=8)
    # the woven cloth with its rune band, a ragged half-woven edge, a shuttle in the shed
    cw = 2 * X - 0.16
    c_top, c_bot = L - 0.12, hz_t + 0.16
    cm = frame(on((c_top + c_bot) / 2, 0.075), (1, 0, 0), d)
    md.add(box(cw, c_top - c_bot, 0.012, bevel=0.0), "Cloth", cm, jitter=0.003, jfreq=5)
    sb = bmesh.new()
    strips_into(sb, glyph_segments("Sowilo", -0.17, 0.01, 0.17, 0.26), 0.028, 0.003)
    strips_into(sb, glyph_segments("Othala", 0.17, 0.01, 0.17, 0.26), 0.028, 0.003)
    for vv in (-0.19, 0.21):
        strips_into(sb, knot_segments(-cw / 2 + 0.05, cw / 2 - 0.05, vv, 0.045, 0.12, border=False), 0.012, 0.003)
    md.add(sb, "Glyph", cm @ mat_trs((0, 0, 0.006)), jitter=0.003, jfreq=5)
    edge = []
    for i in range(12):   # the half-woven edge: uneven picks below the finished cloth
        u = -cw / 2 + cw * (i + 0.5) / 12
        hh = rng.uniform(0.02, 0.07)
        md.add(box(cw / 12 + 0.004, hh, 0.010, bevel=0.0), "Cloth",
               cm @ mat_trs((u, -(c_top - c_bot) / 2 - hh / 2, 0.0)), jitter=0.002)
    sh = cm @ mat_trs((0.10, -(c_top - c_bot) / 2 - 0.10, 0.012))
    md.add(lathe([(0, 0), (0.018, 0.04), (0.02, 0.15), (0.018, 0.26), (0, 0.30)], 6), "Wood", sh @ mat_trs((-0.15, 0, 0), (0, 90, 0)))
    md.add(cyl(0.012, 0.012, 0.10, 6, z0=-0.05), "Cloth", sh @ mat_trs((0, 0.0, 0.0), (0, 90, 0)))
    # warp bands and two rows of loom weights
    nb = 13
    for i in range(nb):
        x = -cw / 2 + 0.04 + i * (cw - 0.08) / (nb - 1)
        back = i % 2 == 1
        p0 = on(c_bot - 0.05, 0.075) + V(x, 0, 0)
        p1 = on(hz_t, 0.16 if not back else 0.10) + V(x, 0, 0) + V(0, 0, -0.03)
        wz = 0.24 + (0.07 if back else 0.0) + rng.uniform(-0.02, 0.02)
        p2 = Vector((p1.x, p1.y + (0.03 if back else -0.01), wz + 0.06))
        md.beam(p0, p1, 0.03, 0.004, slot="Cloth", up=n, bevel=0.0, jitter=0)
        md.beam(p1, p2, 0.03, 0.004, slot="Cloth", up=(0, -1, 0), bevel=0.0, jitter=0)
        md.add(torus(0.048, 0.032, 8, 4, squash=0.8), "Stone", mat_trs((p2.x, p2.y, wz), (90, 0, rng.uniform(-10, 10))),
               jitter=0.006, jfreq=8)
    # the rune crystal cluster in an iron cradle on the beam
    cz = beam_c + V(0, 0, 0.055)
    md.add(cyl(0.08, 0.07, 0.035, 8, bevel=0.006), "Metal", mat_trs(cz))
    for k in range(4):
        a = math.radians(45 + 90 * k)
        md.add(tube([cz + V(0.06 * math.cos(a), 0.06 * math.sin(a), 0.02), cz + V(0.09 * math.cos(a), 0.09 * math.sin(a), 0.11),
                     cz + V(0.06 * math.cos(a), 0.06 * math.sin(a), 0.19)], [0.009, 0.008, 0.0], 4), "Metal")
    for (dx, dy, h, r, tl) in ((0, 0, 0.40, 0.06, (0, 0, 0)), (-0.075, 0.0, 0.19, 0.032, (0, -24, 0)),
                               (0.07, 0.01, 0.16, 0.028, (8, 22, 0)), (0.02, -0.05, 0.13, 0.024, (24, 8, 0))):
        md.add(lathe([(0, 0), (r, 0.05 * h / 0.3), (r * 0.92, h * 0.78), (0, h)], 6), "Glyph",
               mat_trs(cz + V(dx, dy, 0.0), tl), hull=True)
    # ground: a weaving sword leaning on the left upright, a basket of yarn, a spare shuttle, spare weights
    sw0 = V(-X - 0.12, -0.30, 0.0)
    sw1 = on(L * 0.45) + V(-X - 0.06, -0.06, 0)
    m, ln = beam_matrix(sw0, sw1, up=(1, 0, 0))
    md.add(box(ln, 0.05, 0.012, bevel=0.003), "Wood", m)
    bk = mat_trs((0.40, -0.40, 0.0))
    md.add(lathe([(0.14, 0.0), (0.18, 0.16), (0.17, 0.165), (0.13, 0.015), (0.0, 0.015)], 10, cap0=True, cap1=False),
           "Wood", bk)
    for z in (0.05, 0.11):
        md.add(torus(0.155 + z * 0.25, 0.008, 10, 3), "Cloth", bk @ mat_trs((0, 0, z)))
    for i, (dx, dy) in enumerate(((-0.05, 0.02), (0.05, 0.04), (0.0, -0.05))):
        md.add(rock(0.065, 0.065, 0.06, rng, 2, 0.05), "Cloth", bk @ mat_trs((dx, dy, 0.14 + 0.01 * i)))
    md.add(lathe([(0, 0), (0.016, 0.04), (0.018, 0.15), (0.016, 0.26), (0, 0.30)], 6), "Wood",
           mat_trs((0.10, -0.36, 0.017), (0, 90, 25)) @ mat_trs((0, 0, -0.15)))
    for i in range(3):
        md.add(torus(0.048, 0.032, 8, 4, squash=0.8), "Stone", mat_trs((-0.35 + i * 0.07, -0.40 + i * 0.03, 0.025),
                                                                      (0, 0, rng.uniform(0, 90))), jitter=0.004, jfreq=8)
    return md.finish()


BUILDERS = {"station": build_station, "ext2": build_ext2, "ext3": build_ext3, "ext4": build_ext4,
            "ext5": build_ext5, "ext6": build_ext6, "ext7": build_ext7, "ext8": build_ext8}
LABELS = {"station": "Runic Station (Meadows)", "ext2": "T2 Carving Block", "ext3": "T3 Hide Stretcher",
          "ext4": "T4 Frost Whetstone", "ext5": "T5 Linen Scroll Rack", "ext6": "T6 Galdr Lectern",
          "ext7": "T7 Ember Reliquary", "ext8": "T8 Northern Rune Loom"}
BUDGET = {"station": 9000}


# ------------------------------------------------------------------------------------------------ export

def export_fbx(info, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.object.select_all(action='DESELECT')
    info["obj"].select_set(True)
    info["col"].select_set(True)
    bpy.context.view_layer.objects.active = info["obj"]
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, object_types={'MESH'}, apply_unit_scale=True,
        apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y', bake_space_transform=True,
        mesh_smooth_type='FACE', use_mesh_modifiers=False, use_tspace=False, use_custom_props=False,
        add_leaf_bones=False, bake_anim=False, path_mode='STRIP', embed_textures=False)
    print(f"[station] exported {path} ({os.path.getsize(path)} bytes)")


# ------------------------------------------------------------------------------------------------ previews

def preview_materials():
    for name, col in SLOT_COLOURS.items():
        m = slot_material(name)
        m.use_nodes = True
        m.use_backface_culling = True
        b = m.node_tree.nodes.get("Principled BSDF")
        b.inputs["Base Color"].default_value = (*col, 1)
        b.inputs["Roughness"].default_value = 0.42 if name == "Metal" else 0.75
        b.inputs["Metallic"].default_value = 0.55 if name == "Metal" else 0.0
    for name in ["Glyph"] + list(AETT_GLOW):
        m = slot_material(name)
        m.use_nodes = True
        m.use_backface_culling = True
        nt = m.node_tree
        b = nt.nodes.get("Principled BSDF")
        if name == "Glyph":
            attr = nt.nodes.new("ShaderNodeAttribute")
            attr.attribute_type = 'OBJECT'
            attr.attribute_name = "glow"
            nt.links.new(attr.outputs["Color"], b.inputs["Base Color"])
            nt.links.new(attr.outputs["Color"], b.inputs["Emission Color"])
        else:
            b.inputs["Base Color"].default_value = (*AETT_GLOW[name], 1)
            b.inputs["Emission Color"].default_value = (*AETT_GLOW[name], 1)
        b.inputs["Emission Strength"].default_value = 1.0
    wire = bpy.data.materials.get("_wire") or bpy.data.materials.new("_wire")
    wire.use_nodes = True
    b = wire.node_tree.nodes.get("Principled BSDF")
    b.inputs["Base Color"].default_value = (0.02, 0.02, 0.02, 1)
    b.inputs["Roughness"].default_value = 1.0
    ground = bpy.data.materials.get("_ground") or bpy.data.materials.new("_ground")
    ground.use_nodes = True
    b = ground.node_tree.nodes.get("Principled BSDF")
    b.inputs["Base Color"].default_value = (0.035, 0.035, 0.04, 1)
    b.inputs["Roughness"].default_value = 0.9
    human = bpy.data.materials.get("_human") or bpy.data.materials.new("_human")
    human.use_nodes = True
    b = human.node_tree.nodes.get("Principled BSDF")
    b.inputs["Base Color"].default_value = (0.16, 0.18, 0.22, 1)
    b.inputs["Roughness"].default_value = 0.8
    label = bpy.data.materials.get("_label") or bpy.data.materials.new("_label")
    label.use_nodes = True
    b = label.node_tree.nodes.get("Principled BSDF")
    b.inputs["Base Color"].default_value = (0.8, 0.8, 0.8, 1)
    b.inputs["Emission Color"].default_value = (0.8, 0.8, 0.8, 1)
    b.inputs["Emission Strength"].default_value = 0.6


def setup_scene():
    sc = bpy.context.scene
    sc.render.engine = 'BLENDER_EEVEE'
    sc.eevee.taa_render_samples = 48
    sc.render.film_transparent = False
    sc.view_settings.view_transform = 'Standard'
    sc.view_settings.look = 'None'
    world = bpy.data.worlds.new("_world") if sc.world is None else sc.world
    sc.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    bg.inputs["Color"].default_value = (0.018, 0.019, 0.022, 1)
    bg.inputs["Strength"].default_value = 1.0
    me = bpy.data.meshes.new("_ground")
    s = 30
    me.from_pydata([(-s, -s, 0), (s, -s, 0), (s, s, 0), (-s, s, 0)], [], [(0, 1, 2, 3)])
    me.materials.append(bpy.data.materials["_ground"])
    g = bpy.data.objects.new("_ground", me)
    sc.collection.objects.link(g)
    g.location.z = -0.0005
    def sun(name, rot, energy, angle=8):
        ld = bpy.data.lights.new(name, 'SUN')
        ld.energy = energy
        ld.angle = math.radians(angle)
        o = bpy.data.objects.new(name, ld)
        o.rotation_euler = Euler([math.radians(r) for r in rot], 'XYZ')
        sc.collection.objects.link(o)
    sun("_key", (50, 0, -35), 2.6)          # from front-left, high
    sun("_fill", (65, 0, 60), 0.9, 20)      # from front-right, lower
    sun("_rim", (55, 0, 165), 2.4)          # from behind
    cam = bpy.data.objects.new("_cam", bpy.data.cameras.new("_cam"))
    sc.collection.objects.link(cam)
    sc.camera = cam
    return cam


def frame_camera(cam, objs, direction=(-0.62, -1.0, 0.52), lens=55, ortho=False, aspect=1.0, margin=1.08):
    pts = [o.matrix_world @ v.co for o in objs for v in o.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    c = (lo + hi) / 2
    dirv = Vector(direction).normalized()
    rot = (-dirv).to_track_quat('-Z', 'Y')
    cam.rotation_euler = rot.to_euler()
    # fit: project points onto the camera plane
    R = rot.to_matrix()
    right, upv = R @ Vector((1, 0, 0)), R @ Vector((0, 1, 0))
    xs = [(p - c).dot(right) for p in pts]
    ys = [(p - c).dot(upv) for p in pts]
    cx, cy = (max(xs) + min(xs)) / 2, (max(ys) + min(ys)) / 2
    w, h = (max(xs) - min(xs)) * margin, (max(ys) - min(ys)) * margin
    c = c + right * cx + upv * cy
    cd = cam.data
    if ortho:
        cd.type = 'ORTHO'
        cd.ortho_scale = max(w, h * aspect)
        cam.location = c + dirv * 30
    else:
        cd.type = 'PERSP'
        cd.lens = lens
        cd.sensor_fit = 'AUTO'
        fov = 2 * math.atan(cd.sensor_width / (2 * lens))
        depth = max((p - c).dot(dirv) for p in pts)
        dist = max(w, h * aspect) / 2 / math.tan(fov / 2) + depth
        cam.location = c + dirv * dist
    cd.clip_end = 200


def render(path, res=(1024, 1024)):
    sc = bpy.context.scene
    sc.render.resolution_x, sc.render.resolution_y = res
    sc.render.resolution_percentage = 100
    sc.render.filepath = path
    sc.render.image_settings.file_format = 'PNG'
    bpy.ops.render.render(write_still=True)
    print(f"[station] rendered {path}")


def human_silhouette():
    """A 1.8 m figure (scale reference only)."""
    md = Model("_human", ["Stone"], 1)
    for sx in (-1, 1):
        md.add(cyl(0.075, 0.06, 0.86, 8), "Stone", mat_trs((sx * 0.1, 0, 0.0)))
        md.add(cyl(0.05, 0.045, 0.62, 8), "Stone", mat_trs((sx * 0.25, 0, 1.47), (0, 180 - sx * 8, 0)))
    md.add(cyl(0.17, 0.22, 0.62, 10), "Stone", mat_trs((0, 0, 0.84)))
    md.add(cyl(0.05, 0.05, 0.1, 8), "Stone", mat_trs((0, 0, 1.46)))
    md.add(rock(0.105, 0.115, 0.13, random.Random(1), 2, 0.0), "Stone", mat_trs((0, 0, 1.67)))
    mesh = bpy.data.meshes.new("_human")
    md.bm.to_mesh(mesh)
    md.bm.free()
    mesh.materials.append(bpy.data.materials["_human"])
    o = bpy.data.objects.new("_human", mesh)
    bpy.context.scene.collection.objects.link(o)
    return o


def make_previews(infos, outdir):
    os.makedirs(outdir, exist_ok=True)
    preview_materials()
    cam = setup_scene()
    objs = {k: i["obj"] for k, i in infos.items()}
    # 1) 3/4 views, smooth-shaded, placeholder slot colours
    for k, o in objs.items():
        for other in objs.values():
            other.hide_render = other is not o
        frame_camera(cam, [o])
        render(os.path.join(outdir, f"{k}.png"))
    # 2) form views: flat-shaded + wireframe overlay
    wires = {}
    for k, o in objs.items():
        for p in o.data.polygons:
            p.use_smooth = False
        w = bpy.data.objects.new(o.name + "_wire", o.data)
        bpy.context.scene.collection.objects.link(w)
        mod = w.modifiers.new("wire", 'WIREFRAME')
        mod.thickness = 0.0035
        mod.use_replace = True
        mod.use_even_offset = False
        for s in w.material_slots:
            s.link = 'OBJECT'
            s.material = bpy.data.materials["_wire"]
        w.hide_render = True
        wires[k] = w
    for k, o in objs.items():
        for kk, other in objs.items():
            other.hide_render = kk != k
            wires[kk].hide_render = kk != k
        frame_camera(cam, [o])
        render(os.path.join(outdir, f"{k}_form.png"))
    for w in wires.values():
        w.hide_render = True
    for o in objs.values():
        for p in o.data.polygons:
            p.use_smooth = True
    # 3) lineup with a human for scale
    if len(objs) == len(BUILDERS):
        order = list(BUILDERS)
        x = 0.0
        placed = []
        for k in order:
            o = objs[k]
            o.hide_render = False
            sx = infos[k]["size"][0]
            o.location.x = x + sx / 2
            placed.append((k, x + sx / 2))
            x += sx + 0.55
        h = human_silhouette()
        h.location.x = x + 0.2
        bpy.context.view_layer.update()
        for k, cx in placed:
            cu = bpy.data.curves.new("_lbl_" + k, 'FONT')
            cu.body = LABELS[k]
            cu.size = 0.15
            cu.align_x = 'CENTER'
            t = bpy.data.objects.new("_lbl_" + k, cu)
            t.data.materials.append(bpy.data.materials["_label"])
            t.location = (cx, -1.25, 0.02)
            t.rotation_euler = (math.radians(70), 0, 0)
            bpy.context.scene.collection.objects.link(t)
        cu = bpy.data.curves.new("_lbl_h", 'FONT')
        cu.body = "1.8 m"
        cu.size = 0.15
        cu.align_x = 'CENTER'
        t = bpy.data.objects.new("_lbl_h", cu)
        t.data.materials.append(bpy.data.materials["_label"])
        t.location = (x + 0.2, -1.25, 0.02)
        t.rotation_euler = (math.radians(70), 0, 0)
        bpy.context.scene.collection.objects.link(t)
        bpy.context.view_layer.update()
        frame_camera(cam, list(objs.values()) + [h], direction=(0.0, -1.0, 0.30), ortho=True, aspect=2400 / 760,
                     margin=1.05)
        render(os.path.join(outdir, "lineup.png"), (2400, 760))


# ------------------------------------------------------------------------------------------------ main

# ------------------------------------------------------------------------------------------------ final look (stage 3)
# Previews of the in-game look: every slot dressed from station_materials.json exactly as the mod will dress it at
# runtime (vanilla donor albedo x _Color tint, uv0 x _MainTex_ST, point filtering like the donor textures, the donor
# normal map at _BumpScale, smoothness, emission colour x intensity). Textures come from _ref/textures (extracted
# offline, reference only).

LOOK_JSON = os.path.join(HERE, "station_materials.json")
TEX_DIR = os.path.join(HERE, "_ref", "textures")
EMISSION_PREVIEW = 0.5     # Blender's Standard view clips HDR emission to white; the game's bloom spreads it instead


def _tex_files(donor):
    src = donor.get("texture_from") or donor
    alb = os.path.join(TEX_DIR, src["albedo"] + ".png")
    nrm = os.path.join(TEX_DIR, src["albedo"] + "_nrm.png") if src.get("normal") else None
    if not os.path.exists(alb):
        raise RuntimeError(f"missing reference texture {alb}: run export_donor_textures.py (see _ref/textures/README.md)")
    return alb, (nrm if nrm and os.path.exists(nrm) else None)


def _image(path, colour):
    name = os.path.basename(path)
    img = bpy.data.images.get(name) or bpy.data.images.load(path)
    img.colorspace_settings.name = colour
    return img


def glyph_ramp(spec):
    """The carved-glow emission ramp, generated exactly as station_materials.json tells the runtime to build it."""
    w, h = spec["size"]
    e0, e1, power = spec["edge0"], spec["edge1"], spec["power"]
    r0, r1, base = spec["rim0"], spec["rim1"], spec["wall"]
    sst = lambda a, b, x: (lambda t: t * t * (3 - 2 * t))(max(0.0, min(1.0, (x - a) / (b - a))))
    img = bpy.data.images.get("_glyph_ramp")
    if img is None:
        img = bpy.data.images.new("_glyph_ramp", w, h, alpha=False, float_buffer=False)
        img.colorspace_settings.name = "sRGB"
    px = []
    for y in range(h):
        for x in range(w):
            u = (x + 0.5) / w
            v = sst(r0, r1, u) * (base + (1 - base) * sst(e0, e1, u) ** power)
            px += [v, v, v, 1.0]
    img.pixels = px
    return img


def look_material(name, slot_spec, look):
    donor = dict(look["donors"][slot_spec["donor"]])
    if "base" in donor:
        base = look["donors"][donor["base"]]
        for k in ("glossiness", "metallic", "bump_scale"):
            donor.setdefault(k, base.get(k))
    alb, nrm = _tex_files(donor)
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    mat.use_backface_culling = True
    nt = mat.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    uvn = nt.nodes.new("ShaderNodeUVMap")
    uvn.uv_map = "UVMap"
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.vector_type = 'POINT'
    stv = slot_spec["ST"]
    mp.inputs["Scale"].default_value = (stv[0], stv[1], 1.0)
    nt.links.new(uvn.outputs["UV"], mp.inputs["Vector"])
    ti = nt.nodes.new("ShaderNodeTexImage")
    ti.image = _image(alb, "sRGB")
    ti.interpolation = 'Linear'           # smooth, mip-mapped (the runtime uses bilinear copies, see the JSON)
    nt.links.new(mp.outputs["Vector"], ti.inputs["Vector"])
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = 'RGBA'
    mix.blend_type = 'MULTIPLY'
    mix.inputs[0].default_value = 1.0
    nt.links.new(ti.outputs["Color"], mix.inputs[6])
    mix.inputs[7].default_value = tuple(slot_spec["tint"])
    nt.links.new(mix.outputs[2], bsdf.inputs["Base Color"])
    if nrm and (donor.get("bump_scale") or 0) > 0:
        tn = nt.nodes.new("ShaderNodeTexImage")
        tn.image = _image(nrm, "Non-Color")
        tn.interpolation = 'Linear'
        nt.links.new(mp.outputs["Vector"], tn.inputs["Vector"])
        nm = nt.nodes.new("ShaderNodeNormalMap")
        nm.uv_map = "UVMap"
        nm.inputs["Strength"].default_value = float(donor.get("bump_scale") or 1.0)
        nt.links.new(tn.outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    gloss = float(donor.get("glossiness") or 0.0)
    bsdf.inputs["Roughness"].default_value = max(0.3, 1.0 - gloss)
    is_iron = slot_spec["donor"] == "iron"
    bsdf.inputs["Metallic"].default_value = 0.75 if is_iron else 0.0
    em = slot_spec.get("emission")
    if em:
        c = em["colour"]
        tr = nt.nodes.new("ShaderNodeTexImage")              # the carved-glow ramp, sampled at uv0 x ST (ST = 1)
        tr.image = glyph_ramp(look["glyph_ramp"])
        tr.interpolation = 'Linear'
        tr.extension = 'EXTEND'
        nt.links.new(mp.outputs["Vector"], tr.inputs["Vector"])
        mc = nt.nodes.new("ShaderNodeMix")
        mc.data_type = 'RGBA'
        mc.blend_type = 'MULTIPLY'
        mc.inputs[0].default_value = 1.0
        nt.links.new(tr.outputs["Color"], mc.inputs[6])
        mc.inputs[7].default_value = (c[0], c[1], c[2], 1.0)
        nt.links.new(mc.outputs[2], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = em["intensity"] * EMISSION_PREVIEW
    return mat


# Bundle roots that carry sail materials but are NOT ZNetScene prefabs in 1.0.21 (UnityPy over the client bundle,
# 2026-11-18): the runtime looks donors up with ZNetScene.GetPrefab(prefab).transform.Find(renderer), so a locator through
# one of these never resolves in game. linen once pointed at VikingShip / drakkar_sail/Drakkar_Sail / sail_mat; the same
# sail_white texture is on the Karve (prefab Karve, ship/mast/Karve_Sail/Karve_Sail, material sail_white).
NOT_ZNETSCENE_ROOTS = {"drakkar_sail", "karve_sail", "sail"}


def check_look_locators(look):
    """station_materials.json is hand-kept (no script writes it): refuse a donor locator the game cannot resolve."""
    for key, d in look["donors"].items():
        for loc in (d, d.get("texture_from") or {}):
            path = loc.get("renderer") or ""
            root = path.split("/")[0].strip().lower()
            if root in NOT_ZNETSCENE_ROOTS or (loc.get("prefab") == "VikingShip" and root == "drakkar_sail"):
                raise RuntimeError(f"station_materials.json donor '{key}': '{loc.get('prefab')}/{path}' is not reachable from a "
                                   "ZNetScene prefab in 1.0.21 (see NOT_ZNETSCENE_ROOTS)")


def apply_look(infos, look):
    check_look_locators(look)
    for k, info in infos.items():
        obj = info["obj"]
        spec = look["models"][info["name"]]
        names = [m.name for m in obj.data.materials]
        if set(names) != set(spec):
            raise RuntimeError(f"{info['name']}: slots {names} vs station_materials.json {sorted(spec)}")
        for i, ms in enumerate(obj.material_slots):
            ms.link = 'OBJECT'
            ms.material = look_material(f"look_{info['name']}_{names[i]}", spec[names[i]], look)


def setup_final_scene(dusk=False):
    sc = bpy.context.scene
    sc.render.engine = 'BLENDER_EEVEE'
    sc.eevee.taa_render_samples = 64
    sc.view_settings.view_transform = 'Standard'
    sc.view_settings.look = 'None'
    world = sc.world or bpy.data.worlds.new("_world")
    sc.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    bg.inputs["Color"].default_value = (0.010, 0.014, 0.032, 1) if dusk else (0.030, 0.033, 0.040, 1)
    bg.inputs["Strength"].default_value = 1.0
    for o in list(bpy.data.objects):
        if o.name.startswith(("_key", "_fill", "_rim", "_ground", "_cam")):
            bpy.data.objects.remove(o, do_unlink=True)
    gm = bpy.data.materials.get("_ground_final") or bpy.data.materials.new("_ground_final")
    gm.use_nodes = True
    b = gm.node_tree.nodes.get("Principled BSDF")
    b.inputs["Base Color"].default_value = (0.055, 0.053, 0.050, 1) if not dusk else (0.05, 0.05, 0.055, 1)
    b.inputs["Roughness"].default_value = 0.95
    me = bpy.data.meshes.new("_ground")
    s = 40
    me.from_pydata([(-s, -s, 0), (s, -s, 0), (s, s, 0), (-s, s, 0)], [], [(0, 1, 2, 3)])
    me.materials.append(gm)
    g = bpy.data.objects.new("_ground", me)
    sc.collection.objects.link(g)
    g.location.z = -0.0005

    def sun(name, rot, energy, colour, angle=6):
        ld = bpy.data.lights.new(name, 'SUN')
        ld.energy = energy
        ld.color = colour
        ld.angle = math.radians(angle)
        o = bpy.data.objects.new(name, ld)
        o.rotation_euler = Euler([math.radians(r) for r in rot], 'XYZ')
        sc.collection.objects.link(o)
    if dusk:
        sun("_key", (80, 0, -60), 1.1, (1.0, 0.52, 0.28), 3)      # the last of the sun, grazing
        sun("_fill", (55, 0, 120), 0.32, (0.45, 0.6, 1.0), 25)    # blue hour sky
    else:
        sun("_key", (48, 0, -38), 3.0, (1.0, 0.86, 0.70))           # warm key, front-left
        sun("_fill", (62, 0, 62), 0.9, (0.62, 0.76, 1.0), 25)       # cool fill, front-right
        sun("_rim", (58, 0, 168), 1.6, (1.0, 0.95, 0.88))           # rim from behind
    cam = bpy.data.objects.new("_cam", bpy.data.cameras.new("_cam"))
    sc.collection.objects.link(cam)
    sc.camera = cam
    _bloom(sc, strong=dusk)
    return cam


def _bloom(sc, strong=False):
    """A light bloom over the emissive glyphs, like the game's post stack (bloom 0.3 over threshold 0.7)."""
    try:
        ng = bpy.data.node_groups.get("_comp") or bpy.data.node_groups.new("_comp", "CompositorNodeTree")
        for n in list(ng.nodes):
            ng.nodes.remove(n)
        if not ng.interface.items_tree:
            ng.interface.new_socket("Image", in_out='OUTPUT', socket_type='NodeSocketColor')
        rl = ng.nodes.new("CompositorNodeRLayers")
        gl = ng.nodes.new("CompositorNodeGlare")
        if "Type" in gl.inputs:                       # Blender 5.x: the glare type is a menu socket
            gl.inputs["Type"].default_value = 'Bloom'
        else:
            gl.glare_type = 'BLOOM'
        for k, v in (("Threshold", 1.0), ("Strength", 0.7 if strong else 0.45), ("Size", 0.55)):
            if k in gl.inputs:
                gl.inputs[k].default_value = v
        go = ng.nodes.new("NodeGroupOutput")
        ng.links.new(rl.outputs["Image"], gl.inputs["Image"])
        ng.links.new(gl.outputs["Image"], go.inputs[0])
        sc.compositing_node_group = ng
        sc.render.use_compositing = True
    except Exception as e:
        print(f"[station] bloom skipped: {e}")


def _labels(placed, extra_x, z_y=-1.25):
    for k, cx in placed + [("human", extra_x)]:
        cu = bpy.data.curves.new("_lbl_" + k, 'FONT')
        cu.body = LABELS.get(k, "1.8 m")
        cu.size = 0.15
        cu.align_x = 'CENTER'
        t = bpy.data.objects.new("_lbl_" + k, cu)
        t.data.materials.append(bpy.data.materials["_label"])
        t.location = (cx, z_y, 0.02)
        t.rotation_euler = (math.radians(70), 0, 0)
        bpy.context.scene.collection.objects.link(t)


def make_final_previews(infos, outdir):
    os.makedirs(outdir, exist_ok=True)
    look = json.load(open(LOOK_JSON))
    preview_materials()                       # the label / human helper materials
    apply_look(infos, look)
    objs = {k: i["obj"] for k, i in infos.items()}
    cam = setup_final_scene()
    for k, o in objs.items():
        for other in objs.values():
            other.hide_render = other is not o
        frame_camera(cam, [o], lens=55)
        render(os.path.join(outdir, f"{k}.png"))
    if "station" in objs:
        st = objs["station"]
        for other in objs.values():
            other.hide_render = other is not st
        target = Vector((0.10, 0.25, 1.33))
        d = Vector((-0.30, -1.0, 0.12)).normalized()
        cam.location = target + d * 2.15
        cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
        cam.data.type = 'PERSP'
        cam.data.lens = 50
        render(os.path.join(outdir, "station_slab_closeup.png"))
    if len(objs) == len(BUILDERS):
        order = list(BUILDERS)
        x = 0.0
        placed = []
        for k in order:
            o = objs[k]
            o.hide_render = False
            sx = infos[k]["size"][0]
            o.location = (x + sx / 2, 0, 0)
            o.rotation_euler = (0, 0, 0)
            placed.append((k, x + sx / 2))
            x += sx + 0.55
        h = bpy.data.objects.get("_human") or human_silhouette()
        h.location = (x + 0.2, 0, 0)
        h.hide_render = False
        for o in list(bpy.data.objects):
            if o.name.startswith("_lbl_"):
                bpy.data.objects.remove(o, do_unlink=True)
        _labels(placed, x + 0.2)
        bpy.context.view_layer.update()
        frame_camera(cam, list(objs.values()) + [h], direction=(0.0, -1.0, 0.30), ortho=True, aspect=2400 / 760,
                     margin=1.05)
        render(os.path.join(outdir, "lineup.png"), (2400, 760))
        # dusk: the station with its seven extensions round it, within 5 m, as a player would build them
        for o in list(bpy.data.objects):
            if o.name.startswith("_lbl_"):
                bpy.data.objects.remove(o, do_unlink=True)
        h.hide_render = True
        cam = setup_final_scene(dusk=True)
        objs["station"].location = (0, 0, 0)
        objs["station"].rotation_euler = (0, 0, 0)
        ring = [("ext2", 195), ("ext3", 162), ("ext4", 129), ("ext8", 96), ("ext5", 63), ("ext6", 30), ("ext7", -3)]
        for k, ang in ring:                   # the tall loom stands behind the slab, where it shows above it
            a = math.radians(ang)
            r = 3.6
            p = Vector((r * math.cos(a), r * math.sin(a) + 0.5, 0))
            o = objs[k]
            o.location = p
            to_c = (Vector((0, 0.5, 0)) - p).normalized()
            o.rotation_euler = (0, 0, math.atan2(to_c.y, to_c.x) - math.atan2(-1, 0))
            o.hide_render = False
        objs["station"].hide_render = False
        for mat in bpy.data.materials:
            if mat.name.startswith("look_") and mat.node_tree:
                b = mat.node_tree.nodes.get("Principled BSDF")
                if b and b.inputs["Emission Strength"].default_value > 0:
                    b.inputs["Emission Strength"].default_value *= 1.6
        bpy.context.view_layer.update()
        target = Vector((0.0, 1.1, 0.7))
        d = Vector((-0.15, -1.0, 0.55)).normalized()
        cam.location = target + d * 10.0
        cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
        cam.data.type = 'PERSP'
        cam.data.lens = 32
        render(os.path.join(outdir, "dusk.png"), (1600, 1000))



def make_icon_renders(infos, outdir):
    """Build-menu icon renders: each model alone in the approved final look (station_materials.json), a high 3/4 view
    from the front-left like the station's painted icon, transparent background, no ground, framed tight, the glyph
    glow lifted so it still reads at 128 px. tools/make_icons.py turns <model>.png into the 128 px icons (outline,
    shadow) in Assets/Icons/generated/."""
    os.makedirs(outdir, exist_ok=True)
    look = json.load(open(LOOK_JSON))
    preview_materials()
    apply_look(infos, look)
    for mat in bpy.data.materials:
        if mat.name.startswith("look_") and mat.node_tree:
            b = mat.node_tree.nodes.get("Principled BSDF")
            if b and b.inputs["Emission Strength"].default_value > 0:
                b.inputs["Emission Strength"].default_value *= 1.8
    objs = {k: i["obj"] for k, i in infos.items()}
    cam = setup_final_scene()
    g = bpy.data.objects.get("_ground")
    if g:
        g.hide_render = True
    sc = bpy.context.scene
    sc.render.film_transparent = True
    for k, o in objs.items():
        for other in objs.values():
            other.hide_render = other is not o
        o.location = (0, 0, 0)
        o.rotation_euler = (0, 0, 0)
        bpy.context.view_layer.update()
        frame_camera(cam, [o], direction=(-0.62, -1.0, 0.78), lens=85, margin=1.02)
        render(os.path.join(outdir, f"{infos[k]['name']}.png"), (512, 512))
    sc.render.film_transparent = False


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = os.path.join(UNITY, "Assets", "Runic", "Station")
    previews = None
    final = None
    icons = None
    export = True
    models = []
    i = 0
    while i < len(argv):
        a = argv[i]
        if a == "--out":
            out = os.path.abspath(argv[i + 1]); i += 1
        elif a == "--previews":
            previews = os.path.abspath(argv[i + 1]); i += 1
        elif a == "--final":
            final = os.path.abspath(argv[i + 1]); i += 1
        elif a == "--icons":
            icons = os.path.abspath(argv[i + 1]); i += 1
        elif a == "--free-geometry":
            LOCK["on"] = False
        elif a == "--no-export":
            export = False
        elif a == "all":
            models += list(BUILDERS)
        elif a in BUILDERS:
            models.append(a)
        else:
            raise SystemExit(f"unknown argument {a!r}; models: all {' '.join(BUILDERS)}")
        i += 1
    models = list(dict.fromkeys(models or list(BUILDERS)))

    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for me in list(bpy.data.meshes):
        bpy.data.meshes.remove(me)
    sc = bpy.context.scene
    sc.unit_settings.system = 'METRIC'
    sc.unit_settings.scale_length = 1.0

    infos = {}
    for k in models:
        info = BUILDERS[k]()
        budget = BUDGET.get(k, 5000) * (2 if os.environ.get("STATION_COST") else 1)
        if info["tris"] > budget:
            raise RuntimeError(f"{k}: {info['tris']} tris exceeds the {budget} budget")
        infos[k] = info
        if export:
            export_fbx(info, os.path.join(out, info["name"] + ".fbx"))
    if previews:
        make_previews(infos, previews)
    if final:
        make_final_previews(infos, final)
    if icons:
        make_icon_renders(infos, icons)


main()
