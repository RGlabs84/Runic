# armor_ref.py - reads the vanilla reference data in unity/blender/_ref/ (written by dump_player_ref.py from the game's
# own bundle) for make_armor.py and render_armor_previews.py. Pure numpy-free maths on mathutils so it runs inside
# Blender's own Python.
#
# SPACES
#   "Visual space" (V): the local space of Player/Visual in Unity axes (Y up, +Z = the way the player faces,
#   -X = the player's LEFT), BEFORE Visual's own 0.95 scale. The body mesh stands 2.005 units tall here, so a
#   player is 1.905 m in game. Every bone of the body sits at world scale 100 in V (Armature is scaled 100, bones
#   are in centimetre-ish units), and vanilla's Helmet_attach (under Head) is scaled 0.01, i.e. unit scale in V.
#   Rigid pieces copy that trick: an anchor child of the bone with localScale 0.01, so the mesh is in V units.
#   "Blender space" (B): Z up, the figure faces -Y, its LEFT at +X. Conversion (the same one the FBX exporter's
#   axis_forward='-Z', axis_up='Y' plus Unity's X-flip undo): B = (-ux, -uz, uy);  U = (-bx, bz, -by).

import json
import os

from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REF = os.path.join(HERE, "_ref")

C3 = Matrix(((-1, 0, 0), (0, 0, -1), (0, 1, 0)))          # U -> B
C = C3.to_4x4()
CI = C.inverted()                                         # B -> U


def u2b(v):
    return Vector((-v[0], -v[2], v[1]))


def b2u(v):
    return Vector((-v[0], v[2], -v[1]))


def m_u2b(m):
    """A Unity-space affine matrix as the equivalent Blender-space matrix."""
    return C @ m @ CI


def _mat(rows):
    return Matrix(rows)


def load(name):
    with open(os.path.join(REF, name + ".json")) as f:
        return json.load(f)


class Rig:
    """The Player rig in the bind pose (== the prefab pose, checked 2026-11-17)."""

    def __init__(self):
        p = load("Player")
        body = next(m for m in p["meshes"] if m["name"] == "body")
        self.body = body
        self.body_m = _mat(body["m"])
        self.bones_u = {}                       # bone name -> 4x4 in V (Unity axes), scale 100
        for name, bp in zip(body["bones"], body["bindposes"]):
            self.bones_u[name] = self.body_m @ _mat(bp).inverted()
        self.nodes_u = {n["name"]: _mat(n["m"]) for n in p["nodes"]}
        self.helmet_attach_u = self.nodes_u["Helmet_attach"]
        self.visual_scale = p["visual_ls"][0]

    def bone_pos_b(self, name):
        return u2b(self.bones_u[name].translation)

    def bone_b(self, name):
        return m_u2b(self.bones_u[name])

    def body_tris_b(self):
        """(verts, faces) of the body mesh in Blender space, bind pose."""
        vs = [u2b(self.body_m @ Vector(v)) for v in self.body["verts"]]
        faces = []
        for sub in self.body["subs"]:
            for t in sub:
                faces.append((t[2], t[1], t[0]))      # the axis flip is a mirror: reverse the winding
        return vs, faces


def donor_meshes_b(name):
    """Every mesh of a donor item, in Blender space: skinned ones in bind pose (V space), rigid helmet meshes
    placed at the rig's Helmet_attach (AttachItem zeroes the 'attach' child's own transform)."""
    rig = Rig()
    d = load(name)
    out = []
    for m in d["meshes"]:
        M = _mat(m["m"])
        if m["skinned"]:
            # At runtime the SMR is rebound to the PLAYER's bones (AttachItem), so place it through its own bind
            # pose of Spine2. That equals the prefab node matrix for every donor but Wolf (whose node sits ~1 m off).
            k = m["bones"].index("Spine2")
            M = rig.bones_u["Spine2"] @ _mat(m["bindposes"][k])
        else:
            M = rig.helmet_attach_u @ M
            if not m["path"].startswith("attach/") and m["path"] != "attach":
                continue
        vs = [u2b(M @ Vector(v)) for v in m["verts"]]
        faces = [(t[2], t[1], t[0]) for sub in m["subs"] for t in sub]
        out.append((m["name"], m["path"], vs, faces))
    return out
