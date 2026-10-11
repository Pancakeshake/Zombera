"""Reset the scene and build ONE unambiguous reference: a sidewalk band and an apron.

WHY A RESET. Five attempts at placing aprons on the real 447 x 479 m city each failed
for a different reason, and the failures were indistinguishable in a render: an apron
in the grass, an apron across the driveway, an apron spanning into the lot. The real
city cannot settle the question because the direction being got wrong - which end of a
driveway crossing is the carriageway - is not visible in the export. A measured attempt
to read it off the band failed too: sampling the band near a crossing returns the whole
cross-section at once, so the extremes are the band's bottom and top (both ends came
back at z = -0.07 and -0.12) rather than the road end and the lot end.

So this builds the thing at 1:1 with every number known and NOTHING derived from a
crossing rect: a straight run of the real band profile, and one apron crossing it. If
the apron reads correctly here, the geometry is right and only the placement rule
remains - and that rule is one constant.

THE BAND PROFILE IS THE REAL ONE, road -> lot, from RoadMeshBuilder.KerbSection:

    (0.0000, -0.0400)   buried base, under the carriageway
    (0.0200, +0.1061)   kerb face top - the vertical face a vehicle drops off
    (0.0260, +0.1200)   arris, the chamfered top edge
    (0.3000, +0.1200)   flat top begins
    (2.2000, +0.1200)   flat top ends
    (2.2750, +0.1078)   lot roll
    (2.3500, +0.0731)   "
    (2.4250, +0.0212)   "
    (2.5000, -0.0400)   buried base on the lot side

The kerb face is the near-vertical step at 0.00 -> 0.02, and it is what an apron has
to meet: the apron ramps from the carriageway up to the dropped kerb, so its high edge
belongs at the kerb face and its low edge on the road.

Run:
    blender.exe --background --factory-startup --python scripts/pavement/reset_aprons.py
"""

import os
import sys

import bpy
from mathutils import Vector

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import preview as pv  # noqa: E402

OUT_DIR = r"A:\Zombera\zombera_city_export"
OUT_BLEND = os.path.join(OUT_DIR, "aprons.blend")

# The band, 1:1. Road runs along X; the profile runs along Y from road (y=0) to lot
# (y=+2.5). Height is Z.
BAND_PROFILE = [
    (0.0000, -0.0400),
    (0.0200, 0.1061),
    (0.0260, 0.1200),
    (0.3000, 0.1200),
    (2.2000, 0.1200),
    (2.2750, 0.1078),
    (2.3500, 0.0731),
    (2.4250, 0.0212),
    (2.5000, -0.0400),
]

BAND_LENGTH_M = 24.0      # how much straight band to show, centred on the driveway
BAND_WIDTH_M = 2.5        # kerb 0.4 + walk 2.0 + extra 0.1 - the measurement to keep

# The driveway. A vehicle crossing is about 3 m of opening.
DRIVEWAY_M = 3.0

# WHERE THE APRON SITS, AND WHY IT IS 2.5 m AND NOT 0.02 m.
#
# The band's cross-section runs along Y: y = 0 is the kerb line at the carriageway
# edge, y = 2.5 is the lot edge, and X is the direction the street runs. Measured off
# the built mesh: SidewalkBand y = [0.00, 2.50], x = [-12, 12].
#
# So "width of the sidewalk" is the band's 2.5 m of Y, and the apron must span that
# full depth to bridge kerb to lot. An earlier version had these axes the other way
# round and produced an apron 3.00 m along X by 0.02 m along Y - a 2 cm sliver at the
# road edge, invisible in every render, which is exactly what the extents showed.
APRON_LOT_Y = BAND_WIDTH_M      # 2.50, the lot-side edge of the pavement
APRON_ROAD_Y = 0.0              # the kerb line, at the carriageway edge

# The apron climbs from the carriageway at the kerb line to the driveway level at the
# lot edge. The driveway level is the dropped-kerb height the crossings target.
CARRIAGEWAY_Z = 0.00
DROPPED_KERB_Z = 0.02

LIFT_M = 0.005


def _mesh_from_profile(name, col, mat):
    """A straight run of band, extruded along X from the real cross-section."""
    verts = []
    faces = []
    n = len(BAND_PROFILE)
    x0 = -BAND_LENGTH_M * 0.5
    x1 = BAND_LENGTH_M * 0.5
    for x in (x0, x1):
        for (y, z) in BAND_PROFILE:
            verts.append((x, y, z))
    # One quad per profile segment, walked road -> lot so the winding is consistent.
    for i in range(n - 1):
        a = i
        b = i + 1
        c = n + i + 1
        d = n + i
        faces.append((a, b, c, d))

    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.update()
    obj = bpy.data.objects.new(name, me)
    col.objects.link(obj)
    obj.data.materials.append(mat)
    return obj


def _apron(name, col, mat, centre_x):
    """The vehicle crossing: driveway-wide and spanning the full pavement depth.

    Four corners, with the low edge on the carriageway at the kerb line and the high
    edge at the lot side of the pavement. The surface between them IS the ramp.
    """
    x0 = centre_x - DRIVEWAY_M * 0.5
    x1 = centre_x + DRIVEWAY_M * 0.5
    verts = [
        (x0, APRON_ROAD_Y, CARRIAGEWAY_Z + LIFT_M),
        (x1, APRON_ROAD_Y, CARRIAGEWAY_Z + LIFT_M),
        (x1, APRON_LOT_Y, DROPPED_KERB_Z + LIFT_M),
        (x0, APRON_LOT_Y, DROPPED_KERB_Z + LIFT_M),
    ]
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], [(0, 1, 2, 3)])
    me.update()
    uv = me.uv_layers.new(name="UVMap")
    for loop in me.loops:
        co = me.vertices[loop.vertex_index].co
        uv.data[loop.index].uv = (co.x / 4.0, co.y / 4.0)
    obj = bpy.data.objects.new(name, me)
    col.objects.link(obj)
    obj.data.materials.append(mat)
    return obj


