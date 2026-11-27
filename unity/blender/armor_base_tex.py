# armor_base_tex.py - shows the vanilla base layer (an armour's chest + legs) the way the game draws it, for previews.
#
# In Valheim most of a chest/legs armour is a TEXTURE on the player's own body mesh: VisEquipment copies the item's
# m_armorMaterial _ChestTex/_ChestBumpMap/_ChestMetal and _LegsTex/... onto the body material
# (libs-Tools/Decompiled_1.0.21/assembly_valheim/VisEquipment.cs:1041-1045, 1122-1126). The body shader
# (Custom/Player, compiled FORWARDBASE frag, variant 48 DIRECTIONAL, lines 100-132 of the dumped GLSL) composites, all in
# the body's UV0:
#     albedo = lerp(_MainTex * _SkinColor, _ChestTex.rgb, _ChestTex.a)
#     if (_LegsTex.a > 0) albedo = lerp(albedo, _LegsTex.rgb, _LegsTex.a)
# (normal and metal maps blend by the same alphas). The bulky extras are separate skinned meshes with their own
# material. Data (read offline from the 1.0.21 client bundle by dump_armor_textures*.py and
# dump_item_armor_materials.py; GAME DATA, a dev reference only, never ship): _ref/tex/*.png, armor_materials.json
# (material -> textures), item_armor_materials.json (item -> m_armorMaterial), donor_extras.json (extra meshes' UV0
# and materials), body_uv.json (body mesh UV0).

import json
import os

import bpy
import numpy as np
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
TEX = os.path.join(HERE, "_ref", "tex")
SKIN_COLOR = (0.93, 0.80, 0.70)   # _SkinColor is player-chosen; a mid warm tone for previews (assumption)
SIZE = 256

_j = {}


def _load(name):
    if name not in _j:
        with open(os.path.join(TEX, name)) as f:
            _j[name] = json.load(f)
    return _j[name]


def _img_np(texname, size=SIZE):
    """A texture as float RGBA (size, size, 4), Blender's bottom-up row order."""
    path = os.path.join(TEX, texname + ".png")
    img = bpy.data.images.load(path, check_existing=True)
    if img.size[0] != size or img.size[1] != size:
        img = img.copy()
        img.scale(size, size)
    a = np.empty(size * size * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(size, size, 4)


def item_material(item):
    return _load("item_armor_materials.json").get(item, {}).get("armorMaterial")


def _png_np(path, size=SIZE):
    img = bpy.data.images.load(path, check_existing=True)
    if img.size[0] != size or img.size[1] != size:
        img = img.copy()
        img.scale(size, size)
    a = np.empty(size * size * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(size, size, 4)


def body_composite(chest_item, legs_item, name="BodyComposite", chest_png=None, legs_png=None):
    """The body albedo the game shows with these two items equipped (Custom/Player blend). chest_png / legs_png:
    a repainted _ChestTex / _LegsTex to use instead of the vanilla one (the class repaint previews)."""
    mats = _load("armor_materials.json")
    pm = mats["PlayerMaterial"]["tex"]
    skin = _img_np(pm["_MainTex"])
    out = skin.copy()
    out[..., :3] *= np.array(SKIN_COLOR, dtype=np.float32)
    chest_tex = legs_tex = None
    if chest_item:
        cm = mats.get(item_material(chest_item) or "", {}).get("tex", {})
        chest_tex = cm.get("_ChestTex")
    if legs_item:
        lm = mats.get(item_material(legs_item) or "", {}).get("tex", {})
        legs_tex = lm.get("_LegsTex")
    else:
        legs_tex = pm.get("_LegsTex")          # underwear when no legs item
    if chest_png:
        c = _png_np(chest_png)
        out[..., :3] = out[..., :3] * (1 - c[..., 3:4]) + c[..., :3] * c[..., 3:4]
    elif chest_tex and chest_tex != "player_armor_none":
        c = _img_np(chest_tex)
        out[..., :3] = out[..., :3] * (1 - c[..., 3:4]) + c[..., :3] * c[..., 3:4]
    if legs_png or (legs_tex and legs_tex != "player_armor_none"):
        l = _png_np(legs_png) if legs_png else _img_np(legs_tex)
        m = (l[..., 3:4] > 0).astype(np.float32)
        blended = out[..., :3] * (1 - l[..., 3:4]) + l[..., :3] * l[..., 3:4]
        out[..., :3] = out[..., :3] * (1 - m) + blended * m
    out[..., 3] = 1.0
    img = bpy.data.images.get(name) or bpy.data.images.new(name, SIZE, SIZE, alpha=False)
    img.pixels.foreach_set(out.ravel())
    img.pack()
    return img, {"chest_tex": chest_tex, "legs_tex": legs_tex}


def body_uvs():
    return _load("body_uv.json")["uv0"]


def extras_for(item):
    """[(mesh name, uv0 list, main texture name or None)] for an item's skinned extra meshes."""
    out = []
    for r in _load("donor_extras.json").get(item, []):
        mats = r.get("materials", [])
        tex = mats[0]["tex"].get("_MainTex") if mats else None
        out.append((r.get("mesh"), r.get("uv0", []), tex, mats[0]["name"] if mats else None))
    return out


def textured_material(name, img, rough=0.62):
    m = bpy.data.materials.get(name)
    if m:
        return m
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    b = nt.nodes["Principled BSDF"]
    t = nt.nodes.new("ShaderNodeTexImage")
    t.image = img
    t.interpolation = 'Closest' if False else 'Linear'
    nt.links.new(t.outputs["Color"], b.inputs["Base Color"])
    b.inputs["Roughness"].default_value = rough
    return m


def tex_image(texname):
    return bpy.data.images.load(os.path.join(TEX, texname + ".png"), check_existing=True)


def apply_uv(me, uvs):
    """Per-vertex UV0 (Unity order = our vertex order) onto every loop."""
    uvl = me.uv_layers.new(name="UV0")
    for loop in me.loops:
        u = uvs[loop.vertex_index]
        uvl.data[loop.index].uv = (u[0], u[1])
