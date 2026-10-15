"""Check whether an imported animation clip actually animates, before blaming the retarget.

Baking can be blamed for a static result when the truth is that the source clip never moved. This
measures the SOURCE rig's own motion across its action's frame range, using world positions of a few
landmark bones - which is independent of any retarget machinery.

Usage: blender -b --factory-startup --python anim_probe_clip.py -- <anim.fbx> <clip-name>
"""
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <anim.fbx> <clip>")
SRC, CLIP = args[0], args[1]

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=SRC, use_anim=True)

arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
if arm is None:
    raise SystemExit("no armature imported")

want = [a for a in bpy.data.actions if CLIP in a.name]
print("MATCHING_ACTIONS %s" % [a.name for a in want])
if not want:
    raise SystemExit("clip not found")
act = want[0]

if arm.animation_data is None:
    arm.animation_data_create()
arm.animation_data.action = act

# Any other object carrying animation would confuse the reading.
for o in bpy.data.objects:
    if o is not arm and o.animation_data and o.animation_data.action:
        print("OTHER_ANIMATED %r -> %r" % (o.name, o.animation_data.action.name))

f0, f1 = int(act.frame_range[0]), int(act.frame_range[1])
print("ACTION %r frames %d..%d" % (act.name, f0, f1))


def curves_of(a):
    direct = getattr(a, "fcurves", None)
    if direct is not None:
        return list(direct)
    out = []
    for layer in getattr(a, "layers", []):
        for strip in getattr(layer, "strips", []):
            for bag in getattr(strip, "channelbags", []):
                out.extend(bag.fcurves)
    return out


curves = curves_of(act)
print("CURVES %d" % len(curves))
bones_touched = sorted({fc.data_path.split('"')[1] for fc in curves if '"' in fc.data_path})
print("BONES_TOUCHED %d %s" % (len(bones_touched), bones_touched[:20]))

# Does any curve actually vary? A curve with all-equal keys is constant, whatever its count.
varying = []
for fc in curves:
    vals = [kp.co[1] for kp in fc.keyframe_points]
    if len(vals) > 1 and (max(vals) - min(vals)) > 1e-5:
        varying.append(fc.data_path)
print("VARYING_CURVES %d of %d" % (len(varying), len(curves)))
if varying:
    print("  examples: %s" % sorted(set(varying))[:8])

scene = bpy.context.scene
LANDMARKS = ["thigh_l", "calf_l", "upperarm_l", "lowerarm_l", "pelvis", "Head"]
positions = {n: [] for n in LANDMARKS}
for f in range(f0, f1 + 1):
    scene.frame_set(f)
    bpy.context.view_layer.update()
    for n in LANDMARKS:
        pb = arm.pose.bones.get(n)
        if pb is None:
            continue
        positions[n].append((arm.matrix_world @ pb.head).copy())

for n, pts in positions.items():
    if not pts:
        print("BONE %-12s MISSING" % n)
        continue
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    zs = [p.z for p in pts]
    swing = max(max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))
    print("BONE %-12s travel x=%.4f y=%.4f z=%.4f  %s"
          % (n, max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs),
             "MOVES" if swing > 0.005 else "STATIC"))

print("DONE_CLIPPROBE")
