"""Is any part of the foot actually visible through the boot, and where?

The fit's own enclosure test casts a ray outward from the FOOT'S HORIZONTAL CENTRE. In a concave
arch notch the boot can be met behind the foot vertex, so the test says covered while a camera sees
skin. This probe casts rays outward from each foot vertex in many directions and reports the ones
that escape the boot, plus the signed distance of the boot's own lower wall to the body.

  blender --background <fitted.blend> --python AgentScripts/probe_boot_visibility.py -- \
      --body UMA_Human_Male --boots "Swat Boots_M"

Read-only.
"""

import argparse
import math
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as eq  # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--boots", default="Swat Boots_M")
p.add_argument("--rays", type=int, default=48)
p.add_argument("--tag", default="M")
opts = p.parse_args(args)


def world(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(ply.vertices) for ply in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


body = bpy.data.objects[opts.body]
rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None
L = eq.measure_body(body, rig)
boots = bpy.data.objects[opts.boots]
boot_pts, boot_polys = world(boots)
boot_bvh = BVHTree.FromPolygons(boot_pts, boot_polys, all_triangles=False)
body_pts, body_polys = world(body)
body_bvh = BVHTree.FromPolygons(body_pts, body_polys, all_triangles=False)

# lower wall of the boot vs the body: negative = boot surface inside the body
wall = []
for q in boot_pts:
    if q.z < 0.02 or q.z > 0.15:
        continue
    loc, nor, _i, _d = body_bvh.find_nearest(q, 0.35)
    if loc is None:
        continue
    wall.append((q - loc).dot(nor))
wall.sort()
print("WALL %s  lower-wall verts=%d  min=%+.4f  p05=%+.4f  p50=%+.4f  inside_2mm=%d"
      % (opts.tag, len(wall), wall[0], wall[int(0.05 * (len(wall) - 1))],
         wall[len(wall) // 2], sum(1 for d in wall if d < -0.002)))

escapes = []
for tag in ("L", "R"):
    foot = L["foot"].get(tag)
    if foot is None:
        continue
    centre = Vector((sum(q.x for q in foot["points"]) / len(foot["points"]),
                     sum(q.y for q in foot["points"]) / len(foot["points"]), 0.0))
    for q in foot["points"]:
        if q.z < 0.01 or q.z > 0.14:
            continue
        for k in range(opts.rays):
            a = 2.0 * math.pi * k / opts.rays
            d = Vector((math.cos(a), math.sin(a), 0.0))
            origin = Vector((q.x, q.y, q.z)) + d * 0.0015
            hit = boot_bvh.ray_cast(origin, d, 0.35)[0]
            if hit is None:
                escapes.append((q, d, tag))
                break

print("VISIBLE %s  foot_verts_with_an_escape=%d" % (opts.tag, len(escapes)))
by_tag = {}
for q, d, tag in escapes:
    by_tag.setdefault(tag, []).append((q, d))
for tag, rows in sorted(by_tag.items()):
    print("  side %s  %d vertex(es)" % (tag, len(rows)))
    for q, d in rows[:12]:
        print("    q=(%+.4f, %+.4f, %+.4f)  escape=(%+.2f, %+.2f)"
              % (q.x, q.y, q.z, d.x, d.y))