def _camera(name, location, target, lens=45.0):
    """A camera aimed at a point, with an explicit lens."""
    data = bpy.data.cameras.new(name)
    data.lens = lens
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = Vector(location)
    obj.rotation_euler = (Vector(target) - Vector(location)).to_track_quat('-Z', 'Y').to_euler()
    return obj


def _ortho_top(name, centre, half_width_m):
    """A true top-down orthographic camera of known extent.

    Preferred over a perspective camera for the plan check because the framing is a
    number: half_width_m is literally how many metres are in frame, so "is the apron
    the width of the driveway" becomes countable against the band instead of guessed
    from a perspective view that may or may not contain the subject. Three perspective
    attempts framed the ground or the sky and never the band.
    """
    data = bpy.data.cameras.new(name)
    data.type = 'ORTHO'
    data.ortho_scale = half_width_m * 2.0
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = (centre[0], centre[1], 20.0)
    # Straight down. -Z is the view axis and +Y is screen-up, so the world's +Y runs
    # up the image and +X runs right - the same axes the measurements are quoted in.
    obj.rotation_euler = (0.0, 0.0, 0.0)
    return obj


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)

    band_col = bpy.data.collections.new("Band")
    bpy.context.scene.collection.children.link(band_col)
    apron_col = bpy.data.collections.new("Apron")
    bpy.context.scene.collection.children.link(apron_col)

    band_mat = pv.build_material("M_Band", r"A:\Zombera\artifacts\pavement\textures\sidewalk",
                                 "T_Pavement_Slab", 2.0)
    apron_mat = pv.build_material("M_Apron", r"A:\Zombera\artifacts\pavement\textures\sidewalk",
                                  "T_Pavement_Slab", 2.0)

    _mesh_from_profile("SidewalkBand", band_col, band_mat)
    _apron("Apron", apron_col, apron_mat, 0.0)

    # Ground, so the carriageway reads as a surface rather than a void. Built here
    # rather than through add_uv_scaled_plane, which takes no material argument.
    ground_mat = bpy.data.materials.new("M_Ground")
    ground_mat.use_nodes = True
    gb = ground_mat.node_tree.nodes.get("Principled BSDF")
    if gb:
        gb.inputs['Base Color'].default_value = (0.055, 0.055, 0.058, 1.0)
        gb.inputs['Roughness'].default_value = 0.95
    gme = bpy.data.meshes.new("Carriageway")
    gs = 40.0
    gme.from_pydata(
        [(-gs, -gs, 0.0), (gs, -gs, 0.0), (gs, gs, 0.0), (-gs, gs, 0.0)], [], [(0, 1, 2, 3)])
    gme.update()
    gobj = bpy.data.objects.new("Carriageway", gme)
    bpy.context.scene.collection.objects.link(gobj)
    gobj.data.materials.append(ground_mat)

    pv.setup_world(strength=0.50, sun_disc=False, ground_albedo=0.55)
    pv.add_sun(3.0)

    # Cameras. The band runs along X and its profile runs along +Y from the road
    # (y = 0) to the lot (y = 2.5), so the CARRIAGEWAY is at negative y and the lot at
    # positive y.
    #
    #   Plan   - true orthographic top-down, 7 m of frame. The band is 2.5 m deep and
    #            centred at y = 1.25, so 7 m of frame centred there holds the whole
    #            profile with room to see what is on each side of it.
    #   Drive  - 0.55 m up on the carriageway, looking level at the kerb face, so the
    #            ramp is seen edge-on. This is the shot that answers whether the apron
    #            meets the kerb.
    _ortho_top("Cam_Plan", (0.0, 1.25), 3.5)
    _camera("Cam_Drive", (0.0, -4.2, 0.55), (0.0, 1.0, 0.10), lens=45.0)
    # Three-quarter view, which is the one that shows the ramp as a ramp: a top view
    # flattens a 20 mm rise into nothing, so a clean plan cannot distinguish the apron
    # from a painted stripe.
    #
    # Distances chosen off the measured extents - the band is x [-12, 12] and
    # y [0, 2.5] - so the subject fills the frame: from 6.5 m back and 4 m up, a 50 mm
    # lens sees roughly 10 m of the band's 12 m run with the pavement across the
    # middle. Two earlier attempts put the camera inside the band and inside the
    # carriageway respectively, which rendered surfaces with no depth cue at all.
    _camera("Cam_Three4", (5.0, -6.5, 4.0), (0.0, 1.25, 0.06), lens=50.0)

    bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
    print("RESET_BAND_PROFILE_POINTS=%d" % len(BAND_PROFILE))
    print("RESET_BAND_WIDTH_M=%.1f" % BAND_WIDTH_M)
    print("RESET_DRIVEWAY_M=%.1f" % DRIVEWAY_M)
    print("RESET_APRON_Y=%.3f..%.3f  z=%.3f..%.3f" % (
        APRON_ROAD_Y, APRON_LOT_Y, CARRIAGEWAY_Z, DROPPED_KERB_Z))
    print("RESET_SAVED=%s" % OUT_BLEND)
    print("RESET_DONE")


if __name__ == "__main__":
    main()
