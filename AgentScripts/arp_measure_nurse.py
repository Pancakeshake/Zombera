"""Measure the Nurse mesh: bounds, orientation, symmetry, and pose guess.

Foreground, read-only. Answers the question ARP's detector depends on: is this mesh upright,
facing -Y or +Y, and are the arms out (T-pose) or down (A-pose)?
"""
import bpy
from mathutils import Vector

bpy.ops.wm.open_mainfile(filepath=r"D:\Downloads\Weapons.blend")

nurse = bpy.data.objects["Nurse"]
mesh = nurse.data

# World-space bounds.
lo = Vector((1e18,) * 3)
hi = Vector((-1e18,) * 3)
for corner in nurse.bound_box:
    w = nurse.matrix_world @ Vector(corner)
    for i in range(3):
        lo[i] = min(lo[i], w[i])
        hi[i] = max(hi[i], w[i])

size = hi - lo
print("BOUNDS_MIN", tuple(round(v, 4) for v in lo))
print("BOUNDS_MAX", tuple(round(v, 4) for v in hi))
print("SIZE  X=%.4f  Y=%.4f  Z=%.4f" % (size.x, size.y, size.z))
print("HEIGHT_METRES %.4f" % size.z)
print("MATRIX_WORLD", [tuple(round(v, 4) for v in row) for row in nurse.matrix_world])

# Where is the geometric centre in X? A humanoid should straddle X=0 (mirror symmetry).
print("X_CENTRE %.4f  (should be ~0 for a symmetric humanoid)" % ((lo.x + hi.x) * 0.5))

# Slice the mesh by height to find the arm span: hands sit high, feet low.
verts = [nurse.matrix_world @ v.co for v in mesh.vertices]
ztotal = size.z
bands = 10
print("\nHEIGHT BAND PROFILE (fraction of height -> X extent, Y extent, vert count)")
for b in range(bands):
    z0 = lo.z + ztotal * b / bands
    z1 = lo.z + ztotal * (b + 1) / bands
    sel = [v for v in verts if z0 <= v.z < z1]
    if not sel:
        print("  band %d  z=%.3f..%.3f  EMPTY" % (b, z0, z1))
        continue
    xs = [v.x for v in sel]
    ys = [v.y for v in sel]
    print("  band %d  z=%.3f..%.3f  n=%4d  xSpan=%.3f (%.3f..%.3f)  ySpan=%.3f (%.3f..%.3f)"
          % (b, z0, z1, len(sel), max(xs) - min(xs), min(xs), max(xs),
             max(ys) - min(ys), min(ys), max(ys)))

# Pose guess: compare the widest X span in the upper body to the shoulder region.
upper = [v for v in verts if v.z > lo.z + ztotal * 0.7]
if upper:
    uxs = [v.x for v in upper]
    print("\nUPPER_BODY_ASPAN %.4f  (T-pose if close to height, A-pose if much narrower)" % (max(uxs) - min(uxs)))

# Facing direction: the face/nose should protrude. Look at the head band's Y extent vs torso.
print("\nFACING_HINT: compare head Y-centre to hip Y-centre")
for label, frac in (("head", 0.90), ("chest", 0.70), ("hip", 0.50)):
    z = lo.z + ztotal * frac
    sel = [v for v in verts if abs(v.z - z) < ztotal * 0.03]
    if sel:
        ys = [v.y for v in sel]
        print("  %-6s z=%.3f  yCentre=%.4f  yMin=%.4f yMax=%.4f" % (label, z, sum(ys) / len(ys), min(ys), max(ys)))

# Loose geometry check - ARP needs a connected-ish body, not scattered parts.
print("\nMESH_STATS verts=%d edges=%d polys=%d" % (len(mesh.vertices), len(mesh.edges), len(mesh.polygons)))
print("HAS_SHAPEKEYS", bool(mesh.shape_keys))
print("UV_LAYERS", [uv.name for uv in mesh.uv_layers])
print("DONE_MEASURE")
