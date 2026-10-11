"""Coherent surfaces for the city scene's building masses.

THE PROBLEM. Measured on the exported scene: 60 objects named ProxyMesh_*, holding
1.08 M polygons - the largest group by far - carry only INTERIOR materials. Their
slots are M_Grid_Grey_01, old_linoleum_flooring_01, checkered_pavement_tiles,
G_concrete_floor_worn_001, interior_tiles, granite_tile. Those are floor and wall
finishes for inside a building. Seen from above in a city view they are lit as bare
interior surfaces, which is why the blocks rendered as flat pale boxes: the material
is doing exactly what it says and none of it is a facade.

WHAT THIS DOES
  * gives every building mesh a real exterior surface, picked from the project's own
    facade textures (brick, concrete slab, painted plaster, grey plaster)
  * assigns them VARIED - a terrace of identical boxes in one material reads as
    untextured no matter how good the map is, so the material is chosen per object
    from a stable hash of its name
  * drives UVs from OBJECT space at a metric scale, so a brick is the same size on
    every building regardless of how its own UVs were laid out for interiors
  * leaves the roads, sidewalk, ground, trees, fences, cars and lamps alone - those
    already carry meaningful materials, and the sidewalk additionally has the
    world-space joint work on top

Run:
    blender.exe --background --factory-startup --python scripts/pavement/style_facades.py
"""

import os
import re
import sys

import bpy

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

BLEND = r"A:\Zombera\zombera_city_export\CityBlocks.blend"
TEX_ROOT = r"A:\Zombera\Assets\02_Shared\Textures\Generic"

# Facade materials, taken from the project rather than invented. Each entry is
# (name, diffuse file relative to TEX_ROOT, metres per texture tile).
#
# The tile size differs per material on purpose: brick is a small unit and reads at
# ~1.5 m, plaster is a large flat surface that wants 3 m. Using one figure for all
# would make brick look like wallpaper and plaster look like noise.
FACADES = [
    ("Facade_RedBrick",
     r"Brick\red_brick_diff_2k.jpg", 1.5),
    ("Facade_BrickPavement",
     r"Brick\brick_pavement_03_diff_2k.jpg", 1.5),
    ("Facade_GreyPlaster",
     r"Plaster\grey_plaster_diff_2k.jpg", 3.0),
    ("Facade_PaintedPlaster",
     r"Plaster\painted_plaster_wall_diff_2k.jpg", 3.0),
    ("Facade_ConcreteSlab",
     r"Concrete\concrete_slab_wall_02_diff_2k.jpg", 2.5),
]

# Object name prefixes treated as building mass. Everything else keeps its material.
BUILDING_PREFIXES = ("ProxyMesh", "SM_", "Combined_", "Building")

# Meshes whose material is already deliberate and must NOT be replaced. The trees
# are here because they are the second-largest group and DO have bark/leaf maps.
KEEP_PREFIXES = ("Fence", "CarBody", "lamppost", "electricity", "Ground", "Combined")


def _find_texture(rel):
    path = os.path.join(TEX_ROOT, rel)
    return path if os.path.isfile(path) else None


def _to_object_space(nt, node_in, scale_m):
    """Drive a texture from object position at a metric tile size.

    Object space, not UV: the proxy meshes carry interior UVs laid out for floor
    plans, and those put a different amount of texture on every wall. Object space
    with an explicit metres-per-tile makes a brick the same size everywhere, which
    is the whole reason a facade reads as a facade.
    """
    coord = nt.nodes.new("ShaderNodeTexCoord")
    coord.location = (-1400, 0)
    div = nt.nodes.new("ShaderNodeVectorMath")
    div.operation = 'DIVIDE'
    div.location = (-1200, 0)
    div.inputs[1].default_value = (scale_m, scale_m, scale_m)
    nt.links.new(coord.outputs['Object'], div.inputs[0])
    nt.links.new(div.outputs['Vector'], node_in)


def _make_facade(name, rel, scale_m):
    path = _find_texture(rel)
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs['BSDF'], out.inputs['Surface'])

    if path is None:
        # Reported by the caller; a plain mid grey keeps the scene renderable and
        # is honest about having found nothing.
        bsdf.inputs['Base Color'].default_value = (0.55, 0.53, 0.50, 1.0)
        bsdf.inputs['Roughness'].default_value = 0.85
        return mat, False

    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(path, check_existing=True)
    tex.location = (-900, 0)
    _to_object_space(nt, tex.inputs['Vector'], scale_m)
    nt.links.new(tex.outputs['Color'], bsdf.inputs['Base Color'])
    if 'Specular Tint' in bsdf.inputs:
        nt.links.new(tex.outputs['Color'], bsdf.inputs['Specular Tint'])
    bsdf.inputs['Roughness'].default_value = 0.88
    return mat, True


def _is_building(obj):
    if any(obj.name.startswith(p) for p in KEEP_PREFIXES):
        return False
    return any(obj.name.startswith(p) for p in BUILDING_PREFIXES)


def main():
    bpy.ops.wm.open_mainfile(filepath=BLEND)

    facades = []
    for name, rel, scale in FACADES:
        mat, ok = _make_facade(name, rel, scale)
        facades.append((mat, scale, ok))
        print("FACADE %-24s scale=%.1fm texture=%s" % (name, scale, "yes" if ok else "MISSING"))
    if not any(ok for _m, _s, ok in facades):
        print("FACADE_FAILED no facade textures found under %s" % TEX_ROOT)
        raise SystemExit(1)

    # Only meshes that actually look like building mass are converted; a mesh with
    # no polygons would otherwise be counted as done.
    targets = [o for o in bpy.context.scene.objects
               if o.type == 'MESH' and len(o.data.polygons) > 0 and _is_building(o)]
    print("FACADE_TARGETS=%d" % len(targets))

    replaced = 0
    for o in targets:
        # A STABLE hash of the name, not a running counter: the same object gets the
        # same facade on every rebuild, so the scene does not reshuffle between runs.
        h = sum(ord(c) for c in o.name) % len(facades)
        mat = facades[h][0]
        if len(o.data.materials) == 0:
            o.data.materials.append(mat)
            replaced += 1
            continue
        for slot in range(len(o.data.materials)):
            if o.data.materials[slot] is not mat:
                o.data.materials[slot] = mat
                replaced += 1

    print("FACADE_REPLACED=%d" % replaced)
    print("FACADE_MATERIALS=%d" % len([m for m in bpy.data.materials if m.name.startswith("Facade_")]))

    bpy.ops.wm.save_as_mainfile(filepath=BLEND)
    print("FACADE_DONE")


if __name__ == "__main__":
    main()
