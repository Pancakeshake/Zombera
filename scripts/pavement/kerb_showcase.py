"""The kerb section and the driveway apron, as real Blender geometry.

WHY THIS FILE EXISTS. The kerb profile and the crossing apron were implemented in
C# - RoadMeshBuilder.KerbSection.cs and the sweep in RoadMeshBuilder.BeveledBand.cs
- so regenerating the texture pack could not possibly show them. A Blender file
built from texture atlases has no idea a Unity mesher changed. This builds the
SAME section from the SAME numbers that were measured off the Unity mesh, so the
Blender scene and the game agree by construction rather than by coincidence.

The numbers below are copied from a live measurement of the built band, not from
the source:

    straight section, road side to lot side
        (0.0000, -0.0400)  road base            (buried below grade)
        (0.0200, +0.1061)  top of the kerb face
        (0.0260, +0.1200)  arris, onto the top
        (0.3000, +0.1200)  flat slab top begins
        (2.2000, +0.1200)  flat slab top ends   (1.900 m)
        (2.2750, +0.1078)  lot roll
        (2.3500, +0.0731)
        (2.4250, +0.0212)
        (2.5000, -0.0400)  lot base

    crossing, at the centre of a driveway
        road side drops to +0.0200 (flush with the driveway)
        crown and lot side stay at +0.1200

The section is drawn with its width along X and its LENGTH along Y, and repeated
as a short run so it reads as pavement rather than as an extruded diagram. The
road side is the LOW-X edge, which is also where the kerb face is.
"""

import math
import os
import sys

import bpy

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import preview as pv  # noqa: E402

TEX_SIDEWALK = r"A:\Zombera\artifacts\pavement\textures\sidewalk"
PREFIX_SIDEWALK = "T_Pavement_Slab"
TILE_M = 2.0

# (metres from the road edge, height in metres) - the straight section.
PROFILE_STRAIGHT = [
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

ROAD_EDGE_DROP_M = 0.1000   # road side falls this far at a crossing centre
GRADE_HOLD_M = 0.60         # the lot side holds full height for this width
APRON_WIDTH_M = 0.30        # full drop is reached this far in from the road

RUN_LENGTH_M = 8.0          # how long a drawn run is
CROSS_CENTRE_M = 4.0        # where the driveway crossing sits along it


def _resample(profile, per_segment=5):
    """Densify a profile so a per-vertex drop can blend smoothly along it.

    The measured profile has nine points, and the crossing's fall is a function of
    distance from the road edge - so nine points would make the blend a nine-step
    staircase. Densifying is what turns it into the smooth transverse fall the
    mesher actually produces.
    """
    out = []
    for i in range(len(profile) - 1):
        a, b = profile[i], profile[i + 1]
        for k in range(per_segment):
            t = k / float(per_segment)
            out.append((a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t))
    out.append(profile[-1])
    return out


def _dip_blend(from_road_m):
    """1 = no drop at all, 0 = the crossing's full drop. Mirrors the C# helper."""
    apron = from_road_m - APRON_WIDTH_M
    if apron <= 0.0:
        return 0.0
    span = max(GRADE_HOLD_M - APRON_WIDTH_M, 0.01)
    return min(1.0, apron / span)


def _crossing_factor(along_m, centre_m, half_len_m):
    """The raised cosine the mesher uses along the street, 0 outside the crossing."""
    d = abs(along_m - centre_m)
    if d >= half_len_m:
        return 0.0
    u = (along_m - (centre_m - half_len_m)) / (2.0 * half_len_m)
    return 0.5 * (1.0 - math.cos(u * 2.0 * math.pi))


def build_run(name, col, profile, with_crossing, mat, tile=TILE_M):
    """Sweep a profile along Y into a pavement run, dipping at the crossing.

    The mesh is built with an explicit vertex grid rather than by extruding, so
    every vertex knows both its distance from the road edge (which sets the dip)
    and its position along the run (which sets the crossing factor).
    """
    prof = _resample(profile)
    n_across = len(prof)
    n_along = 33
    half_cross = 4.5   # the crossing's half length along the street

    verts = []
    uvs = []
    faces = []
    for j in range(n_along):
        y = RUN_LENGTH_M * j / float(n_along - 1)
        factor = _crossing_factor(y, CROSS_CENTRE_M, half_cross) if with_crossing else 0.0
        for i in range(n_across):
            x, z = prof[i]
            blend = _dip_blend(x)
            # Same rule as the mesher: the drop is the full fall scaled by
            # (1 - blend), and blend reaches 1 at the lot edge so nothing there
            # moves at all.
            z -= ROAD_EDGE_DROP_M * (1.0 - blend) * factor
            verts.append((x, y, z))
            uvs.append((x / tile, y / tile))

    for j in range(n_along - 1):
        for i in range(n_across - 1):
            a = j * n_across + i
            b = a + 1
            c = a + n_across + 1
            d = a + n_across
            faces.append((a, b, c, d))

    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.update()

    # UVs in world metres, matching the material's scale so the Blender view and
    # the game show the same texel density.
    uv = me.uv_layers.new(name="UVMap")
    for loop in me.loops:
        uv.data[loop.index].uv = uvs[loop.vertex_index]

    obj = bpy.data.objects.new(name, me)
    col.objects.link(obj)
    obj.data.materials.append(mat)
    return obj


def _surface(name, col, x0, x1, z, mat):
    """A flat reference surface at a known grade, so the runs are not floating.

    Without these the kerb renders as a slab hanging in space and the one thing it
    exists to show - how far it stands above the carriageway - is unreadable. The
    grades are the model's own: the carriageway at 0, the lot at the pavement top.
    """
    verts = [(x0, -1.0, z), (x1, -1.0, z), (x1, RUN_LENGTH_M + 1.0, z), (x0, RUN_LENGTH_M + 1.0, z)]
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], [(0, 1, 2, 3)])
    me.update()
    uv = me.uv_layers.new(name="UVMap")
    for loop in me.loops:
        co = me.vertices[loop.vertex_index].co
        uv.data[loop.index].uv = (co.x / TILE_M, co.y / TILE_M)
    obj = bpy.data.objects.new(name, me)
    col.objects.link(obj)
    obj.data.materials.append(mat)
    return obj


