import bpy, re, os
from mathutils import Vector
from mathutils.bvhtree import BVHTree

TXT = r"A:\Zombera\clothes-fit\markers\body-landmarks.txt"
original = {}
for line in open(TXT, encoding="utf-8"):
    m = re.match(r"\s+(B_\w+)\s+bone \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)\s+-> skin \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", line)
    if m:
        original[m.group(1)] = Vector((float(m.group(5)), float(m.group(6)), float(m.group(7))))

body = bpy.data.objects["UMA_Human_Male"]
dg = bpy.context.evaluated_depsgraph_get()
me = body.evaluated_get(dg).to_mesh()
verts = [body.matrix_world @ v.co for v in me.vertices]
polys = [list(p.vertices) for p in me.polygons]
tree = BVHTree.FromPolygons(verts, polys, all_triangles=False)

print("%-16s %-26s %-26s %-8s %s" % ("marker", "now", "built", "moved", "offset from skin"))
rows = []
for obj in sorted((o for o in bpy.data.objects if o.name.startswith("B_")), key=lambda o: o.name):
    now = obj.location.copy()
    was = original.get(obj.name)
    delta = (now - was) if was else Vector()
    loc, nor, idx, dist = tree.find_nearest(now)
    rows.append((delta.length, obj.name, now, was, dist))
for dist_moved, name, now, was, skin_dist in sorted(rows, reverse=True):
    print("%-16s (%6.3f,%6.3f,%6.3f)  (%6.3f,%6.3f,%6.3f)  %6.3f  %6.3f" % (
        name, now.x, now.y, now.z, was.x, was.y, was.z, dist_moved, skin_dist))
