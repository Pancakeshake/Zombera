"""How many pieces is a garment made of, and which boundary loops belong to which piece?

WHY THIS DECIDES THE FIX. "The cloth must bridge further up under the arm" has two entirely different repairs:
if the sleeve is CONTINUOUS with the torso, the armpit cloth is a fold and can be moved; if it is a SEPARATE
TUBE whose inboard rim is an open boundary, no amount of moving closes the opening - the rim has to be brought
over the torso instead.

A garment's boundary loops alone cannot answer it: a sewn rim and a coat-hanger-shaped open rim look the same in
a loop table. Connectivity can, so this counts components and lists each one's own loops.

    blender -b <blend> --python AgentScripts\\probe_pieces.py -- --object "Swat Armour_M"
"""

import sys

import bpy
from mathutils import Vector

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []

name = ""
i = 0
while i < len(tail):
    if tail[i] == "--object" and i + 1 < len(tail):
        name = tail[i + 1]
        i += 2
    else:
        i += 1

obj = bpy.data.objects.get(name)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh object %r" % name)

bpy.context.view_layer.update()
mesh = obj.data
matrix = obj.matrix_world
points = [matrix @ v.co for v in mesh.vertices]

# Union-find over the faces' shared vertices: a shell is one component, and two pieces that merely touch are two.
parent = list(range(len(points)))


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


def union(a, b):
    ra, rb = find(a), find(b)
    if ra != rb:
        parent[rb] = ra


for poly in mesh.polygons:
    indices = list(poly.vertices)
    for k in range(1, len(indices)):
        union(indices[0], indices[k])

groups = {}
for index in range(len(points)):
    groups.setdefault(find(index), []).append(index)

edge_use = {}
for poly in mesh.polygons:
    indices = list(poly.vertices)
    for k in range(len(indices)):
        a, b = indices[k], indices[(k + 1) % len(indices)]
        key = (a, b) if a < b else (b, a)
        edge_use[key] = edge_use.get(key, 0) + 1
boundary = [key for key, count in edge_use.items() if count == 1]

print("PIECES object=%s verts=%d faces=%d components=%d boundary_edges=%d"
      % (name, len(points), len(mesh.polygons), len(groups), len(boundary)), flush=True)
for order, (root, indices) in enumerate(sorted(groups.items(), key=lambda row: -len(row[1]))):
    member = set(indices)
    own = sum(1 for a, b in boundary if a in member)
    xs = [points[i].x for i in indices]
    ys = [points[i].y for i in indices]
    zs = [points[i].z for i in indices]
    print("PIECE %d verts=%-5d boundary_edges=%-4d x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
          % (order, len(indices), own, min(xs), max(xs), min(ys), max(ys), min(zs), max(zs)), flush=True)
    if own:
        # the loops of THIS piece, so an open rim can be told from an unsewn seam by where it runs
        neighbours = {}
        for a, b in boundary:
            if a in member:
                neighbours.setdefault(a, []).append(b)
                neighbours.setdefault(b, []).append(a)
        seen, loops = set(), []
        for start in sorted(neighbours):
            if start in seen:
                continue
            loop, previous, current = [start], None, start
            seen.add(start)
            while True:
                options = [v for v in neighbours[current] if v != previous]
                if not options:
                    break
                step = options[0]
                if step == start or step in seen:
                    break
                loop.append(step)
                seen.add(step)
                previous, current = current, step
            if len(loop) >= 3:
                loops.append(loop)
        for k, loop in enumerate(sorted(loops, key=len, reverse=True)[:6]):
            perimeter = sum((points[loop[a]] - points[loop[(a + 1) % len(loop)]]).length
                            for a in range(len(loop)))
            centre = sum((points[i] for i in loop), Vector()) / len(loop)
            print("  LOOP %d.%-2d edges=%-4d perimeter=%.4f centre=(%.3f, %.3f, %.3f)"
                  % (order, k, len(loop), perimeter, centre.x, centre.y, centre.z), flush=True)

print("PIECES_DONE", flush=True)
