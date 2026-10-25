"""Diagnose the in-memory closure of the helmet shell: what got filled, is the result solid, and
which body points read as outside at the current fit.

    blender -b clothes-fit/helmet/case.blend --python AgentScripts/helmet/probe_closed.py -- --tag M
"""

import bmesh
import bpy
import sys
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\AgentScripts\helmet")
import helmet_geom as hg  # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
tag = "M"
if "--tag" in args:
    tag = args[args.index("--tag") + 1]

BODY = "UMA_Human_Male" if tag == "M" else "UMA_Human_Female"
HELMET = "Swat Helmet_%s" % tag
RIG = "Hips" if tag == "M" else "Hips_Female"
body = bpy.data.objects[BODY]
helmet = bpy.data.objects[HELMET]
rig = bpy.data.objects[RIG]
for pose_bone in rig.pose.bones:
    pose_bone.matrix_basis.identity()
bpy.context.view_layer.update()

frame = hg.head_frame(rig)
body_pts, body_polys = hg.mesh_points(body)

bm = bmesh.new()
bm.from_mesh(helmet.data)
bm.edges.ensure_lookup_table()
boundary0 = [e for e in bm.edges if len(e.link_faces) == 1]
print("OPEN boundary edges %d" % len(boundary0))

# Fill and re-check.
bmesh.ops.holes_fill(bm, edges=boundary0, sides=0)
bm.edges.ensure_lookup_table()
left = [e for e in bm.edges if len(e.link_faces) == 1]
print("AFTER holes_fill boundary %d" % len(left))
if left:
    bmesh.ops.triangle_fill(bm, use_beauty=True, use_dissolve=False, edges=left)
    bm.edges.ensure_lookup_table()
    left2 = [e for e in bm.edges if len(e.link_faces) == 1]
    print("AFTER triangle_fill boundary %d" % len(left2))
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
print("AFTER fill faces %d volume %.3f" % (len(bm.faces), bm.calc_volume(signed=True)))
big = [f for f in bm.faces if len(f.verts) > 8]
print("CAP candidates faces>8 verts %d sizes %s" % (len(big), sorted((len(f.verts) for f in big), reverse=True)[:10]))
bm.verts.index_update()
bm.faces.index_update()
mw = helmet.matrix_world
pts = [mw @ v.co for v in bm.verts]
polys = [tuple(v.index for v in f.verts) for f in bm.faces]
bm.free()
bvh = hg.BVHTree.FromPolygons([tuple(q) for q in pts], polys, all_triangles=False, epsilon=0.0)

# Probe points: head centre, 10 cm above the helmet, 10 cm in front of the face, and the body points.
o = frame["origin"]
for label, q in (("head-centre", o),
                 ("above", o + frame["up"] * 0.30),
                 ("front", o + frame["forward"] * 0.30),
                 ("back", o - frame["forward"] * 0.30),
                 ("side", o + frame["right"] * 0.30)):
    print("SIGNED %-12s %+.4f" % (label, hg.signed(bvh, q)))

body_local = [hg.local_point(q, frame) for q in body_pts]
must = [i for i, q in enumerate(body_local)
        if q.z >= -0.015 and abs(q.x) <= 0.125 and -0.11 <= q.y <= 0.18]
rows = []
for i in must:
    d = hg.signed(bvh, body_pts[i])
    if d is not None and d > 0.002:
        q = body_local[i]
        rows.append((d, q.x, q.y, q.z, i))
rows.sort(reverse=True)
print("OUTSIDE %d of %d" % (len(rows), len(must)))
for r in rows[:15]:
    print("  OUT d %.4f local (%+.3f,%+.3f,%+.3f) bodyidx %d" % r)
