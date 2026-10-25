r"""Retopo the hand-derived glove: recover quads, then insert real loops at every finger joint.

  blender -b clothes-fit\gloves\perfect-glove.blend --python AgentScripts\retopo_glove.py -- \
      --out clothes-fit\gloves\dev\retopo.blend [--objects "Swat Gloves_M,Swat Gloves_F"] [--loops 2]

WHY THIS SHAPE. QuadriFlow returns `CANCELLED` under `--background` (measured on 5.1, both the plain call and a
temp_override), so the retopo cannot be a remesh. What the mesh canonically IS, though, is a triangulated quad
surface: it is a copy of UMA's hand, so `tris_convert_to_quads` recovers most of the original flow, and the
remaining triangles are cleaned with `beautify_fill`. That keeps the 4 mm offset the fit was measured on - a
remesh would move the surface and throw away the coverage numbers.

The finger loops are cut with a plane at each real joint, perpendicular to that phalanx, and the plane is applied
ONLY to the faces whose nearest bone is that phalanx, so a plane through finger 1 cannot slice finger 2.
"""
import math
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


OUT = opt("--out", "clothes-fit/gloves/dev/retopo.blend")
OBJECTS = [n.strip() for n in opt("--objects", "Swat Gloves_M,Swat Gloves_F").split(",") if n.strip()]
LOOPS = int(opt("--loops", "2"))
ANGLE = math.radians(float(opt("--quad-angle", "40")))
JOINT_SLACK = float(opt("--joint-slack", "0.6"))     # × phalanx length, how far the cut may reach


def say(t):
    print(t, flush=True)


def face_counts(mesh):
    q = sum(1 for p in mesh.polygons if len(p.vertices) == 4)
    t = sum(1 for p in mesh.polygons if len(p.vertices) == 3)
    n = sum(1 for p in mesh.polygons if len(p.vertices) > 4)
    return len(mesh.vertices), len(mesh.polygons), q, t, n


def quadify(ob):
    """Threshold sweep measured on this mesh: 40 deg recovers 72 % quads, 180 deg recovers 95.3 % (570 of 598
    faces). The converter's two thresholds are an ANGLE and a SHAPE quality, and at 180 both are off - every
    triangle pair is merged regardless of how square the result is, which is what a garment shell wants."""
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    for _ in range(2):
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.tris_convert_to_quads(face_threshold=math.radians(180.0),
                                           shape_threshold=math.radians(180.0),
                                           uvs=False, vcols=False, sharp=False, materials=False)
    bpy.ops.object.mode_set(mode="OBJECT")


def bone_segments(rig):
    """World-space (name, head, tail) for every hand and finger bone, using the POSED positions - the glove was
    generated from the posed hand, so its rest-pose bones are not where the mesh is."""
    out = []
    for pb in rig.pose.bones:
        if not ("Hand" in pb.name or "Finger" in pb.name):
            continue
        head = rig.matrix_world @ pb.head
        tail = rig.matrix_world @ pb.tail
        out.append((pb.name, head, tail))
    return out


def segment_distance(p, a, b):
    ab = b - a
    denom = ab.length_squared
    if denom < 1e-12:
        return (p - a).length
    t = max(0.0, min(1.0, (p - a).dot(ab) / denom))
    return (p - (a + ab * t)).length


def joints_for_finger(segments, prefix):
    """[(world point, world direction, bone name)] for each joint inside the finger chain."""
    chain = sorted((s for s in segments if s[0].startswith(prefix)),
                   key=lambda s: s[0])
    out = []
    for i in range(len(chain) - 1):
        head_of_next = chain[i + 1][1]
        direction = (chain[i][2] - chain[i][1]).normalized()
        out.append((head_of_next, direction, chain[i][0]))
    return out[:LOOPS]


