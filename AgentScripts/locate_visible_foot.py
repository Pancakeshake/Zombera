"""Locate exactly which pixels in a boot side render are BODY, by re-casting the render camera's rays.

The pink sliver is small; guessing its world position from the image is unreliable. This reproduces the
`render_object_sheet.py` side camera for one object and prints an ASCII map of what the first ray hit is,
so the visible body faces can be named and targeted.

  blender --background <fitted.blend> --python AgentScripts/locate_visible_foot.py -- \
      --body UMA_Human_Male --boots "Swat Boots_M" --u0 240 --u1 400 --v0 600 --v1 740
"""

import argparse
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\scripts\blender")

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--boots", default="Swat Boots_M")
p.add_argument("--u0", type=int, default=240)
p.add_argument("--u1", type=int, default=400)
p.add_argument("--v0", type=int, default=600)
p.add_argument("--v1", type=int, default=740)
p.add_argument("--res", type=int, default=900)
p.add_argument("--pad", type=float, default=1.18)
opts = p.parse_args(args)


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


boots = bpy.data.objects[opts.boots]
pts = world_points(boots)
xs = [q.x for q in pts]
ys = [q.y for q in pts]
zs = [q.z for q in pts]
centre = Vector(((min(xs) + max(xs)) / 2.0, (min(ys) + max(ys)) / 2.0, (min(zs) + max(zs)) / 2.0))
size = Vector((max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)))
d = Vector((-1.0, 0.0, 0.0))
scale = 2.0 * max(size.y / 2.0, size.z / 2.0) * opts.pad
origin = centre + d * 6.0
# Camera at -X looking +X, up +Z: screen right is -Y. Deriving this from the object matrix needs a
# depsgraph update; the render camera is orthographic and axis-aligned, so state it directly.
right = Vector((0.0, -1.0, 0.0))
up = Vector((0.0, 0.0, 1.0))
view = Vector((1.0, 0.0, 0.0))
dg = bpy.context.evaluated_depsgraph_get()
print("CAM centre=(%.4f, %.4f, %.4f) size=(%.4f, %.4f, %.4f) ortho=%.4f"
      % (centre.x, centre.y, centre.z, size.x, size.y, size.z, scale))

rows = []
for v in range(opts.v0, opts.v1, 6):
    row = ""
    for u in range(opts.u0, opts.u1, 6):
        p_world = (origin
                   + right * ((u / float(opts.res)) - 0.5) * scale
                   + up * (0.5 - (v / float(opts.res))) * scale)
        hit = bpy.context.scene.ray_cast(dg, p_world, view, distance=20.0)
        name = hit[4].name if hit[0] and hit[4] is not None else ""
        if name == opts.body:
            row += "B"
            rows.append((u, v, hit[1].copy(), hit[4].name))
        elif name == opts.boots:
            row += "."
        elif name:
            row += name[0].lower()
        else:
            row += " "
    print("MAP %4d |%s|" % (v, row))

print("BODY_HITS %d" % len(rows))
for u, v, loc, name in rows[:20]:
    print("  pixel(%d,%d) world=(%+.4f, %+.4f, %+.4f) %s" % (u, v, loc.x, loc.y, loc.z, name))
