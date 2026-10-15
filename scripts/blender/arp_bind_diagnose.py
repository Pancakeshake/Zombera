"""Quantify how far a bind displaces the mesh in its REST pose, and where.

An unposed armature modifier must be the identity transform, so any displacement is a weighting error.
Reporting the DISTRIBUTION rather than the maximum separates two very different faults: a few outlier
vertices caught by a distant bone, versus a whole region of the mesh being pulled.

Usage: blender -b --factory-startup --python arp_bind_diagnose.py -- <file.blend> <object>
"""
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, OBJ_NAME = args[0], args[1]

bpy.ops.wm.open_mainfile(filepath=SRC)
body = bpy.data.objects.get(OBJ_NAME)
rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")

# Force the rest pose explicitly, in case a pose was left applied.
for pb in rig.pose.bones:
    pb.rotation_mode = "XYZ"
    pb.rotation_euler = (0.0, 0.0, 0.0)
    pb.location = (0.0, 0.0, 0.0)
    pb.scale = (1.0, 1.0, 1.0)
bpy.context.view_layer.update()

rest = [body.matrix_world @ v.co for v in body.data.vertices]
deps = bpy.context.evaluated_depsgraph_get()
ev = body.evaluated_get(deps)
me = ev.to_mesh()
deformed = [ev.matrix_world @ v.co for v in me.vertices]
if len(deformed) != len(rest):
    raise SystemExit("vertex count changed: %d vs %d" % (len(rest), len(deformed)))

deltas = [(d - r).length for r, d in zip(rest, deformed)]
order = sorted(range(len(deltas)), key=lambda i: deltas[i], reverse=True)

lo = Vector((min(p.x for p in rest), min(p.y for p in rest), min(p.z for p in rest)))
hi = Vector((max(p.x for p in rest), max(p.y for p in rest), max(p.z for p in rest)))
height = hi.z - lo.z

print("VERTS %d  height=%.4f" % (len(rest), height))
print("DEVIATION distribution:")
for label, thresh in (("== 0", 1e-5), ("< 1mm", 1e-3), ("< 1cm", 1e-2),
                      ("< 5cm", 5e-2), ("< 20cm", 0.2), (">= 20cm", -1)):
    if thresh < 0:
        n = sum(1 for d in deltas if d >= 0.2)
    else:
        n = sum(1 for d in deltas if d < thresh)
    print("   %-8s %5d verts (%.1f%%)" % (label, n, 100.0 * n / len(deltas)))

print("WORST 12 vertices:")
for i in order[:12]:
    p = rest[i]
    frac = (p.z - lo.z) / height if height else 0.0
    groups = [(body.vertex_groups[g.group].name, round(g.weight, 3))
              for g in body.data.vertices[i].groups if g.weight > 1e-6]
    print("   v%-5d dev=%.4f  z=%.3f (%.0f%% of height)  x=%.3f  groups=%s"
          % (i, deltas[i], p.z, frac * 100, p.x, groups))

# Group the deviation by height band, so a specific region (a skirt, say) is identifiable.
print("DEVIATION by height band (v = fraction of body height):")
for b in range(10):
    a0, a1 = b / 10.0, (b + 1) / 10.0
    sel = [i for i, p in enumerate(rest)
           if height and a0 <= (p.z - lo.z) / height < a1]
    if not sel:
        continue
    worst = max(deltas[i] for i in sel)
    mean = sum(deltas[i] for i in sel) / len(sel)
    bad = sum(1 for i in sel if deltas[i] > 1e-3)
    print("   %.1f-%.1f  n=%-4d  worst=%.4f  mean=%.4f  over1mm=%d (%.0f%%)"
          % (a0, a1, len(sel), worst, mean, bad, 100.0 * bad / len(sel)))

print("DONE_BINDDIAG")