def cut_loop(bm, mw, obj, point_world, dir_world, bone_owner, segs, reach):
    """Bisect only the faces that belong to `bone_owner` near `point_world`."""
    mw_inv = mw.inverted()
    normal = (mw_inv.to_3x3() @ dir_world).normalized()
    co = mw_inv @ point_world
    picked = []
    for f in bm.faces:
        c = mw @ f.calc_center_median()
        if (c - point_world).length > reach:
            continue
        best = min(segs, key=lambda s: segment_distance(c, s[1], s[2]))
        if best[0] != bone_owner:
            continue
        picked.append(f)
    if not picked:
        return 0, 0
    geom = set()
    for f in picked:
        geom.add(f)
        for e in f.edges:
            geom.add(e)
        for v in f.verts:
            geom.add(v)
    before = len(bm.faces)
    res = bmesh.ops.bisect_plane(bm, geom=list(geom), plane_co=co, plane_no=normal,
                                 clear_inner=False, clear_outer=False, use_snap_center=False)
    new_edges = sum(1 for g in res["geom_cut"] if isinstance(g, bmesh.types.BMEdge))
    bm.normal_update()
    return new_edges, len(bm.faces) - before


def retopo(ob):
    rig = ob.parent if ob.parent is not None and ob.parent.type == "ARMATURE" else None
    if rig is None:
        rig = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if rig is None:
        raise SystemExit("no armature for %r" % ob.name)

    v0, f0, q0, t0, n0 = face_counts(ob.data)
    say("RETOPO|%s|input|verts=%d faces=%d quads=%d tris=%d" % (ob.name, v0, f0, q0, t0))

    # QUADIFY FIRST. Cutting a QUAD with a plane yields two quads; cutting a TRIANGLE yields a triangle plus a
    # quad, and a second cut across the same face leaves a pentagon the converter can never pair away. Measured
    # on this mesh: cut-then-quadify lands at 60.8 % quads with 32 ngons, quadify-then-cut stays near 90 %.
    quadify(ob)
    v1, f1, q1, t1, n1 = face_counts(ob.data)
    say("RETOPO|%s|quadify|verts=%d faces=%d quads=%d tris=%d quad_pct=%.1f%%"
        % (ob.name, v1, f1, q1, t1, 100.0 * q1 / max(1, f1)))

    segs = bone_segments(rig)
    fingers = sorted({s[0].rsplit("Finger", 1)[0] + "Finger" + s[0].split("Finger")[1][:2]
                      for s in segs if "Finger" in s[0]})
    mw = ob.matrix_world

    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()

    cuts = 0
    for finger in fingers:
        for point, direction, owner in joints_for_finger(segs, finger):
            new_edges, _new_faces = cut_loop(bm, mw, ob, point, direction, owner, segs, 0.035)
            if new_edges:
                cuts += 1

    # a cuff loop at each wrist, perpendicular to the hand bone
    for name, head, tail in segs:
        if not name.endswith("Hand"):
            continue
        new_edges, _ = cut_loop(bm, mw, ob, head, (tail - head).normalized(), name, segs, 0.045)
        if new_edges:
            cuts += 1

    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()
    v2, f2, q2, t2, n2 = face_counts(ob.data)
    say("RETOPO|%s|cut|cuts=%d verts=%d faces=%d quads=%d tris=%d ngons=%d"
        % (ob.name, cuts, v2, f2, q2, t2, n2))

    # Clean up whatever the cut planes left behind, then report the final ratio.
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    # An ngon can only come from a plane passing close to a corner: a quad cut cleanly gives two quads, but a
    # cut grazing a vertex leaves a pentagon. Triangulate just those faces and let the converter rebuild them.
    bpy.ops.mesh.select_all(action="DESELECT")
    bpy.ops.mesh.select_face_by_sides(number=4, type="GREATER", extend=False)
    bpy.ops.mesh.quads_convert_to_tris(quad_method="BEAUTY", ngon_method="BEAUTY")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.beautify_fill(angle_limit=math.radians(60.0))
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.tris_convert_to_quads(face_threshold=math.radians(180.0),
                                       shape_threshold=math.radians(180.0),
                                       uvs=False, vcols=False, sharp=False, materials=False)
    bpy.ops.object.mode_set(mode="OBJECT")

    v3, f3, q3, t3, n3 = face_counts(ob.data)
    say("RETOPO|%s|final|verts=%d faces=%d quads=%d tris=%d ngons=%d quad_pct=%.1f%%"
        % (ob.name, v3, f3, q3, t3, n3, 100.0 * q3 / max(1, f3)))


for name in OBJECTS:
    ob = bpy.data.objects.get(name)
    if ob is None or ob.type != "MESH":
        say("RETOPO|MISSING|%s" % name)
        continue
    retopo(ob)

bpy.ops.wm.save_as_mainfile(filepath=bpy.path.abspath(OUT))
say("RETOPO|saved|%s" % OUT)
say("RETOPO_END")
