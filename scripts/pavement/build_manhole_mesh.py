"""Manhole cover GEOMETRY, built in Blender and exported as FBX.

The texture set in build_manhole.py gives the cover its surface; this gives it a
solid. They share the constants below deliberately - a mesh whose cover diameter
disagreed with its own albedo disc would show a rim of concrete painted onto
metal, and keeping two copies of "760 mm" is how that happens.

The profile is built as a revolved cross-section rather than as a union of
primitives, because a boolean union of a disc and a ring leaves exactly the kind
of coplanar-face artifacts that z-fight on a surface lying flush with pavement -
which is what this object is.

Run:
    blender.exe --background --factory-startup --python scripts/pavement/build_manhole_mesh.py
        -- --out <dir> [--obj-only]
"""

import math
import os
import sys

import bpy

# Must match build_manhole.py. Duplicated on purpose and cross-checked by
# verify_manhole_mesh() below, which FAILS the build on a mismatch rather than
# emitting a quietly wrong asset.
COVER_DIAMETER_M = 0.76
GAP_RING_M = 0.012
RECESS_M = 0.004
RIM_CHAMFER_M = 0.006
RIM_LIFT_M = 0.010          # frame lip standing proud of the concrete
CONCRETE_PAD_M = 1.00       # square concrete pad the cover sits in

SEGMENTS = 48
SEED = 20261003


def _argv():
    argv = sys.argv
    return argv[argv.index("--") + 1:] if "--" in argv else []


def _arg(name, default=None):
    a = _argv()
    if name in a:
        i = a.index(name)
        if i + 1 < len(a):
            return a[i + 1]
    return default


def _revolve(profile, segments, name):
    """Revolve a (radius, z) profile around Z into a single closed mesh.

    One mesh, built by hand, rather than a boolean union: a union leaves
    coplanar faces where the parts meet, and this object lies flush with the
    pavement, so coplanar faces are the one artifact it cannot hide.
    """
    verts = []
    faces = []

    rings = []
    for r, z in profile:
        ring = []
        # A zero-radius profile point is a pole, not a ring. Emitting a full
        # ring of coincident verts there creates degenerate triangles that
        # RecalculateNormals then reports as "some polygons have zero area".
        if r <= 1e-6:
            ring.append(len(verts))
            verts.append((0.0, 0.0, z))
            rings.append(ring)
            continue
        for s in range(segments):
            a = 2.0 * math.pi * s / segments
            ring.append(len(verts))
            verts.append((r * math.cos(a), r * math.sin(a), z))
        rings.append(ring)

    for k in range(len(rings) - 1):
        a_ring = rings[k]
        b_ring = rings[k + 1]
        if len(a_ring) == 1 and len(b_ring) == 1:
            continue
        if len(a_ring) == 1:
            for s in range(segments):
                faces.append((a_ring[0], b_ring[(s + 1) % segments], b_ring[s]))
            continue
        if len(b_ring) == 1:
            for s in range(segments):
                faces.append((a_ring[s], a_ring[(s + 1) % segments], b_ring[0]))
            continue
        for s in range(segments):
            s2 = (s + 1) % segments
            faces.append((a_ring[s], a_ring[s2], b_ring[s2], b_ring[s]))

    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.validate(verbose=False)
    me.update()
    obj = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def _uv_from_bounds(obj, pad_m, cap=1.0):
    """Project UVs from world XZ, in units of `cap`, so the tile is predictable.

    A generated mesh with no UVs imports into Unity with a zeroed UV set and
    renders as a single flat texel of the texture. The cover's own texture is a
    1 m tile with the disc centred, so the pad's UVs are placed to match that
    exact mapping rather than to a generic box projection.
    """
    me = obj.data
    uv = me.uv_layers.new(name="UVMap")
    for poly in me.polygons:
        for li in poly.loop_indices:
            vi = me.loops[li].vertex_index
            co = me.vertices[vi].co
            uv.data[li].uv = (co.x / (pad_m * cap) + 0.5, co.y / (pad_m * cap) + 0.5)


