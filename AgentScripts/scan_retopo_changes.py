import bpy, re
from mathutils import Vector
from mathutils.bvhtree import BVHTree

TXT = r"A:\Zombera\clothes-fit\markers\retopo-landmarks.txt"
was = {}
for line in open(TXT, encoding="utf-8"):
    m = re.match(r"\s+(\w+)\s+\(\s*([-\d.]+),\s*([-\d.]+),\s*([-\d.]+)\)", line)
    if m:
        was[m.group(1)] = Vector((float(m.group(2)), float(m.group(3)), float(m.group(4))))

obj = bpy.data.objects["Swat Armour"]
pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
polys = [list(p.vertices) for p in obj.data.polygons]
tree = BVHTree.FromPolygons(pts, polys, all_triangles=False)

now = {o.name: o.location.copy() for o in bpy.data.objects if o.name in was}
print("markers in file: %d ; recorded: %d" % (len(now), len(was)))
missing = sorted(set(was) - set(now))
extra = sorted({o.name for o in bpy.data.objects if o.type == "MESH" and o.name.startswith(("hem", "neck", "shoulder", "upper", "lower", "elbow", "forearm", "wrist", "chest", "armpit", "pelvis"))} - set(was))
print("missing:", missing)
print("extra:", extra)
print()
print("%-14s %-8s %-24s %-24s %s" % ("marker", "moved", "now", "built", "offset from cloth"))
rows = []
for name, p in now.items():
    d = (p - was[name]).length
    _loc, _n, _i, dist = tree.find_nearest(p)
    rows.append((d, name, p, was[name], dist))
for d, name, p, o, dist in sorted(rows, reverse=True):
    print("%-14s %7.4f  (%7.4f,%7.4f,%7.4f)  (%7.4f,%7.4f,%7.4f)  %6.4f" % (name, d, p.x, p.y, p.z, o.x, o.y, o.z, dist))
