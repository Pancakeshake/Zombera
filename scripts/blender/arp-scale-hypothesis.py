"""Is the stretch-bone offset a SCALE artifact? Test by scaling the whole character and re-measuring.

HYPOTHESIS. `forearm_stretch.l` has STRETCH_TO rest_length=0.35481 while its own length is 0.17741 -
exactly 2x too big, so it resolves to 0.5x scale even at rest. ARP's stretch rest_length is an ABSOLUTE
distance captured when the constraint was created. This rig came from an FBX whose armature imports at
object scale 0.01, and it was then normalised to identity (`rig_transfer_weights.py` finding 2). If the
constraint was created against the 100x-scale skeleton, its rest_length is a 100x quantity and every
stretch bone is now wrong by construction.

PREDICTION. Scaling the rig AND mesh by 100 makes the ratio rest_length/length correct, and the rest
deviation collapses to ~0 without touching a single constraint.

This matters because it decides the fix: a scale artifact is repaired by scaling (or by re-running ARP's
binding at the correct scale), whereas a genuinely wrong constraint needs its targets rebuilt.

Usage: blender --background --factory-startup --python arp-scale-hypothesis.py -- <blend> <mesh> <rig>
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, MESH_NAME, RIG_NAME = args[0], args[1], args[2]

bpy.ops.wm.open_mainfile(filepath=SRC)
obj = bpy.data.objects[MESH_NAME]
rig = bpy.data.objects[RIG_NAME]


def fresh_points():
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(deps)
    me = ev.to_mesh()
    try:
        return [ev.matrix_world @ v.co for v in me.vertices]
    finally:
        ev.to_mesh_clear()


def deviation(label):
    rest = [obj.matrix_world @ v.co for v in obj.data.vertices]
    pts = fresh_points()
    devs = [((a - b).length, i) for i, (a, b) in enumerate(zip(rest, pts))]
    worst = max(d for d, _ in devs)
    n = sum(1 for d, _ in devs if d > 0.005)
    # Normalised by character height, so a scaled character is still comparable.
    height = max(p.z for p in rest) - min(p.z for p in rest)
    print("SC %-40s rest_dev=%.6f  (%.4f%% of height %.3f)  moved=%d"
          % (label, worst, 100.0 * worst / height if height else 0, height, n))
    return worst


def stretch_report(tag):
    print("SC %s stretch bones:" % tag)
    for n in ("arm_stretch.l", "forearm_stretch.l", "forearm_twist.l",
              "thigh_stretch.l", "leg_stretch.l", "leg_twist.l"):
        pb = rig.pose.bones.get(n)
        if pb is None:
            continue
        for c in pb.constraints:
            if c.type == "STRETCH_TO":
                length = (pb.matrix.to_translation() - pb.tail).length
                ratio = (c.rest_length / length) if length > 1e-9 else 0.0
                print("SC   %-20s boneLen=%.5f  rest_length=%.5f  ratio=%.4f" %
                      (n, length, c.rest_length, ratio))


stretch_report("baseline")
deviation("baseline (scale 1.0)")

# --- the prediction: scale rig + mesh by 100 together
for o in bpy.context.view_layer.objects:
    o.select_set(False)
obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
bpy.context.view_layer.update()

for o in (rig, obj):
    o.scale = (100.0, 100.0, 100.0)
bpy.context.view_layer.update()
stretch_report("after x100 scale (applied to objects only)")
deviation("after x100 scale")

# --- also try the reverse, in case the constraints were built for a smaller skeleton
for o in (rig, obj):
    o.scale = (1.0, 1.0, 1.0)
bpy.context.view_layer.update()
deviation("restored to scale 1.0")

for o in (rig, obj):
    o.scale = (0.01, 0.01, 0.01)
bpy.context.view_layer.update()
stretch_report("after x0.01 scale")
deviation("after x0.01 scale")

print("DONE_SC")
