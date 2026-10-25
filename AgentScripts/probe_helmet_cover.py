"""Why does growing a helmet not cover more skull? Compare the fit's nearest-normal test with a ray test.

For each skull point above the eyes on the fitted body, report:
  - nearest:  the fit's `_crown_poke` rule - outside if (q - nearest) . normal > 2 mm
  - inward:   how many of those nearest faces have a normal pointing at the head centre (an inner wall / liner)
  - ray:      outside if a ray from the head centre through q, continued outward, hits no helmet face
Then repeats the counts with the helmet scaled about its top by each factor, so the trend with size is visible.

blender -b fitted.blend --python probe_helmet_cover.py -- --garment Police_Helmet_M --body UMA_Human_Male --rig Hips
Reads only; never saves.
"""
import sys
import argparse
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
p = argparse.ArgumentParser()
p.add_argument("--garment", required=True)
p.add_argument("--body", required=True)
p.add_argument("--rig", required=True)
p.add_argument("--scales", default="1.0,1.1,1.2,1.3,1.4")
opts = p.parse_args(argv)


def evaluated_world(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    pts = [obj.matrix_world @ v.co for v in me.vertices]
    polys = [tuple(f.vertices) for f in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


rig = bpy.data.objects[opts.rig]


def bone_world(*names):
    for n in names:
        b = rig.pose.bones.get(n)
        if b is not None:
            return rig.matrix_world @ b.head
    return None


head = bone_world("Head")
eye_l = bone_world("LeftEye", "LeftEyeAdjust")
eye_r = bone_world("RightEye", "RightEyeAdjust")
eye_z = (eye_l.z + eye_r.z) / 2.0 if eye_l and eye_r else head.z + 0.08
body_pts, _ = evaluated_world(bpy.data.objects[opts.body])
skull = [q for q in body_pts if q.z > eye_z and (Vector((q.x, q.y)) - Vector((head.x, head.y))).length < 0.16]
centre = sum(skull, Vector()) / len(skull)
centre.z = eye_z
print("skull points above the eyes: %d, centre %s" % (len(skull), tuple(round(c, 4) for c in centre)))

g_pts, g_polys = evaluated_world(bpy.data.objects[opts.garment])
top = max(p.z for p in g_pts)
gx = sum(p.x for p in g_pts) / len(g_pts)
gy = sum(p.y for p in g_pts) / len(g_pts)
pivot = Vector((gx, gy, top))

for s in [float(x) for x in opts.scales.split(",")]:
    pts = [pivot + (p - pivot) * s for p in g_pts]
    bvh = BVHTree.FromPolygons(pts, g_polys, all_triangles=False)
    near_out = inward = ray_out = 0
    # the fit's own crown zone (`_crown_poke`): skull points above 55% of the helmet's height
    lo = min(p.z for p in pts)
    crown_z = lo + 0.55 * (max(p.z for p in pts) - lo)
    zone = [q for q in skull if q.z >= crown_z]
    for q in zone:
        loc, nor, _i, _d = bvh.find_nearest(q, 0.6)
        if loc is not None and (q - loc).dot(nor) > 0.002:
            near_out += 1
            if nor.dot(centre - loc) > 0.0:
                inward += 1
        d = (q - centre).normalized()
        hit = bvh.ray_cast(q + d * 0.001, d, 0.5)
        if hit[0] is None:
            ray_out += 1
    print("scale x%.2f  crown zone %4d  nearest-rule outside %4d (nearest face points at the head: %4d)"
          "  ray outside %4d" % (s, len(zone), near_out, inward, ray_out))
print("DONE_PROBE")