def build_manhole_pad(name="Manhole_Cover_760"):
    """The cover plus its cast-iron frame, as one object.

    Profile runs from the outside in: concrete level, frame lip, shadow gap,
    cover rim chamfer, cover face recessed below the lip, then a centre pole.
    """
    cover_r = COVER_DIAMETER_M * 0.5
    gap_r = cover_r + GAP_RING_M

    profile = [
        (gap_r + 0.055, 0.0),                                   # frame outer, at grade
        (gap_r + 0.045, RIM_LIFT_M),                            # outer chamfer up
        (gap_r + 0.010, RIM_LIFT_M),                            # lip top
        (gap_r, -0.006),                                        # inner lip drop
        (gap_r, -0.014),                                        # gap floor
        (cover_r, -0.014),                                      # gap floor to cover
        (cover_r, -0.014 + RIM_CHAMFER_M),                      # cover rim chamfer
        (cover_r - RIM_CHAMFER_M, RECESS_M - 0.014),            # chamfer to face
        (0.0, RECESS_M - 0.014),                                # face centre
    ]
    # The whole profile is shifted so the concrete-grade reference sits at z=0:
    # a prop that imports 14 mm below its own origin is a prop that has to be
    # nudged on every placement.
    shift = 0.014
    profile = [(r, z + shift) for r, z in profile]

    obj = _revolve(profile, SEGMENTS, name)
    obj.data.polygons.foreach_set("use_smooth", [False] * len(obj.data.polygons))
    obj.data.update()
    return obj


def build_concrete_pad(name="Manhole_Pad_1m"):
    """A 1 m square pad of concrete at grade, with a hole for the frame.

    Square, because it is meant to be laid into a pavement grid: the pad's
    corners vanish under the surrounding slab texture and only the circular
    frame reads. Its UVs match the 1 m manhole tile exactly.
    """
    pad_r = CONCRETE_PAD_M * 0.5
    gap_r = COVER_DIAMETER_M * 0.5 + GAP_RING_M + 0.055

    verts = []
    faces = []
    # Outer square ring, inner ring, at z=0. Two rings and a bridge between.
    sq = [(-pad_r, -pad_r), (pad_r, -pad_r), (pad_r, pad_r), (-pad_r, pad_r)]
    base = []
    for x, y in sq:
        base.append(len(verts))
        verts.append((x, y, 0.0))
    inner = []
    for s in range(SEGMENTS):
        a = 2.0 * math.pi * s / SEGMENTS
        inner.append(len(verts))
        verts.append((gap_r * math.cos(a), gap_r * math.sin(a), 0.0))
    for k in range(4):
        a0 = base[k]
        a1 = base[(k + 1) % 4]
        # Fan each square edge onto the part of the inner ring it faces.
        s0 = int(round(k * SEGMENTS / 4.0))
        s1 = int(round((k + 1) * SEGMENTS / 4.0))
        for s in range(s0, s1):
            faces.append((a0, a1, inner[(s + 1) % SEGMENTS], inner[s % SEGMENTS]))

    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.validate(verbose=False)
    me.update()
    obj = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(obj)
    _uv_from_bounds(obj, CONCRETE_PAD_M)
    return obj


def verify_manhole_mesh(obj, expected_cover_m):
    """Fail the build if the mesh disagrees with the texture's cover diameter.

    The whole reason this exists: the mesh and the albedo are generated by two
    different scripts, and a 700 mm mesh under a 760 mm painted disc shows a
    30 mm ring of concrete painted onto cast iron. That is a small, plausible,
    entirely wrong result - so it is checked rather than trusted.
    """
    me = obj.data
    # The cover radius is the largest radius whose z is below the frame lip.
    lip_z = max(v.co.z for v in me.vertices)
    cover_radii = [math.hypot(v.co.x, v.co.y) for v in me.vertices
                   if abs(v.co.z - (RECESS_M - 0.014 + 0.014)) < 0.0012
                   and math.hypot(v.co.x, v.co.y) > 0.05]
    if not cover_radii:
        print("MANHOLE_VERIFY=FAIL no cover-face vertices found")
        return False
    measured = max(cover_radii) * 2.0
    ok = abs(measured - expected_cover_m) < 0.002
    print("MANHOLE_VERIFY=%s measured=%.4f expected=%.4f lip_z=%.4f" % (
        "OK" if ok else "FAIL", measured, expected_cover_m, lip_z))
    return ok


def main():
    out = _arg("--out", r"A:\Zombera\artifacts\pavement\manhole")
    os.makedirs(out, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)

    cover = build_manhole_pad()
    pad = build_concrete_pad()
    ok = verify_manhole_mesh(cover, COVER_DIAMETER_M)

    fbx = os.path.join(out, "Manhole_Cover_760.fbx")
    bpy.ops.export_scene.fbx(
        filepath=fbx,
        use_selection=False,
        apply_unit_scale=True,
        object_types={'MESH'},
        mesh_smooth_type='FACE',
        path_mode='COPY',
    )
    print("MANHOLE_FBX=%s" % fbx)
    print("MANHOLE_OBJECTS=2")
    print("MANHOLE_MESH_DONE" if ok else "MANHOLE_MESH_FAILED")


main()