def build_labels(col, mat):
    """Name the edges, so the picture cannot be read the wrong way round.

    Laid FLAT on the ground like paint rather than stood up, and rotated so the
    text reads from the camera side. The first version stood them upright and they
    rendered mirrored, because a face seen from behind shows mirrored text - so a
    label meant to remove ambiguity was itself ambiguous.
    """
    def label(text, x, y, z):
        curve = bpy.data.curves.new(text, type='FONT')
        curve.body = text
        curve.size = 0.20
        curve.align_x = 'CENTER'
        obj = bpy.data.objects.new(text, curve)
        col.objects.link(obj)
        obj.location = (x, y, z)
        # Flat on the ground (X rotation 90) and turned to read along +X.
        obj.rotation_euler = (math.radians(90.0), 0.0, math.radians(-90.0))
        obj.data.materials.append(mat)
        return obj

    label("ROAD", 0.0, 1.0, 0.012)
    label("LOT", 2.5, 1.0, 0.132)
    label("KERB FACE", 0.55, 3.2, 0.012)
    label("APRON ->", 0.55, 6.4, 0.012)


def _plain_mat(name, rgb, rough):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    b = mat.node_tree.nodes.get("Principled BSDF")
    if b:
        b.inputs['Base Color'].default_value = (rgb[0], rgb[1], rgb[2], 1.0)
        b.inputs['Roughness'].default_value = rough
    return mat


def build_kerb_showcase():
    """A collection holding the two runs and their labels."""
    col = bpy.data.collections.get("Kerb")
    if col is not None:
        for o in list(col.objects):
            bpy.data.objects.remove(o, do_unlink=True)
        bpy.data.collections.remove(col)
    col = bpy.data.collections.new("Kerb")
    bpy.context.scene.collection.children.link(col)

    mat = pv.build_material("M_KerbShowcase", TEX_SIDEWALK, PREFIX_SIDEWALK, TILE_M)

    # Grades, from the model: carriageway at 0, lot at the pavement top. Drawn
    # BEFORE the runs so they read as the ground the kerb stands on.
    #
    # PLAIN greys, not the pavement material. Texturing them was tried first and
    # it buried the subject: the kerb is a 0.16 m step, and a busy concrete texture
    # on the plane either side of it is far more contrast than the step itself, so
    # the eye reads the texture and not the section. A neutral carriageway makes
    # the kerb the only detailed thing in frame.
    road_mat = _plain_mat("M_GradeRoad", (0.16, 0.16, 0.17), 0.75)
    lot_mat = _plain_mat("M_GradeLot", (0.30, 0.295, 0.285), 0.85)
    _surface("Grade_Road", col, -2.6, 0.0, 0.0, road_mat)
    _surface("Grade_Lot", col, 2.5, 6.4, 0.120, lot_mat)

    straight = build_run("Kerb_StraightSection", col, PROFILE_STRAIGHT, False, mat)
    crossing = build_run("Kerb_DrivewayApron", col, PROFILE_STRAIGHT, True, mat)

    # Side by side across X, so both are visible from one camera at a shallow
    # angle - which is the only angle at which a kerb reads as a kerb.
    straight.location = (0.0, 0.0, 0.0)
    crossing.location = (3.2, 0.0, 0.0)

    label_mat = bpy.data.materials.new("M_Label")
    label_mat.use_nodes = True
    b = label_mat.node_tree.nodes.get("Principled BSDF")
    if b:
        b.inputs['Base Color'].default_value = (0.95, 0.70, 0.10, 1.0)
        b.inputs['Roughness'].default_value = 0.8
    # Labels only on the straight run; they name the orientation, which is shared.
    build_labels(col, label_mat)
    return col


def main():
    col = build_kerb_showcase()
    print("KERB_OBJECTS=%d" % len(col.objects))
    print("KERB_STRAIGHT_TOP_M=%.4f" % max(z for _, z in PROFILE_STRAIGHT))
    print("KERB_FACE_RISE_M=%.4f" % (PROFILE_STRAIGHT[1][1] - PROFILE_STRAIGHT[0][1]))
    print("KERB_FLAT_SPAN_M=%.4f" % (PROFILE_STRAIGHT[4][0] - PROFILE_STRAIGHT[3][0]))
    print("KERB_SHOWCASE_DONE")


if __name__ == "__main__":
    main()
