"""How far is the cloth from the body inside a region, and where is its deepest point?

A pocket under the arm and a tight seam look the same in a full-body render. This prints, for the garment vertices
inside a box: how many there are, the distance to the body at each, and the deepest point by name - so "the shirt
must bridge further up" becomes a number and a coordinate rather than an impression.

    blender -b <blend> --python AgentScripts\\probe_region.py -- \
        --object "Swat Armour_M" --body UMA_Human_Male \
        --box 0.12,0.30,-0.12,0.12,1.35,1.60
"""

import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []

name, body_name, box_text = "", "", ""
i = 0
while i < len(tail):
    if tail[i] == "--object" and i + 1 < len(tail):
        name = tail[i + 1]
        i += 2
    elif tail[i] == "--body" and i + 1 < len(tail):
        body_name = tail[i + 1]
        i += 2
    elif tail[i] == "--box" and i + 1 < len(tail):
        box_text = tail[i + 1]
        i += 2
    else:
        i += 1

obj = bpy.data.objects.get(name)
body = bpy.data.objects.get(body_name)
if obj is None or body is None:
    raise SystemExit("need a mesh --object and a mesh --body")

bpy.context.view_layer.update()

bverts, btris = [], []
matrix = body.matrix_world
bverts.extend(matrix @ v.co for v in body.data.vertices)
for poly in body.data.polygons:
    indices = list(poly.vertices)
    for k in range(1, len(indices) - 1):
        btris.append((indices[0], indices[k], indices[k + 1]))
tree = BVHTree.FromPolygons(bverts, btris, all_triangles=True)

values = [float(part) for part in box_text.split(",")] if box_text else None
if values is None:
    low = Vector((-1e6, -1e6, -1e6))
    high = Vector((1e6, 1e6, 1e6))
else:
    # "--box x_min,x_max,y_min,y_max,z_min,z_max"; repeated per side by passing the mirrored x range.
    low = Vector((values[0], values[2], values[4]))
    high = Vector((values[1], values[3], values[5]))

inside = []
for vertex in obj.data.vertices:
    p = obj.matrix_world @ vertex.co
    if not (low.x <= p.x <= high.x and low.y <= p.y <= high.y and low.z <= p.z <= high.z):
        continue
    loc, nor, _index, dist = tree.find_nearest(p, 0.60)
    if loc is None:
        continue
    inside.append((dist, p, (p - loc).dot(nor)))

if not inside:
    print("REGION %s empty: no vertex inside the box" % name, flush=True)
    raise SystemExit(0)

inside.sort(reverse=True)
distances = [row[0] for row in inside]
print("REGION object=%s body=%s verts=%d nearest=%.4f median=%.4f farthest=%.4f m"
      % (name, body_name, len(inside), distances[-1], distances[len(distances) // 2], distances[0]),
      flush=True)
for dist, p, side in inside[:8]:
    print("REGION_DEEP dist=%.4f m at (%.3f, %.3f, %.3f) side=%+.4f"
          % (dist, p.x, p.y, p.z, side), flush=True)
zs = [p.z for _d, p, _s in inside]
print("REGION_Z z %.3f..%.3f  (lowest cloth in the box is the fold's floor)" % (min(zs), max(zs)), flush=True)
print("REGION_DONE", flush=True)
