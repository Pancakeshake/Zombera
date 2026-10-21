"""Measure how mirror-symmetric a mesh actually is, and about which axis.

WHY THIS IS A MEASUREMENT AND NOT AN ASSUMPTION. Quad Remesher's symmetry setting is a HARD prior: with
`--symmetry X` the remesher assumes the model mirrors about X=0 and will fold a non-symmetric model onto
itself. For a character that is safe (default is X, and every character here is left-right symmetric about
X). For a vehicle the axis is a property of how the asset was modelled, not of what it is - the Sedan in
`Master_with_UMA.blend` runs its LENGTH along X and its WIDTH along Y, which is the opposite of the usual
DCC convention, so guessing from "it's a car" picks the wrong axis and mirrors the front onto the back.

The test is unambiguous and cheap: build a KD-tree of the vertices, and for each vertex measure the
distance to the nearest vertex of its own mirror image. A truly symmetric model reports ~0 on the mirror
axis and a distance comparable to the model's size on the others.

Reported per axis in model units and as a percentage of the model's smallest bounding-box dimension, so
the number means the same thing on a toy-sized asset and a life-sized one.

Usage:
    blender -b --factory-startup --python check-mesh-symmetry.py -- <file.blend> <object> [tolerance]
"""
import sys

import bpy
from mathutils import Vector
from mathutils.kdtree import KDTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <file.blend> <object> [tolerance]")

PATH, NAME = args[0], args[1]
TOL = float(args[2]) if len(args) > 2 else 0.005

bpy.ops.wm.open_mainfile(filepath=PATH)
obj = bpy.data.objects.get(NAME)
if obj is None or obj.type != "MESH":
    raise SystemExit("mesh object %r not found in %s" % (NAME, PATH))

mesh = obj.data
# World space, and measured about the object's own bounding-box CENTRE rather than the origin. An asset
# that is symmetric but parked 3 cm off-centre reports a large error about the origin and a ~0 error about
# its centre, and it is the latter that decides whether the symmetry prior fits.
pts = [obj.matrix_world @ v.co for v in mesh.vertices]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (lo + hi) * 0.5
size = hi - lo
scale = min(size.x, size.y, size.z) or 1.0

print("SYM file=%s object=%s verts=%d" % (PATH, NAME, len(pts)))
print("SYM bounds lo=(%.4f, %.4f, %.4f) hi=(%.4f, %.4f, %.4f) centre=(%.5f, %.5f, %.5f)"
      % (*lo, *hi, *centre))
print("SYM size=(%.4f, %.4f, %.4f)   tolerance=%.5f (%.3f%% of min dimension)"
      % (*size, TOL, TOL / scale * 100.0))

tree = KDTree(len(pts))
for i, p in enumerate(pts):
    tree.insert(p, i)
tree.balance()

for axis, label in enumerate("XYZ"):
    worst = 0.0
    total = 0.0
    within = 0
    for p in pts:
        m = p.copy()
        m[axis] = 2.0 * centre[axis] - p[axis]
        _, _, dist = tree.find(m)
        worst = max(worst, dist)
        total += dist
        if dist <= TOL:
            within += 1
    mean = total / len(pts)
    pct = within / len(pts) * 100.0
    verdict = "SYMMETRIC" if pct >= 99.0 else ("PARTIAL" if pct >= 80.0 else "not symmetric")
    print("SYM axis=%s  within=%6.2f%%  mean=%.5f (%.3f%%)  worst=%.5f (%.3f%%)  -> %s"
          % (label, pct, mean, mean / scale * 100.0, worst, worst / scale * 100.0, verdict))

print("DONE_SYM")
