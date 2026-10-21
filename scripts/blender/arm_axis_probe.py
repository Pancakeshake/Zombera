"""Map the arm/hand from the mesh by X slice - where is the limb, really?

The marker seeds for this character kept landing on the skirt because every attempt assumed where the arm
is. This stops assuming: it slices the mesh by |X| and reports the Z range at each slice. The torso ends
where the slices stop spanning a wide Z range and start spanning a narrow one - the arm. The far end of
those narrow slices is the hand.

Usage: blender -b --factory-startup --python arm_axis_probe.py -- <blend> <mesh> [rig]
"""
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <blend> <mesh> [rig]")
SRC, MESH_NAME = args[0], args[1]

bpy.ops.wm.open_mainfile(filepath=SRC)
mesh = bpy.data.objects.get(MESH_NAME)
pts = [mesh.matrix_world @ v.co for v in mesh.data.vertices]
xs = [p.x for p in pts]
print("MESH %r verts=%d  X %.3f..%.3f  Z %.3f..%.3f"
      % (mesh.name, len(pts), min(xs), max(xs),
         min(p.z for p in pts), max(p.z for p in pts)))

# Positive-X half only, sliced by |X|.
SLICES = 14
xmax = max(abs(x) for x in xs)
print("|X| slices (x0..x1 : vertex count, Z range, mean Y) - a limb shows as a NARROW Z band:")
for i in range(SLICES):
    a = xmax * i / SLICES
    b = xmax * (i + 1) / SLICES
    sel = [p for p in pts if a <= abs(p.x) < b]
    if not sel:
        print("   %5.3f..%5.3f  (empty)" % (a, b))
        continue
    zs = [p.z for p in sel]
    ys = [p.y for p in sel]
    print("   %5.3f..%5.3f  n=%-4d  Z %6.3f..%6.3f (span %.3f)  meanY %6.3f"
          % (a, b, len(sel), min(zs), max(zs), max(zs) - min(zs), sum(ys) / len(ys)))

# Where does the geometry stop being torso? The widest slice is the skirt/hip; the arm is the outer,
# Z-narrow region.
print("OUTERMOST 5%% of vertices by |X| (these must be the hand):")
outer = sorted(pts, key=lambda p: -abs(p.x))[:max(5, len(pts) // 20)]
zs = [p.z for p in outer]
ys = [p.y for p in outer]
xs2 = [p.x for p in outer]
print("   n=%d  X %.3f..%.3f  Z %.3f..%.3f  meanY %.3f"
      % (len(outer), min(abs(x) for x in xs2), max(abs(x) for x in xs2),
         min(zs), max(zs), sum(ys) / len(ys)))
print("   centroid=(%.3f, %.3f, %.3f)"
      % (sum(xs2) / len(xs2), sum(ys) / len(ys), sum(zs) / len(zs)))

# Same for the negative side, to confirm symmetry.
print("DONE_ARM_PROBE")
