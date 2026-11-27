# make_armor.py - builds Runic's class armour pieces procedurally: 12 custom helmets and a kit of RIGID plates per
# class and tier that ride the player's bones over vanilla's skinned chest/legs (which stay as the base layer).
#
#   blender --background --factory-startup --python unity/blender/make_armor.py -- <class|all> <tier|all> <part|all> [out_dir]
#   e.g.  ... -- all all all          every piece      ... -- Paladin 4 pauldron_l      one piece
#   (through the RAM gate: ~/valheim-testbed/heavy.sh 4G runic-blender blender --background --python ...)
#
# Writes one FBX per piece to unity/blender/out/armor/<Class>_T<tier>_<part>.fbx (NOT under unity/Assets: nothing
# here is in a bundle yet; stage 1 is shapes for approval) and merges the attach data into
# unity/blender/armor_attach.json. Deterministic: fixed seed, no randomness outside it.
#
# STAGE 1 (2026-11-17): form only. Material SLOTS, UV0 and the attach manifest are final-shaped so stage 3 (texture)
# builds on them; colours are placeholders the preview script assigns.
#
# SPACES (see armor_ref.py): every piece is modelled in place on the vanilla Player rig's bind pose, read from the
# game's own bundle (_ref/Player.json: the 53-bone body, its bind poses and Helmet_attach), in Blender axes
# (Z up, the figure faces -Y, its LEFT is +X). The fit is checked against the real body AND the vanilla donor
# chest/legs of that class and tier, so plates sit over the base layer instead of through it.
#   - helmets are exported in Helmet_attach space (VisEquipment.m_helmet): the FBX goes under the item prefab's
#     "attach" child exactly like a vanilla helmet (AttachItem zeroes "attach" itself, children keep theirs).
#   - plates are exported around their own centre (SKINNED-CHARACTER-BUNDLE-FACTS 8b: the holder's origin is the
#     prop's centre). armor_attach.json gives, per piece, the bone and the transform of an ANCHOR child to create
#     on it: localScale 0.01 (bones sit at world scale ~95: Armature x100, Visual x0.95, FACTS 8), and a
#     localRotation that undoes the bone's bind rotation, so in the bind pose the anchor is axis-aligned with the
#     character and the mesh needs no further offset. Same trick as vanilla's Helmet_attach (scale 0.01).
#
# MATERIAL SLOTS (Unity imports one submesh per slot IN THIS ORDER, only the slots a piece uses; the manifest lists
# them per piece): Metal, Leather, Fur (fur/cloth), Glyph (rune strokes, the mod lights them in the class colour),
# Crystal (focus/ember/ice crystals, the tier's glow). UV0 is world-scaled (1 UV = UV_METRES), triplanar per face.

import json
import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector, noise
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import armor_ref as R  # noqa: E402

SEED = 4127
SLOTS = ["Metal", "Leather", "Fur", "Glyph", "Crystal", "Mail", "Gilt", "Bone", "Wood"]
METAL, LEATHER, FUR, GLYPH, CRYSTAL, MAIL, GILT, BONE, WOOD = range(9)
UV_METRES = 0.5
CLASSES = ["Mage", "SpellSword", "Paladin"]
TIERS = [1, 2, 3, 4]

# Vanilla base layer per class/tier (Features/Items/ArmorSets.cs Donors): chest, legs. Fit obstacles only.
DONORS = {
    "Mage": [("ArmorTrollLeatherChest", "ArmorTrollLeatherLegs"), ("ArmorFenringChest", "ArmorFenringLegs"),
             ("ArmorMageChest_Ashlands", "ArmorMageLegs_Ashlands"), ("ArmorMageChest", "ArmorMageLegs")],
    "SpellSword": [("ArmorRootChest", "ArmorRootLegs"), ("ArmorWolfChest", "ArmorWolfLegs"),
                   ("ArmorAshlandsMediumChest", "ArmorAshlandsMediumlegs"), ("ArmorDeepNorthMediumChest", "ArmorDeepNorthMediumlegs")],
    "Paladin": [("ArmorBronzeChest", "ArmorBronzeLegs"), ("ArmorPaddedCuirass", "ArmorPaddedGreaves"),
                ("ArmorFlametalChest", "ArmorFlametalLegs"), ("ArmorCarapaceChest", "ArmorCarapaceLegs")],
}
# T4 base layers before the owner's "fix t4 plates" / option B pick (2026-11-17): the vanilla Deep North sets. Used only
# to rebuild today's T4 plates as the named alternates <plate>_v1. ArmorSets.cs still lists these until it is changed.
DONORS_V1_T4 = {"Mage": ("ArmorDeepNorthMageChest", "ArmorDeepNorthMagelegs"),
                "SpellSword": ("ArmorDeepNorthMediumChest", "ArmorDeepNorthMediumlegs"),
                "Paladin": ("ArmorDeepNorthHeavyChest", "ArmorDeepNorthHeavylegs")}
# T4 plate fix (owner 2026-11-17: "fix t4 plates"): build switches. STRICT clears the base layer everywhere (no median
# filter, longer reach) so plates sit fully over it; DONOR_OVERRIDE swaps a class/tier's base layer (option B).
FIT = {"strict": False, "legacy": False}   # T4 builds are strict by default (option B approved); legacy = today's v1
DONOR_OVERRIDE = {}
T4_BASE_B = {"Mage": ("ArmorMageChest", "ArmorMageLegs"),            # Mistlands robe: shoulders 3.7 cm vs DN 5.0
             "Paladin": ("ArmorCarapaceChest", "ArmorCarapaceLegs"),  # Mistlands carapace: 2.6 cm vs DN Heavy 5.8
             "SpellSword": ("ArmorDeepNorthMediumChest", "ArmorDeepNorthMediumlegs")}  # already slim (2.7): kept


def donors_for(cls, tier):
    if tier == 4 and FIT["legacy"]:
        return DONORS_V1_T4[cls]
    return DONOR_OVERRIDE.get((cls, tier), DONORS[cls][tier - 1])


def strict_for(tier):
    """The strict fit (base layer fully cleared) is the T4 default since the owner approved option B."""
    return FIT["strict"] or (tier == 4 and not FIT["legacy"])


DONOR_HELMETS = {
    "Mage": ["HelmetTrollLeather", "HelmetFenring", "HelmetMage_Ashlands", "HelmetDNMage"],
    "SpellSword": ["HelmetRoot", "HelmetDrake", "HelmetAshlandsMediumHood", "HelmetDNMediumHood"],
    "Paladin": ["HelmetBronze", "HelmetPadded", "HelmetFlametal", "HelmetDNHeavy"],
}

# part -> bone it rides (Valheim humanoid bone names, read from the body's SkinnedMeshRenderer bone list)
PARTS = {
    "Mage": {"helmet": "Helmet_attach", "mantle_l": "LeftShoulder", "mantle_r": "RightShoulder", "belt": "Hips"},
    "SpellSword": {"helmet": "Helmet_attach", "pauldron_l": "LeftArm", "bracer_l": "LeftForeArm",
                   "bracer_r": "RightForeArm", "belt": "Hips"},
    "Paladin": {"helmet": "Helmet_attach", "pauldron_l": "LeftArm", "pauldron_r": "RightArm", "gorget": "Spine2",
                "tasset_l": "LeftUpLeg", "tasset_r": "RightUpLeg"},
}
BUDGET = {"helmet": 2500, "plate": 1500, "kit": 6000}

# Helmet slots redone on owner review (2026-11-17): they carry two variants (A, B) for the owner to choose from,
# plus the first pass as helmet_v1.
REDO = {("Mage", 1), ("Mage", 2), ("Mage", 3), ("Mage", 4),
        ("Paladin", 1), ("Paladin", 2), ("Paladin", 3), ("Paladin", 4)}

# The owner's pick per redone slot (step-2 shape approval, 2026-11-17: "B all"). The chosen variant is exported as
# the plain "helmet" part; the other variant and the first pass stay as named alternates (helmet_A, helmet_v1).
CHOSEN = {ct: "B" for ct in REDO}
CHOSEN[("Mage", 4)] = "A"
APPROVALS = {ct: "shapes approved (B), 2026-11-17, owner: \"B all\"" for ct in REDO}
APPROVALS[("Mage", 3)] = "shapes approved (B), 2026-11-17, owner: \"B\""
APPROVALS[("Mage", 4)] = "shapes approved (A), 2026-11-17, owner: \"t4 mage go a\""
T4_PLATE_STATUS = "Option B approved, 2026-11-17 (strict fit over the slimmer T4 base)"
# Plain helmets the owner approved as first modelled.
APPROVED_PLAIN = {("SpellSword", t): "shapes approved, 2026-11-17, owner: \"approve spellsword\"" for t in (1, 2, 3, 4)}


def parts_for(cls, tier):
    out = []
    for p in PARTS[cls]:
        if p == "helmet" and (cls, tier) in REDO:
            if (cls, tier) in CHOSEN:
                alt = "helmet_A" if CHOSEN[(cls, tier)] == "B" else "helmet_B"
                out += ["helmet", alt, "helmet_v1"]
            else:
                out += ["helmet_A", "helmet_B", "helmet_v1"]
        else:
            out.append(p)
    if tier == 4:
        # today's T4 plates (vanilla Deep North base, standard fit) kept as named alternates
        out += [p + "_v1" for p in PARTS[cls] if p != "helmet"]
        if cls == "SpellSword":
            # the option-B bracers before the bracer fix (strict fit, inflated over the base's elbow cuff)
            out += ["bracer_l_v2", "bracer_r_v2"]
    return out


def bone_for(cls, part):
    if part.startswith("helmet"):
        return "Helmet_attach"
    return PARTS[cls][part[:-3] if part.endswith(("_v1", "_v2")) else part]

# Runes per class (Futhark order index into GLYPHS): Mage = Ansuz, Kenaz, Laguz, Perthro, Ingwaz;
# SpellSword = Tiwaz, Sowilo, Uruz, Thurisaz, Raidho; Paladin = Algiz, Tiwaz, Othala, Dagaz, Ehwaz.
CLASS_RUNES = {"Mage": [3, 5, 20, 13, 21], "SpellSword": [16, 15, 1, 2, 4], "Paladin": [14, 16, 23, 22, 18]}

# Core/Vfx/RuneGlyphs.cs Strokes, copied verbatim (x 0..1 left->right, y 0..1 TOP->bottom).
GLYPHS = [
    [[.3, 0, .3, 1], [.3, .36, .78, .04], [.3, .62, .78, .3]],
    [[.3, 1, .3, 0, .72, .34, .72, 1]],
    [[.3, 0, .3, 1], [.3, .26, .74, .5, .3, .74]],
    [[.3, 0, .3, 1], [.3, .04, .74, .34], [.3, .3, .74, .6]],
    [[.3, 0, .3, 1], [.3, 0, .72, .24, .3, .48, .74, 1]],
    [[.72, .12, .3, .5, .72, .88]],
    [[.2, .04, .8, .96], [.8, .04, .2, .96]],
    [[.3, 0, .3, 1], [.3, 0, .72, .26, .3, .52]],
    [[.25, 0, .25, 1], [.75, 0, .75, 1], [.25, .32, .75, .62]],
    [[.5, 0, .5, 1], [.28, .34, .72, .62]],
    [[.5, 0, .5, 1]],
    [[.46, .14, .2, .42, .46, .7], [.54, .3, .8, .58, .54, .86]],
    [[.5, 0, .5, 1], [.5, 0, .78, .22], [.5, 1, .22, .78]],
    [[.3, 0, .3, 1], [.3, 0, .72, .26, .72, .02], [.3, 1, .72, .74, .72, .98]],
    [[.5, 0, .5, 1], [.5, .46, .18, .06], [.5, .46, .82, .06]],
    [[.66, 0, .3, .42, .7, .58, .34, 1]],
    [[.5, 0, .5, 1], [.18, .32, .5, 0, .82, .32]],
    [[.3, 0, .3, 1], [.3, 0, .72, .25, .3, .5, .72, .75, .3, 1]],
    [[.22, 0, .22, 1], [.78, 0, .78, 1], [.22, 0, .5, .36, .78, 0]],
    [[.22, 0, .22, 1], [.78, 0, .78, 1], [.22, 0, .78, .42], [.78, 0, .22, .42]],
    [[.35, 0, .35, 1], [.35, 0, .72, .32]],
    [[.5, .14, .82, .5, .5, .86, .18, .5, .5, .14]],
    [[.2, 0, .2, 1, .8, 0, .8, 1, .2, 0]],
    [[.5, 0, .82, .36, .2, 1], [.5, 0, .18, .36, .8, 1]],
]

# Tier styling shared by all classes: T1 rough bronze/leather, T2 iron + wolf fur, T3 black metal/flametal refined
# with ember, T4 frost-steel ornate with ice.
STYLE = {
    1: dict(rough=0.0024, seg=16, rim=0.0045, fur=False, runes=1, crystal=0.0, dents=4, chip=0.35),
    2: dict(rough=0.0010, seg=18, rim=0.0050, fur=True, runes=2, crystal=0.0, dents=2, chip=0.12),
    3: dict(rough=0.0, seg=20, rim=0.0045, fur=False, runes=3, crystal=1.0, dents=0, chip=0.0),
    4: dict(rough=0.0, seg=22, rim=0.0055, fur=True, runes=3, crystal=1.5, dents=0, chip=0.0),
}


def lerp(a, b, t):
    return a + (b - a) * t


def smooth(t):
    t = max(0.0, min(1.0, t))
    return t * t * (3 - 2 * t)


def rad(d):
    return math.radians(d)


# ------------------------------------------------------------------------------------------------ geometry kernel

class Piece:
    """One exported mesh: a bmesh in Blender world space (on the bind-pose rig) plus its slot indices."""

    def __init__(self, name):
        self.name = name
        self.bm = bmesh.new()
        self.notes = []
        self.glyph_top = self.bm.faces.layers.int.new("glyph_top")   # texture phase: lit floor of a rune cut

    def v(self, co):
        return self.bm.verts.new(co)

    def face(self, vs, slot):
        out = []
        for x in vs:
            if not out or out[-1] is not x:
                out.append(x)
        if len(out) > 2 and out[0] is out[-1]:
            out.pop()
        if len(out) < 3:
            return None
        f = self.bm.faces.new(out)
        f.material_index = slot
        return f

    def orient(self, faces):
        faces = [f for f in faces if f is not None]
        if faces:
            bmesh.ops.recalc_face_normals(self.bm, faces=faces)

    def bvh(self):
        return BVHTree.FromBMesh(self.bm)

    def tris(self):
        return sum(len(f.verts) - 2 for f in self.bm.faces)


def grid_normals(P, closed_u, outward):
    nu, nv = len(P), len(P[0])
    N = [[None] * nv for _ in range(nu)]
    for i in range(nu):
        for j in range(nv):
            ip = (i + 1) % nu if closed_u else min(i + 1, nu - 1)
            im = (i - 1) % nu if closed_u else max(i - 1, 0)
            jp, jm = min(j + 1, nv - 1), max(j - 1, 0)
            n = (P[ip][j] - P[im][j]).cross(P[i][jp] - P[i][jm])
            o = outward(P[i][j])
            if n.length < 1e-9:
                n = o.copy()
            n.normalize()
            if n.dot(o) < 0:
                n = -n
            N[i][j] = n
    return N


def sheet(pc, P, slot, thick, closed_u, outward, holes=frozenset(), rough=0.0, pole=False, seed=0.0):
    """A thick shell over the grid P[i][j] (i around/across, j along): outer + inner surface + walls on every open
    border and round every hole. pole=True: the last row collapses to one point (a dome's top)."""
    nu, nv = len(P), len(P[0])
    if rough > 0:
        P = [[p + outward(p) * (rough * noise.noise(p * 38.0 + Vector((seed, 1.7, 0)))) for p in col] for col in P]
    N = grid_normals(P, closed_u, outward)
    O = [[None] * nv for _ in range(nu)]
    I = [[None] * nv for _ in range(nu)]
    for i in range(nu):
        for j in range(nv):
            if pole and j == nv - 1 and i > 0:
                O[i][j], I[i][j] = O[0][j], I[0][j]
                continue
            n = outward(P[i][j]).normalized() if (pole and j == nv - 1) else N[i][j]
            O[i][j] = pc.v(P[i][j])
            I[i][j] = pc.v(P[i][j] - n * thick)
    ncu = nu if closed_u else nu - 1
    cells = {(i, j) for i in range(ncu) for j in range(nv - 1)} - set(holes)
    made = []

    def ii(i):
        return i % nu if closed_u else i

    for (i, j) in cells:
        a, b, c, d = (i, j), (ii(i + 1), j), (ii(i + 1), j + 1), (i, j + 1)
        made.append(pc.face([O[a[0]][a[1]], O[b[0]][b[1]], O[c[0]][c[1]], O[d[0]][d[1]]], slot))
        made.append(pc.face([I[d[0]][d[1]], I[c[0]][c[1]], I[b[0]][b[1]], I[a[0]][a[1]]], slot))
        for (nb, e0, e1) in (((i, j - 1), a, b), ((i + 1, j), b, c), ((i, j + 1), c, d), ((i - 1, j), d, a)):
            nbk = (nb[0] % nu if closed_u else nb[0], nb[1])
            if nbk in cells:
                continue
            if O[e0[0]][e0[1]] is O[e1[0]][e1[1]]:
                continue
            made.append(pc.face([O[e0[0]][e0[1]], O[e1[0]][e1[1]], I[e1[0]][e1[1]], I[e0[0]][e0[1]]], slot))
    pc.orient(made)
    return P, N


def tube(pc, pts, radius, slot, sides=6, closed=False, cap=True, up=None, twist=0.0):
    """A tube along a polyline. radius: float or callable(k, n) -> r (0 makes a point)."""
    n = len(pts)
    rings = []
    prev_side = None
    for k in range(n):
        t = (pts[min(k + 1, n - 1)] - pts[max(k - 1, 0)]) if not closed else (pts[(k + 1) % n] - pts[(k - 1) % n])
        t.normalize()
        ref = up or Vector((0, 0, 1))
        if abs(t.dot(ref)) > 0.95:
            ref = Vector((1, 0, 0))
        s = t.cross(ref).normalized() if prev_side is None else (prev_side - t * prev_side.dot(t)).normalized()
        prev_side = s
        u = s.cross(t).normalized()
        r = radius(k, n) if callable(radius) else radius
        if r <= 1e-6:
            rings.append([pc.v(pts[k])] * sides)
            continue
        ring = []
        for q in range(sides):
            ang = 2 * math.pi * q / sides + twist
            ring.append(pc.v(pts[k] + (s * math.cos(ang) + u * math.sin(ang)) * r))
        rings.append(ring)
    made = []
    segs = n if closed else n - 1
    for k in range(segs):
        A, B = rings[k], rings[(k + 1) % n]
        for q in range(sides):
            made.append(pc.face([A[q], A[(q + 1) % sides], B[(q + 1) % sides], B[q]], slot))
    if not closed and cap:
        if rings[0][0] is not rings[0][1]:
            made.append(pc.face(rings[0][::-1], slot))
        if rings[-1][0] is not rings[-1][1]:
            made.append(pc.face(rings[-1], slot))
    pc.orient(made)
    if slot == GLYPH:
        for f in made:
            if f is not None:
                f[pc.glyph_top] = 1


def crystal(pc, base, axis, length, radius, slot=CRYSTAL, sides=6, spin=0.0):
    """An elongated hexagonal bipyramid (focus / ember / ice crystal)."""
    axis = axis.normalized()
    ref = Vector((0, 0, 1)) if abs(axis.z) < 0.9 else Vector((1, 0, 0))
    s = axis.cross(ref).normalized()
    u = s.cross(axis)
    rings = []
    for f in (0.28, 0.72):
        ring = []
        for q in range(sides):
            ang = 2 * math.pi * q / sides + spin
            ring.append(pc.v(base + axis * (length * f) + (s * math.cos(ang) + u * math.sin(ang)) * radius))
        rings.append(ring)
    a, b = pc.v(base), pc.v(base + axis * length)
    made = []
    for q in range(sides):
        q1 = (q + 1) % sides
        made.append(pc.face([a, rings[0][q1], rings[0][q]], slot))
        made.append(pc.face([rings[0][q], rings[0][q1], rings[1][q1], rings[1][q]], slot))
        made.append(pc.face([rings[1][q], rings[1][q1], b], slot))
    pc.orient(made)


def blade(pc, base_pts, normals, heights, thick, slot, edge=0.25):
    """A crest/fin standing on a surface: base points sunk 2 mm, a tapered (blade-edged) top."""
    n = len(base_pts)
    L, Rr, TL, TR = [], [], [], []
    for k in range(n):
        t = base_pts[min(k + 1, n - 1)] - base_pts[max(k - 1, 0)]
        side = t.cross(normals[k]).normalized()
        b = base_pts[k] - normals[k] * 0.002
        top = base_pts[k] + normals[k] * heights[k]
        L.append(pc.v(b - side * thick / 2))
        Rr.append(pc.v(b + side * thick / 2))
        TL.append(pc.v(top - side * thick * edge / 2))
        TR.append(pc.v(top + side * thick * edge / 2))
    made = []
    for k in range(n - 1):
        made.append(pc.face([L[k], L[k + 1], TL[k + 1], TL[k]], slot))
        made.append(pc.face([Rr[k + 1], Rr[k], TR[k], TR[k + 1]], slot))
        made.append(pc.face([TL[k], TL[k + 1], TR[k + 1], TR[k]], slot))
        made.append(pc.face([Rr[k], Rr[k + 1], L[k + 1], L[k]], slot))
    made.append(pc.face([L[0], TL[0], TR[0], Rr[0]], slot))
    made.append(pc.face([Rr[-1], TR[-1], TL[-1], L[-1]], slot))
    pc.orient(made)


def project(bvh, p, n_hint, reach=0.06):
    """Snap p onto the outermost surface along n_hint. Returns (point, normal) or (None, None)."""
    hit = bvh.ray_cast(p + n_hint * reach, -n_hint, reach * 2.5)
    if hit[0] is None:
        return None, None
    nrm = hit[1] if hit[1].dot(n_hint) > 0 else -hit[1]
    return hit[0], nrm


def rivet(pc, bvh, p, n_hint, r=0.0045, slot=METAL):
    q, n = project(bvh, p, n_hint, reach=0.3)
    if q is None:
        return
    ref = Vector((0, 0, 1)) if abs(n.z) < 0.9 else Vector((1, 0, 0))
    s = n.cross(ref).normalized()
    u = s.cross(n)
    ring = [pc.v(q - n * 0.001 + (s * math.cos(2 * math.pi * k / 5) + u * math.sin(2 * math.pi * k / 5)) * r) for k in range(5)]
    top = pc.v(q + n * r * 0.7)
    made = [pc.face([ring[k], ring[(k + 1) % 5], top], slot) for k in range(5)]
    made.append(pc.face(ring[::-1], slot))
    pc.orient(made)


