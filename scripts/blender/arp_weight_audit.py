"""Locate the mis-weighted region precisely: which vertices carry arm weights on the body axis.

The bind diagnosis showed the worst deviations are at 59-71% of body height with x near 0 - the midline,
where no arm geometry exists - yet those vertices are dominated by forearm_stretch / arm_stretch. This
separates genuinely-arm vertices from body vertices that merely sit near the arms, so a correction can
target only the latter.

Usage: blender -b --factory-startup --python arp_weight_audit.py -- <file.blend> <object> [max_x]
"""
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, OBJ_NAME = args[0], args[1]
MAX_X = float(args[2]) if len(args) > 2 else 0.25

bpy.ops.wm.open_mainfile(filepath=SRC)
body = bpy.data.objects.get(OBJ_NAME)
rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")

ARM_TOKENS = ("forearm", "arm_stretch", "arm_twist", "hand", "shoulder", "upperarm", "clavicle")

pts = [body.matrix_world @ v.co for v in body.data.vertices]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
height = hi.z - lo.z

# The real arm span, from geometry that is unambiguously limb: extremities beyond this x are arms.
xs = sorted(abs(p.x) for p in pts)
arm_extent = xs[int(len(xs) * 0.98)]
print("VERTS %d  height=%.4f  98th-percentile |x|=%.3f" % (len(pts), height, arm_extent))

offenders = []
for i, v in enumerate(body.data.vertices):
    p = pts[i]
    groups = [(body.vertex_groups[g.group].name, g.weight)
              for g in v.groups if g.weight > 1e-6]
    if not groups:
        continue
    arm_mass = sum(w for n, w in groups if any(t in n for t in ARM_TOKENS))
    total = sum(w for _n, w in groups)
    frac = arm_mass / total if total else 0.0
    # A body-axis vertex dominated by arm bones is the fault. Near-midline, inside arm reach.
    if abs(p.x) < MAX_X and frac > 0.4:
        offenders.append((i, p, frac, groups))

print("OFFENDERS (|x| < %.2f and arm-weight fraction > 0.4): %d" % (MAX_X, len(offenders)))
if offenders:
    zs = [p.z for _i, p, _f, _g in offenders]
    print("  z range %.3f .. %.3f  (%.0f%% .. %.0f%% of height)"
          % (min(zs), max(zs), 100 * (min(zs) - lo.z) / height, 100 * (max(zs) - lo.z) / height))
    print("  x range %.3f .. %.3f" % (min(abs(p.x) for _i, p, _f, _g in offenders),
                                      max(abs(p.x) for _i, p, _f, _g in offenders)))
    # Which body bones are available to take the weight instead, per height.
    print("  sample offenders:")
    for i, p, frac, groups in sorted(offenders, key=lambda o: -o[2])[:8]:
        top = sorted(groups, key=lambda kv: -kv[1])[:4]
        print("    v%-5d z=%.3f (%.0f%%) x=%+.3f armFrac=%.2f  %s"
              % (i, p.z, 100 * (p.z - lo.z) / height, p.x, frac,
                 [(n, round(w, 2)) for n, w in top]))

# What bones exist that could legitimately hold the dress, by name.
print("CANDIDATE BODY BONES:")
for b in rig.data.bones:
    if any(t in b.name for t in ("spine", "root", "pelvis", "hips", "thigh", "buttock")):
        print("   %-20r head_z=%.3f" % (b.name, (rig.matrix_world @ b.head_local).z))

print("DONE_AUDIT")
