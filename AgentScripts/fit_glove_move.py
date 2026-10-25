import json, math
from mathutils import Vector, Matrix

a = json.load(open(r"A:\Zombera\clothes-fit\glove124-stages\01-Swat_Gloves_M-placer.json", encoding="utf-8"))
b = json.load(open(r"A:\Zombera\clothes-fit\glove-src\moved-right.json", encoding="utf-8"))
right = [i for i, p in enumerate(a["points"]) if p[0] > 0]
pa = [Vector(a["points"][i]) for i in right]
pb = [Vector(p) for p in b["points"]]

def frame(p0, p1, p2):
    x = (p1 - p0).normalized()
    y = (p1 - p0).cross(p2 - p0).normalized()
    z = x.cross(y)
    return Matrix((x, y, z)).transposed()

# three far-apart, non-collinear vertices
n = len(pa)
i0, i1, i2 = 0, n // 3, 2 * n // 3
Fa = frame(pa[i0], pa[i1], pa[i2])
Fb = frame(pb[i0], pb[i1], pb[i2])
R = Fb @ Fa.inverted()
loc, rot, scale = R.to_4x4().decompose()
axis, angle = rot.to_axis_angle()
print("ROTATION %.2f deg about (%.3f, %.3f, %.3f)   scale %.4f" % (math.degrees(angle), axis.x, axis.y, axis.z, scale.x))
shift = (pb[i0] - R @ pa[i0])
print("Then TRANSLATION %.4f %.4f %.4f" % (shift.x, shift.y, shift.z))
worst = 0.0
for u, v in zip(pa, pb):
    d = ((R @ u) + shift - v).length
    if d > worst:
        worst = d
print("RIGID FIT residual: worst %.5f m over %d verts" % (worst, len(pa)))