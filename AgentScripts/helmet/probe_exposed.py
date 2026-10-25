"""Where exactly does the head sit outside the helmet, and where does the helmet enter the body?

    blender -b clothes-fit/helmet/case.blend --python AgentScripts/helmet/probe_exposed.py -- --tag M

Read-only. Prints exposed body points and penetrating helmet points in the HEAD's own frame, so the
same numbers can be compared between the male and the female (whose rigs sit in different world frames).
"""

import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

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


def pts_of(obj):
    mw = obj.matrix_world
    return [mw @ v.co for v in obj.data.vertices], [tuple(p.vertices) for p in obj.data.polygons]


body_pts, body_polys = pts_of(body)
helmet_pts, helmet_polys = pts_of(helmet)
body_bvh = BVHTree.FromPolygons([tuple(q) for q in body_pts], body_polys, all_triangles=False)
helmet_bvh = BVHTree.FromPolygons([tuple(q) for q in helmet_pts], helmet_polys, all_triangles=False)

mw = rig.matrix_world
bones = rig.data.bones
head_h = mw @ bones["Head"].head_local
head_t = mw @ bones["Head"].tail_local
eye_l = mw @ bones["LeftEye"].head_local
eye_r = mw @ bones["RightEye"].head_local
up = (head_t - head_h).normalized()
right = (eye_l - eye_r).normalized()
right = (right - up * right.dot(up)).normalized()
forward = right.cross(up).normalized()
origin = head_h + up * 0.10


def local(p):
    d = p - origin
    return d.dot(right), d.dot(forward), d.dot(up)


def signed(bvh, p):
    loc, nor, _i, _d = bvh.find_nearest(p, 1.0)
    if loc is None:
        return None, None
    return (p - loc).dot(nor), (p - loc).length


skull = [q for q in body_pts if q.z >= head_h.z]
helmet_e = [local(q) for q in helmet_pts]
print("FRAME origin %s right %s forward %s up %s"
      % (tuple(round(v, 3) for v in origin), tuple(round(v, 3) for v in right),
         tuple(round(v, 3) for v in forward), tuple(round(v, 3) for v in up)))
print("HELMET local x %.4f..%.4f  y %.4f..%.4f  z %.4f..%.4f"
      % (min(q[0] for q in helmet_e), max(q[0] for q in helmet_e),
         min(q[1] for q in helmet_e), max(q[1] for q in helmet_e),
         min(q[2] for q in helmet_e), max(q[2] for q in helmet_e)))
head_points = [local(q) for q in skull]
print("SKULL  local x %.4f..%.4f  y %.4f..%.4f  z %.4f..%.4f"
      % (min(q[0] for q in head_points), max(q[0] for q in head_points),
         min(q[1] for q in head_points), max(q[1] for q in head_points),
         min(q[2] for q in head_points), max(q[2] for q in head_points)))

# Exposed: body skull points outside the helmet by > 2 mm. Group them into sectors so a handful of
# rim points does not look like a scalp hole.
rows = []
for q in skull:
    d, dist = signed(helmet_bvh, q)
    if d is not None and d > 0.002:
        x, y, z = local(q)
        rows.append((d, dist, x, y, z, q))
rows.sort(reverse=True)
print("EXPOSED %d of %d skull points" % (len(rows), len(skull)))
for sector, test in (
        ("top", lambda x, y, z: z > 0.18),
        ("upper-front", lambda x, y, z: y > 0.02 and 0.06 < z <= 0.18),
        ("upper-back", lambda x, y, z: y < -0.02 and 0.06 < z <= 0.18),
        ("side", lambda x, y, z: abs(x) > 0.08 and 0.0 < z <= 0.18),
        ("lower", lambda x, y, z: z <= 0.06)):
    sel = [r for r in rows if test(r[2], r[3], r[4])]
    if sel:
        print("  sector %-11s n=%3d  worst %.4f  x %+.3f..%+.3f  y %+.3f..%+.3f  z %+.3f..%+.3f"
              % (sector, len(sel), sel[0][0], min(r[2] for r in sel), max(r[2] for r in sel),
                 min(r[3] for r in sel), max(r[3] for r in sel),
                 min(r[4] for r in sel), max(r[4] for r in sel)))
for r in rows[:12]:
    print("  EXPOSED d %.4f nearest %.4f local (%+.3f,%+.3f,%+.3f)" % r[:5])

# Penetrating: helmet points inside the body by > 2 mm, in the same frame.
inner = []
for q in helmet_pts:
    d, dist = signed(body_bvh, q)
    if d is not None and d < -0.002:
        x, y, z = local(q)
        inner.append((d, dist, x, y, z, q))
inner.sort()
print("HELMET INSIDE BODY %d of %d" % (len(inner), len(helmet_pts)))
for r in inner[:12]:
    print("  INSIDE d %.4f nearest %.4f local (%+.3f,%+.3f,%+.3f)" % r[:5])
