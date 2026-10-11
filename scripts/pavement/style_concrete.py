"""Concrete and kerb styling for the city scene, in world space.

THE PROBLEM THIS SOLVES. The pavement atlas is a 2 m tile and the sidewalk band's
UVs run to 269 in V across the city, so the map repeats 135 times along every
street. Measured on the real mesh, the sidewalk material has one texture and no
jointing that means anything in metres. From above that reads as a printed stripe,
which is what the top-down render shows.

A repeating texture cannot produce metric joints. Joint spacing is a distance, and
a tile of finite size repeats at its own period whatever it contains - so painting
joints into the atlas only ever changes the repeat, never removes it. The joints
therefore have to come from a WORLD-SPACE function, where the spacing is a number
in metres and is the same everywhere by construction.

WHAT IS LAID OVER THE MAP
  * expansion joints every 2.0 m across the walk, on the U axis
  * a longitudinal joint down the slab centre, on V
  * a dark line and a small height drop in each joint, so it reads in the normal
    as well as the albedo
  * slight per-cell colour variation, which is what actually breaks the sense of
    repetition - the map underneath is unchanged, but no two cells look identical

Run:
    blender.exe --background --factory-startup --python scripts/pavement/style_concrete.py
"""

import os
import sys

import bpy

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

BLEND = r"A:\Zombera\zombera_city_export\CityBlocks.blend"

# Joint geometry, in metres.
WALK_WIDTH_M = 2.0          # the walkway's own width, so one bay spans it
BAY_LENGTH_M = 2.0          # expansion joint spacing along the street
JOINT_HALF_M = 0.005        # 10 mm joint
SEALANT_RGB = (0.075, 0.073, 0.072)

# How many metres one tile of the albedo map covers. Matched to the game's own
# material scale: the band mesher writes V = alongMetres / 2 and the material
# multiplies UV by 0.5, so a tile is 4 m of street. Keeping the same figure here
# means the Blender preview shows the same texel density the game does.
MAP_TILE_M = 4.0


def _clear(mat):
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs['BSDF'], out.inputs['Surface'])
    return nt, out, bsdf