def rune(pc, bvh, center, n_hint, up_hint, size, glyph, width=0.0058, lift=0.0016, slot=GLYPH):
    """Lays an Elder Futhark rune (RuneGlyphs.cs strokes) onto the piece's surface as an inlaid ribbon: the top sits
    `lift` above the metal, the walls sink 2 mm into it. Readable from outside (not mirrored)."""
    c0, n0 = project(bvh, center, n_hint, reach=0.3)
    if c0 is None:
        return 0
    right = (-n0).cross(up_hint).normalized()
    up = n0.cross(right).normalized()
    w, h = size * 0.62, size
    count = 0
    for line in GLYPHS[glyph]:
        pts2 = [(line[k], line[k + 1]) for k in range(0, len(line), 2)]
        dense = []
        for k in range(len(pts2) - 1):
            (x0, y0), (x1, y1) = pts2[k], pts2[k + 1]
            seg = math.hypot((x1 - x0) * w, (y1 - y0) * h)
            m = max(1, int(seg / 0.02))
            for s in range(m + (1 if k == len(pts2) - 2 else 0)):
                t = s / m
                dense.append((lerp(x0, x1, t), lerp(y0, y1, t)))
        pts, nrms = [], []
        for (gx, gy) in dense:
            p = c0 + right * ((gx - 0.5) * w) + up * ((0.5 - gy) * h)
            q, n = project(bvh, p, n0)
            if q is None:
                q, n = p, n0
            pts.append(q)
            nrms.append(n)
        if len(pts) < 2:
            continue
        TL, TR, BL, BR = [], [], [], []
        for k in range(len(pts)):
            t = pts[min(k + 1, len(pts) - 1)] - pts[max(k - 1, 0)]
            side = nrms[k].cross(t).normalized()
            # square the stroke ends past the polyline end so strokes meet cleanly at joints
            ext = t.normalized() * (width * 0.5) * (-1 if k == 0 else (1 if k == len(pts) - 1 else 0))
            p = pts[k] + ext
            TL.append(pc.v(p - side * width / 2 + nrms[k] * lift))
            TR.append(pc.v(p + side * width / 2 + nrms[k] * lift))
            BL.append(pc.v(p - side * width / 2 - nrms[k] * 0.0035))
            BR.append(pc.v(p + side * width / 2 - nrms[k] * 0.0035))
        made = []
        for k in range(len(pts) - 1):
            made.append(pc.face([TL[k], TR[k], TR[k + 1], TL[k + 1]], slot))
            made.append(pc.face([BL[k], TL[k], TL[k + 1], BL[k + 1]], slot))
            made.append(pc.face([TR[k], BR[k], BR[k + 1], TR[k + 1]], slot))
        made.append(pc.face([BL[0], BR[0], TR[0], TL[0]], slot))
        made.append(pc.face([TL[-1], TR[-1], BR[-1], BL[-1]], slot))
        # orient by hand: top faces point along the surface normal
        for f in made:
            if f is None:
                continue
            f.normal_update()
        top = [f for f in made[0:(len(pts) - 1) * 3:3] if f is not None]
        if top and sum(f.normal.dot(n0) for f in top) < 0:
            for f in made:
                if f is not None:
                    f.normal_flip()
        for f in top:
            f[pc.glyph_top] = 1
        count += 1
    return count


# ------------------------------------------------------------------------------------------------ fitting

def _bvh(meshes):
    vs, fs = [], []
    for (v, f) in meshes:
        o = len(vs)
        vs.extend(v)
        fs.extend([tuple(i + o for i in t) for t in f])
    return BVHTree.FromPolygons(vs, fs) if fs else None


class Obstacles:
    """The body (walked with the gap rule) plus the vanilla base layer (always cleared within reach: a cape or
    robe standing off the body is still something the plate must sit on, not under)."""

    def __init__(self, meshes, base=(), entry_aware=False, probe=None, strict=False, reach=0.26):
        self.bvh = _bvh(meshes)
        self.base = _bvh(list(base))
        self.strict = strict
        self.reach = reach
        # entry_aware (used by the v2 helmets only, so the approved-pending pieces keep their exact fit): a gap only
        # ends the walk when the next surface is ENTERED (a new solid), not when it is an internal exit; the face
        # winding's sign is read once from a probe ray that must be an exit (straight up out of the head).
        self.sign = 0.0
        if entry_aware and probe is not None and self.bvh is not None:
            h = self.bvh.ray_cast(probe, Vector((0, 0, 1)), 1.0)
            if h[0] is not None:
                self.sign = 1.0 if h[1].z > 0 else -1.0

    GAP = 0.045

    def far(self, o, d, mx):
        """Distance to the outer skin of what the ray starts in (body + base layer stacked tight on it), within mx.
        Hits are walked outward; a jump of more than GAP to the next surface is open air (the shoulder below a
        helmet's rim, the chest under a chin), and the piece belongs in that gap, so the walk stops there."""
        best, p = 0.0, o
        for _ in range(12):
            h = self.bvh.ray_cast(p, d, mx)
            if h[0] is None:
                break
            t = (h[0] - o).length
            if t > mx:
                break
            if best > 0.0 and t - best > self.GAP:
                if self.sign == 0.0 or h[1].dot(d) * self.sign < 0:
                    break
            best, p = t, h[0] + d * 1e-4
        if self.base is not None:
            best = max(best, self.far_base(o, d, mx))
        return best

    def far_body(self, o, d, mx):
        base, self.base = self.base, None
        try:
            return self.far(o, d, mx)
        finally:
            self.base = base

    def far_base(self, o, d, mx):
        """Farthest base-layer surface within mx (no gap rule: a cape standing off the body still counts)."""
        if self.base is None:
            return 0.0
        best, p = 0.0, o
        for _ in range(12):
            h = self.base.ray_cast(p, d, mx)
            if h[0] is None:
                break
            t = (h[0] - o).length
            if t > mx:
                break
            best, p = t, h[0] + d * 1e-4
        return best


def fit_grid(obs, ray_at, nu, nv, closed, clear, cap):
    """r[i][j] = max(shape, farthest obstacle + clear). Each vertex takes the worst of 9 rays at the half-steps
    round it (an obstacle between two vertices still lifts the faces over it); obstacles farther out than
    shape + cap are someone else's (the chest under a helmet's chin ray), so they are ignored. Then one smoothing
    pass that never lowers a vertex below 80 % of its own need."""
    shape = [[ray_at(i, j)[2] for j in range(nv)] for i in range(nu)]
    extra = [[0.0] * nv for _ in range(nu)]
    xbase = [[0.0] * nv for _ in range(nu)]
    if obs:
        for i in range(nu):
            for j in range(nv):
                worst = wb = 0.0
                for di in (-0.5, 0.0, 0.5):
                    for dj in (-0.5, 0.0, 0.5):
                        fi, fj = i + di, j + dj
                        if not closed:
                            fi = min(max(fi, 0.0), nu - 1.0)
                        fj = min(max(fj, 0.0), nv - 1.0)
                        o, d, rs = ray_at(fi, fj)
                        f = obs.far_body(o, d, rs + cap)
                        if f > 0:
                            worst = max(worst, f + clear - rs)
                        fb = obs.far_base(o, d, rs + (max(cap, obs.reach) if getattr(obs, "strict", False) else cap))
                        if fb > 0:
                            wb = max(wb, fb + clear - rs)
                extra[i][j] = worst
                xbase[i][j] = wb
        # the base layer's need is median-filtered: a broad cape or robe lifts the plate, a lone root tendril or
        # spike does not (it may poke through; the body itself is never filtered)
        for i in range(nu):
            for j in range(nv):
                vals = sorted(xbase[(i + di) % nu if closed else min(max(i + di, 0), nu - 1)][min(max(j + dj, 0), nv - 1)]
                              for di in (-1, 0, 1) for dj in (-1, 0, 1))
                extra[i][j] = max(extra[i][j], vals[8] if getattr(obs, "strict", False) else vals[4])
    ex = [[0.0] * nv for _ in range(nu)]
    for i in range(nu):
        for j in range(nv):
            acc, n = 0.0, 0
            for di in (-1, 0, 1):
                ii = (i + di) % nu if closed else min(max(i + di, 0), nu - 1)
                for dj in (-1, 0, 1):
                    acc += extra[ii][min(max(j + dj, 0), nv - 1)]
                    n += 1
            ex[i][j] = max(extra[i][j], acc / n)
    return [[shape[i][j] + ex[i][j] for j in range(nv)] for i in range(nu)]


class Sphere:
    """A spherical frame: dir(a, e) = cos e (cos a Y0 + sin a X0) + sin e Z0 (a=0 along Y0, +90 toward X0)."""

    def __init__(self, c, z0, y0):
        self.c = Vector(c)
        self.z = Vector(z0).normalized()
        self.y = (Vector(y0) - self.z * Vector(y0).dot(self.z)).normalized()
        self.x = self.z.cross(self.y)

    def d(self, a, e):
        return (self.y * math.cos(a) + self.x * math.sin(a)) * math.cos(e) + self.z * math.sin(e)

    def p(self, a, e, r):
        return self.c + self.d(a, e) * r

    def out(self, p):
        v = p - self.c
        return v.normalized() if v.length > 1e-9 else self.z.copy()


class Cyl:
    """A cylindrical frame round an axis: point(th, t, r) = o + ax t + (cos th ref + sin th side) r."""

    def __init__(self, o, ax, ref):
        self.o = Vector(o)
        self.ax = Vector(ax).normalized()
        self.ref = (Vector(ref) - self.ax * Vector(ref).dot(self.ax)).normalized()
        self.side = self.ax.cross(self.ref)

    def d(self, th):
        return self.ref * math.cos(th) + self.side * math.sin(th)

    def p(self, th, t, r):
        return self.o + self.ax * t + self.d(th) * r

    def out(self, p):
        v = p - self.o
        v -= self.ax * v.dot(self.ax)
        return v.normalized() if v.length > 1e-9 else self.ref.copy()


def sphere_shell(pc, sph, obs, a_rng, e_rng, nu, nv, r_fn, clear, cap, thick, slot, rough=0.0, offset=0.0,
                 e_lo_fn=None, holes=frozenset(), closed=False, pole=False, seed=0.0, e_hi_fn=None, dents=0):
    """A fitted shell on a Sphere frame. e_lo_fn(a) / e_hi_fn(a) move the lower / upper edge per azimuth."""
    span = nu if closed else nu - 1

    def ae(fi, fj):
        a = lerp(a_rng[0], a_rng[1], fi / span)
        lo = e_lo_fn(a) if e_lo_fn else e_rng[0]
        hi = e_hi_fn(a) if e_hi_fn else e_rng[1]
        return a, lerp(lo, hi, fj / (nv - 1))

    def ray_at(fi, fj):
        a, e = ae(fi, fj)
        return sph.c, sph.d(a, e), r_fn(a, e)
    rf = fit_grid(obs, ray_at, nu, nv, closed, clear, cap)
    As = [ae(i, 0)[0] for i in range(nu)]
    grid_e = [[ae(i, j)[1] for j in range(nv)] for i in range(nu)]
    P = [[sph.c + sph.d(As[i], grid_e[i][j]) * (rf[i][j] + offset) for j in range(nv)] for i in range(nu)]
    if pole:
        top = sph.c + sph.z * (sum(rf[i][-1] for i in range(nu)) / nu + offset)
        for i in range(nu):
            P[i][-1] = top
    if dents:
        P = apply_dents(P, sph.out, make_dents(P, sph.out, dents, seed))
    P, N = sheet(pc, P, slot, thick, closed, sph.out, holes=holes, rough=rough, pole=pole, seed=seed)
    return P, As, grid_e


def cyl_shell(pc, cyl, obs, th_rng, t_rng, nu, nv, r_fn, clear, cap, thick, slot, rough=0.0, offset=0.0,
              closed=False, holes=frozenset(), seed=0.0, dents=0):
    span = nu if closed else nu - 1

    def tt(fi, fj):
        return lerp(th_rng[0], th_rng[1], fi / span), lerp(t_rng[0], t_rng[1], fj / (nv - 1))

    def ray_at(fi, fj):
        th, t = tt(fi, fj)
        return cyl.o + cyl.ax * t, cyl.d(th), r_fn(th, t)
    rf = fit_grid(obs, ray_at, nu, nv, closed, clear, cap)
    Th = [tt(i, 0)[0] for i in range(nu)]
    Ts = [tt(0, j)[1] for j in range(nv)]
    P = [[cyl.o + cyl.ax * Ts[j] + cyl.d(Th[i]) * (rf[i][j] + offset) for j in range(nv)] for i in range(nu)]
    if dents:
        P = apply_dents(P, cyl.out, make_dents(P, cyl.out, dents, seed))
    P, N = sheet(pc, P, slot, thick, closed, cyl.out, holes=holes, rough=rough, seed=seed)
    return P, Th, Ts


def rim_tube(pc, pts, r, slot, closed, fur=False, sides=5, chip=0.0):
    if chip > 0 and not fur:
        rr = lambda k, n: r * (1.0 - chip * max(0.0, noise.noise(Vector((k * 0.83, 3.1, 0.7)))) * 1.6)
        tube(pc, pts, rr, slot, sides=sides, closed=closed)
        return
    if fur:
        rr = lambda k, n: r * (1.0 + 0.28 * math.sin(k * 2.7) + 0.18 * math.sin(k * 5.3 + 1.0))
        tube(pc, pts, rr, slot, sides=sides, closed=closed)
    else:
        tube(pc, pts, r, slot, sides=sides, closed=closed)


def row(P, j):
    return [col[j] for col in P]


def col(P, i):
    return list(P[i])


def push(pts, ctr_fn, d):
    return [p + ctr_fn(p) * d for p in pts]


# ------------------------------------------------------------------------------------------------ the rig context

class Ctx:
    def __init__(self, cls, tier):
        self.cls, self.tier = cls, tier
        self.rig = RIG
        self.st = STYLE[tier]
        chest, legs = donors_for(cls, tier)
        self.donor_chest = donor_tris(chest)
        self.donor_legs = donor_tris(legs)
        body = self.rig.body_tris_b()
        reach = 0.18 if cls == "SpellSword" else 0.26      # measured best per class (T4 fix, 2026-11-17)
        self.obs_body_chest = Obstacles([body], self.donor_chest, strict=strict_for(tier), reach=reach)
        self.obs_all = Obstacles([body], self.donor_chest + self.donor_legs, strict=strict_for(tier), reach=reach)
        self.obs_body = Obstacles([body])
        self.obs_body_v2 = Obstacles([body], entry_aware=True,
                                     probe=R.u2b(self.rig.helmet_attach_u.translation))
        self.runes = CLASS_RUNES[cls]

    def bone(self, name):
        return self.rig.bone_pos_b(name)


_DONOR_CACHE = {}


def donor_tris(name):
    if name not in _DONOR_CACHE:
        _DONOR_CACHE[name] = [(v, f) for (_, _, v, f) in R.donor_meshes_b(name)]
    return _DONOR_CACHE[name]


# ------------------------------------------------------------------------------------------------ HELMETS

def head_sphere():
    return Sphere(R.u2b(RIG.helmet_attach_u.translation), (0, 0, 1), (0, -1, 0))


def r_dome(top=0.150, side=0.112, front=0.128, back=0.138, point=0.0, flat=0.0, low=0.0):
    """A helmet shape as radius per direction (a, e) about Helmet_attach. point > 0 raises a spangenhelm cone,
    flat > 0 squares the crown (great helm), low widens the lower rim outward (a flare)."""
    def f(a, e):
        ca = math.cos(a)
        horiz = lerp(side, front if ca > 0 else back, abs(ca) ** 1.4)
        se = math.sin(e)
        r = 1.0 / math.sqrt((math.cos(e) / horiz) ** 2 + (max(se, 0) / top) ** 2 + (min(se, 0) / horiz) ** 2)
        if point > 0 and e > 0:
            r += point * (max(0.0, se) ** 6)
        if flat > 0:
            # square the crown: push the shoulder of the dome out towards a cylinder with a flat lid
            r += flat * (math.sin(2 * max(e, 0)) ** 2)
        if low > 0 and e < 0:
            r += low * (min(1.0, -e / rad(50)) ** 1.5)
        return r
    return f


def on(bvh, frame, a, e, far=0.5):
    """The outermost surface point of the piece so far in direction (a, e) of a Sphere frame, and its normal."""
    d = frame.d(a, e)
    h = bvh.ray_cast(frame.c + d * far, -d, far)
    if h[0] is None:
        return None, None
    n = h[1] if h[1].dot(d) > 0 else -h[1]
    return h[0], n


def meridian(bvh, sph, e_from, e_to, n, a=0.0):
    """Points over the crown along the front-back meridian; e beyond 90 deg continues down the back."""
    pts, ns = [], []
    for k in range(n):
        e = lerp(e_from, e_to, k / (n - 1))
        aa, ee = (a, e) if e <= rad(90) else (a + math.pi, math.pi - e)
        q, m = on(bvh, sph, aa, ee)
        if q is not None:
            pts.append(q)
            ns.append(m)
    return pts, ns


def band(pc, sph, obs, r_fn, e0, e1, nu, offset, slot, clear, a_rng=(-math.pi, math.pi), closed=True, thick=0.006,
         rough=0.0, nv=2, seed=0.0):
    """A flat band (circlet, brow band, plate) lying on the fitted helmet shape at `offset` above it."""
    return sphere_shell(pc, sph, obs, a_rng, (e0, e1), nu, nv, r_fn, clear, 0.05, thick, slot, rough=rough,
                        offset=offset, closed=closed, seed=seed)


# ------------------------------------------------------------------------------------------------ detail kit

def make_dents(P, outward, count, seed, r_rng=(0.018, 0.034), depth=(0.0025, 0.0045)):
    """Hammer dents for the lower tiers: smooth round depressions at seeded grid points."""
    rnd = random.Random(SEED + int(seed * 1000) % 100000)
    flat = [p for colp in P for p in colp]
    out = []
    for _ in range(count):
        c = flat[rnd.randrange(len(flat))]
        out.append((c.copy(), rnd.uniform(*r_rng), rnd.uniform(*depth)))
    return out


def apply_dents(P, outward, dents):
    if not dents:
        return P
    Q = []
    for colp in P:
        nc = []
        for p in colp:
            d = 0.0
            for c, r, dep in dents:
                x = (p - c).length / r
                if x < 1:
                    d += dep * (1 - x * x) ** 2
            nc.append(p - outward(p) * d)
        Q.append(nc)
    return Q


def zig(pc, pts, r, slot, sides=3):
    if len(pts) > 1:
        tube(pc, pts, r, slot, sides=sides)


def rivet_row(pc, bvh, pts, nfn, every=1, r=0.0042):
    for k in range(0, len(pts), every):
        rivet(pc, bvh, pts[k], nfn(pts[k]), r=r)


def interlace(pc, pts, normals, amp, r=0.0021, lift=0.003, closed=True, slot=None):
    """A two-strand interlace (knotwork border) along a band's centre line: two zigzags that cross at every
    point, one riding over the other in turn."""
    slot = METAL if slot is None else slot
    n = len(pts)
    A, B = [], []
    for k in range(n):
        t = pts[(k + 1) % n] - pts[(k - 1) % n] if closed else pts[min(k + 1, n - 1)] - pts[max(k - 1, 0)]
        side = t.cross(normals[k]).normalized()
        sgn = 1 if k % 2 == 0 else -1
        A.append(pts[k] + side * amp * sgn + normals[k] * (lift + 0.0016 * sgn))
        B.append(pts[k] - side * amp * sgn + normals[k] * (lift - 0.0016 * sgn))
    if closed:
        A.append(A[0])
        B.append(B[0])
    tube(pc, A, r, slot, sides=3)
    tube(pc, B, r, slot, sides=3)


def filigree(pc, bvh, c, n, up, size, mirror=1, r=0.0019, turns=1.5, slot=None):
    """An ornate scroll (S-curl) lying on the surface: two spirals sharing a stem."""
    slot = METAL if slot is None else slot
    right = (-n).cross(up).normalized() * mirror
    up = n.cross(right).normalized() * mirror
    for half in (1, -1):
        pts = []
        for k in range(10):
            t = k / 9
            rad_ = size * (1.0 - 0.78 * t)
            ang = half * (math.pi * 0.5 + t * turns * math.pi)
            p = c + right * (half * size * 0.9 + math.cos(ang) * rad_ * half) + up * (math.sin(ang) * rad_)
            q, m = project(bvh, p, n, reach=0.04)
            pts.append((q if q is not None else p) + (m if m is not None else n) * 0.0016)
        tube(pc, pts, lambda kk, nn: r * (1.0 - 0.5 * kk / (nn - 1)), slot, sides=3)


def lacing(pc, A, B, r=0.0022, slot=None):
    """Criss-cross lacing between two edges (lists of points of equal length)."""
    slot = LEATHER if slot is None else slot
    m = min(len(A), len(B))
    p1 = [A[k] if k % 2 == 0 else B[k] for k in range(m)]
    p2 = [B[k] if k % 2 == 0 else A[k] for k in range(m)]
    tube(pc, p1, r, slot, sides=3)
    tube(pc, p2, r, slot, sides=3)


def flutes(pc, bvh, frame, azimuths, e0, e1, h=0.003, w=0.008, n=6):
    """Raised ridges running from e0 to e1 along meridians of a Sphere frame (fluted plate)."""
    for a in azimuths:
        pts, ns = [], []
        for k in range(n):
            q, m = on(bvh, frame, a, lerp(e0, e1, k / (n - 1)))
            if q is not None:
                pts.append(q)
                ns.append(m)
        if len(pts) > 2:
            blade(pc, pts, ns, [h * (0.4 + 0.6 * math.sin(math.pi * k / (len(pts) - 1))) for k in range(len(pts))],
                  w, METAL, edge=0.45)


def aventail(pc, sph, obs, r_fn, rim_lo, a0, a1, drop, nu, clear, offset=0.0):
    """A mail aventail: a curtain of rings hanging from under a helmet's rim (rim_lo(a) = the rim's elevation)
    with a scalloped hem, fitted clear of the neck. Its own slot (Mail) so stage 3 can give it a ring texture."""
    step = (a1 - a0) / (nu - 1)
    lo = lambda a: rim_lo(a) - drop - rad(4) * (0.5 + 0.5 * math.cos(math.pi * (a - a0) / step))
    hi = lambda a: rim_lo(a) + rad(4)
    P, _, _ = sphere_shell(pc, sph, obs, (a0, a1), (0, 0), nu, 3,
                           lambda a, e: r_fn(a, e) + 0.010 * max(0.0, rim_lo(a) - e) / max(drop, 1e-3), clear, 0.09,
                           0.004, MAIL, offset=offset - 0.003, e_lo_fn=lo, e_hi_fn=hi, seed=a0)
    return P


