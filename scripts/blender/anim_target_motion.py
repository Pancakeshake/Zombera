"""Measure how far the BAKED TARGET bones travel across the clip.

Splits the retarget into its two halves. The source clip is known to move (measured separately), so a
static result here means the constraint chain or the bake is at fault - and reporting per-bone travel
distinguishes "nothing was copied" from "the wrong bones were copied".

Usage: blender -b --factory-startup --python anim_target_motion.py -- <blend> [clip]
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <blend> [rig-name]")
SRC = args[0]
WANT_RIG = args[1] if len(args) > 1 else None

bpy.ops.wm.open_mainfile(filepath=SRC)
if WANT_RIG:
    rig = bpy.data.objects.get(WANT_RIG)
    if rig is None:
        raise SystemExit("armature %r not found; have %s"
                         % (WANT_RIG, [o.name for o in bpy.data.objects if o.type == "ARMATURE"]))
else:
    rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
act = rig.animation_data.action if rig.animation_data else None
print("RIG %r bones=%d  action=%r" % (rig.name, len(rig.data.bones), act.name if act else None))
if act is None:
    raise SystemExit("no action on the rig")

f0, f1 = int(act.frame_range[0]), int(act.frame_range[1])
print("FRAMES %d..%d" % (f0, f1))

# ARP constraint summary: if the deform bones are driven by controllers, keying them does nothing.
kinds = {}
for pb in rig.pose.bones:
    for c in pb.constraints:
        kinds[c.type] = kinds.get(c.type, 0) + 1
print("CONSTRAINTS %s" % kinds)

WATCH = ["thigh.l", "leg.l", "foot.l", "arm.l", "forearm.l", "hand.l",
         "spine_01.x", "spine_02.x", "head.x", "shoulder.l", "root.x"]
scene = bpy.context.scene
travel = {n: [] for n in WATCH}

# Read the rig's own evaluated state, not the object transform, so constraints are included.
for f in range(f0, f1 + 1):
    scene.frame_set(f)
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = rig.evaluated_get(deps)
    for n in WATCH:
        pb = ev.pose.bones.get(n)
        if pb is None:
            continue
        travel[n].append((ev.matrix_world @ pb.head).copy())

for n in WATCH:
    pts = travel[n]
    if not pts:
        print("BONE %-12s MISSING" % n)
        continue
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    zs = [p.z for p in pts]
    d = max(max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))
    print("BONE %-12s travel x=%.4f y=%.4f z=%.4f  %s"
          % (n, max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs),
             "MOVES" if d > 0.005 else "STATIC"))

# Is the mesh actually deforming? Compare evaluated vertex spread across the range.
body = next((o for o in bpy.data.objects if o.type == "MESH" and
             any(m.type == "ARMATURE" for m in o.modifiers)), None)
if body:
    scene.frame_set(f0)
    deps = bpy.context.evaluated_depsgraph_get()
    a = [body.evaluated_get(deps).matrix_world @ v.co
         for v in body.evaluated_get(deps).to_mesh().vertices]
    scene.frame_set((f0 + f1) // 2)
    deps = bpy.context.evaluated_depsgraph_get()
    b = [body.evaluated_get(deps).matrix_world @ v.co
         for v in body.evaluated_get(deps).to_mesh().vertices]
    if len(a) == len(b):
        worst = max((y - x).length for x, y in zip(a, b))
        mean = sum((y - x).length for x, y in zip(a, b)) / len(a)
        print("MESH %r vertex displacement frame %d vs %d: max=%.4f mean=%.4f"
              % (body.name, f0, (f0 + f1) // 2, worst, mean))
        print("MESH_STATIC" if worst < 0.005 else "MESH_DEFORMS")

print("DONE_TARGETMOTION")
