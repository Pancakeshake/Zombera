"""Visualise the MEASURED kerb cross-section against a real kerb profile.

Every measured number here was read off the built Unity mesh by
AgentScripts/ProbeKerbProfile.cs, NOT inferred from the mesher source - which is
the point, because inferring it is what produced a wrong answer earlier.

THE MEASUREMENT, and what it means:

    u= 0.0000  y=-0.1200   kerb face base
    u= 0.0500  y= 0.0000   grade
    u= 0.1000  y=+0.0878   roll
    u= 1.4678  y=+0.1200   FLAT TOP
    u= 1.5678  y=+0.0878   lot-side roll
    u= 1.6678  y=-0.1200   lot base

  1. The kerb face spans 0.05 of the 1.6678 UV units across the band, i.e. 3%,
     while carrying a 0.12 m rise against the flat top's 0.12 m. So on a texture
     applied with uniform scale the face receives roughly 30x more texel density
     per metre than the top does - the 10 mm transverse joint becomes a vertical
     band about 0.5 m tall, and a stone-size speck on the top becomes a streak.

  2. The profile is SYMMETRIC: the road side and the lot side roll by the same
     0.0878 m from the same -0.12 m base. Nothing in the geometry distinguishes
     "the kerb" from "the back edge of the pavement", so a texture has no edge
     to key its details off either.

  3. There are 7 vertices per cross-section ring, with a single vertex at grade
     and a single vertex at the roll. Seven points cannot represent a chamfer, a
     vertical face AND an arris - so the kerb's crisp features are absent from
     the geometry, and no amount of texture can put them back.

The proposed profile below uses the SAME seven points, repositioned. It costs no
extra vertices and no extra draw calls.

Run:
    blender.exe --background --factory-startup --python scripts/pavement/kerb_diagram.py
"""

import math
import os
import sys

import bpy

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import preview as pv  # noqa: E402

OUT = r"A:\Zombera\artifacts\pavement\preview\kerb-profile.png"

# Scale metres -> scene units so the 1.67 m band fills a 2000 px frame at about
# 1000 px/m, which makes the 6 mm chamfer a visible 6 px feature.
S = 1000.0

# MEASURED from the built mesh after the fix, with the axes the right way round.
#
# The first version of this diagram had them BACKWARDS. `outerRing` is the outward
# offset (road side) and `innerRing` is the block outline (lot side), so the road
# is at u=0 and the lot at u=1.10 - not the other way about. The table now lists
# the ROAD side first, which is where the kerb face is.
#
# (u offset from the road edge, height in metres, what it is)
MEASURED = [
    (0.0000, -0.0400, "road base"),
    (0.0200, 0.1061, "kerb face top - 82.2 deg"),
    (0.0260, 0.1200, "arris/chamfer - 66.6 deg"),
    (0.3000, 0.1200, "flat slab top begins"),
    (2.2000, 0.1200, "flat slab top ends (1.90 m)"),
    (2.2750, 0.1078, "lot roll 9.2 deg"),
    (2.3500, 0.0731, "lot roll 24.8 deg"),
    (2.4250, 0.0212, "lot roll 34.7 deg"),
    (2.5000, -0.0400, "lot base"),
]

FACE_UV_SPAN = MEASURED[2][0] - MEASURED[0][0]
TOP_UV_SPAN = MEASURED[4][0] - MEASURED[3][0]


def _ribbon(name, col, pts, z, mat, width_scene):
    """Draw a (u, height) polyline as a flat ribbon in the XY plane at depth z.

    Offsetting perpendicular to the polyline rather than vertically, because the
    face segment is near-vertical and a vertical offset would collapse it to zero
    width exactly where the arris needs to be read.
    """
    verts = []
    faces = []
    n = len(pts)
    for i, (u, h, _label) in enumerate(pts):
        x, y = u * S, h * S
        # Central-difference tangent, one-sided at the ends.
        if i == 0:
            tx, ty = pts[1][0] * S - x, pts[1][1] * S - y
        elif i == n - 1:
            tx, ty = x - pts[i - 1][0] * S, y - pts[i - 1][1] * S
        else:
            tx = pts[i + 1][0] * S - pts[i - 1][0] * S
            ty = pts[i + 1][1] * S - pts[i - 1][1] * S
        ln = math.hypot(tx, ty) or 1.0
        nx, ny = -ty / ln, tx / ln
        verts.append((x + nx * width_scene, y + ny * width_scene, z))
        verts.append((x - nx * width_scene, y - ny * width_scene, z))

    for i in range(n - 1):
        a, b = i * 2, i * 2 + 1
        c, d = (i + 1) * 2, (i + 1) * 2 + 1
        faces.append((a, c, d, b))

    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.update()
    obj = bpy.data.objects.new(name, me)
    col.objects.link(obj)
    obj.data.materials.append(mat)
    return obj