def helmet(cls, tier):
    cx = Ctx(cls, tier)
    st = cx.st
    pc = Piece(f"{cls}_T{tier}_helmet")
    sph = head_sphere()
    nu = {"Mage": 18, "SpellSword": 20, "Paladin": 18}[cls] if tier >= 3 else 2 * (st["seg"] // 2)
    rough = st["rough"]
    obs = cx.obs_body       # helmets fit the head and neck; donor collars are reported, not fitted round
    runes = cx.runes
    clear = 0.016
    UP = Vector((0, 0, 1))

    def side_runes(bvh, n_each, a0, da, e, size, start=0):
        for k in range(n_each):
            for s in (-1, 1):
                a = s * (a0 + da * k)
                q, m = on(bvh, sph, a, e)
                if q is not None:
                    rune(pc, bvh, q, m, UP, size, runes[(start + k * 2 + (s > 0)) % 5])

    if cls == "Paladin":
        # GREAT HELM line: T1 a bronze conical face-helm, T2 an iron flat-topped great helm with a cross, T3 a
        # black-metal sculpted helm with a crown band, ember stones and a low crest, T4 a frost-steel helm with a
        # crown of ice spikes, a tall crest and swept wing plates.
        shapes = {1: r_dome(top=0.160, side=0.118, front=0.134, back=0.140, point=0.050),
                  2: r_dome(top=0.150, side=0.124, front=0.138, back=0.142, flat=0.030),
                  3: r_dome(top=0.158, side=0.126, front=0.146, back=0.144, flat=0.020, point=0.012, low=0.012),
                  4: r_dome(top=0.160, side=0.128, front=0.150, back=0.146, flat=0.018, point=0.016, low=0.016)}
        r_fn = shapes[tier]
        e_lo = (lambda a: rad(-50 + 8 * (1 - math.cos(a)) / 2)) if tier > 1 else (lambda a: rad(-44 + 6 * (1 - math.cos(a)) / 2))
        nv, slit_j = 11, 3
        holes = set()
        for i in range(nu):
            a = -math.pi + 2 * math.pi * i / nu
            if abs(a) < rad(62) and not abs(a) < rad(9 if tier > 1 else 14):
                holes.add((i, slit_j))
        P, As, Es = sphere_shell(pc, sph, obs, (-math.pi, math.pi), (rad(-50), rad(90)), nu, nv, r_fn, clear,
                                 0.09, 0.006, METAL, rough=rough, e_lo_fn=e_lo, holes=frozenset(holes), closed=True,
                                 pole=True, seed=tier, dents=st["dents"])
        bvh = pc.bvh()
        # brow band above the slit
        brow = []
        for i in range(nu):
            a = -math.pi + 2 * math.pi * i / nu
            e = lerp(Es[i][slit_j + 1], Es[i][slit_j + 2], 0.45)
            q, m = on(bvh, sph, a, e)
            brow.append(q + m * 0.003)
        rim_tube(pc, brow, 0.0065 if tier > 1 else 0.005, METAL, closed=True, sides=4, chip=st["chip"])
        lower = row(P, 0)
        rim_tube(pc, push(lower, sph.out, 0.002), st["rim"], METAL, closed=True, sides=5, chip=st["chip"])
        if tier == 2:
            rim_tube(pc, push(lower, sph.out, 0.010), 0.009, FUR, closed=True, fur=True, sides=6)
        if tier == 1:
            # a mail aventail round the back and sides, hanging from under the rim
            aventail(pc, sph, obs, r_fn, e_lo, rad(78), rad(282), rad(20), 12, clear)
        # the cross: a bar down the front centre (and across the brow at T2+)
        cen, nrm = [], []
        for k in range(7):
            e = lerp(rad(-40), lerp(rad(25), rad(55), tier / 4), k / 6)
            q, m = on(bvh, sph, 0.0, e)
            if q is not None:
                cen.append(q)
                nrm.append(m)
        blade(pc, cen, nrm, [0.006] * len(cen), 0.026 if tier != 3 else 0.020, METAL, edge=0.8)
        if tier >= 2:
            for k in range(5):
                for s in (-1, 1):
                    a, e = s * rad(18 + 5 * k), rad(-18 - 3 * k)
                    q, m = on(bvh, sph, a, e)
                    if q is not None:
                        rivet(pc, bvh, q, m, r=0.004)
        if tier == 1:
            for i in range(0, nu, 2):
                a = -math.pi + 2 * math.pi * i / nu
                q, m = on(bvh, sph, a, rad(-30 if abs(a) > rad(60) else -36))
                if q is not None:
                    rivet(pc, bvh, q, m, r=0.005)
        bvh = pc.bvh()
        if tier <= 2:
            # riveted spangen ribs over the crown (side to side; T1 also front to back behind the face plate)
            for a0 in ((math.pi / 2, math.pi) if tier == 1 else (math.pi / 2,)):
                pts, ns = meridian(bvh, sph, rad(16), rad(164), 13, a=a0)
                if len(pts) > 2:
                    blade(pc, pts, ns, [0.003] * len(pts), 0.016, METAL, edge=0.85)
                    rivet_row(pc, bvh, pts[1:-1:2], sph.out, r=0.0038)
        if tier == 2:
            # a riveted band where the flat lid meets the walls
            ring = []
            for i in range(nu):
                q, m = on(bvh, sph, -math.pi + 2 * math.pi * i / nu, rad(56))
                if q is not None:
                    ring.append(q + m * 0.002)
            rim_tube(pc, ring, 0.005, METAL, closed=True, sides=4)
            rivet_row(pc, bvh, ring[::2], sph.out, r=0.0042)
        if tier >= 3:
            # knotwork on the brow band; fluted face plate below the slit
            interlace(pc, brow, [sph.out(p) for p in brow], 0.0062, r=0.0028, lift=0.0045)
            flutes(pc, bvh, sph, [rad(a) for a in (-44, -26, 26, 44)], rad(-38), rad(-10), h=0.003, w=0.007, n=5)
            flutes(pc, bvh, sph, [rad(a) for a in (108, -108, 144, -144)], rad(-20), rad(64), h=0.004, w=0.009, n=6)
        if tier == 3:
            # swept horns at the temples
            for s in (-1, 1):
                q, m = on(bvh, sph, s * rad(96), rad(30))
                if q is not None:
                    pts = [q - m * 0.004]
                    for k in range(1, 7):
                        t = k / 6
                        pts.append(q + m * (0.030 * t) + Vector((s * 0.022 * t, 0.040 * t * t, 0.050 * t - 0.012 * t * t)))
                    tube(pc, pts, lambda kk, nn: 0.014 * (1 - kk / (nn - 1)) ** 0.85, METAL, sides=5)
        if tier == 4:
            # filigree scrolls on the cheeks
            for s in (-1, 1):
                q, m = on(bvh, sph, s * rad(48), rad(-26))
                if q is not None:
                    filigree(pc, bvh, q, m, UP, 0.016, mirror=s)
        side_runes(bvh, st["runes"] if tier < 4 else 1, rad(80), rad(26), rad(30), 0.038)
        if tier >= 3:
            pts, ns = meridian(bvh, sph, rad(30), rad(150), 11)
            hs = [0.016 + (0.045 if tier == 4 else 0.016) * math.sin(math.pi * k / (len(pts) - 1)) ** 0.7 for k in range(len(pts))]
            blade(pc, pts, ns, hs, 0.012, METAL, edge=0.3)
            for s in (-1, 0, 1):
                q, m = on(bvh, sph, s * rad(30), rad(26))
                if q is not None:
                    crystal(pc, q - m * 0.004, m, 0.016 if s else 0.024, 0.008 if s else 0.010)
        if tier == 4:
            # a crown of upright ice spikes evenly round the crown (front kept clear for the crest)
            for k in range(8):
                a = -math.pi + 2 * math.pi * (k + 0.5) / 8
                if abs(a) < rad(30):
                    continue
                q, m = on(bvh, sph, a, rad(44))
                if q is not None:
                    up = (m * 0.55 + UP).normalized()
                    crystal(pc, q - m * 0.005, up, 0.036 + 0.012 * abs(math.sin(a)), 0.0065, spin=a)
            # swept wing plates on the temples, rising backward
            for s in (-1, 1):
                pts, ns = [], []
                for k in range(7):
                    a, e = s * rad(lerp(78, 132, k / 6)), rad(lerp(14, 40, k / 6))
                    q, m = on(bvh, sph, a, e)
                    if q is not None:
                        pts.append(q)
                        ns.append((m + UP * 0.3 + Vector((0, 0.5, 0))).normalized())
                if len(pts) > 2:
                    blade(pc, pts, ns, [0.010, 0.026, 0.040, 0.050, 0.054, 0.046, 0.022][:len(pts)], 0.008, METAL, edge=0.2)

    elif cls == "SpellSword":
        # OPEN HELM line (agile, sees everything): T1 a rough bronze spangen cap with nasal and leather cheek
        # flaps, T2 an iron spectacle helm with a wolf-fur nape, T3 a sleek black-metal helm with a carved-blade
        # crest, swept neck guard and blade cheek guards, T4 frost-steel with a tall blade crest, blade wings at
        # the temples and ice eye-guards.
        shapes = {1: r_dome(top=0.150, side=0.112, front=0.130, back=0.138, point=0.014),
                  2: r_dome(top=0.150, side=0.114, front=0.132, back=0.140, point=0.024),
                  3: r_dome(top=0.150, side=0.114, front=0.134, back=0.146, point=0.008, low=0.024),
                  4: r_dome(top=0.152, side=0.116, front=0.136, back=0.150, point=0.010, low=0.030)}
        r_fn = shapes[tier]

        def e_lo(a):
            ca = math.cos(a)
            front, sidev, back = rad(14), rad(-6), rad(-26 - 3 * tier)
            if ca > 0:
                return lerp(sidev, front, ca ** 1.5)
            return lerp(sidev, back, (-ca) ** 0.9)
        P, As, Es = sphere_shell(pc, sph, obs, (-math.pi, math.pi), (0, rad(90)), nu, 7, r_fn, clear, 0.09, 0.005,
                                 METAL, rough=rough, e_lo_fn=e_lo, closed=True, pole=True, seed=tier + 10,
                                 dents=st["dents"])
        bvh = pc.bvh()
        lower = row(P, 0)
        rim_tube(pc, push(lower, sph.out, 0.002), st["rim"], METAL, closed=True, sides=5, chip=st["chip"])
        if tier in (2, 3):
            # mail aventail round the back and sides (the Gjermundbu look)
            aventail(pc, sph, obs, r_fn, e_lo, rad(84), rad(276), rad(24), 12, clear)
        brow = []
        for i in range(nu):
            a = -math.pi + 2 * math.pi * i / nu
            q, m = on(bvh, sph, a, lerp(Es[i][0], Es[i][1], 0.9))
            brow.append(q + m * 0.002)
        rim_tube(pc, brow, 0.0055, METAL if tier != 1 else LEATHER, closed=True, sides=4)
        # nasal: down the nose, held clear of it by the fit
        cen, nrm = [], []
        for k in range(6):
            e = lerp(rad(-24), rad(30), k / 5)
            d = sph.d(0.0, e)
            rr = max(r_fn(0.0, e), obs.far(sph.c, d, 0.2) + 0.012)
            q, m = on(bvh, sph, 0.0, e)
            if q is None or e < rad(14):
                q, m = sph.c + d * rr, d
            cen.append(q)
            nrm.append(m)
        blade(pc, cen, nrm, [0.005] * len(cen), 0.020, METAL, edge=0.7)
        if tier >= 2:
            # spectacle guard round the eyes, hanging from the brow
            for s in (-1, 1):
                ring = []
                for k in range(9):
                    t = math.pi * k / 8
                    a = s * (rad(20) + rad(16) * (1 - math.cos(t)))
                    e = rad(14) - rad(20) * math.sin(t)
                    d = sph.d(a, e)
                    ring.append(sph.c + d * (max(obs.far(sph.c, d, 0.2), 0.10) + 0.020))
                tube(pc, ring, 0.006 if tier < 4 else 0.0065, METAL, sides=4)
        if tier in (1, 3, 4):
            # cheek guards: leather flaps (T1), blade-shaped swept plates (T3/T4)
            for s in (-1, 1):
                a_rng = (s * rad(54), s * rad(104))
                r_c = (lambda a, e: r_fn(a, e) + (0.012 * max(0.0, -e) / rad(45) if tier >= 3 else 0.0))
                lo = rad(-34 - 3 * (tier >= 3))
                Pc, _, Ec = sphere_shell(pc, sph, obs, a_rng, (lo, rad(2)), 4, 4, r_c, clear, 0.035, 0.004,
                                         LEATHER if tier == 1 else METAL, rough=rough, offset=0.004, seed=s + tier)
                rim_tube(pc, push(row(Pc, 0), sph.out, 0.002), st["rim"] * 0.9, METAL, closed=False, sides=4,
                         chip=st["chip"])
                if tier == 1:
                    # laced to the helmet's rim
                    lacing(pc, push(row(Pc, 3), sph.out, 0.003), push(row(Pc, 2), sph.out, 0.003))
                else:
                    # a layered inner plate on each guard
                    sphere_shell(pc, sph, obs, (lerp(a_rng[0], a_rng[1], 0.2), lerp(a_rng[0], a_rng[1], 0.8)),
                                 (lo + rad(8), rad(-6)), 3, 2, r_c, clear, 0.035, 0.003, METAL, offset=0.009)
        bvh = pc.bvh()
        if tier == 4:
            back = [p for p in lower if (p - sph.c).dot(Vector((0, 1, 0))) > 0.02]
            back.sort(key=lambda p: math.atan2(p.x, p.y))
            if len(back) > 2:
                rim_tube(pc, push(back, sph.out, 0.008), 0.012, FUR, closed=False, fur=True, sides=6)
        if tier == 2:
            for a0 in (rad(55), rad(-55), rad(125), rad(-125)):
                pts = [q for q, m in (on(bvh, sph, a0, rad(e)) for e in (22, 36, 50, 64, 76)) if q is not None]
                if len(pts) > 2:
                    blade(pc, pts, [sph.out(p) for p in pts], [0.0028] * len(pts), 0.014, METAL, edge=0.85)
                    rivet_row(pc, bvh, pts[::2], sph.out, r=0.0036)
        if tier >= 3:
            flutes(pc, bvh, sph, [rad(a) for a in (62, -62, 118, -118)], rad(26), rad(74), h=0.004, w=0.008, n=5)
        if tier == 2:
            # a low comb along the crown and studs round the brow band
            pts, ns = meridian(bvh, sph, rad(24), rad(150), 11)
            blade(pc, pts, ns, [0.004 + 0.008 * math.sin(math.pi * k / (len(pts) - 1)) for k in range(len(pts))],
                  0.010, METAL, edge=0.5)
            for i in range(0, nu, 2):
                a = -math.pi + 2 * math.pi * i / nu
                if abs(a) < rad(40):
                    continue
                rivet(pc, bvh, brow[i], sph.out(brow[i]), r=0.0045)
        if tier == 1:
            for i in range(0, nu, 2):
                a = -math.pi + 2 * math.pi * i / nu
                q, m = on(bvh, sph, a, rad(40))
                if q is not None:
                    rivet(pc, bvh, q, m, r=0.0045)
            for a0 in (0.0, math.pi / 2):
                pts, ns = meridian(bvh, sph, rad(15), rad(165), 13, a=a0)
                blade(pc, pts, ns, [0.003] * len(pts), 0.018, METAL, edge=0.9)
        if tier >= 3:
            # the carved-blade crest along the crown, point forward, a glowing fuller down its side
            pts, ns = meridian(bvh, sph, rad(26), rad(160 if tier == 4 else 152), 12)
            h = 0.030 if tier == 3 else 0.050
            hs = [h * (math.sin(math.pi * (0.12 + 0.88 * k / (len(pts) - 1))) ** 0.5) for k in range(len(pts))]
            hs[0] = 0.004
            blade(pc, pts, ns, hs, 0.010, METAL, edge=0.15)
            for side in (-1, 1):
                fp = []
                for k in range(2, len(pts) - 2):
                    t = pts[min(k + 1, len(pts) - 1)] - pts[k - 1]
                    sd = t.cross(ns[k]).normalized()
                    fp.append(pts[k] + ns[k] * hs[k] * 0.42 + sd * side * 0.0052)
                tube(pc, fp, 0.0022, GLYPH, sides=3)
            q, m = on(bvh, sph, 0.0, rad(22))
            if q is not None and tier == 3:
                crystal(pc, q - m * 0.003 + UP * 0.012, m, 0.016, 0.007)
        if tier == 4:
            for s in (-1, 1):
                # blade wings at the temples, swept back and up
                pts, ns = [], []
                for k in range(6):
                    a, e = s * rad(lerp(84, 128, k / 5)), rad(lerp(18, 34, k / 5))
                    q, m = on(bvh, sph, a, e)
                    if q is not None:
                        pts.append(q)
                        ns.append((m + Vector((0, 0.7, 0.6))).normalized())
                if len(pts) > 2:
                    blade(pc, pts, ns, [0.016, 0.046, 0.066, 0.074, 0.060, 0.026][:len(pts)], 0.008, METAL, edge=0.12)
                # ice eye-guard crystals at the outer corners of the spectacles
                q, m = on(bvh, sph, s * rad(52), rad(10))
                if q is not None:
                    crystal(pc, q - m * 0.003, (m + Vector((s * 0.5, 0.8, 0.4))).normalized(), 0.030, 0.0065)
        bvh = pc.bvh()
        if tier >= 3:
            # a layered visor brim over the eyes and knotwork round the brow band
            Pv, _, _ = band(pc, sph, obs, r_fn, rad(12), rad(20), 6, 0.010, METAL, clear, a_rng=(rad(-58), rad(58)),
                            closed=False, thick=0.004)
            rim_tube(pc, push(row(Pv, 0), sph.out, 0.002), 0.0035, METAL, closed=False, sides=3)
            interlace(pc, brow, [sph.out(p) for p in brow], 0.0055, r=0.0026, lift=0.004)
            bvh = pc.bvh()
        if tier == 4:
            for s in (-1, 1):
                q, m = on(bvh, sph, s * rad(80), rad(-20))
                if q is not None:
                    filigree(pc, bvh, q, m, UP, 0.013, mirror=s)
        side_runes(bvh, st["runes"] if tier < 4 else 2, rad(116), rad(22), rad(34), 0.030)

    else:  # Mage
        # HOOD + CIRCLET line: T1 a leather hood with a bronze circlet and one amber stone, T2 a fur-hemmed hood with
        # an iron circlet, temple plaques and three stones, T3 a black-metal plated hood with a crown of swept
        # prongs and an ember focus, T4 a frost-steel hood with a fan of ice spires and a halo of shards behind.
        peak = {1: 0.040, 2: 0.048, 3: 0.056, 4: 0.064}[tier]
        base = r_dome(top=0.156 + 0.002 * tier, side=0.126 + 0.002 * tier, front=0.132, back=0.160 + 0.002 * tier)

        def r_fn(a, e):
            # the hood's cowl: a soft point pulled out behind the crown
            k = max(0.0, -math.cos(a)) ** 3 * math.sin(max(0.0, min(math.pi, (e + rad(10)) * 1.6))) ** 2
            return base(a, e) + peak * k

        def e_lo(a):
            ca = math.cos(a)
            # the opening frames the face: brow at the front, down past the jaw at the sides, the nape behind
            front, sidev, back = rad(16), rad(-46), rad(-46)
            if ca > 0:
                return lerp(sidev, front, ca ** 2.2)
            return lerp(sidev, back, (-ca) ** 0.8)
        hood_slot = LEATHER if tier <= 2 else METAL
        P, As, Es = sphere_shell(pc, sph, obs, (-math.pi, math.pi), (0, rad(90)), nu, 8, r_fn, clear + 0.002, 0.09,
                                 0.004, hood_slot, rough=rough * 0.6, e_lo_fn=e_lo, closed=True, pole=True,
                                 seed=tier + 20, dents=1 if tier == 1 else 0)
        bvh = pc.bvh()
        lower = row(P, 0)
        hem_fur = tier in (2, 4)
        rim_tube(pc, push(lower, sph.out, 0.004 if hem_fur else 0.002), 0.010 if hem_fur else 0.0055,
                 FUR if hem_fur else (LEATHER if tier == 1 else METAL), closed=True, fur=hem_fur, sides=5 if hem_fur else 4,
                 chip=st["chip"])
        if tier >= 3:
            # plated hood: raised seams from the brow over the crown into the cowl point
            for a0 in (rad(-38), 0.0, rad(38)):
                pts, ns = meridian(bvh, sph, rad(30), rad(150), 10, a=a0)
                if len(pts) > 2:
                    blade(pc, pts, ns, [0.004] * len(pts), 0.010, METAL, edge=0.5)
        # the circlet: a flat band round the brow, on top of the hood
        Pb, _, _ = band(pc, sph, obs, r_fn, rad(17), rad(27 if tier < 3 else 29), nu, 0.0065, METAL, clear + 0.002,
                        thick=0.007, rough=rough * 0.5, seed=tier)
        rim_tube(pc, row(Pb, 0), 0.0028, METAL, closed=True, sides=3, chip=st["chip"])
        if tier <= 2:
            rim_tube(pc, row(Pb, 1), 0.0028, METAL, closed=True, sides=3, chip=st["chip"])
        bvh = pc.bvh()
        mid = [a.lerp(b, 0.5) for a, b in zip(row(Pb, 0), row(Pb, 1))]
        if tier <= 2:
            rivet_row(pc, bvh, [p for k, p in enumerate(mid) if k % 2 == 1 and abs(k - nu // 2) > 2], sph.out, r=0.0034)
        else:
            interlace(pc, mid, [sph.out(p) for p in mid], 0.0048, r=0.0024, lift=0.003)
        if tier >= 2:
            # temple plaques carrying runes
            for s in (-1, 1):
                Pq, _, _ = band(pc, sph, obs, r_fn, rad(-14), rad(16), 3, 0.0065, METAL, clear + 0.002,
                                a_rng=(s * rad(78), s * rad(112)), closed=False, thick=0.005, rough=rough * 0.5, nv=3,
                                seed=s)
                bq = pc.bvh()
                for (i, j) in (((0, 0), (0, 2), (2, 0), (2, 2)) if tier < 4 else ()):
                    rivet(pc, bq, Pq[i][j], sph.out(Pq[i][j]), r=0.0032)
                if tier == 4:
                    filigree(pc, bq, Pq[1][0] + sph.out(Pq[1][0]) * 0.0 + Vector((0, 0, -0.006)), sph.out(Pq[1][0]), UP,
                             0.009, mirror=s)
            bvh = pc.bvh()
        # the brow mount: a lancet plate rising from the circlet holding the focus crystal
        q, m = on(bvh, sph, 0.0, rad(22))
        if q is not None:
            up = (m * 0.35 + UP).normalized()
            L = {1: 0.026, 2: 0.032, 3: 0.046, 4: 0.075}[tier]
            Rr = {1: 0.009, 2: 0.010, 3: 0.012, 4: 0.013}[tier]
            mount, mn = [], []
            for k in range(5):
                t = k / 4
                mount.append(q + up * (L * 0.55 * t) + m * 0.002)
                mn.append(m)
            blade(pc, mount, mn, [0.004, 0.006, 0.007, 0.006, 0.003], Rr * 2.6, METAL, edge=0.7)
            crystal(pc, q + m * 0.010 + up * 0.004, up, L, Rr, spin=0.5)
        if tier in (2, 3, 4):
            # flanking stones (T2: two; T3: two embers on prongs; T4: a fan of ice spires)
            fan = {2: [(26, 0.016, 0.006, 0.2)], 3: [(24, 0.022, 0.007, 0.5)],
                   4: [(18, 0.050, 0.008, 0.25), (38, 0.032, 0.007, 0.55)]}[tier]
            for (adeg, L, Rr, lean) in fan:
                for s in (-1, 1):
                    q, m = on(bvh, sph, s * rad(adeg), rad(24))
                    if q is not None:
                        up = (m * 0.4 + UP + Vector((s * lean, 0, 0))).normalized()
                        crystal(pc, q - m * 0.002, up, L, Rr, spin=0.3)
        if tier >= 3:
            # a crown of swept prongs rising from the back half of the circlet
            for k in range(4):
                a = rad(lerp(72, 162, k / 3))
                for s in (-1, 1):
                    q, m = on(bvh, sph, s * a, rad(24))
                    if q is None:
                        continue
                    L = (0.040 if tier == 3 else 0.050) * (1.0 - 0.35 * k / 3)
                    dirp = (m * 0.55 + UP + Vector((0, 0.35, 0))).normalized()
                    pts = [q + dirp * (L * t) + m * (0.010 * t * t) for t in (0, 0.33, 0.66, 1.0)]
                    tube(pc, pts, lambda kk, nn: 0.0065 * (1 - kk / (nn - 1)) ** 0.9, METAL, sides=4)
        if tier == 4:
            # the halo: a ring of small ice shards standing behind the head, radiating from its centre
            hc = sph.c + Vector((0, 0.150, 0.045))
            for k in range(5):
                ang = rad(lerp(-90, 90, k / 4))
                d = Vector((math.sin(ang), 0.25, math.cos(ang))).normalized()
                p0 = hc + d * 0.115
                crystal(pc, p0, d, 0.038 if k % 2 == 0 else 0.026, 0.0068, spin=0.0)
            arc = [hc + Vector((math.sin(rad(a)), 0.25, math.cos(rad(a)))).normalized() * 0.112
                   for a in range(-104, 105, 13)]
            tube(pc, arc, 0.0045, METAL, sides=3)
            # anchor the halo to the hood with two short struts
            for s in (-1, 1):
                q, m = on(bvh, sph, s * rad(150), rad(30))
                if q is not None:
                    tgt = hc + Vector((math.sin(rad(s * 78)), 0.25, math.cos(rad(s * 78)))).normalized() * 0.112
                    tube(pc, [q - m * 0.003, q.lerp(tgt, 0.5) + m * 0.006, tgt], 0.0042, METAL, sides=4)
        if tier <= 2:
            # laced seam over the crown and down the cowl, and laces at the throat
            pts, ns = meridian(bvh, sph, rad(32), rad(150), 13)
            tube(pc, [p + n * 0.002 for p, n in zip(pts, ns)], 0.0030, LEATHER, sides=4)
            A, B = [], []
            for p, n in zip(pts, ns):
                t = Vector((1, 0, 0))
                A.append(p + n * 0.003 + t * 0.006)
                B.append(p + n * 0.003 - t * 0.006)
            lacing(pc, A, B, r=0.0017)
            for s in (-1, 1):
                a = s * rad(58)
                q0, m0 = on(bvh, sph, a, e_lo(a) + rad(6))
                if q0 is not None:
                    knot = [q0 + m0 * 0.004, q0 + m0 * 0.010 + Vector((0, -0.004, -0.030)),
                            q0 + m0 * 0.012 + Vector((0, -0.006, -0.055))]
                    tube(pc, knot, 0.0028, LEATHER, sides=3)
        bvh = pc.bvh()
        if tier <= 2:
            for a0 in (rad(118), rad(-118)):
                pts = [q for q, m in (on(bvh, sph, a0, rad(e)) for e in range(-30, 80, 12)) if q is not None]
                if len(pts) > 2:
                    tube(pc, [p + sph.out(p) * 0.002 for p in pts], 0.003, LEATHER, sides=3)
                    sd = Vector((0, 0, 1)).cross(sph.out(pts[0])).normalized()
                    lacing(pc, [p + sd * 0.006 + sph.out(p) * 0.003 for p in pts],
                           [p - sd * 0.006 + sph.out(p) * 0.003 for p in pts], r=0.0016)
        else:
            for e0 in ((rad(46), rad(64)) if tier == 3 else (rad(52),)):
                ring = [q for q, m in (on(bvh, sph, rad(a), e0) for a in range(62, 300, 17)) if q is not None]
                if len(ring) > 2:
                    tube(pc, [p + sph.out(p) * 0.003 for p in ring], 0.0042, METAL, sides=3)
                    rivet_row(pc, bvh, ring[1::2], sph.out, r=0.0034)
            bvh = pc.bvh()
        n_r = st["runes"]
        if tier >= 2:
            # runes on the temple plaques, then on the circlet
            for s in (-1, 1):
                q, m = on(bvh, sph, s * rad(95), rad(1))
                if q is not None:
                    rune(pc, bvh, q, m, UP, 0.024, runes[(1 + (s > 0)) % 5])
            n_r -= 1
        side_runes(bvh, min(n_r, 1 if tier == 4 else 2), rad(52), rad(20), rad(22), 0.021, start=2)
    return pc


# ------------------------------------------------------------------------------------------------ PLATES

def shoulder_sphere(side, bone="LeftArm"):
    """Over the shoulder joint: z axis tilted outward from vertical, a=0 points straight out to the side."""
    s = 1 if side == "l" else -1
    arm = RIG.bone_pos_b("LeftArm" if s > 0 else "RightArm")
    c = arm + Vector((-0.02 * s, 0.0, -0.005))
    up = Vector((0.42 * s, 0.0, 1.0))
    return Sphere(c, up, (s, 0, -0.42)), s


def pauldron(cls, tier, side):
    """Layered pauldron on the upper arm: a closed dome cap (its neck-side edge rises clear of the collar) over
    lames that lap downward like shingles. Paladin: big, bell-flared, with an upturned haute-piece from T2.
    SpellSword: one, on the LEFT (the off-hand side), slimmer, with a blade fin from T3."""
    cx = Ctx(cls, tier)
    st = cx.st
    pc = Piece(f"{cls}_T{tier}_pauldron_{side}")
    sph, s = shoulder_sphere(side)
    obs = cx.obs_body_chest
    heavy = cls == "Paladin"
    base = (0.116 if heavy else 0.104) + 0.006 * tier
    flare = (0.012 + 0.006 * tier) if heavy else 0.004

    def r_fn(a, e):
        return base * (1.0 + 0.10 * math.cos(a) * (1 - math.sin(max(e, 0)))) + flare * max(0.0, rad(34) - e) / rad(60)
    span = rad(106 if heavy else 100)
    n_lames = ({1: 2, 2: 3, 3: 3, 4: 3} if heavy else {1: 1, 2: 2, 3: 2, 4: 3})[tier]
    cap_nu, lame_nu = (12, 8) if heavy else (14, 10)
    rough = st["rough"]
    e_cap_lo = rad(34)
    cap_lo = lambda a: lerp(e_cap_lo, rad(66), smooth((abs(a) - span * 0.7) / (math.pi - span * 0.7)))
    P, As, Es = sphere_shell(pc, sph, obs, (-math.pi, math.pi), (e_cap_lo, rad(90)), cap_nu, 4, r_fn, 0.012, 0.10,
                             0.005, METAL, rough=rough, offset=0.005 * n_lames, e_lo_fn=cap_lo, closed=True,
                             pole=True, seed=tier, dents=st["dents"])
    lames = []
    e_floor = rad(-12 if heavy else -4)
    step = (e_cap_lo + rad(9) - e_floor) / n_lames
    e_hi = e_cap_lo + rad(9)
    for k in range(n_lames):
        e_lo = e_hi - step - rad(8)
        e_lo = max(e_lo, e_floor)
        sp = span * (1.0 + 0.05 * (k + 1)) if heavy else span * (1.0 - 0.07 * (k + 1))
        Pk, _, _ = sphere_shell(pc, sph, obs, (-sp, sp), (e_lo, e_hi), lame_nu, 2, r_fn, 0.012, 0.10, 0.005, METAL,
                                rough=rough, offset=0.005 * (n_lames - 1 - k), seed=tier + k + 1,
                                dents=1 if st["dents"] else 0)
        lames.append(Pk)
        e_hi = e_lo + rad(8)
    bvh = pc.bvh()
    for k, Pk in enumerate([P] + lames):
        rim_tube(pc, push(row(Pk, 0), sph.out, 0.002), st["rim"] * (1.15 if heavy else 1.0), METAL,
                 closed=(k == 0), sides=4 if k == 0 else 3, chip=st["chip"])
    if tier == 2:
        rim_tube(pc, push(row(lames[-1], 0), sph.out, 0.008), 0.011, FUR, closed=False, fur=True, sides=5)
    if heavy and tier >= 2:
        # haute-piece: an upturned flange standing on the cap's neck-side edge
        pts, ns = [], []
        for k in range(6):
            a = math.pi + lerp(-0.7, 0.7, k / 5)
            e = cap_lo(math.atan2(math.sin(a), math.cos(a))) + rad(6)
            q, n = on(bvh, sph, a, e)
            if q is not None:
                pts.append(q)
                ns.append((n * 0.6 + sph.z).normalized())
        if len(pts) > 2:
            hs = [0.024 * math.sin(math.pi * (0.1 + 0.8 * k / (len(pts) - 1))) * (1.0 + 0.4 * (tier - 2)) for k in range(len(pts))]
            blade(pc, pts, ns, hs, 0.008, METAL, edge=0.6)
    if tier == 1:
        for k in range(5):
            q, n = on(bvh, sph, lerp(-span * 0.8, span * 0.8, k / 4), rad(46))
            if q is not None:
                rivet(pc, bvh, q, n, r=0.005)
        strap = []
        for k in range(8):
            q, n = on(bvh, sph, lerp(-span * 0.95, span * 0.95, k / 7), rad(4 if heavy else 14))
            if q is not None:
                strap.append(q + n * 0.003)
        if len(strap) > 2:
            tube(pc, strap, 0.005, LEATHER, sides=4)
    if tier >= 3:
        if heavy:
            q, n = on(bvh, sph, 0.0, rad(62))
            if q is not None:
                crystal(pc, q - n * 0.004, n, 0.030 if tier == 3 else 0.040, 0.011)
            if tier == 4:
                for a in (-0.75, 0.75):
                    q, n = on(bvh, sph, a, rad(55))
                    if q is not None:
                        crystal(pc, q - n * 0.004, (n + sph.z * 0.5).normalized(), 0.046, 0.008)
        else:
            pts, ns = [], []
            for k in range(7):
                q, n = on(bvh, sph, 0.0, lerp(rad(82), rad(-6), k / 6))
                if q is not None:
                    pts.append(q)
                    ns.append(n)
            if len(pts) > 2:
                hs = [0.010 + 0.022 * math.sin(math.pi * k / (len(pts) - 1)) * (1.4 if tier == 4 else 1.0) for k in range(len(pts))]
                blade(pc, pts, ns, hs, 0.008, METAL, edge=0.15)
            q, n = on(bvh, sph, rad(-42), rad(60))
            if q is not None:
                crystal(pc, q - n * 0.003, n, 0.022 if tier == 3 else 0.032, 0.008)
    bvh = pc.bvh()
    if tier == 2:
        for Pk in lames:
            rivet_row(pc, bvh, [a.lerp(b, 0.35) for a, b in zip(row(Pk, 0), row(Pk, 1))][1:-1:2], sph.out, r=0.0042)
    if tier >= 3:
        fl = [-0.7, 0.7] if heavy else [0.45, 0.95, -1.25]
        flutes(pc, bvh, sph, [a * s for a in fl], rad(46), rad(84), h=0.0035, w=0.008, n=5)
    if tier == 4 and lames:
        for a in ((0.5,) if heavy else (0.6,)):
            q, n = on(bvh, sph, a * s, rad(24))
            if q is not None:
                filigree(pc, bvh, q, n, sph.z, 0.016, mirror=1 if a > 0 else -1)
    bvh = pc.bvh()
    nr = (2 if tier <= 2 else 3) if heavy else (1 if tier <= 2 else 2)
    for k in range(nr):
        a = (k - (nr - 1) / 2) * rad(36) + (rad(16) if not heavy else 0.0)
        q, n = on(bvh, sph, a * s, rad(54))
        if q is not None:
            rune(pc, bvh, q, n, sph.z, 0.036 if heavy else 0.032, cx.runes[(k + tier) % 5])
    return pc


def mantle(cls, tier, side):
    """Mage shoulder mantle on the clavicle: a soft cap (leather / fur / plate by tier) over a pointed metal lame,
    with a focus crystal floating in an open cradle of prongs above it (the 1-2 cm gap is the design)."""
    cx = Ctx(cls, tier)
    st = cx.st
    pc = Piece(f"{cls}_T{tier}_mantle_{side}")
    s = 1 if side == "l" else -1
    arm = RIG.bone_pos_b("LeftArm" if s > 0 else "RightArm")
    sph = Sphere(arm + Vector((-0.045 * s, 0.0, 0.0)), Vector((0.30 * s, 0.0, 1.0)), (s, 0, -0.3))
    obs = cx.obs_body_chest
    base = 0.098 + 0.004 * tier
    span = rad(100)
    r_fn = lambda a, e: base * (1.0 + 0.22 * math.cos(a) ** 2 * (1 - math.sin(max(e, 0))))
    slot0 = LEATHER if tier == 1 else (FUR if tier == 2 else METAL)
    two = tier >= 2
    m_lo = lambda a: lerp(rad(16), rad(62), smooth((abs(a) - span * 0.7) / (math.pi - span * 0.7)))
    P0, _, _ = sphere_shell(pc, sph, obs, (-math.pi, math.pi), (rad(16), rad(88)), 14, 4, r_fn, 0.012, 0.07, 0.004,
                            slot0, rough=st["rough"], offset=0.008 if two else 0.0, e_lo_fn=m_lo, closed=True,
                            pole=True, seed=tier * 3)
    shells = [(P0, True)]
    if two:
        # the metal lame, pointed down the arm from T3
        tip = rad({2: 0, 3: 16, 4: 24}[tier])
        lo_fn = lambda a: rad(-4) - tip * max(0.0, math.cos(a)) ** 4
        P1, _, _ = sphere_shell(pc, sph, obs, (-span, span), (rad(-4), rad(24)), 12, 3, r_fn, 0.012, 0.07, 0.004,
                                METAL, rough=st["rough"], e_lo_fn=lo_fn, seed=tier * 3 + 1)
        shells.append((P1, False))
    bvh = pc.bvh()
    fur_hem = tier in (2, 4)
    for k, (Pk, closed) in enumerate(shells):
        lo = push(row(Pk, 0), sph.out, 0.002)
        if k == 0 and fur_hem:
            rim_tube(pc, lo, 0.008, FUR, closed=closed, fur=True, sides=5)
        else:
            rim_tube(pc, lo, st["rim"], METAL if tier > 1 else LEATHER, closed=closed, sides=4)
    # the cradle and its floating focus crystal
    top, tn = on(bvh, sph, 0.0, rad(72))
    if top is not None:
        up = (tn * 0.4 + Vector((0, 0, 1))).normalized()
        L = {1: 0.040, 2: 0.050, 3: 0.064, 4: 0.082}[tier]
        Rr = {1: 0.012, 2: 0.014, 3: 0.016, 4: 0.018}[tier]
        hover = 0.020
        ref = Vector((0, 1, 0)) if abs(up.y) < 0.9 else Vector((1, 0, 0))
        sx = up.cross(ref).normalized()
        sy = up.cross(sx)
        crystal(pc, top + up * hover, up, L, Rr, spin=0.2)
        nprong = 3 if tier < 4 else 4
        boss = [top - tn * 0.003 + (sx * math.cos(2 * math.pi * k / 6) + sy * math.sin(2 * math.pi * k / 6)) * (Rr + 0.006)
                for k in range(6)]
        tube(pc, boss, 0.004, METAL, sides=4, closed=True)
        for k in range(nprong):
            ang = 2 * math.pi * k / nprong + 0.4
            rd = sx * math.cos(ang) + sy * math.sin(ang)
            pts = []
            for t in (0.0, 0.3, 0.6, 0.85, 1.0):
                h = top - tn * 0.002 + up * ((hover + L * 0.62) * t)
                spread = Rr + 0.006 + 0.010 * math.sin(math.pi * t * 0.8) - 0.006 * t * t
                pts.append(h + rd * spread)
            tube(pc, pts, lambda kk, nn: 0.0042 * (1 - 0.65 * kk / (nn - 1)), METAL, sides=4)
    if tier >= 3:
        for a in (-0.8, 0.8):
            q, n = on(bvh, sph, a, rad(10))
            if q is not None:
                crystal(pc, q - n * 0.003, (n + Vector((0, 0, 0.5))).normalized(), 0.020 + 0.008 * (tier - 3), 0.0055)
    bvh = pc.bvh()
    if tier == 1:
        lacing(pc, push(row(P0, 0), sph.out, 0.004), push([a.lerp(b, 0.3) for a, b in zip(row(P0, 0), row(P0, 1))],
                                                         sph.out, 0.004))
    if tier == 2:
        rivet_row(pc, bvh, [a.lerp(b, 0.4) for a, b in zip(row(P1, 0), row(P1, 1))][1:-1:2], sph.out, r=0.0038)
    if tier >= 3:
        flutes(pc, bvh, sph, [-0.85, -0.42, 0.42, 0.85], rad(32), rad(78), h=0.003, w=0.007, n=5)
    if tier == 4:
        for a in (0.55,):
            q, n = on(bvh, sph, a, rad(8))
            if q is not None:
                filigree(pc, bvh, q, n, sph.z, 0.012, mirror=1 if a > 0 else -1)
    bvh = pc.bvh()
    nr = 1 if tier <= 2 else 2
    for k in range(nr):
        a = ((k - (nr - 1) / 2) * rad(42)) * s
        q, n = on(bvh, sph, a + math.pi * 0.0, rad(40) if not two else rad(10))
        if q is not None:
            rune(pc, bvh, q, n, sph.z, 0.026, cx.runes[(k + tier) % 5])
    return pc


def bracer_t4(cls, tier, side):
    """SpellSword T4 bracer (owner 2026-11-17: "fix t4 bracers"): refined frost-steel, top of the line. Sits on the
    slim stretch of the forearm BELOW the Deep North Medium base's bulky elbow cuff (measured: the cuff stands to
    0.14 m over the first ~35 % of the forearm, the base hugs the arm from 45 % to the wrist), so it needs no
    inflation. A hinged outer shell of three lames shingled toward the wrist, leather straps round the inner side,
    hinge rivets, a raised rune ridge between two glowing grooves, flared elbow and wrist rims, an ice stone."""
    cx = Ctx(cls, tier)
    pc = Piece(f"{cls}_T{tier}_bracer_{side}")
    s = 1 if side == "l" else -1
    fa = RIG.bone_pos_b("LeftForeArm" if s > 0 else "RightForeArm")
    hd = RIG.bone_pos_b("LeftHand" if s > 0 else "RightHand")
    ax = hd - fa
    L = ax.length
    cyl = Cyl(fa, ax, Vector((0.85 * s, 0.0, 0.53)))
    obs = cx.obs_body_chest
    t0, t1 = 0.44 * L, 0.93 * L

    def r_fn(th, t):
        f = (t - t0) / (t1 - t0)
        r = lerp(0.074, 0.064, f)
        r += 0.008 * max(0.0, 1 - f / 0.10) ** 2          # elbow flare
        r += 0.006 * max(0.0, (f - 0.90) / 0.10) ** 2      # wrist flare
        return r
    half = rad(110)
    lames = [(0.00, 0.40), (0.33, 0.70), (0.63, 1.00)]
    rows = []
    for k, (a, b) in enumerate(lames):
        P, _, _ = cyl_shell(pc, cyl, obs, (-half, half), (lerp(t0, t1, a), lerp(t0, t1, b)), 9, 2, r_fn, 0.008, 0.06,
                            0.004, METAL, offset=0.004 * (2 - k), seed=40 + k + 5 * s)
        rows.append(P)
        rim_tube(pc, push(row(P, 1), cyl.out, 0.0015), 0.0030, METAL, closed=False, sides=3)
        if k == 0:
            rim_tube(pc, push(row(P, 0), cyl.out, 0.0015), 0.0034, METAL, closed=False, sides=3)
    bvh = pc.bvh()
    # leather straps round the open inner side, buckled at the plate's edge; fitted to the arm and the base's thin
    # forearm wrap only (a short reach, so rays toward the torso don't drag them out to the hip)
    strap_obs = Obstacles([RIG.body_tris_b()], cx.donor_chest + cx.donor_legs, strict=False)
    for f in (0.24, 0.80):
        t = lerp(t0, t1, f)
        Pst, _, _ = cyl_shell(pc, cyl, strap_obs, (half - rad(8), 2 * math.pi - half + rad(8)), (t - 0.008, t + 0.008),
                              6, 2, lambda th, tt: r_fn(0.0, tt) - 0.004, 0.010, 0.03, 0.003, LEATHER, seed=60 + f)
    # hinge rivets along one edge, buckle studs on the other
    for k, P in enumerate(rows):
        for i in (0, len(P) - 1):
            p = P[i][0].lerp(P[i][1], 0.5)
            rivet(pc, bvh, p, cyl.out(p), r=0.0032)
    # the raised rune ridge, two glowing grooves either side of it
    pts, ns = [], []
    for k in range(7):
        t = lerp(t0 + 0.006, t1 - 0.004, k / 6)
        q, n = project(bvh, cyl.p(0.0, t, 0.2), cyl.d(0.0), reach=0.2)
        if q is not None:
            pts.append(q)
            ns.append(n)
    if len(pts) > 2:
        hs = [0.006 + 0.008 * math.sin(math.pi * (0.15 + 0.7 * k / (len(pts) - 1))) for k in range(len(pts))]
        blade(pc, pts, ns, hs, 0.008, METAL, edge=0.35)
        for sg in (-1, 1):
            groove = []
            for k in range(7):
                t = lerp(t0 + 0.010, t1 - 0.008, k / 6)
                th = sg * 0.20
                q, n = project(bvh, cyl.p(th, t, 0.2), cyl.d(th), reach=0.2)
                if q is not None:
                    groove.append(q + n * 0.0008)
            tube(pc, groove, 0.0016, GLYPH, sides=3)
        tip = pts[-1]
        crystal(pc, tip - ns[-1] * 0.002, (cyl.ax + ns[-1] * 0.8).normalized(), 0.020, 0.0055)
    bvh = pc.bvh()
    for k, f in enumerate((0.30, 0.68)):
        t = lerp(t0, t1, f)
        th = -0.72
        q, n = project(bvh, cyl.p(th, t, 0.2), cyl.d(th), reach=0.2)
        if q is not None:
            rune(pc, bvh, q, n, -cyl.ax, 0.020, cx.runes[(k + 4) % 5], width=0.0042)
    return pc


def bracer(cls, tier, side):
    if tier == 4 and not FIT.get("bracer_v2") and not FIT["legacy"]:
        return bracer_t4(cls, tier, side)
    cx = Ctx(cls, tier)
    st = cx.st
    pc = Piece(f"{cls}_T{tier}_bracer_{side}")
    s = 1 if side == "l" else -1
    fa = RIG.bone_pos_b("LeftForeArm" if s > 0 else "RightForeArm")
    hd = RIG.bone_pos_b("LeftHand" if s > 0 else "RightHand")
    ax = (hd - fa)
    L = ax.length
    # reference direction = the back of the forearm (outward, up from the A-pose)
    ref = Vector((0.85 * s, 0.0, 0.53))
    cyl = Cyl(fa, ax, ref)
    obs = cx.obs_body_chest
    t0, t1 = L * 0.22, L * 0.86
    r0, r1 = 0.050, 0.041
    flare = {1: 0.0, 2: 0.006, 3: 0.012, 4: 0.016}[tier]
    r_fn = lambda th, t: lerp(r0, r1, (t - t0) / (t1 - t0)) + flare * max(0.0, 1 - (t - t0) / (0.25 * (t1 - t0))) ** 2
    seg = 16 if tier >= 3 else 2 * (st["seg"] // 2) - 4
    P, Th, Ts = cyl_shell(pc, cyl, obs, (0, 2 * math.pi), (t0, t1), seg, 4, r_fn, 0.008, 0.04, 0.004,
                          LEATHER if tier == 1 else METAL, rough=st["rough"], closed=True, seed=tier + 5 * s,
                          dents=st["dents"] if tier > 1 else 0)
    bvh = pc.bvh()
    for j in (0, len(P[0]) - 1):
        rim_tube(pc, push(row(P, j), cyl.out, 0.002), st["rim"], METAL if tier > 1 else LEATHER, closed=True, sides=4)
    if tier == 1:
        # bronze splints over the leather
        for th in (-0.5, 0.0, 0.5):
            pts = []
            for k in range(5):
                t = lerp(t0 + 0.02, t1 - 0.02, k / 4)
                q, n = project(bvh, cyl.p(th, t, 0.2), cyl.d(th), reach=0.2)
                if q is not None:
                    pts.append(q)
            if len(pts) > 2:
                blade(pc, pts, [cyl.out(p) for p in pts], [0.004] * len(pts), 0.014, METAL, edge=0.9)
    if st["fur"] and tier == 2:
        rim_tube(pc, push(row(P, 0), cyl.out, 0.007), 0.009, FUR, closed=True, fur=True, sides=6)
    if tier >= 2:
        # the carved blade along the outside of the forearm (the SpellSword's mark)
        pts, ns = [], []
        for k in range(7):
            t = lerp(t0 - 0.015, t1 + 0.01, k / 6)
            q, n = project(bvh, cyl.p(0.0, min(max(t, t0 + 0.002), t1 - 0.002), 0.2), cyl.d(0.0), reach=0.2)
            if q is not None:
                pts.append(q + cyl.ax * (t - min(max(t, t0 + 0.002), t1 - 0.002)))
                ns.append(n)
        hmax = {2: 0.010, 3: 0.020, 4: 0.028}[tier]
        hs = [hmax * (0.35 + 0.65 * math.sin(math.pi * (k / (len(pts) - 1)) ** 0.8)) for k in range(len(pts))]
        if len(pts) > 2:
            blade(pc, pts, ns, hs, 0.009, METAL, edge=0.15)
    if tier >= 3:
        q, n = project(bvh, cyl.p(rad(-60), lerp(t0, t1, 0.25), 0.2), cyl.d(rad(-60)), reach=0.2)
        if q is not None:
            crystal(pc, q - n * 0.003, n, 0.018 if tier == 3 else 0.026, 0.007)
    bvh = pc.bvh()

    def along(th, n=6, lift=0.003):
        out = []
        for k in range(n):
            q, m = project(bvh, cyl.p(th, lerp(t0 + 0.012, t1 - 0.012, k / (n - 1)), 0.2), cyl.d(th), reach=0.2)
            if q is not None:
                out.append((q + m * lift, m))
        return out
    if tier == 1:
        A, B = along(math.pi - 0.28), along(math.pi + 0.28)
        lacing(pc, [p for p, _ in A], [p for p, _ in B], r=0.002)
    if tier == 2:
        for j in (0, len(P[0]) - 1):
            rivet_row(pc, bvh, row(P, j)[::2], cyl.out, r=0.0038)
    if tier >= 3:
        for th in (0.8, -0.8):
            pts = along(th, n=5, lift=0.0)
            if len(pts) > 2:
                blade(pc, [p for p, _ in pts], [m for _, m in pts], [0.0035] * len(pts), 0.007, METAL, edge=0.45)
    if tier == 4:
        q, m = project(bvh, cyl.p(-1.6, lerp(t0, t1, 0.55), 0.2), cyl.d(-1.6), reach=0.2)
        if q is not None:
            filigree(pc, bvh, q, m, -cyl.ax, 0.013)
    bvh = pc.bvh()
    nr = min(st["runes"], 3)
    for k in range(nr):
        t = lerp(t0, t1, (k + 1) / (nr + 1))
        th = rad(-38 if tier >= 2 else 0) if nr else 0
        rune(pc, bvh, cyl.p(th * (1 if tier >= 2 else 1), t, 0.2), cyl.d(th), -cyl.ax, 0.026, cx.runes[(k + tier) % 5])
    return pc


def belt(cls, tier):
    """A rune belt round the waist, with a front plate; the Mage's carries hanging rune stones."""
    cx = Ctx(cls, tier)
    st = cx.st
    pc = Piece(f"{cls}_T{tier}_belt")
    hips = RIG.bone_pos_b("Hips")
    z0 = 1.005
    cyl = Cyl(Vector((0.0, 0.005, z0)), (0, 0, 1), (0, -1, 0))   # th = 0 front, +90 deg = figure's left
    obs = cx.obs_all
    width = 0.040 + 0.004 * tier
    seg = 24
    P, Th, Ts = cyl_shell(pc, cyl, obs, (0, 2 * math.pi), (-width / 2, width / 2), seg, 2,
                          lambda th, t: 0.150 + 0.012 * math.cos(th) ** 2, 0.010, 0.14, 0.005, LEATHER,
                          closed=True, seed=tier)
    bvh = pc.bvh()
    # the front plate: a raised metal plate (a blade-shaped buckle for SpellSword, a round boss for the Mage)
    pw = {1: 0.30, 2: 0.36, 3: 0.40, 4: 0.46}[tier]
    ph = width + 0.016 + 0.006 * tier
    plate_P = []
    nplate = 5
    for i in range(nplate):
        th = lerp(-pw, pw, i / (nplate - 1))
        colp = []
        for j in range(3):
            t = lerp(-ph / 2, ph / 2, j / 2)
            if cls == "SpellSword":
                t -= 0.012 * (1 - abs(i - 2) / 2) * (1 if j == 0 else 0) * tier  # the point of the blade-buckle
            q, n = project(bvh, cyl.p(th, max(min(t, width / 2 - 0.001), -width / 2 + 0.001), 0.3), cyl.d(th), reach=0.25)
            colp.append(q + cyl.d(th) * 0.004 + cyl.ax * (t - max(min(t, width / 2 - 0.001), -width / 2 + 0.001)))
        plate_P.append(colp)
    sheet(pc, plate_P, METAL, 0.006, False, cyl.out, rough=st["rough"], seed=tier + 3)
    bvh = pc.bvh()
    rune(pc, bvh, cyl.p(0.0, 0.0, 0.3), cyl.d(0.0), Vector((0, 0, 1)), min(ph * 0.82, 0.05), cx.runes[0])
    if tier >= 2:
        for th in (-pw - 0.06, pw + 0.06):
            rivet(pc, bvh, cyl.p(th, 0.0, 0.3), cyl.d(th), r=0.006)
    if tier >= 3:
        for th in (-pw * 0.6, pw * 0.6):
            q, n = project(bvh, cyl.p(th, 0.0, 0.3), cyl.d(th), reach=0.25)
            if q is not None:
                crystal(pc, q - n * 0.003, n, 0.014, 0.006)
    # studs all round (T1/T2), knotwork all round (T3/T4)
    cen = [a.lerp(b, 0.5) for a, b in zip(row(P, 0), row(P, 1))]
    if tier <= 2:
        rivet_row(pc, bvh, [p for k, p in enumerate(cen) if k % 2 == 1], cyl.out, r=0.0042)
    else:
        interlace(pc, cen, [cyl.out(p) for p in cen], 0.0075, r=0.0024, lift=0.003)
    bvh = pc.bvh()
    # runes round the belt
    for k in range(st["runes"]):
        for sgn in (-1, 1):
            th = sgn * (pw + 0.30 + 0.28 * k)
            rune(pc, bvh, cyl.p(th, 0.0, 0.3), cyl.d(th), Vector((0, 0, 1)), width * 0.75, cx.runes[(k + 1 + (sgn > 0)) % 5])
    if cls == "Mage":
        # hanging rune stones on cords at the front sides
        n_st = {1: 2, 2: 2, 3: 4, 4: 4}[tier]
        ths = [rad(a) for a in ((-34, 34) if n_st == 2 else (-50, -30, 30, 50))]
        for i, th in enumerate(ths):
            top, n = project(bvh, cyl.p(th, -width / 2 + 0.004, 0.3), cyl.d(th), reach=0.25)
            if top is None:
                continue
            drop = 0.07 + 0.025 * (i % 2) + 0.01 * tier
            # hang straight down, kept outside whatever is below (robe / skirt)
            bot = top + Vector((0, 0, -drop))
            far = obs.far(cyl.o + cyl.ax * (bot.z - z0), cyl.d(th), 0.4)
            out = max(0.0, far + 0.016 - (bot - (cyl.o + cyl.ax * (bot.z - z0))).dot(cyl.d(th)))
            bot = bot + cyl.d(th) * out
            cord = [top + cyl.d(th) * 0.004, top.lerp(bot, 0.5) + cyl.d(th) * (out * 0.6 + 0.004), bot]
            tube(pc, cord, 0.0022, LEATHER, sides=3)
            # the stone: a flat tablet (a short, flattened crystal for T3+)
            stone_c = bot + Vector((0, 0, -0.026))
            if tier >= 3:
                crystal(pc, bot, Vector((0, 0, -1)), 0.06 + 0.012 * (tier - 3), 0.013, spin=th)
            else:
                d = cyl.d(th)
                sx = Vector((0, 0, 1)).cross(d).normalized()
                tab = [[stone_c + sx * (x * 0.020) + Vector((0, 0, z * 0.030)) for z in (-1, 1)] for x in (-1, 1)]
                sheet(pc, tab, METAL if tier == 2 else LEATHER, 0.010, False, lambda p: d)
                tb = BVHTree.FromBMesh(pc.bm)
                rune(pc, tb, stone_c + d * 0.02, d, Vector((0, 0, 1)), 0.026, cx.runes[(i + 1) % 5], width=0.0035)
    return pc


def gorget(cls, tier):
    """Paladin gorget: a collar of lames lying on the shoulder tops and upper chest/back, under the great helm's
    rim and inside the pauldrons, with a rune medallion at the front. Fitted along rays from the upper chest, so
    each lame rests on the slope of the shoulders instead of cutting into it."""
    cx = Ctx(cls, tier)
    st = cx.st
    pc = Piece(f"{cls}_T{tier}_gorget")
    sp2 = RIG.bone_pos_b("Spine2")
    sph = Sphere(Vector((0.0, sp2.y - 0.010, sp2.z - 0.030)), (0, 0, 1), (0, -1, 0))   # a = 0 front, +90 left
    obs = cx.obs_body_chest
    lames = 2
    e_top = rad(66 if strict_for(tier) else 62)   # strict (T4 fix): rise up to cover a high vanilla collar
    lo = lambda a: rad(lerp(24, 50, math.sin(a) ** 2))      # stays on the shoulder tops at the sides
    r_fn = lambda a, e: 0.150 + 0.004 * tier
    shells = []
    for k in range(lames):
        f0, f1 = k / lames, (k + 1) / lames
        P = sphere_shell(pc, sph, obs, (-math.pi, math.pi), (0, 0), 12, 2, r_fn, 0.012, 0.12, 0.005, METAL,
                         rough=st["rough"], offset=0.005 * k, closed=True, seed=tier * 7 + k, dents=st["dents"],
                         e_lo_fn=lambda a, f0=f0: lerp(lo(a), e_top, f0) - (rad(3) if f0 > 0 else 0.0),
                         e_hi_fn=lambda a, f1=f1: lerp(lo(a), e_top, f1))[0]
        shells.append(P)
    for P in shells:
        rim_tube(pc, push(row(P, 0), sph.out, 0.002), st["rim"] * 1.1, METAL, closed=True, sides=3, chip=st["chip"])
    if tier == 2:
        rim_tube(pc, push(row(shells[-1], 1), sph.out, 0.006), 0.010, FUR, closed=True, fur=True, sides=5)
    else:
        rim_tube(pc, push(row(shells[-1], 1), sph.out, 0.002), st["rim"], METAL, closed=True, sides=3)
    bvh = pc.bvh()
    # front medallion: a raised ring carrying the class's first rune, a stone set above it from T3
    e_m = lerp(lo(0.0), e_top, 0.32)
    q, n = on(bvh, sph, 0.0, e_m)
    if q is not None:
        up = (sph.z - n * n.dot(sph.z)).normalized()
        sd = n.cross(up)
        ring = []
        for k in range(10):
            ang = 2 * math.pi * k / 10
            qq, nn = project(bvh, q + (sd * math.cos(ang) + up * math.sin(ang)) * 0.030, n, reach=0.05)
            ring.append((qq if qq is not None else q) + n * 0.004)
        tube(pc, ring, 0.004, METAL, sides=4, closed=True)
        bvh = pc.bvh()
        rune(pc, bvh, q, n, up, 0.040, cx.runes[0])
        if tier >= 3:
            q2, n2 = on(bvh, sph, 0.0, e_m + rad(14))
            if q2 is not None:
                crystal(pc, q2 - n2 * 0.004, (n2 + up * 0.3).normalized(), 0.022 if tier == 3 else 0.030, 0.010)
    if tier == 3:
        for a in (math.pi - rad(28), -math.pi + rad(28)):
            q, n = on(bvh, sph, a, lerp(lo(a), e_top, 0.3))
            if q is not None:
                rune(pc, bvh, q, n, sph.z, 0.032, cx.runes[1 + (a > 0)])
    if tier == 1:
        for k in range(8):
            a = -math.pi + 2 * math.pi * (k + 0.5) / 8
            q, n = on(bvh, sph, a, lerp(lo(a), e_top, 0.18))
            if q is not None:
                rivet(pc, bvh, q, n, r=0.0045)
    if tier == 2:
        for P in shells:
            rivet_row(pc, bvh, [a.lerp(b, 0.3) for a, b in zip(row(P, 0), row(P, 1))][::2], sph.out, r=0.0040)
    if tier >= 3:
        flutes(pc, bvh, sph, [rad(a) for a in (-40, 40)], lerp(lo(0.0), e_top, 0.05),
               e_top - rad(2), h=0.003, w=0.007, n=5)
    if tier == 4:
        q, n = on(bvh, sph, math.pi, lerp(lo(math.pi), e_top, 0.40))
        if q is not None:
            filigree(pc, bvh, q, n, sph.z, 0.015)
    return pc


def tasset(cls, tier, side):
    """Paladin tasset: lames hanging down the front and outside of the thigh from the belt line, each upper lame
    lapping over the one below, riding the upper-leg bone."""
    cx = Ctx(cls, tier)
    st = cx.st
    pc = Piece(f"{cls}_T{tier}_tasset_{side}")
    s = 1 if side == "l" else -1
    up = RIG.bone_pos_b("LeftUpLeg" if s > 0 else "RightUpLeg")
    kn = RIG.bone_pos_b("LeftLeg" if s > 0 else "RightLeg")
    ax = (kn - up).normalized()
    cyl = Cyl(up, ax, (0.35 * s, -1, 0))
    obs = cx.obs_all
    n_l = {1: 2, 2: 3, 3: 3, 4: 3}[tier]
    lame_h, lap = 0.088 + 0.004 * tier, 0.018
    th_rng = (rad(-52), rad(18)) if s > 0 else (rad(-18), rad(52))
    r_fn = lambda th, t: 0.094 + 0.005 * tier + t * 0.10
    shells = []
    for k in range(n_l):
        a0 = 0.015 + k * (lame_h - lap)
        Pk, _, _ = cyl_shell(pc, cyl, obs, th_rng, (a0, a0 + lame_h), 6, 2, r_fn, 0.014, 0.12, 0.005, METAL,
                             rough=st["rough"], offset=0.005 * (n_l - 1 - k), seed=tier * 11 + k,
                             dents=1 if st["dents"] else 0)
        shells.append(Pk)
    for Pk in shells:
        rim_tube(pc, push(row(Pk, 1), cyl.out, 0.002), st["rim"], METAL, closed=False, sides=3, chip=st["chip"])
    if tier == 2:
        rim_tube(pc, push(row(shells[0], 0), cyl.out, 0.008), 0.010, FUR, closed=False, fur=True, sides=5)
    bvh = pc.bvh()
    strap = [p + cyl.out(p) * 0.007 - ax * 0.004 for p in row(shells[0], 0)]
    tube(pc, strap, 0.0065, LEATHER if tier <= 2 else METAL, sides=4)
    if tier == 1:
        for Pk in shells:
            for i in (1, 3, 5):
                p = Pk[min(i, len(Pk) - 1)][0].lerp(Pk[min(i, len(Pk) - 1)][1], 0.5)
                rivet(pc, bvh, p, cyl.out(p), r=0.0045)
    if tier == 2:
        for Pk in shells:
            rivet_row(pc, bvh, [a.lerp(b, 0.7) for a, b in zip(row(Pk, 0), row(Pk, 1))][1::2], cyl.out, r=0.004)
    if tier >= 3:
        for Pk in shells:
            for i in (3,):
                a, b = Pk[i][0], Pk[i][1]
                pts = [a.lerp(b, f) for f in (0.12, 0.5, 0.88)]
                blade(pc, pts, [cyl.out(p) for p in pts], [0.003] * 3, 0.007, METAL, edge=0.45)
    if tier == 4:
        top = shells[0]
        p = top[3][0].lerp(top[3][1], 0.5)
        q, n = project(bvh, p, cyl.out(p), reach=0.2)
        if q is not None:
            filigree(pc, bvh, q, n, -ax, 0.014)
    bvh = pc.bvh()
    mid = shells[min(1, n_l - 1)]
    p = mid[3][0].lerp(mid[3][1], 0.45)
    rune(pc, bvh, p, cyl.out(p), -ax, 0.038, cx.runes[(tier + (s > 0)) % 5])
    if tier >= 3:
        lo = shells[-1]
        p = lo[3][0].lerp(lo[3][1], 0.5)
        q, n = project(bvh, p, cyl.out(p), reach=0.2)
        if q is not None:
            crystal(pc, q - n * 0.003, (ax + n * 0.5).normalized(), 0.022 if tier == 3 else 0.030, 0.008)
    return pc


# ================================================================================================ HELMETS v2
# Owner review 2026-11-17: "change the 2 mage helmets and the paladin helmets try again entirely". New concepts for
# Mage T1/T2 and Paladin T1-T4, two variants (A, B) per slot for the owner to choose from. The v1 builders stay
# (part "helmet_v1") so nothing is lost.

UPV = Vector((0, 0, 1))

VARIANTS = {
    ("Mage", 1, "A"): "Antler-crowned seer's hood: rune-stitched leather cowl with a drooping tail, a bone circlet "
                      "growing two antlers, carved bone beads at the temples, a focus shard on the brow",
    ("Mage", 1, "B"): "Root-woven seer's crown: leather headwrap and rune-painted blindfold under a crown of "
                      "twisted roots that rises into gnarled spires with amber shards; bone beads on the tails",
    ("Mage", 2, "A"): "Iron prong crown over a fur-trimmed hood: seven tall prongs (centre tallest) tipped with "
                      "stones, hanging rune-stone beads at the temples",
    ("Mage", 2, "B"): "Veiled iron crown: fur-hemmed hood, crenellated iron band with a central focus, a veil of "
                      "chains across the eyes and chain swags to the back",
    ("Paladin", 1, "A"): "Valsgarde spectacle helm (bronze): riveted cross bands, low comb, spectacle guard with "
                         "nasal, full mail aventail over mouth and neck",
    ("Paladin", 1, "B"): "Mask helm (bronze): full face mask with eye holes, nose ridge, moustache and lips, "
                         "solid neck guard, low comb",
    ("Paladin", 2, "A"): "Iron spectacle helm, gilded: comb crest ending in beast heads front and back, gilded "
                         "brow band and boar-headed eyebrows, sun-disc boss on the forehead, mail aventail",
    ("Paladin", 2, "B"): "Iron mask helm, gilded: gilded brows and moustache, shield-boss disc on the forehead, "
                         "beast-head crest, runes on the mask's cheeks, laminated neck guard with fur",
    ("Paladin", 3, "A"): "Black-metal horned helm: rune-cut horns curving up into bird heads, gilded rune brow, "
                         "ember sun-boss, beast-head crest, spectacle guard, mail aventail",
    ("Paladin", 3, "B"): "Black-metal winged mask helm: four-feather wings swept back from the temples, ember "
                         "crown, ember-stone boss, beast-head crest, gilded mask features, laminated neck guard",
    ("Paladin", 4, "A"): "Frost-steel halo helm: a gilded sun halo behind the head with ice rays, ice crown on the "
                         "brow band, beast-head crest, gilded spectacles, mail aventail",
    ("Paladin", 4, "B"): "Frost-steel great-winged mask helm: great five-feather wings, ice crown, beast-head "
                         "crest, gilded mask features, an ice-stone boss on the brow, laminated neck guard",
}


def beast_head(pc, p, fwd, up, size, slot=None, eye_slot=None):
    """A stylised Norse beast head (dragon / boar): skull and snout, open lower jaw, swept ears, glowing eyes."""
    slot = METAL if slot is None else slot
    eye_slot = GLYPH if eye_slot is None else eye_slot
    fwd = fwd.normalized()
    side = fwd.cross(up).normalized()
    up = side.cross(fwd).normalized()
    pts = [p - fwd * size * 0.35, p, p + fwd * size * 0.65 + up * size * 0.04, p + fwd * size * 1.25 - up * size * 0.02]
    radii = [0.30, 0.44, 0.34, 0.20]
    tube(pc, pts, lambda k, n: size * radii[k], slot, sides=5)
    jp = [p - up * size * 0.16, p + fwd * size * 0.6 - up * size * 0.34, p + fwd * size * 1.08 - up * size * 0.40]
    tube(pc, jp, lambda k, n: size * (0.20 - 0.06 * k), slot, sides=4)
    for s in (-1, 1):
        base = p + up * size * 0.26 + side * s * size * 0.20 - fwd * size * 0.12
        tube(pc, [base, base + up * size * 0.30 - fwd * size * 0.30 + side * s * size * 0.10],
             lambda k, n: size * 0.13 * (1 - k / (n - 1)), slot, sides=4)
        e = p + fwd * size * 0.40 + up * size * 0.24 + side * s * size * 0.28
        crystal(pc, e - side * s * size * 0.06, (side * s + fwd * 0.4).normalized(), size * 0.16, size * 0.075,
                slot=eye_slot, sides=4)


def comb_crest(pc, bvh, sph, h, e_from=rad(16), e_to=rad(160), heads=0, head_size=0.026, gilt_edge=False,
               thick=0.012, n=12):
    """A raised comb crest front to back over the crown; heads = 0 none, 1 front, 2 front and back."""
    pts, ns = meridian(bvh, sph, e_from, e_to, n)
    if len(pts) < 3:
        return
    hs = [h * (0.55 + 0.45 * math.sin(math.pi * k / (len(pts) - 1))) for k in range(len(pts))]
    blade(pc, pts, ns, hs, thick, METAL, edge=0.7)
    if gilt_edge:
        tube(pc, [p + m * hh for p, m, hh in zip(pts, ns, hs)], 0.0034, GILT, sides=3)
    if heads >= 1:
        f = (pts[0] - pts[1]).normalized()
        beast_head(pc, pts[0] + ns[0] * hs[0] * 0.55 + f * head_size * 0.2, (f + ns[0] * 0.15).normalized(), ns[0],
                   head_size, slot=GILT if gilt_edge else METAL)
    if heads >= 2:
        f = (pts[-1] - pts[-2]).normalized()
        beast_head(pc, pts[-1] + ns[-1] * hs[-1] * 0.55 + f * head_size * 0.2, (f + ns[-1] * 0.15).normalized(),
                   ns[-1], head_size * 0.9, slot=GILT if gilt_edge else METAL)


def eye_ring_pts(sph, obs, s, a0=30, e0=4, ra=14, re=10, n=8, clear=0.018):
    out = []
    for k in range(n):
        t = 2 * math.pi * k / n
        a, e = s * rad(a0 + ra * math.cos(t)), rad(e0 + re * math.sin(t))
        d = sph.d(a, e)
        out.append(sph.c + d * (max(obs.far(sph.c, d, 0.2), 0.10) + clear))
    return out


def spectacles(pc, sph, obs, bvh, gilt=False, boar=False, r=0.0062):
    """Vendel spectacle guard: an eye ring each side, eyebrow arcs (gilded from T2, ending in boar heads), nasal."""
    for s in (-1, 1):
        ring = eye_ring_pts(sph, obs, s)
        tube(pc, ring, r, METAL, sides=3, closed=True)
        brow = []
        for k in range(7):
            a = s * rad(lerp(10, 54, k / 6))
            e = rad(16 + 4 * math.sin(math.pi * k / 6))
            d = sph.d(a, e)
            q, m = on(bvh, sph, a, e)
            brow.append((q + m * 0.004) if q is not None else sph.c + d * (max(obs.far(sph.c, d, 0.2), 0.11) + 0.02))
        tube(pc, brow, lambda k, n: 0.0055 * (1.0 - 0.35 * abs(k - 3) / 3), GILT if gilt else METAL, sides=4)
        if boar:
            end, fwd = brow[-1], (brow[-1] - brow[-2]).normalized()
            m = sph.out(end)
            curl = [end, end + fwd * 0.008 - UPV * 0.002, end + fwd * 0.010 - UPV * 0.010 + m * 0.002,
                    end + fwd * 0.004 - UPV * 0.014 + m * 0.003]
            tube(pc, curl, lambda k, n: 0.0045 * (1 - 0.5 * k / (n - 1)), GILT, sides=3)
    cen = []
    for k in range(6):
        e = lerp(rad(-22), rad(18), k / 5)
        d = sph.d(0.0, e)
        cen.append((sph.c + d * (max(obs.far(sph.c, d, 0.2), 0.11) + 0.014), d))
    blade(pc, [p for p, _ in cen], [m for _, m in cen], [0.005] * len(cen), 0.022, GILT if gilt else METAL, edge=0.7)


def face_mask(pc, sph, obs, tier, rough, gilt=False):
    """A Sutton-Hoo-like face mask from brow to chin: eye holes, a sculpted nose ridge, moustache, brows."""
    nu, nv = 10, 7
    holes = frozenset({(1, 4), (2, 4), (6, 4), (7, 4)})
    r_fn = lambda a, e: 0.112
    P, As, Es = sphere_shell(pc, sph, obs, (rad(-72), rad(72)), (rad(-44), rad(16)), nu, nv, r_fn, 0.014, 0.09, 0.005,
                             METAL, rough=rough, holes=holes, seed=40 + tier, dents=STYLE[tier]["dents"])
    rim_tube(pc, push(row(P, 0), sph.out, 0.002), 0.0045, METAL, closed=False, sides=4, chip=STYLE[tier]["chip"])
    bvh = pc.bvh()
    nose = [q for q, m in (on(bvh, sph, 0.0, rad(e)) for e in (12, 4, -4, -12, -19)) if q is not None]
    if len(nose) > 2:
        blade(pc, nose, [sph.out(p) for p in nose], [0.004, 0.008, 0.012, 0.015, 0.010][:len(nose)], 0.020, METAL,
              edge=0.55)
    sl = GILT if gilt else METAL
    for s in (-1, 1):
        mo = [q for q, m in (on(bvh, sph, s * rad(a), rad(e)) for a, e in ((3, -22), (12, -24), (22, -28), (30, -34)))
              if q is not None]
        if len(mo) > 2:
            tube(pc, [p + sph.out(p) * 0.003 for p in mo], lambda k, n: 0.0058 * (1 - 0.6 * k / (n - 1)), sl, sides=4)
        br = [q for q, m in (on(bvh, sph, s * rad(a), rad(e)) for a, e in ((8, 15), (22, 17), (36, 16), (50, 12)))
              if q is not None]
        if len(br) > 2:
            tube(pc, [p + sph.out(p) * 0.003 for p in br], 0.0050, sl, sides=4)
    lips = [q for q, m in (on(bvh, sph, rad(a), rad(-31)) for a in (-9, -4, 0, 4, 9)) if q is not None]
    if len(lips) > 2:
        tube(pc, [p + sph.out(p) * 0.002 for p in lips], 0.0035, METAL, sides=3)
    return P


def cheek_guards(pc, sph, obs, r_fn, tier, rough, slot=None):
    slot = METAL if slot is None else slot
    out = []
    for s in (-1, 1):
        Pc, _, _ = sphere_shell(pc, sph, obs, (s * rad(64), s * rad(112)), (rad(-40), rad(6)), 4, 4, r_fn, 0.016,
                                0.05, 0.004, slot, rough=rough, offset=0.006, seed=s + tier)
        rim_tube(pc, push(row(Pc, 0), sph.out, 0.002), 0.004, METAL, closed=False, sides=4, chip=STYLE[tier]["chip"])
        out.append((s, Pc))
    return out


def neck_guard(pc, sph, obs, r_fn, tier, rough, lames=1, fur=False):
    rims = []
    for k in range(lames):
        e_hi = rad(-12 - 8 * k)
        e_lo = e_hi - rad(14 if lames == 1 else 10)
        Pn, _, _ = sphere_shell(pc, sph, obs, (rad(116), rad(244)), (e_lo, e_hi + rad(5)), 9, 2,
                                lambda a, e: r_fn(a, e) + 0.030 * max(0.0, -e - rad(12)) / rad(20), 0.016, 0.09, 0.005,
                                METAL, rough=rough, offset=0.007 + 0.004 * (lames - 1 - k), seed=tier * 5 + k,
                                dents=1 if STYLE[tier]["dents"] else 0)
        rim_tube(pc, push(row(Pn, 0), sph.out, 0.002), 0.0045, METAL, closed=False, sides=4, chip=STYLE[tier]["chip"])
        rims.append(row(Pn, 0))
    if fur:
        rim_tube(pc, push(rims[-1], sph.out, 0.008), 0.010, FUR, closed=False, fur=True, sides=5)


def aventail_ring(pc, sph, obs, r_fn, rim_lo, drop, nu=18, clear=0.016):
    """A mail aventail all the way round, hanging from below the spectacles at the front (Valsgarde style)."""
    step = 2 * math.pi / nu
    dr = drop if callable(drop) else (lambda a: drop)
    lo = lambda a: rim_lo(a) - dr(a) - rad(4) * (0.5 + 0.5 * math.cos(math.pi * (a + math.pi) / step))
    hi = lambda a: rim_lo(a) + rad(4)
    P, _, _ = sphere_shell(pc, sph, obs, (-math.pi, math.pi), (0, 0), nu, 3,
                           lambda a, e: r_fn(a, e) + 0.014 * max(0.0, rim_lo(a) - e) / max(dr(a), 1e-3), clear, 0.09,
                           0.004, MAIL, offset=-0.003, e_lo_fn=lo, e_hi_fn=hi, closed=True, seed=7)
    return P


def wing(pc, root, s, scale, n, slot=None, curl=0.25):
    """A fan of blade feathers swept back and up from a temple (s = side)."""
    slot = METAL if slot is None else slot
    X = Vector((s, 0, 0))
    back = Vector((0, 1, 0))
    for k in range(n):
        f = k / max(n - 1, 1)
        d = (UPV * lerp(1.0, 0.15, f) + back * lerp(0.35, 1.0, f) + X * 0.30).normalized()
        L = scale * (1.0 - 0.10 * k)
        pts = []
        for j in range(5):
            t = j / 4
            pts.append(root + d * (L * t) + X * (curl * scale * t * t) - UPV * (0.10 * scale * t * t * f))
        hd = X.cross(d).normalized()
        if hd.z < 0 and abs(hd.z) > 0.2:
            hd = -hd
        width = scale * 0.20
        blade(pc, pts, [hd] * 5, [width * w for w in (0.25, 0.75, 0.95, 0.80, 0.30)], 0.0055, slot, edge=0.3)


def rune_horn(pc, base, out, s, length, r0, ring_slot=None, tip=None, tip_size=0.018, inward=0.6):
    """A rune-cut horn: curves out, up and back in (a lyre); glowing cut bands; tip = 'bird' / 'ice' / None."""
    ring_slot = GLYPH if ring_slot is None else ring_slot
    X = Vector((s, 0, 0))
    P0 = base
    P1 = base + out * (length * 0.45) + UPV * (length * 0.10)
    P2 = base + out * (length * 0.35) + UPV * (length * 0.75) + Vector((0, 0.10 * length, 0))
    P3 = base - X * (length * 0.20 * inward) + UPV * (length * 0.95) - Vector((0, 0.05 * length, 0))
    pts = []
    n = 9
    for k in range(n):
        t = k / (n - 1)
        pts.append(P0 * (1 - t) ** 3 + P1 * 3 * t * (1 - t) ** 2 + P2 * 3 * t * t * (1 - t) + P3 * t ** 3)
    rad_fn = lambda k, nn: r0 * (1.0 - 0.72 * k / (nn - 1))
    tube(pc, pts, rad_fn, METAL, sides=5)
    for k in (3, 6):
        t = (pts[k + 1] - pts[k - 1]).normalized()
        ref = Vector((0, 0, 1)) if abs(t.z) < 0.9 else Vector((1, 0, 0))
        a1 = t.cross(ref).normalized()
        a2 = t.cross(a1)
        rr = rad_fn(k, n) + 0.0012
        ring = [pts[k] + (a1 * math.cos(2 * math.pi * q / 8) + a2 * math.sin(2 * math.pi * q / 8)) * rr for q in range(8)]
        tube(pc, ring, 0.0016, ring_slot, sides=3, closed=True)
    tdir = (pts[-1] - pts[-2]).normalized()
    if tip == "bird":
        beast_head(pc, pts[-1], (tdir + Vector((0, -0.6, 0))).normalized(), Vector((0, 0, 1)), tip_size)
    elif tip == "ice":
        crystal(pc, pts[-1] - tdir * 0.004, tdir, 0.040, 0.0075)


def halo(pc, hc, R, rays, ray_len, ray_slot=None, n=22):
    """A gilded sun halo standing behind the head (facing forward) with rays."""
    ray_slot = CRYSTAL if ray_slot is None else ray_slot
    ring = [hc + Vector((math.cos(2 * math.pi * k / n), 0.0, math.sin(2 * math.pi * k / n))) * R for k in range(n)]
    tube(pc, ring, 0.0055, GILT, sides=4, closed=True)

    for k in range(rays):
        ang = 2 * math.pi * (k + 0.5) / rays
        if math.sin(ang) < -0.45:
            continue
        d = Vector((math.cos(ang), 0.0, math.sin(ang)))
        crystal(pc, hc + d * (R + 0.002), d, ray_len * (1.0 if k % 2 == 0 else 0.6), 0.0062, slot=ray_slot, spin=0.0)


def sun_boss(pc, bvh, sph, a, e, R, h, rays=8, centre=None):
    """A raised sun / shield-boss disc on the helmet (gilded), its rays as small blades; centre = stone slot."""
    q, n = on(bvh, sph, a, e)
    if q is None:
        return
    up = (UPV - n * n.dot(UPV)).normalized()
    sd = n.cross(up)
    rings = []
    for (fr, fh) in ((0.0, 1.0), (0.45, 0.85), (0.85, 0.35), (1.0, 0.0)):
        rings.append([q + (sd * math.cos(2 * math.pi * k / 10) + up * math.sin(2 * math.pi * k / 10)) * (R * fr)
                      + n * (h * fh) for k in range(10)])
    verts = [[pc.v(p) for p in rg] for rg in rings]
    bottom = [pc.v(p - n * 0.003) for p in rings[-1]]
    made = []
    apex = verts[0][0]
    for k in range(10):
        k1 = (k + 1) % 10
        made.append(pc.face([apex, verts[1][k], verts[1][k1]], GILT))
        for j in (1, 2):
            made.append(pc.face([verts[j][k], verts[j + 1][k], verts[j + 1][k1], verts[j][k1]], GILT))
        made.append(pc.face([verts[3][k], bottom[k], bottom[k1], verts[3][k1]], GILT))
    made.append(pc.face(bottom[::-1], GILT))
    pc.orient(made)
    tube(pc, [p + n * 0.002 for p in rings[-1]], 0.0028, GILT, sides=3, closed=True)
    for k in range(rays):
        ang = 2 * math.pi * k / rays
        dirv = sd * math.cos(ang) + up * math.sin(ang)
        pts = [q + dirv * (R * f) + n * 0.002 for f in (1.05, 1.35, 1.6)]
        blade(pc, pts, [n] * 3, [0.004, 0.003, 0.0015], 0.006, GILT, edge=0.4)
    if centre is not None:
        crystal(pc, q + n * (h * 0.6), n, R * 0.9, R * 0.35, slot=centre)


def crystal_crown(pc, bvh, sph, e, n, L, r, a_skip=0.0, slot=None):
    slot = CRYSTAL if slot is None else slot
    for k in range(n):
        a = -math.pi + 2 * math.pi * (k + 0.5) / n
        if abs(a) < a_skip:
            continue
        q, m = on(bvh, sph, a, e)
        if q is not None:
            crystal(pc, q - m * 0.004, (m * 0.5 + UPV).normalized(), L * (1.0 if k % 2 == 0 else 0.7), r, slot=slot,
                    spin=a)


def vendel_dome(pc, cx, sph, tier, e_front, e_side, e_back, point=0.014, nu=16, nv=7, seed=0):
    st = STYLE[tier]
    r_fn = r_dome(top=0.144 + 0.002 * tier, side=0.118, front=0.132, back=0.142, point=point)

    def e_lo(a):
        ca = math.cos(a)
        if ca > 0:
            return lerp(e_side, e_front, ca ** 1.5)
        return lerp(e_side, e_back, (-ca) ** 0.9)
    P, As, Es = sphere_shell(pc, sph, cx.obs_body_v2, (-math.pi, math.pi), (0, rad(90)), nu, nv, r_fn, 0.016, 0.09,
                             0.005, METAL, rough=st["rough"], e_lo_fn=e_lo, closed=True, pole=True, seed=seed,
                             dents=st["dents"])
    rim_tube(pc, push(row(P, 0), sph.out, 0.002), st["rim"], METAL, closed=True, sides=4, chip=st["chip"])
    return P, r_fn, e_lo


def brow_band(pc, sph, obs, r_fn, e_lo, slot, nu=16, width=rad(9), thick=0.006):
    Pb, _, _ = sphere_shell(pc, sph, obs, (-math.pi, math.pi), (0, 0), nu, 2, r_fn, 0.016, 0.09, thick, slot,
                            offset=0.005, e_lo_fn=lambda a: e_lo(a) + rad(2), e_hi_fn=lambda a: e_lo(a) + rad(2) + width,
                            closed=True)
    return Pb


def paladin_v2(cls, tier, var):
    cx = Ctx(cls, tier)
    st = cx.st
    pc = Piece(f"{cls}_T{tier}_helmet_{var}")
    sph = head_sphere()
    obs = cx.obs_body_v2
    runes = cx.runes
    rough = st["rough"]
    mask = var == "B"
    gilt = tier >= 2
    if mask:
        P, r_fn, e_lo = vendel_dome(pc, cx, sph, tier, rad(14), rad(-6), rad(-16), point=0.016, seed=tier)
    else:
        P, r_fn, e_lo = vendel_dome(pc, cx, sph, tier, rad(12), rad(-14), rad(-26), point=0.004, seed=tier + 10)
    bvh = pc.bvh()
    # brow band: plain bronze (T1), gilded (T2+), with runes
    Pb = brow_band(pc, sph, obs, r_fn, e_lo, GILT if gilt else METAL)
    bvh = pc.bvh()
    # cross bands (Vendel construction): side to side, riveted
    for a0 in ((math.pi / 2,) if (tier <= 2 or not mask) else ()):
        pts, ns = meridian(bvh, sph, rad(14), rad(166), 13, a=a0)
        if len(pts) > 2:
            blade(pc, pts, ns, [0.0035] * len(pts), 0.020, METAL, edge=0.85)
            if tier <= 2:
                rivet_row(pc, bvh, pts[1:-1:2], sph.out, r=0.0040)
    if tier == 1:
        for a0 in (rad(45), rad(-45), rad(135), rad(-135)):
            pts = [q for q, m in (on(bvh, sph, a0, rad(e)) for e in (20, 34, 48, 62, 74)) if q is not None]
            if len(pts) > 2:
                blade(pc, pts, [sph.out(p) for p in pts], [0.0028] * len(pts), 0.014, METAL, edge=0.85)
                rivet_row(pc, bvh, pts[::2], sph.out, r=0.0036)
    elif tier == 2 and not mask:
        # a fluted (ribbed) crown between the bands, the richer smith-work
        flutes(pc, bvh, sph, [rad(a) for a in (35, -35, 145, -145)],
               rad(22), rad(74), h=0.004, w=0.008, n=5)
    bvh = pc.bvh()
    # the comb crest
    heads = (1 if not mask else 0) if tier == 1 else (2 if not mask else 1)
    ch = ({1: 0.036, 2: 0.046, 3: 0.052, 4: 0.060} if not mask else {1: 0.020, 2: 0.026, 3: 0.030, 4: 0.034})[tier]
    comb_crest(pc, bvh, sph, ch, heads=heads, head_size=(0.040 + 0.004 * tier) if not mask else 0.036,
               gilt_edge=gilt, e_from=rad(46), e_to=rad(158), thick=0.016 if not mask else 0.012, n=9)
    bvh = pc.bvh()
    if mask:
        face_mask(pc, sph, obs, tier, rough, gilt=gilt)
        neck_guard(pc, sph, obs, r_fn, tier, rough, lames=1 if tier == 1 else 2, fur=(tier == 2))
    else:
        spectacles(pc, sph, obs, bvh, gilt=gilt, boar=(tier >= 2))
        rim_lo = lambda a: lerp(e_lo(a), rad(-6), smooth((math.cos(a) - 0.35) / 0.5))
        aventail_ring(pc, sph, obs, r_fn, rim_lo, lambda a: rad(lerp(14, 30, smooth((math.cos(a) + 0.3) / 1.1))), nu=14)
    bvh = pc.bvh()
    # forehead disc: sun disc (A) / shield boss (B) from T2; with an ember / ice stone from T3
    if tier >= 2:
        sun_boss(pc, bvh, sph, 0.0, rad(29), 0.020 + 0.002 * tier, 0.007, rays=4 if not mask else 0,
                 centre=CRYSTAL if tier >= 3 else None)
    # brow runes (gold Glyph) either side
    n_r = 1
    for k in range(n_r):
        for s in (-1, 1):
            a = s * rad(70 + 26 * k)
            q, m = on(bvh, sph, a, e_lo(a) + rad(6.5))
            if q is not None:
                rune(pc, bvh, q, m, UPV, 0.024, runes[(k * 2 + (s > 0)) % 5], width=0.0050)
    if mask and tier == 2:
        # rune roundels on the cheek guards
        for s in (-1, 1):
            q, m = on(bvh, sph, s * rad(58), rad(-20))
            if q is not None:
                rune(pc, bvh, q, m, UPV, 0.024, runes[1 + (s > 0)], width=0.0048)
    if tier == 3 and not mask:
        for s in (-1, 1):
            q, m = on(bvh, sph, s * rad(92), rad(26))
            if q is not None:
                rune_horn(pc, q - m * 0.006, (m + Vector((0, 0, 0.1))).normalized(), s, 0.13, 0.022, tip="bird",
                          tip_size=0.026, inward=0.9)
    if tier == 3 and mask:
        for s in (-1, 1):
            q, m = on(bvh, sph, s * rad(100), rad(22))
            if q is not None:
                wing(pc, q, s, 0.13, 4)
        crystal_crown(pc, bvh, sph, rad(42), 6, 0.036, 0.0068, a_skip=rad(24))
    if tier == 4 and not mask:
        hc = sph.c + Vector((0.0, 0.150, 0.060))
        halo(pc, hc, 0.175, 10, 0.060, n=18)
        for s in (-1, 1):
            q, m = on(bvh, sph, s * rad(150), rad(30))
            if q is not None:
                tgt = hc + Vector((s * 0.175 * math.cos(rad(25)), 0.0, 0.175 * math.sin(rad(-25))))
                tube(pc, [q - m * 0.003, q.lerp(tgt, 0.5) + Vector((0, 0.01, 0)), tgt], 0.0045, GILT, sides=4)
        crystal_crown(pc, bvh, sph, rad(36), 6, 0.028, 0.0058, a_skip=rad(22))
    if tier == 4 and mask:
        for s in (-1, 1):
            q, m = on(bvh, sph, s * rad(100), rad(20))
            if q is not None:
                wing(pc, q, s, 0.20, 5, curl=0.3)
        crystal_crown(pc, bvh, sph, rad(40), 6, 0.038, 0.0068, a_skip=rad(26))
    return pc


def mage_hood(pc, cx, sph, tier, peak, slot, hem_slot, hem_r, fur_hem, seed):
    st = STYLE[tier]
    base = r_dome(top=0.164, side=0.134, front=0.138, back=0.168)

    def r_fn(a, e):
        k = max(0.0, -math.cos(a)) ** 3 * math.sin(max(0.0, min(math.pi, (e + rad(10)) * 1.6))) ** 2
        brim = max(0.0, math.cos(a)) ** 4 * max(0.0, math.sin(min(math.pi, max(0.0, (e - rad(8)) * 3.0))))
        bell = max(0.0, (-e - rad(18)) / rad(45)) ** 1.2
        return base(a, e) + peak * k + 0.030 * brim + 0.045 * bell

    def e_lo(a):
        ca = math.cos(a)
        if ca > 0:
            return lerp(rad(-42), rad(14), ca ** 2.6)
        return lerp(rad(-42), rad(-36), (-ca) ** 2)
    P, As, Es = sphere_shell(pc, sph, cx.obs_body_v2, (-math.pi, math.pi), (0, rad(90)), 18, 9, r_fn, 0.018, 0.09,
                             0.004, slot, rough=st["rough"] * 0.6, e_lo_fn=e_lo, closed=True, pole=True, seed=seed,
                             dents=0)
    rim_tube(pc, push(row(P, 0), sph.out, 0.004 if fur_hem else 0.002), hem_r, hem_slot, closed=True, fur=fur_hem,
             sides=6 if fur_hem else 4, chip=st["chip"] if not fur_hem else 0.0)
    return P, r_fn, e_lo


def hood_tail(pc, bvh, sph, slot, length, r0):
    """The cowl's point drooping down the back."""
    q, m = on(bvh, sph, math.pi, rad(38))
    if q is None:
        return
    back = Vector((0, 1, 0))
    pts = [q - m * 0.010]
    for k in range(1, 6):
        t = k / 5
        pts.append(q + back * (0.045 * t) + UPV * (0.010 * t - length * t * t))
    tube(pc, pts, lambda k, n: r0 * (1 - k / (n - 1)) ** 0.8, slot, sides=6)


def bead_string(pc, top, length, beads, slot_bead, rune_tablets=False, glyphs=(), cord=None, out=None):
    cord = LEATHER if cord is None else cord
    bot = top + Vector((0, 0, -length))
    if out is not None:
        bot = bot + out * 0.012
    tube(pc, [top, top.lerp(bot, 0.5) + (out * 0.006 if out is not None else Vector()), bot], 0.0018, cord, sides=3)
    for k in range(beads):
        t = (k + 1) / (beads + 0.4)
        p = top.lerp(bot, t)
        if rune_tablets and out is not None:
            sx = Vector((0, 0, 1)).cross(out).normalized()
            tab = [[p + sx * (x * 0.011) + Vector((0, 0, z * 0.015)) for z in (-1, 1)] for x in (-1, 1)]
            sheet(pc, tab, slot_bead, 0.006, False, lambda q, o=out: o)
            tb = BVHTree.FromBMesh(pc.bm)
            if glyphs:
                rune(pc, tb, p + out * 0.012, out, Vector((0, 0, 1)), 0.018, glyphs[k % len(glyphs)], width=0.0032)
        else:
            crystal(pc, p + Vector((0, 0, 0.007)), Vector((0, 0, -1)), 0.014, 0.0062, slot=slot_bead, sides=5)


def antler(pc, base, s, scale):
    """A small deer antler: a beam sweeping up, back and out, with three tines."""
    X = Vector((s, 0, 0))
    back = Vector((0, 1, 0))
    beam = []
    for k in range(6):
        t = k / 5
        beam.append(base + X * (0.035 * t) * scale + UPV * (0.10 * t) * scale + back * (0.05 * t * t) * scale)
    tube(pc, beam, lambda k, n: 0.0075 * scale * (1 - 0.65 * k / (n - 1)), BONE, sides=5)
    for (k, dvec, L) in ((1, (0.2, -0.6, 0.9), 0.040), (3, (0.5, -0.3, 0.8), 0.045), (4, (-0.2, 0.3, 1.0), 0.035)):
        d = Vector((dvec[0] * s, dvec[1], dvec[2])).normalized()
        tube(pc, [beam[k], beam[k] + d * (L * 0.5 * scale) + X * 0.004, beam[k] + d * (L * scale)],
             lambda kk, n: 0.0045 * scale * (1 - kk / (n - 1)), BONE, sides=4)


def root_strand(pc, pts, r, slot=None):
    slot = WOOD if slot is None else slot
    tube(pc, pts, lambda k, n: r * (1.0 + 0.25 * math.sin(k * 2.1)), slot, sides=5)


def mage_v2(cls, tier, var):
    cx = Ctx(cls, tier)
    st = cx.st
    pc = Piece(f"{cls}_T{tier}_helmet_{var}")
    sph = head_sphere()
    obs = cx.obs_body_v2
    runes = cx.runes
    if tier == 1 and var == "A":
        P, r_fn, e_lo = mage_hood(pc, cx, sph, 1, 0.060, LEATHER, LEATHER, 0.0065, False, 31)
        bvh = pc.bvh()
        hood_tail(pc, bvh, sph, LEATHER, 0.11, 0.024)
        # rune stitching: laced seams and big stitched runes on the cowl's sides
        pts, ns = meridian(bvh, sph, rad(30), rad(150), 13)
        tube(pc, [p + n * 0.002 for p, n in zip(pts, ns)], 0.003, LEATHER, sides=3)
        lacing(pc, [p + n * 0.003 + Vector((0.006, 0, 0)) for p, n in zip(pts, ns)],
               [p + n * 0.003 - Vector((0.006, 0, 0)) for p, n in zip(pts, ns)], r=0.0017)
        for s in (-1, 1):
            q, m = on(bvh, sph, s * rad(112), rad(14))
            if q is not None:
                rune(pc, bvh, q, m, UPV, 0.046, runes[3 if s > 0 else 0], width=0.0055)
        # bone circlet growing antlers
        Pb, _, _ = band(pc, sph, obs, r_fn, rad(18), rad(26), 18, 0.007, BONE, 0.018, thick=0.007)
        rim_tube(pc, row(Pb, 0), 0.0026, BONE, closed=True, sides=3, chip=0.3)
        bvh = pc.bvh()
        for s in (-1, 1):
            q, m = on(bvh, sph, s * rad(68), rad(24))
            if q is not None:
                antler(pc, q - m * 0.003, s, 1.0)
            q, m = on(bvh, sph, s * rad(54), rad(18))
            if q is not None:
                bead_string(pc, q + m * 0.004, 0.065, 3, BONE, out=m)
        # the focus shard on the brow, held by two bone tines
        q, m = on(bvh, sph, 0.0, rad(22))
        if q is not None:
            up = (m * 0.35 + UPV).normalized()
            crystal(pc, q + m * 0.006, up, 0.030, 0.0085, spin=0.4)
            for s in (-1, 1):
                sd = Vector((s, 0, 0))
                tube(pc, [q + sd * 0.010, q + sd * 0.012 + up * 0.016 + m * 0.006, q + sd * 0.006 + up * 0.028 + m * 0.008],
                     lambda k, n: 0.0035 * (1 - 0.6 * k / (n - 1)), BONE, sides=4)
    elif tier == 1 and var == "B":
        # leather headwrap (no hood), rune-painted blindfold, root crown
        wrap_lo = lambda a: lerp(rad(-14), rad(18), max(0.0, math.cos(a)) ** 1.6) if math.cos(a) > 0 else \
            lerp(rad(-14), rad(-26), (-math.cos(a)) ** 0.9)
        r_fn = r_dome(top=0.150, side=0.118, front=0.132, back=0.146)
        P, _, _ = sphere_shell(pc, sph, obs, (-math.pi, math.pi), (0, rad(90)), 16, 6, r_fn, 0.018, 0.09, 0.004,
                               LEATHER, rough=0.0012, e_lo_fn=wrap_lo, closed=True, pole=True, seed=33)
        rim_tube(pc, push(row(P, 0), sph.out, 0.002), 0.005, LEATHER, closed=True, sides=4, chip=0.2)
        bvh = pc.bvh()
        # wrapping straps round the crown
        for e0 in (rad(36), rad(58)):
            ring = [q for q, m in (on(bvh, sph, rad(a), e0 + rad(6) * math.sin(rad(a) * 2)) for a in range(-180, 180, 20))
                    if q is not None]
            tube(pc, [p + sph.out(p) * 0.003 for p in ring] + [ring[0] + sph.out(ring[0]) * 0.003], 0.0042, LEATHER, sides=3)
        # blindfold over the eyes with a painted rune
        Pf, _, _ = band(pc, sph, obs, r_fn, rad(-3), rad(11), 10, 0.004, LEATHER, 0.018,
                        a_rng=(rad(-100), rad(100)), closed=False, thick=0.004)
        bvh = pc.bvh()
        q, m = on(bvh, sph, 0.0, rad(4))
        if q is not None:
            rune(pc, bvh, q, m, UPV, 0.030, runes[2], width=0.0050)
        # tails hanging down the back, bone beads on their ends
        for s in (-1, 1):
            q, m = on(bvh, sph, math.pi - s * rad(14), rad(-18))
            if q is None:
                continue
            tail = [[q + Vector((s * 0.012 * x - s * 0.006, 0.004 + 0.010 * t, -0.11 * t)) for t in (0, 0.33, 0.66, 1.0)]
                    for x in (-1, 1)]
            sheet(pc, tail, LEATHER, 0.003, False, lambda p: Vector((0, 1, 0)))
            bead_string(pc, q + Vector((s * 0.002, 0.016, -0.11)), 0.04, 2, BONE)
        # the root crown: three twisted strands round the brow, gnarled spires rising, amber caught in them
        for k in range(3):
            ring = []
            for i in range(19):
                a = -math.pi + 2 * math.pi * i / 18
                e = rad(24) + rad(3.5) * math.sin(3 * a + k * 2.1)
                q, m = on(bvh, sph, a, e)
                if q is not None:
                    ring.append(q + m * (0.006 + 0.003 * math.cos(3 * a + k * 2.1)))
            root_strand(pc, ring, 0.0042)
        rnd = random.Random(SEED + 77)
        spires = [(-150, 0.075), (-112, 0.10), (-76, 0.125), (-40, 0.085), (-12, 0.060), (14, 0.065),
                  (42, 0.090), (78, 0.13), (114, 0.105), (152, 0.08)]
        for (adeg, L) in spires:
            a = rad(adeg)
            q, m = on(bvh, sph, a, rad(28))
            if q is None:
                continue
            d = (m * 0.55 + UPV).normalized()
            pts = [q - m * 0.004]
            p = q
            for j in range(1, 6):
                kink = Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), 0)) * 0.006
                p = p + d * (L / 5) + kink
                pts.append(p)
            root_strand(pc, pts, 0.0065)
            if L > 0.1:
                br = pts[3]
                bd = (d + Vector((math.sin(a) * 0.8, rnd.uniform(-0.3, 0.3), 0.2))).normalized()
                root_strand(pc, [br, br + bd * 0.022, br + bd * 0.040 + UPV * 0.006], 0.0032)
        for adeg in (-76, 0, 78):
            q, m = on(bvh, sph, rad(adeg), rad(30))
            if q is not None:
                crystal(pc, q + m * 0.006 + UPV * 0.012, (m * 0.3 + UPV).normalized(), 0.024 if adeg else 0.032, 0.0075)
    elif tier == 2 and var == "A":
        P, r_fn, e_lo = mage_hood(pc, cx, sph, 2, 0.050, LEATHER, FUR, 0.012, True, 41)
        bvh = pc.bvh()
        hood_tail(pc, bvh, sph, LEATHER, 0.07, 0.022)
        Pb, _, _ = band(pc, sph, obs, r_fn, rad(18), rad(29), 18, 0.007, METAL, 0.018, thick=0.007)
        rim_tube(pc, row(Pb, 0), 0.003, METAL, closed=True, sides=3)
        rim_tube(pc, row(Pb, 1), 0.003, METAL, closed=True, sides=3)
        bvh = pc.bvh()
        mid = [a.lerp(b, 0.5) for a, b in zip(row(Pb, 0), row(Pb, 1))]
        rivet_row(pc, bvh, mid[1::2], sph.out, r=0.0033)
        # seven tall prongs, the centre tallest, stones on three of them
        prongs = [(0, 0.095, True), (22, 0.072, False), (-22, 0.072, False), (44, 0.060, True), (-44, 0.060, True),
                  (68, 0.044, False), (-68, 0.044, False)]
        for (adeg, h, stone) in prongs:
            a = rad(adeg)
            base = []
            ns = []
            for da in (-5, 0, 5):
                q, m = on(bvh, sph, a + rad(da), rad(25))
                if q is not None:
                    base.append(q)
                    ns.append((m * 0.35 + UPV).normalized())
            if len(base) < 3:
                continue
            blade(pc, base, ns, [h * 0.35, h, h * 0.35], 0.006, METAL, edge=0.15)
            if stone:
                tip = base[1] + ns[1] * h
                crystal(pc, tip - ns[1] * 0.004, ns[1], 0.020 if adeg else 0.030, 0.0065 if adeg else 0.009)
        # rune-stone beads at the temples
        for s in (-1, 1):
            q, m = on(bvh, sph, s * rad(86), rad(18))
            if q is not None:
                bead_string(pc, q + m * 0.004, 0.10, 2, METAL, rune_tablets=True, glyphs=(runes[s > 0], runes[2 + (s > 0)]),
                            out=m)
        bvh = pc.bvh()
        for s in (-1, 1):
            q, m = on(bvh, sph, s * rad(118), rad(24))
            if q is not None:
                rune(pc, bvh, q, m, UPV, 0.024, runes[4 - (s > 0)], width=0.0048)
    else:  # tier 2 B: veiled iron crown
        P, r_fn, e_lo = mage_hood(pc, cx, sph, 2, 0.050, FUR, FUR, 0.013, True, 42)
        bvh = pc.bvh()
        Pb, _, _ = band(pc, sph, obs, r_fn, rad(16), rad(27), 18, 0.007, METAL, 0.018, thick=0.007)
        rim_tube(pc, row(Pb, 0), 0.003, METAL, closed=True, sides=3)
        rim_tube(pc, row(Pb, 1), 0.003, METAL, closed=True, sides=3)
        bvh = pc.bvh()
        # crenellated top edge: short pointed teeth all round
        for i in range(18):
            a = -math.pi + 2 * math.pi * (i + 0.5) / 18
            base, ns = [], []
            for da in (-4, 0, 4):
                q, m = on(bvh, sph, a + rad(da), rad(26))
                if q is not None:
                    base.append(q)
                    ns.append((m * 0.4 + UPV).normalized())
            if len(base) == 3:
                h = 0.030 if abs(a) < rad(50) else 0.020
                blade(pc, base, ns, [h * 0.3, h, h * 0.3], 0.005, METAL, edge=0.15)
        # the focus above the veil
        q, m = on(bvh, sph, 0.0, rad(22))
        if q is not None:
            crystal(pc, q + m * 0.008, (m * 0.3 + UPV).normalized(), 0.034, 0.0095, spin=0.4)
        # the veil: chains across the eyes, from the band down to the nose, a swag along the bottom
        bottoms = []
        for k in range(9):
            a = rad(lerp(-44, 44, k / 8))
            strand = []
            for j in range(6):
                e = lerp(rad(15), rad(-18 - 6 * (1 - abs(k - 4) / 4)), j / 5)
                d = sph.d(a, e)
                strand.append(sph.c + d * (max(obs.far(sph.c, d, 0.2), 0.10) + 0.022 - 0.004 * j / 5))
            tube(pc, strand, lambda kk, n: 0.0036 if kk % 2 == 0 else 0.0022, MAIL, sides=4)
            bottoms.append(strand[-1])
            crystal(pc, strand[-1] + Vector((0, 0, 0.004)), Vector((0, 0, -1)), 0.012, 0.0042, slot=METAL, sides=4)
        tube(pc, bottoms, 0.0018, MAIL, sides=3)
        for s in (-1, 1):
            sw = []
            for k in range(7):
                a = s * rad(lerp(50, 150, k / 6))
                e = rad(14) - rad(18) * math.sin(math.pi * k / 6)
                q, m = on(bvh, sph, a, e)
                if q is not None:
                    sw.append(q + m * 0.006)
            tube(pc, sw, lambda kk, n: 0.0026 if kk % 2 == 0 else 0.0018, MAIL, sides=4)
        bvh = pc.bvh()
        for s in (-1, 1):
            q, m = on(bvh, sph, s * rad(108), rad(21))
            if q is not None:
                rune(pc, bvh, q, m, UPV, 0.024, runes[1 + (s > 0)], width=0.0048)
    return pc


def helmet_v2(cls, tier, var):
    if cls == "Paladin":
        return paladin_v2(cls, tier, var)
    if tier >= 3:
        return mage34(cls, tier, var)
    return mage_v2(cls, tier, var)


# ------------------------------------------------------------------------------------------------ Mage T3/T4 v2
# Owner review 2026-11-17: "redo mage t3 t4". Caster CROWNS continuing T1 B (root-woven crown + blindfold) and T2 B
# (veiled iron crown over a fur hood): a close coif under a tall crown band, rune-cut spires, glowing focus, veils.

VARIANTS.update({
    ("Mage", 3, "A"): "Ember spire crown: tall black-metal band with knotwork over a black leather coif, seven rune-cut "
                      "spires rising at the front (centre tallest) tipped with ember crystals, a veil of black chain "
                      "across the eyes with ember drops",
    ("Mage", 3, "B"): "Mistland seer's flame crown: black-metal band with rune inlay, flame-blades sweeping back over "
                      "the crown, a large ember focus held in a ring above the brow, a curtain of black chain round "
                      "the sides and back with ember drops, a leather drape at the nape",
    ("Mage", 4, "A"): "Frost spire crown: frost-steel band with knotwork and crenellated teeth over a fur coif, a "
                      "palisade of ice spires (centre tallest), a framed ice focus on the brow, an ice veil of "
                      "icicle beads across the eyes",
    ("Mage", 4, "B"): "Crown of the Deep North: frost-steel band over a fur coif, a sunburst halo of ice spires "
                      "standing behind the head, an icicle fringe hanging all round (a short ice veil at the front), "
                      "a floating ice focus in a frost-steel ring",
})


def coif(pc, cx, sph, tier, slot, seed, fur_hem=False):
    r_fn = r_dome(top=0.146, side=0.118, front=0.132, back=0.146)

    def e_lo(a):
        ca = math.cos(a)
        if ca > 0:
            return lerp(rad(-16), rad(15), ca ** 1.6)
        return lerp(rad(-16), rad(-28), (-ca) ** 0.9)
    P, _, _ = sphere_shell(pc, sph, cx.obs_body_v2, (-math.pi, math.pi), (0, rad(90)), 16, 6, r_fn, 0.016, 0.09,
                           0.004, slot, rough=0.0, e_lo_fn=e_lo, closed=True, pole=True, seed=seed)
    if fur_hem:
        rim_tube(pc, push(row(P, 0), sph.out, 0.004), 0.009, FUR, closed=True, fur=True, sides=5)
    else:
        rim_tube(pc, push(row(P, 0), sph.out, 0.002), 0.004, slot, closed=True, sides=3)
    return P, r_fn, e_lo


def crown_band(pc, sph, obs, r_fn, e0, e1, slot, nu=16, knot=True, thick=0.008):
    Pb, _, _ = band(pc, sph, obs, r_fn, e0, e1, nu, 0.008, slot, 0.016, thick=thick)
    rim_tube(pc, row(Pb, 0), 0.0032, slot, closed=True, sides=3)
    rim_tube(pc, row(Pb, 1), 0.0032, slot, closed=True, sides=3)
    if knot:
        mid = [a.lerp(b, 0.5) for a, b in zip(row(Pb, 0), row(Pb, 1))]
        interlace(pc, mid, [sph.out(p) for p in mid], 0.0052, r=0.0024, lift=0.0032)
    return Pb


def spire(pc, base, d, L, r0, rings=2, tip=None, tip_len=0.022, ring_slot=None, sides=5):
    """A tapered rune-cut spire: glowing cut rings, optional crystal tip."""
    ring_slot = GLYPH if ring_slot is None else ring_slot
    d = d.normalized()
    n = 5
    pts = [base + d * (L * k / (n - 1)) for k in range(n)]
    rf = lambda k, nn: r0 * (1.0 - 0.85 * k / (nn - 1))
    tube(pc, pts, rf, METAL, sides=sides)
    ref = Vector((0, 0, 1)) if abs(d.z) < 0.9 else Vector((1, 0, 0))
    a1 = d.cross(ref).normalized()
    a2 = d.cross(a1)
    for f in ((0.30, 0.62) if rings == 2 else (0.45,))[:rings]:
        c = base + d * (L * f)
        rr = r0 * (1.0 - 0.85 * f) + 0.0012
        ring = [c + (a1 * math.cos(2 * math.pi * q / 6) + a2 * math.sin(2 * math.pi * q / 6)) * rr for q in range(6)]
        tube(pc, ring, 0.0014, ring_slot, sides=3, closed=True)
    if tip is not None:
        crystal(pc, pts[-1] - d * (tip_len * 0.25), d, tip_len, max(0.004, r0 * 0.75), slot=tip)


def chain_veil(pc, sph, obs, a_from, a_to, n, e_top, e_bot_fn, r_link=0.0032, drop=None, drop_len=0.012,
               swag=True, clear=0.022, links=6):
    bottoms = []
    for k in range(n):
        a = lerp(a_from, a_to, k / max(n - 1, 1))
        strand = []
        for j in range(links):
            e = lerp(e_top, e_bot_fn(a), j / (links - 1))
            dv = sph.d(a, e)
            strand.append(sph.c + dv * (max(obs.far(sph.c, dv, 0.25), 0.10) + clear - 0.004 * j / (links - 1)))
        tube(pc, strand, lambda kk, nn: r_link if kk % 2 == 0 else r_link * 0.6, MAIL, sides=4)
        bottoms.append(strand[-1])
        if drop is not None:
            crystal(pc, strand[-1] + Vector((0, 0, 0.003)), Vector((0, 0, -1)), drop_len, drop_len * 0.33, slot=drop,
                    sides=4)
    if swag and len(bottoms) > 1:
        tube(pc, bottoms, r_link * 0.6, MAIL, sides=3)


def mage34(cls, tier, var):
    cx = Ctx(cls, tier)
    pc = Piece(f"{cls}_T{tier}_helmet_{var}")
    sph = head_sphere()
    obs = cx.obs_body_v2
    runes = cx.runes
    if tier == 3:
        P, r_fn, e_lo = coif(pc, cx, sph, 3, LEATHER, 51 if var == "A" else 52)
        bvh = pc.bvh()
        if var == "A":
            crown_band(pc, sph, obs, r_fn, rad(17), rad(33), METAL)
            bvh = pc.bvh()
            spires = [(0, 0.135, True), (22, 0.105, False), (-22, 0.105, False), (44, 0.090, True),
                      (-44, 0.090, True), (66, 0.072, False), (-66, 0.072, False)]
            for (adeg, L, tipc) in spires:
                q, m = on(bvh, sph, rad(adeg), rad(31))
                if q is None:
                    continue
                d = (m * 0.18 + UPV).normalized()
                spire(pc, q - m * 0.004, d, L, 0.0085 if adeg == 0 else 0.0068, rings=2 if L > 0.08 else 1,
                      tip=CRYSTAL if tipc else None, tip_len=0.030 if adeg == 0 else 0.020)
            for adeg in (-11, 11):
                q, m = on(bvh, sph, rad(adeg), rad(25))
                if q is not None:
                    crystal(pc, q - m * 0.002, m, 0.012, 0.0055, spin=0.3)
            chain_veil(pc, sph, obs, rad(-44), rad(44), 9, rad(16), lambda a: rad(-16 - 8 * math.cos(a * 2)),
                       drop=CRYSTAL)
            bvh = pc.bvh()
            for s in (-1, 1):
                q, m = on(bvh, sph, s * rad(128), rad(24))
                if q is not None:
                    rune(pc, bvh, q, m, UPV, 0.026, runes[1 + (s > 0)], width=0.0050)
        else:
            Pb = crown_band(pc, sph, obs, r_fn, rad(16), rad(28), METAL, knot=False)
            bvh = pc.bvh()
            # rune inlay all round the band
            for k in range(6):
                a = -math.pi + 2 * math.pi * (k + 0.5) / 6
                q, m = on(bvh, sph, a, rad(22))
                if q is not None:
                    rune(pc, bvh, q, m, UPV, 0.022, runes[k % 5], width=0.0046)
            # flame blades sweeping back over the crown from the band
            for s in (-1, 1):
                for k, (adeg, L) in enumerate(((16, 0.11), (42, 0.10), (68, 0.085), (96, 0.07), (124, 0.055))):
                    a = s * rad(adeg)
                    q, m = on(bvh, sph, a, rad(27))
                    if q is None:
                        continue
                    back = Vector((0, 1, 0))
                    d = (UPV * 1.0 + back * 0.55 + m * 0.25).normalized()
                    pts = [q - m * 0.003]
                    for j in range(1, 5):
                        t = j / 4
                        pts.append(q + d * (L * t) + back * (0.03 * t * t) - m * (0.004 * t))
                    hd = (pts[-1] - pts[0]).normalized().cross(m).normalized()
                    blade(pc, pts, [hd * s] * len(pts), [0.004, 0.012, 0.014, 0.010, 0.003], 0.0055, METAL, edge=0.2)
                    tube(pc, [p + m * 0.0035 for p in pts[1:-1]], 0.0016, GLYPH, sides=3)
            # the ember focus in a ring above the brow
            q, m = on(bvh, sph, 0.0, rad(27))
            if q is not None:
                up = (m * 0.3 + UPV).normalized()
                c = q + up * 0.045 + m * 0.010
                sd = Vector((1, 0, 0))
                fwd = sd.cross(up)
                ring = [c + (sd * math.cos(2 * math.pi * k / 10) + up * math.sin(2 * math.pi * k / 10)) * 0.026
                        for k in range(10)]
                tube(pc, ring, 0.0040, METAL, sides=4, closed=True)
                tube(pc, [q + m * 0.004, c - up * 0.026], 0.0045, METAL, sides=4)
                crystal(pc, c - up * 0.022, up, 0.046, 0.012, spin=0.4)
            # chain curtain round the sides and back, ember drops; a frontlet chain with a drop on the forehead
            chain_veil(pc, sph, obs, rad(52), rad(308), 12, rad(15), lambda a: rad(-24 - 6 * math.sin(a * 3) ** 2),
                       drop=CRYSTAL, drop_len=0.016, swag=False, links=5)
            front = [q2 + m2 * 0.006 for q2, m2 in (on(bvh, sph, rad(a), rad(14) - rad(4) * math.cos(rad(a) * 2.2))
                                                   for a in range(-48, 49, 12)) if q2 is not None]
            tube(pc, front, lambda kk, nn: 0.0030 if kk % 2 == 0 else 0.0019, MAIL, sides=4)
            if front:
                mid = front[len(front) // 2]
                crystal(pc, mid, Vector((0, -0.2, -1)).normalized(), 0.020, 0.006)
            # the cloth drape at the nape
            q, m = on(bvh, sph, math.pi, rad(-18))
            if q is not None:
                dr = [[q + Vector((x * 0.050, 0.010 + 0.016 * t, -0.11 * t + 0.008 * math.sin(x * 3 + t * 4)))
                       for t in (0, 0.33, 0.66, 1.0)] for x in (-1, -0.33, 0.33, 1)]
                sheet(pc, dr, LEATHER, 0.003, False, lambda p: Vector((0, 1, 0)))
    else:  # tier 4
        P, r_fn, e_lo = coif(pc, cx, sph, 4, FUR, 61 if var == "A" else 62, fur_hem=True)
        bvh = pc.bvh()
        Pb = crown_band(pc, sph, obs, r_fn, rad(18), rad(33), METAL)
        bvh = pc.bvh()
        if var == "A":
            # crenellated teeth on the band, then a palisade of ice spires
            for i in range(16):
                a = -math.pi + 2 * math.pi * (i + 0.5) / 16
                base, ns = [], []
                for da in (-4, 0, 4):
                    q, m = on(bvh, sph, a + rad(da), rad(32))
                    if q is not None:
                        base.append(q)
                        ns.append((m * 0.3 + UPV).normalized())
                if len(base) == 3:
                    blade(pc, base, ns, [0.004, 0.016, 0.004], 0.005, METAL, edge=0.15)
            ice = [(0, 0.15, 0.011), (14, 0.10, 0.008), (-14, 0.10, 0.008), (30, 0.125, 0.009), (-30, 0.125, 0.009),
                   (48, 0.09, 0.008), (-48, 0.09, 0.008), (66, 0.105, 0.008), (-66, 0.105, 0.008),
                   (86, 0.075, 0.007), (-86, 0.075, 0.007), (110, 0.06, 0.006), (-110, 0.06, 0.006)]
            for (adeg, L, r) in ice:
                q, m = on(bvh, sph, rad(adeg), rad(30))
                if q is not None:
                    crystal(pc, q - m * 0.004, (m * 0.15 + UPV).normalized(), L, r, spin=rad(adeg))
            # the framed ice focus on the brow
            q, m = on(bvh, sph, 0.0, rad(23))
            if q is not None:
                up = (UPV - m * m.dot(UPV)).normalized()
                frame = [q + up * 0.022 + m * 0.006, q + Vector((0.016, 0, 0)) + m * 0.006, q - up * 0.020 + m * 0.006,
                         q - Vector((0.016, 0, 0)) + m * 0.006]
                tube(pc, frame, 0.0035, METAL, sides=4, closed=True)
                crystal(pc, q - up * 0.016 + m * 0.010, up, 0.036, 0.0095, spin=0.4)
            # ice veil: icicle beads across the eyes
            for k in range(9):
                a = rad(lerp(-42, 42, k / 8))
                dv0 = sph.d(a, rad(17))
                top = sph.c + dv0 * (max(obs.far(sph.c, dv0, 0.25), 0.10) + 0.022)
                bot_e = rad(-6 - 8 * (1 - abs(k - 4) / 4))
                dv1 = sph.d(a, bot_e)
                bot = sph.c + dv1 * (max(obs.far(sph.c, dv1, 0.25), 0.10) + 0.020)
                tube(pc, [top, top.lerp(bot, 0.5) + sph.out(top) * 0.003, bot], 0.0012, MAIL, sides=3)
                for f in (0.35, 0.7, 1.0):
                    p = top.lerp(bot, f)
                    crystal(pc, p + Vector((0, 0, 0.004)), Vector((0, 0, -1)), 0.012 if f < 1 else 0.018,
                            0.0038, sides=4)
            for s in (-1, 1):
                q, m = on(bvh, sph, s * rad(140), rad(25))
                if q is not None:
                    rune(pc, bvh, q, m, UPV, 0.026, runes[2 + (s > 0)], width=0.0050)
        else:
            # the sunburst halo of ice spires behind the head
            hc = sph.c + Vector((0.0, 0.110, 0.070))
            R = 0.150
            ring = [hc + Vector((math.cos(2 * math.pi * k / 18), 0.0, math.sin(2 * math.pi * k / 18))) * R
                    for k in range(18)]
            tube(pc, ring, 0.0055, METAL, sides=4, closed=True)
            for k in range(13):
                ang = rad(lerp(-15, 195, k / 12))
                dv = Vector((math.cos(ang), 0.0, math.sin(ang)))
                L = 0.035 + 0.055 * math.sin(max(0.0, min(math.pi, ang)))
                crystal(pc, hc + dv * (R + 0.003), dv, L, 0.0065, spin=0.0)
            for s in (-1, 1):
                q, m = on(bvh, sph, s * rad(120), rad(26))
                if q is not None:
                    tgt = hc + Vector((s * R * math.cos(rad(20)), 0.0, -R * math.sin(rad(20))))
                    tube(pc, [q - m * 0.003, q.lerp(tgt, 0.5) + Vector((0, 0.01, 0.01)), tgt], 0.0045, METAL, sides=4)
            # icicle fringe all round the band's lower edge (short across the eyes = the ice veil)
            for i in range(22):
                a = -math.pi + 2 * math.pi * (i + 0.5) / 22
                q, m = on(bvh, sph, a, rad(19))
                if q is None:
                    continue
                front = max(0.0, math.cos(a))
                L = (0.024 + 0.022 * (i % 2)) * (1.0 - 0.35 * front) + 0.012
                crystal(pc, q + m * 0.004 + Vector((0, 0, 0.004)), (Vector((0, 0, -1)) + m * 0.15).normalized(), L,
                        0.0042, sides=4, spin=a)
            # the floating ice focus in a frost-steel ring above the brow, small spires either side
            q, m = on(bvh, sph, 0.0, rad(30))
            if q is not None:
                up = (m * 0.3 + UPV).normalized()
                c = q + up * 0.052 + m * 0.012
                sd = Vector((1, 0, 0))
                ring = [c + (sd * math.cos(2 * math.pi * k / 10) + up * math.sin(2 * math.pi * k / 10)) * 0.030
                        for k in range(10)]
                tube(pc, ring, 0.0042, METAL, sides=4, closed=True)
                tube(pc, [q + m * 0.004, c - up * 0.030], 0.0045, METAL, sides=4)
                crystal(pc, c - up * 0.020, up, 0.040, 0.011, spin=0.4)
            bvh = pc.bvh()
            for s in (-1, 1):
                q, m = on(bvh, sph, s * rad(138), rad(25))
                if q is not None:
                    rune(pc, bvh, q, m, UPV, 0.026, runes[3 + (s > 0) - 1], width=0.0050)
            for s in (-1, 1):
                for adeg, L in ((22, 0.075), (44, 0.06)):
                    q, m = on(bvh, sph, s * rad(adeg), rad(31))
                    if q is not None:
                        crystal(pc, q - m * 0.004, (m * 0.2 + UPV + Vector((s * 0.15, 0, 0))).normalized(), L, 0.0075)
    return pc


BUILDERS = {
    "helmet": lambda c, t: helmet_v2(c, t, CHOSEN[(c, t)]) if (c, t) in CHOSEN else helmet(c, t),
    "helmet_v1": lambda c, t: helmet(c, t),
    "helmet_A": lambda c, t: helmet_v2(c, t, "A"),
    "helmet_B": lambda c, t: helmet_v2(c, t, "B"),
    "pauldron_l": lambda c, t: pauldron(c, t, "l"),
    "pauldron_r": lambda c, t: pauldron(c, t, "r"),
    "mantle_l": lambda c, t: mantle(c, t, "l"),
    "mantle_r": lambda c, t: mantle(c, t, "r"),
    "bracer_l": lambda c, t: bracer(c, t, "l"),
    "bracer_r": lambda c, t: bracer(c, t, "r"),
    "belt": lambda c, t: belt(c, t),
    "gorget": lambda c, t: gorget(c, t),
    "tasset_l": lambda c, t: tasset(c, t, "l"),
    "tasset_r": lambda c, t: tasset(c, t, "r"),
}


# ------------------------------------------------------------------------------------------------ finishing

def finish(pc):
    """Triplanar world-scaled UV0, compacted material slots, a Blender object in world (bind-pose) placement."""
    bm = pc.bm
    bmesh.ops.remove_doubles(bm, verts=[v for v in bm.verts if not v.link_faces], dist=0.0)
    for v in [v for v in bm.verts if not v.link_faces]:
        bm.verts.remove(v)
    bm.normal_update()
    uv = bm.loops.layers.uv.new("UVMap")
    gtop = bm.faces.layers.int.get("glyph_top")
    for f in bm.faces:
        if f.material_index == GLYPH and gtop is not None:
            # texture phase (the station's carved-glow convention): UV0.x = depth in the cut, sampled by the glyph
            # emission ramp at ST (1,1): the lit floor (rune ribbon tops, glowing grooves) 0.92, the walls 0.30
            x = 0.92 if f[gtop] else 0.30
            for lp in f.loops:
                lp[uv].uv = (x, 0.5)
            continue
        n = f.normal
        ax = max(range(3), key=lambda k: abs(n[k]))
        for lp in f.loops:
            co = lp.vert.co
            if ax == 0:
                lp[uv].uv = (co.y / UV_METRES, co.z / UV_METRES)
            elif ax == 1:
                lp[uv].uv = (co.x / UV_METRES, co.z / UV_METRES)
            else:
                lp[uv].uv = (co.x / UV_METRES, co.y / UV_METRES)
    used = sorted({f.material_index for f in bm.faces})
    remap = {old: new for new, old in enumerate(used)}
    counts = {SLOTS[u]: 0 for u in used}
    for f in bm.faces:
        counts[SLOTS[f.material_index]] += len(f.verts) - 2
        f.material_index = remap[f.material_index]
    me = bpy.data.meshes.new(pc.name)
    bm.to_mesh(me)
    for u in used:
        mat = bpy.data.materials.get(SLOTS[u]) or bpy.data.materials.new(SLOTS[u])
        me.materials.append(mat)
    for p in me.polygons:
        p.use_smooth = True
    ob = bpy.data.objects.new(pc.name, me)
    bpy.context.scene.collection.objects.link(ob)
    ob["slots"] = json.dumps([SLOTS[u] for u in used])
    ob["tris"] = sum(counts.values())
    ob["slot_tris"] = json.dumps(counts)
    return ob


def build(cls, tier, part):
    if part.endswith("_v2") and not part.startswith("helmet"):
        FIT["bracer_v2"] = True
        try:
            pc = BUILDERS[part[:-3]](cls, tier)
        finally:
            FIT["bracer_v2"] = False
        pc.name = pc.name + "_v2"
    elif part.endswith("_v1") and not part.startswith("helmet"):
        FIT["legacy"] = True
        try:
            pc = BUILDERS[part[:-3]](cls, tier)
        finally:
            FIT["legacy"] = False
        pc.name = pc.name + "_v1"
    else:
        pc = BUILDERS[part](cls, tier)
    if part == "helmet_v1":
        pc.name = f"{cls}_T{tier}_helmet_v1"
    if part == "helmet":
        pc.name = f"{cls}_T{tier}_helmet"
    tris = pc.tris()
    ob = finish(pc)
    ob["part"] = part
    ob["cls"] = cls
    ob["tier"] = tier
    return ob


def overlaps(ob, cx):
    """Triangle pairs where the piece cuts the body / the donor base layer, in the bind pose."""
    me = ob.data
    vs = [ob.matrix_world @ v.co for v in me.vertices]
    fs = [tuple(p.vertices) for p in me.polygons]
    mine = BVHTree.FromPolygons(vs, fs)
    body = BVHTree.FromPolygons(*RIG.body_tris_b())
    out = {"body": len(mine.overlap(body))}
    for nm, lst in (("chest", cx.donor_chest), ("legs", cx.donor_legs)):
        n = 0
        for (v, f) in lst:
            n += len(mine.overlap(BVHTree.FromPolygons(v, f)))
        out[nm] = n
    return out


def anchor_for(part, bone, ob):
    """The anchor transform on the bone and the matrix that takes the piece from world (bind pose) into it."""
    if bone == "Helmet_attach":
        H = RIG.helmet_attach_u
        to_local_b = R.m_u2b(H).inverted()
        return {"parent": "Helmet_attach (VisEquipment.m_helmet), as a child of the item prefab's \"attach\"",
                "localPosition": [0, 0, 0], "localRotation": [0, 0, 0, 1], "localEulerAngles": [0, 0, 0],
                "localScale": [1, 1, 1]}, to_local_b
    me = ob.data
    lo = Vector((min(v.co.x for v in me.vertices), min(v.co.y for v in me.vertices), min(v.co.z for v in me.vertices)))
    hi = Vector((max(v.co.x for v in me.vertices), max(v.co.y for v in me.vertices), max(v.co.z for v in me.vertices)))
    pivot_b = (lo + hi) / 2
    pivot_u = R.b2u(pivot_b)
    Bu = RIG.bones_u[bone]
    lp = Bu.inverted() @ pivot_u
    rot = Bu.to_3x3().normalized()
    lr = rot.inverted().to_quaternion()
    eul = lr.to_matrix().to_euler('ZXY')
    to_local_b = Matrix.Translation(-pivot_b)
    return {"parent": bone,
            "localPosition": [round(lp.x, 6), round(lp.y, 6), round(lp.z, 6)],
            "localRotation": [round(lr.x, 6), round(lr.y, 6), round(lr.z, 6), round(lr.w, 6)],
            "localEulerAngles": [round(math.degrees(eul.x) % 360, 3), round(math.degrees(eul.y) % 360, 3),
                                 round(math.degrees(eul.z) % 360, 3)],
            "localScale": [0.01, 0.01, 0.01],
            "pivot_visual_space": [round(pivot_u.x, 5), round(pivot_u.y, 5), round(pivot_u.z, 5)]}, to_local_b


def export_fbx(ob, to_local_b, path):
    """Moves a COPY of the mesh into anchor space and writes it like make_runestone.py does."""
    me = ob.data.copy()
    me.transform(to_local_b)
    tmp = bpy.data.objects.new(ob.name, me)
    ob.name = ob.name + "_world"
    tmp.name = me.name = ob.name[:-6]
    bpy.context.scene.collection.objects.link(tmp)
    bpy.ops.object.select_all(action='DESELECT')
    tmp.select_set(True)
    bpy.context.view_layer.objects.active = tmp
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, object_types={'MESH'}, apply_unit_scale=True,
        apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y', bake_space_transform=True,
        mesh_smooth_type='FACE', use_mesh_modifiers=False, use_tspace=False, use_custom_props=False,
        add_leaf_bones=False, bake_anim=False, path_mode='STRIP', embed_textures=False)
    bpy.data.objects.remove(tmp, do_unlink=True)
    ob.name = ob.name[:-6]


RIG = None

# Which equipped item shows a piece (coordinator decision 2026-11-18): the helmet with the helmet item; pauldrons, mantles,
# gorget and bracers with the CHEST item; belt and tassets with the LEGS item. Features/Items/ArmorModels.cs reads
# "worn_with" from armor_attach.json and hangs the plate under that item prefab's attach_<bone> child.
WORN_WITH = {"helmet": "helmet", "pauldron": "chest", "mantle": "chest", "gorget": "chest", "bracer": "chest",
             "belt": "legs", "tasset": "legs"}


def worn_with(part):
    return WORN_WITH[part.split("_")[0]]


# APPROVED GEOMETRY (step 2, 2026-11-17: "all armor approved to texture phase"): approved/armor_v1 holds the approved
# FBX of every chosen piece and geometry.json their exact vertex positions (sha1). Every build re-imports what it
# exported and compares; a different geometry is refused unless --free-geometry (an approved re-model). UV-only changes
# (texture phase) pass. The builds are deterministic: scalar noise.noise and a seeded random.Random only (no
# noise_vector, which is not reproducible across Blender 5.3 processes); verified identical across processes.
LOCK = {"dir": os.path.join(HERE, "approved", "armor_v1"), "on": True}


def verify_locked(name, path):
    gpath = os.path.join(LOCK["dir"], "geometry.json")
    if not LOCK["on"] or not os.path.exists(gpath):
        return "unlocked"
    geo = json.load(open(gpath)).get(name)
    if geo is None:
        return "not in the approved set"
    import hashlib
    keep = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    new = [o for o in bpy.data.objects if o not in keep]
    ob = [o for o in new if o.type == 'MESH'][0]
    co = sorted(tuple(round(c, 5) for c in (ob.matrix_world @ v.co)) for v in ob.data.vertices)
    sha = hashlib.sha1(json.dumps(co).encode()).hexdigest()
    slots = [m.name.split(".")[0] for m in ob.data.materials]
    polys = len(ob.data.polygons)
    for o in new:
        bpy.data.objects.remove(o, do_unlink=True)
    if sha != geo["sha1"] or polys != geo["polys"] or slots != geo["slots"]:
        raise RuntimeError(f"{name}: geometry differs from the approved FBX (approved/armor_v1). Shapes are locked "
                           f"since the owner's step-2 approval; use --free-geometry only for an approved re-model.")
    return "= approved geometry"


def init():
    global RIG
    if RIG is None:
        RIG = R.Rig()
    return RIG


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    cls_a = argv[0] if len(argv) > 0 else "all"
    tier_a = argv[1] if len(argv) > 1 else "all"
    part_a = argv[2] if len(argv) > 2 else "all"
    if "--free-geometry" in argv:
        argv.remove("--free-geometry")
        LOCK["on"] = False
    out_dir = os.path.abspath(argv[3]) if len(argv) > 3 else os.path.join(HERE, "out", "armor")
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    init()
    noise.seed_set(SEED) if hasattr(noise, "seed_set") else None
    man_path = os.path.join(HERE, "armor_attach.json")
    manifest = json.load(open(man_path)) if os.path.exists(man_path) else {}
    manifest["_about"] = ("Rigid Runic armour pieces (make_armor.py). For each piece: create an empty ANCHOR as a "
                          "child of `parent` with this local transform, then the FBX's mesh under it at identity. "
                          "Units: Unity, the rig's bind pose, read from the 1.0.21 Player prefab. localScale 0.01 "
                          "cancels the bone chain's x100 (Armature) so the mesh is in Visual-space metres (x0.95 in "
                          "world, like the body). localRotation undoes the bone's bind rotation, so in the bind pose "
                          "the anchor is axis-aligned with the character. Helmets go under the item's \"attach\" child "
                          "exactly like vanilla helmets (VisEquipment.AttachItem parents it to m_helmet = Helmet_attach).")
    classes = CLASSES if cls_a == "all" else [cls_a]
    tiers = TIERS if tier_a == "all" else [int(tier_a)]
    report = []
    for c in classes:
        for t in tiers:
            kit = 0
            helm_max = 0
            parts = parts_for(c, t) if part_a == "all" else [part_a]
            cx = Ctx(c, t)
            for p in parts:
                bone = bone_for(c, p)
                ob = build(c, t, p)
                tris = int(ob["tris"])
                legacy = p.endswith("_v1") and not p.startswith("helmet")
                alt_v2 = p.endswith("_v2") and not p.startswith("helmet")
                if p.startswith("helmet"):
                    if p == "helmet" or (p in ("helmet_A", "helmet_B") and (c, t) not in CHOSEN):
                        helm_max = max(helm_max, tris)
                elif not legacy and not alt_v2:
                    kit += tris
                if legacy:
                    FIT["legacy"] = True
                    try:
                        ov = overlaps(ob, Ctx(c, t))
                        base_names = list(donors_for(c, t))
                    finally:
                        FIT["legacy"] = False
                else:
                    ov = overlaps(ob, cx)
                    base_names = list(donors_for(c, t))
                anc, to_local = anchor_for(p, bone, ob)
                path = os.path.join(out_dir, f"{ob.name}.fbx")
                export_fbx(ob, to_local, path)
                lockstate = verify_locked(ob.name, path)
                lim = BUDGET["helmet"] if p.startswith("helmet") else BUDGET["plate"]
                entry = dict(anc)
                entry.update({"fbx": os.path.relpath(path, os.path.dirname(HERE)), "class": c, "tier": t, "part": p,
                              "slots": json.loads(ob["slots"]), "tris": tris,
                              "slot_tris": json.loads(ob["slot_tris"]), "bind_pose_overlaps": ov,
                              "donor_base": base_names, "worn_with": worn_with(p)})
                if alt_v2:
                    entry["status"] = ("superseded: the option-B T4 bracer before the bracer fix (strict fit, "
                                       "inflated over the base's elbow cuff), kept as a named alternate")
                elif t == 4 and not p.startswith("helmet"):
                    entry["status"] = (T4_PLATE_STATUS if not legacy else
                                       "superseded: the T4 plate before the option-B fix (vanilla Deep North base, "
                                       "standard fit), kept as a named alternate")
                if p in ("helmet_A", "helmet_B"):
                    entry["concept"] = VARIANTS[(c, t, p[-1])]
                    entry["alternate"] = (f"not chosen (the owner picked {CHOSEN[(c, t)]})" if (c, t) in CHOSEN
                                          else "variant awaiting the owner's pick")
                if p == "helmet" and (c, t) in APPROVED_PLAIN:
                    entry["status"] = APPROVED_PLAIN[(c, t)]
                if p == "helmet" and (c, t) in CHOSEN:
                    entry["concept"] = VARIANTS[(c, t, CHOSEN[(c, t)])]
                    entry["chosen_variant"] = CHOSEN[(c, t)]
                    entry["status"] = APPROVALS[(c, t)]
                if p == "helmet_v1":
                    entry["superseded"] = ("v1 (first pass), kept for reference; replaced by helmet_A / helmet_B on "
                                           "owner review 2026-11-17")
                manifest[ob.name] = entry
                line = (f"[armor] {ob.name:28s} tris {tris:5d}/{lim}  bone {bone:14s} slots {entry['slots']} overlaps {ov}"
                        f"  geometry {lockstate}")
                print(line)
                report.append(line)
                if tris > lim:
                    print(f"[armor] WARNING {ob.name} over budget")
            if part_a == "all":
                kit += helm_max
                manifest.setdefault("_kits", {})[f"{c}_T{t}"] = {
                    "tris": kit, "base_donors": list(donors_for(c, t)),
                    "note": ("T4 base layer changed by the option-B pick: set ArmorSets.cs Donors to these and set the "
                             "T4 armour stats in code (do not inherit the Mistlands donors' stats)"
                             if t == 4 and c != "SpellSword" else "")}
                print(f"[armor] KIT {c} T{t}: {kit} tris with the chosen helmet (budget {BUDGET['kit']})")
    with open(man_path, "w") as f:
        json.dump(manifest, f, indent=1, sort_keys=True)
    print(f"[armor] manifest {man_path} ({len(manifest) - 1} pieces)")


if __name__ == "__main__":
    main()
