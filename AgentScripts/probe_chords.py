"""WHICH faces of a garment are inside the body, and which PIECE do they belong to?

The `no body through the cloth` check counts face centres inside the body and reports the deepest one, which on the
SWAT armour has read 0.0686 m in every build since the check was added - through a placer correction of +134 mm, a
hem re-seat, a sleeve reorder and two conform passes. A number that does not move is not a placement or a conform
problem, so this locates it: the faces, their depth, and the connected piece they sit on.

A garment face can be inside while all three of its corners are outside, which is why this samples centres - the
same primitive the gate uses.

    blender -b <fitted.blend> --python AgentScripts\\probe_chords.py -- --object "Swat Armour_M" --body UMA_Human_Male
"""

import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []

object_name, body_name, limit = "", "", 10
i = 0
while i < len(tail):
    if tail[i] == "--object" and i + 1 < len(tail):
        object_name = tail[i + 1]
        i += 2
    elif tail[i] == "--body" and i + 1 < len(tail):
        body_name = tail[i + 1]
        i += 2
    elif tail[i] == "--limit" and i + 1 < len(tail):
        limit = int(tail[i + 1])
        i += 2
    else:
        i += 1

if not object_name or not body_name:
    raise SystemExit("--object <garment> --body <body> are required")

dg = bpy.context.evaluated_depsgraph_get()
bpy.context.view_layer.update()

body = bpy.data.objects[body_name]
bev = body.evaluated_get(dg)
bm = bev.to_mesh()
bmw = bev.matrix_world
bverts = [bmw @ v.co for v in bm.vertices]
bm.calc_loop_triangles()
btris = [tuple(t.vertices) for t in bm.loop_triangles]
tree = BVHTree.FromPolygons([tuple(p) for p in bverts], btris, all_triangles=True)
bev.to_mesh_clear()

garment = bpy.data.objects[object_name]
gev = garment.evaluated_get(dg)
gm = gev.to_mesh()
gmw = gev.matrix_world
gverts = [gmw @ v.co for v in gm.vertices]
faces = [tuple(p.vertices) for p in gm.polygons]

parent = list(range(len(gm.vertices)))


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


for face in faces:
    for k in range(1, len(face)):
        ra, rb = find(face[0]), find(face[k])
        if ra != rb:
            parent[rb] = ra
sizes = {}
for v in range(len(gm.vertices)):
    sizes[find(v)] = sizes.get(find(v), 0) + 1
gev.to_mesh_clear()

hits = []
for face in faces:
    centre = sum((gverts[i] for i in face), Vector()) / len(face)
    loc, nor, _idx, _dist = tree.find_nearest(centre, 1.0)
    if loc is None:
        continue
    signed = (centre - loc).dot(nor)
    if signed < -0.002:
        hits.append((-signed, centre, find(face[0])))

hits.sort(key=lambda row: -row[0])
print("CHORDS %s on %s: %d of %d faces inside (%.2f%%), deepest %.4f m"
      % (object_name, body_name, len(hits), len(faces), 100.0 * len(hits) / max(1, len(faces)),
         hits[0][0] if hits else 0.0), flush=True)
for depth, centre, root in hits[:limit]:
    print("   depth %.4f m at (%.3f, %.3f, %.3f)  piece=%d verts=%d"
          % (depth, centre.x, centre.y, centre.z, root, sizes.get(root, 0)), flush=True)
if hits:
    by_piece = {}
    for depth, _c, root in hits:
        by_piece.setdefault(root, []).append(depth)
    print("   by piece: %s" % ", ".join("piece%d(verts=%d): %d face(s), worst %.4f"
                                        % (root, sizes.get(root, 0), len(v), v[0])
                                        for root, v in sorted(by_piece.items(),
                                                              key=lambda kv: -len(kv[1]))), flush=True)
print("CHORDS_DONE", flush=True)