def _flat_mat(name, rgb, rough=0.6):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    b = mat.node_tree.nodes.get("Principled BSDF")
    if b:
        b.inputs['Base Color'].default_value = (rgb[0], rgb[1], rgb[2], 1.0)
        b.inputs['Roughness'].default_value = rough
    return mat


def _grade_line(col, x0, x1, height, mat, depth):
    me = bpy.data.meshes.new("Grade")
    y = height * S
    me.from_pydata([(x0, y, depth), (x1, y, depth), (x1, y + 3.0, depth), (x0, y + 3.0, depth)],
                   [], [(0, 1, 2, 3)])
    me.update()
    obj = bpy.data.objects.new("Grade", me)
    col.objects.link(obj)
    obj.data.materials.append(mat)
    return obj


def main():
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    pv.clear_scene()

    sc = bpy.context.scene
    available = [e.identifier for e in sc.render.bl_rna.properties['engine'].enum_items]
    for c in ('CYCLES', 'BLENDER_EEVEE_NEXT', 'BLENDER_EEVEE'):
        if c in available:
            sc.render.engine = c
            break
    sc.cycles.samples = 32
    sc.cycles.device = 'CPU'
    sc.render.resolution_x = 2000
    sc.render.resolution_y = 900
    sc.view_settings.view_transform = 'Standard'

    col = bpy.data.collections.new("KerbDiagram")
    sc.collection.children.link(col)

    mat_m = _flat_mat("M_Measured", (0.82, 0.26, 0.18))
    mat_g = _flat_mat("M_Grade", (0.55, 0.56, 0.58), rough=0.9)

    _ribbon("KerbSection", col, MEASURED, 0.0, mat_m, 9.0)

    # Grade lines at 0 and at the 0.12 m pavement height, so both profiles are
    # read against the two levels the game actually uses.
    _grade_line(col, -40.0, 1780.0, 0.0, mat_g, 20.0)
    _grade_line(col, -40.0, 1780.0, 0.12, mat_g, 20.0)

    pv.setup_world(strength=0.5, sun_disc=False, ground_albedo=0.5)
    pv.add_sun(strength=3.0, elevation_deg=60.0, azimuth_deg=200.0)

    # ORTHOGRAPHIC, straight down the Z axis: this is a cross-section drawing, so
    # perspective would foreshorten the far end of the band and make the kerb
    # and the lot edge look like different sizes when they are identical.
    cam_data = bpy.data.cameras.new("Cam")
    cam_data.type = 'ORTHO'
    # The band is now 2.5 m across, i.e. 2500 scene units, so the frame is scaled
    # to it rather than to the old 1.7 m reading. A cross-section that runs off
    # the edge of its own diagram is worse than no diagram.
    cam_data.ortho_scale = 2900.0
    cam = bpy.data.objects.new("Cam", cam_data)
    sc.collection.objects.link(cam)
    cam.location = (1250.0, 0.0, 900.0)
    cam.rotation_euler = (0.0, 0.0, 0.0)
    sc.camera = cam

    sc.render.filepath = OUT
    bpy.ops.render.render(write_still=True)

    print("KERB_FACE_UV_SPAN=%.4f TOP_UV_SPAN=%.4f RATIO=%.0fx"
          % (FACE_UV_SPAN, TOP_UV_SPAN, TOP_UV_SPAN / FACE_UV_SPAN))
    print("KERB_WRITTEN=%s exists=%s" % (OUT, os.path.isfile(OUT)))
    print("KERB_DIAGRAM_DONE")


if __name__ == "__main__":
    main()