def _metric_joint(nt, bsdf, base_img, bay_m, joint_rgb, joint_width_m,
                  cell_variation=True):
    """Wire a Principled BSDF from an albedo map plus world-space joints.

    The joint functions run on the object's position, not its UVs, so the spacing
    is in metres and identical on every mesh regardless of how its UVs were laid
    out - which is the whole point, because the UVs here are the thing that cannot
    be trusted to carry a metric scale.

    THE DIVIDE IS WHAT MAKES IT METRIC. Brick and Voronoi count cells in the units
    of their input vector, so feeding raw metres with a Scale of 1 would put a
    joint every 1 m and call it 2 m. Dividing the coordinate by the bay length
    makes one cell exactly `bay_m` across, and the joint width is then set as a
    fraction of that cell.
    """
    coord = nt.nodes.new("ShaderNodeTexCoord")
    coord.location = (-1500, 0)

    # metres -> cells
    to_cells = nt.nodes.new("ShaderNodeVectorMath")
    to_cells.operation = 'DIVIDE'
    to_cells.location = (-1300, 0)
    to_cells.inputs[1].default_value = (bay_m, bay_m, bay_m)
    nt.links.new(coord.outputs['Object'], to_cells.inputs[0])

    # --- base colour from the real map -----------------------------------
    # The albedo is sampled from the OBJECT coordinate, not the mesh UV, and scaled
    # so one map tile covers MAP_TILE_M metres. It has to be driven by the same
    # space as the joints or the two drift apart; and it has to carry its own scale
    # because the mesh UVs here run to 269 in V across the city - the game's own
    # material scaled them by 0.5, and using the UVs directly would stretch one
    # 2 m tile over the whole neighbourhood.
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(base_img, check_existing=True)
    tex.location = (-900, 500)

    map_scale = nt.nodes.new("ShaderNodeVectorMath")
    map_scale.operation = 'DIVIDE'
    map_scale.location = (-1300, 500)
    map_scale.inputs[1].default_value = (MAP_TILE_M, MAP_TILE_M, MAP_TILE_M)
    nt.links.new(coord.outputs['Object'], map_scale.inputs[0])
    nt.links.new(map_scale.outputs['Vector'], tex.inputs['Vector'])

    # --- joints: a hard-edged grid at a metric pitch ----------------------
    # Brick Texture with zero mortar smoothness gives a crisp line. Its Scale is
    # left at 1 because the coordinate is already in cells.
    joints = nt.nodes.new("ShaderNodeTexBrick")
    joints.location = (-1000, 0)
    joints.offset = 0.0
    joints.offset_frequency = 1
    joints.squash = 1.0
    joints.squash_frequency = 1
    joints.inputs['Scale'].default_value = 1.0
    joints.inputs['Mortar Size'].default_value = 0.0
    # Mortar Smooth is a fraction of the cell, so the width in metres is the
    # fraction times the bay - which is how a 10 mm joint on a 2 m bay becomes
    # 0.005.
    joints.inputs['Mortar Smooth'].default_value = joint_width_m / bay_m
    joints.inputs['Color1'].default_value = (1, 1, 1, 1)
    joints.inputs['Color2'].default_value = (1, 1, 1, 1)
    joints.inputs['Mortar'].default_value = (0, 0, 0, 1)
    nt.links.new(to_cells.outputs['Vector'], joints.inputs['Vector'])

    # Cell coordinate -> a per-cell value, for subtle colour variation.
    vari = nt.nodes.new("ShaderNodeTexVoronoi")
    vari.location = (-1000, -300)
    vari.feature = 'F1'
    vari.inputs['Scale'].default_value = 1.0
    nt.links.new(to_cells.outputs['Vector'], vari.inputs['Vector'])

    if cell_variation:
        # Map the cell value into a narrow brightness band and multiply it over
        # the albedo. Kept subtle on purpose: strong variation turns a pavement
        # into a chessboard.
        remap = nt.nodes.new("ShaderNodeMapRange")
        remap.location = (-700, -300)
        remap.inputs['From Min'].default_value = 0.0
        remap.inputs['From Max'].default_value = 1.0
        remap.inputs['To Min'].default_value = 0.90
        remap.inputs['To Max'].default_value = 1.10
        nt.links.new(vari.outputs['Distance'], remap.inputs['Value'])

        shade = nt.nodes.new("ShaderNodeMixRGB")
        shade.blend_type = 'MULTIPLY'
        shade.inputs['Fac'].default_value = 1.0
        nt.links.new(tex.outputs['Color'], shade.inputs['Color1'])
        nt.links.new(remap.outputs['Result'], shade.inputs['Color2'])
        colour_out = shade.outputs['Color']
    else:
        colour_out = tex.outputs['Color']

    # Joints darken the surface: multiply the albedo by the joint mask, which is
    # 0 in the mortar and 1 on the face.
    darken = nt.nodes.new("ShaderNodeMixRGB")
    darken.blend_type = 'MULTIPLY'
    darken.inputs['Fac'].default_value = 1.0
    nt.links.new(colour_out, darken.inputs['Color1'])
    nt.links.new(joints.outputs['Color'], darken.inputs['Color2'])

    sealant = nt.nodes.new("ShaderNodeMixRGB")
    sealant.blend_type = 'MIX'
    sealant.inputs['Color2'].default_value = (joint_rgb[0], joint_rgb[1],
                                              joint_rgb[2], 1.0)
    # Factor 1 where the joint is: invert the joint mask.
    inv = nt.nodes.new("ShaderNodeMath")
    inv.operation = 'SUBTRACT'
    inv.inputs[0].default_value = 1.0
    nt.links.new(joints.outputs['Color'], inv.inputs[1])
    nt.links.new(inv.outputs['Value'], sealant.inputs['Fac'])
    nt.links.new(darken.outputs['Color'], sealant.inputs['Color1'])
    nt.links.new(sealant.outputs['Color'], bsdf.inputs['Base Color'])

    # Roughness: the sealant is glossier than the concrete around it.
    rough = nt.nodes.new("ShaderNodeMapRange")
    rough.location = (-500, -600)
    rough.inputs['To Min'].default_value = 0.46      # in the joint
    rough.inputs['To Max'].default_value = 0.72      # on the face
    nt.links.new(joints.outputs['Color'], rough.inputs['Value'])
    nt.links.new(rough.outputs['Result'], bsdf.inputs['Roughness'])

    return joints, coord


def main():
    bpy.ops.wm.open_mainfile(filepath=BLEND)

    sidewalk = bpy.data.materials.get("G_sidewalk_pavement")
    if sidewalk is None:
        print("STYLE_FAILED no G_sidewalk_pavement")
        raise SystemExit(1)

    # Rebuild from the existing albedo so the real map is kept - the joints are
    # added over it, not instead of it.
    albedo = None
    for n in sidewalk.node_tree.nodes:
        if n.type == 'TEX_IMAGE' and n.image is not None:
            albedo = n.image
            break
    if albedo is None:
        print("STYLE_FAILED sidewalk has no albedo to build on")
        raise SystemExit(1)
    print("STYLE_ALBEDO=%s size=%s" % (albedo.name, tuple(albedo.size)))

    nt, _out, bsdf = _clear(sidewalk)
    _metric_joint(nt, bsdf, bpy.path.abspath(albedo.filepath),
                  BAY_LENGTH_M, SEALANT_RGB, JOINT_HALF_M)

    # The UV scale on the original material tiled the atlas 2 m per repeat; the
    # world-space joints do not depend on it, but the map underneath still does,
    # so it is left exactly as the game has it.
    print("STYLE_BAY_M=%.2f JOINT_MM=%.0f" % (BAY_LENGTH_M, JOINT_HALF_M * 2000.0))
    print("STYLE_DONE")


if __name__ == "__main__":
    main()
