"""Measure how much ATLAS AREA each body region owns, and how it is laid out.

Answers the practical question behind "can we author a new shirt in Blender": a texture swap needs the
garment to own a contiguous, reasonably sized patch of UV space. If the shirt is spread across a hundred
tiny islands scattered through the atlas, a new texture cannot be authored without re-unwrapping; if it
sits in one or two large islands, it can.

Also reports island count and size DISTRIBUTION per region, because the average hides the problem - a
region can average 400 px per island while its largest island is 40 px, and that is not paintable.

Run:
  blender --background <rigged.blend> --python <this> [-- --object NAME --atlas WxH]
"""

import sys

import bpy
import numpy as np

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(flag, default=None):
    return args[args.index(flag) + 1] if flag in args else default


obj_name = opt("--object")
atlas_w = int(opt("--atlas-w", "2048"))
atlas_h = int(opt("--atlas-h", "2048"))

LEG_BONES = {"LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase",
             "RightUpLeg", "RightLeg", "RightFoot", "RightToeBase", "Hips"}
ARM_BONES = {"LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand",
             "RightShoulder", "RightArm", "RightForeArm", "RightHand"}
HEAD_BONES = {"Head", "head_end", "headfront", "neck"}
SKIN_ARM_BONES = {"LeftHand", "RightHand", "LeftForeArm", "RightForeArm"}

obj = bpy.data.objects.get(obj_name) if obj_name else None
if obj is None:
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    obj = meshes[0]
me = obj.data
arm = obj.find_armature()
head = arm.data.bones["Head"]
head_head = head.head_local.copy()
up = (head.tail_local - head_head).normalized()
fwd = head.matrix_local.to_3x3() @ __import__("mathutils").Vector((0.0, 1.0, 0.0))

region_of_vert = []
for v in me.vertices:
    best, bw = None, 0.0
    for g in v.groups:
        if g.weight > bw:
            bw, best = g.weight, obj.vertex_groups[g.group].name
    if best in HEAD_BONES or best is None:
        off = v.co - head_head
        along, forward = off.dot(up), off.dot(fwd)
        is_hair = (along > 0.045) and not (forward > 0.035 and along < 0.075)
        region_of_vert.append("hair" if is_hair else "head")
    elif best in SKIN_ARM_BONES:
        region_of_vert.append("arm_skin")
    elif best in ARM_BONES:
        region_of_vert.append("arm_cloth")
    elif best in LEG_BONES:
        region_of_vert.append("legs")
    else:
        region_of_vert.append("other")

print("=" * 88)
print(f"MESH {obj.name!r}  verts={len(me.vertices)} polys={len(me.polygons)}  atlas={atlas_w}x{atlas_h}")
print("=" * 88)

uv_layer = me.uv_layers.active
uv = np.empty(len(me.loops) * 2, dtype=np.float32)
uv_layer.data.foreach_get("uv", uv)
uv = uv.reshape(-1, 2)

loop_start = np.empty(len(me.polygons), dtype=np.int32)
loop_total = np.empty(len(me.polygons), dtype=np.int32)
me.polygons.foreach_get("loop_start", loop_start)
me.polygons.foreach_get("loop_total", loop_total)

# UV area per polygon, attributed to the region of its first vertex.
area_px = {r: 0.0 for r in set(region_of_vert)}
polys_per_region = {r: 0 for r in set(region_of_vert)}
# Bounding box per region, to see whether a region is one clean block or scattered.
bbox = {r: [1e9, 1e9, -1e9, -1e9] for r in set(region_of_vert)}

for pi in range(len(me.polygons)):
    s, n = loop_start[pi], loop_total[pi]
    if n < 3:
        continue
    pts = uv[s:s + n]
    # Shoelace area in UV units, then scaled to atlas pixels.
    x, y = pts[:, 0], pts[:, 1]
    a = 0.5 * abs(float(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1))))
    r = region_of_vert[me.loops[s].vertex_index]
    area_px[r] += a * atlas_w * atlas_h
    polys_per_region[r] += 1
    b = bbox[r]
    b[0] = min(b[0], float(x.min()))
    b[1] = min(b[1], float(y.min()))
    b[2] = max(b[2], float(x.max()))
    b[3] = max(b[3], float(y.max()))

total = sum(area_px.values())
print(f"{'region':12s} {'polys':>6s} {'UV area px':>12s} {'% of mesh UV':>13s}  "
      f"{'u range':>15s} {'v range':>15s}")
for r in sorted(area_px, key=lambda k: -area_px[k]):
    b = bbox[r]
    print(f"{r:12s} {polys_per_region[r]:6d} {area_px[r]:12.0f} "
          f"{100.0 * area_px[r] / total:12.1f}%  "
          f"[{b[0]:.3f},{b[2]:.3f}] [{b[1]:.3f},{b[3]:.3f}]")

print()
print(f"total UV area = {total:.0f} px  ({100.0 * total / (atlas_w * atlas_h):.1f}% of the atlas)")

# Count UV islands per region using edge adjacency in UV space.
print()
print("UV ISLANDS PER REGION (edge-adjacent loops sharing a UV position)")
n_loops = len(me.loops)
parent = list(range(n_loops))


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


for e in me.edges:
    # Find the loops that use this edge, via polygons.
    pass

# Simpler and sufficient: group polygons whose shared vertices have matching UVs.
uv_key = {}
for li in range(n_loops):
    key = (round(float(uv[li][0]), 4), round(float(uv[li][1]), 4))
    uv_key.setdefault(key, []).append(li)
for key, loops in uv_key.items():
    for other in loops[1:]:
        ra, rb = find(loops[0]), find(other)
        if ra != rb:
            parent[rb] = ra

island_region = {}
for pi in range(len(me.polygons)):
    s = loop_start[pi]
    r = region_of_vert[me.loops[s].vertex_index]
    root = find(s)
    island_region.setdefault((r, root), 0)
    island_region[(r, root)] += 1

from collections import defaultdict
per = defaultdict(list)
for (r, root), npoly in island_region.items():
    per[r].append(npoly)

for r in sorted(per, key=lambda k: -sum(per[k])):
    sizes = sorted(per[r], reverse=True)
    print(f"  {r:12s} islands={len(sizes):4d}  largest={sizes[0]:4d} polys  "
          f"top5={sizes[:5]}  median={sizes[len(sizes)//2]}")
