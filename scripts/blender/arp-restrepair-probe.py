"""Can the off-rest stretch/twist bones be brought back to rest, and what does the core skeleton look like?

WHY. The ARP rig has NO `arm.l` / `forearm.l` / `thigh.l` / `leg.l` deform bones. Measured, the arm
deform chain is `shoulder.l` -> `arm_stretch.l` -> `forearm_stretch.l` -> `hand.l`, and the six bones
`arm_stretch.*`, `forearm_stretch.*`, `forearm_twist.*` sit 0.34-0.69 m and ~180 deg off their rest
matrices while the pose is identity. Those same bones carry the weight on the 62 displaced wrist
vertices. So "ignore the helper bones" is not available here - they ARE the arm chain.

This script tries, in order, the candidate repairs and reports the resulting rest deviation for each, so
the fix is chosen from measurement instead of theory:

  A. baseline                        (expected 0.1499)
  B. mute constraints on the 6 off-rest bones
  C. B, plus rest_length reset on their STRETCH_TO constraints
  D. mute ALL constraints on deform bones   (upper bound: is the skeleton itself sound?)
  E. mute every constraint in the rig       (does anything else contribute?)

Each candidate is measured from scratch (constraints restored first), because muting is cumulative and
a stale evaluation makes the numbers lie.

Usage: blender --background --factory-startup --python arp-restrepair-probe.py -- <blend> <mesh> <rig>
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, MESH_NAME, RIG_NAME = args[0], args[1], args[2]

bpy.ops.wm.open_mainfile(filepath=SRC)
obj = bpy.data.objects[MESH_NAME]
rig = bpy.data.objects[RIG_NAME]

OFF_REST = ("arm_stretch.l", "arm_stretch.r", "forearm_stretch.l", "forearm_stretch.r",
            "forearm_twist.l", "forearm_twist.r")


def fresh_points():
    """Always re-evaluate. Toggling constraints and reading immediately returns the previous state."""
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(deps)
    me = ev.to_mesh()
    try:
        return [ev.matrix_world @ v.co for v in me.vertices]
    finally:
        ev.to_mesh_clear()


rest = [obj.matrix_world @ v.co for v in obj.data.vertices]


def deviation():
    pts = fresh_points()
    devs = [((a - b).length, i) for i, (a, b) in enumerate(zip(rest, pts))]
    n = sum(1 for d, _ in devs if d > 0.005)
    return max(d for d, _ in devs), n


def restore_all():
    for pb in rig.pose.bones:
        for c in pb.constraints:
            c.mute = False
    bpy.context.view_layer.update()


def report(label):
    d, n = deviation()
    print("RR %-46s rest_dev=%.6f  moved=%d" % (label, d, n))
    return d, n


restore_all()
report("A. baseline")

# --- B: mute constraints on the six off-rest bones
restore_all()
for name in OFF_REST:
    pb = rig.pose.bones.get(name)
    if pb is None:
        print("RR   (missing %s)" % name)
        continue
    for c in pb.constraints:
        c.mute = True
bpy.context.view_layer.update()
report("B. mute constraints on the 6 off-rest bones")

# --- C: B + reset STRETCH_TO rest_length to the bone's current posed length
for name in OFF_REST:
    pb = rig.pose.bones.get(name)
    if pb is None:
        continue
    for c in pb.constraints:
        if c.type == "STRETCH_TO":
            cur = (pb.matrix.to_translation() - pb.tail).length
            print("RR   %s STRETCH_TO rest_length=%.5f -> current=%.5f"
                  % (name, c.rest_length, cur))
            c.rest_length = cur
bpy.context.view_layer.update()
report("C. B + STRETCH_TO rest_length reset")

# --- D: mute ALL constraints on deform bones
restore_all()
muted = 0
for b in rig.data.bones:
    if not b.use_deform:
        continue
    for c in rig.pose.bones[b.name].constraints:
        c.mute = True
        muted += 1
bpy.context.view_layer.update()
print("RR   (muted %d constraints on deform bones)" % muted)
report("D. mute all constraints on deform bones")

# --- E: mute every constraint in the rig
restore_all()
muted = 0
for pb in rig.pose.bones:
    for c in pb.constraints:
        c.mute = True
        muted += 1
bpy.context.view_layer.update()
print("RR   (muted %d constraints on all bones)" % muted)
report("E. mute every constraint in the rig")

# --- what does the core skeleton look like with constraints muted? Do the core bones reach rest?
print("RR --- core bones, pose vs rest, all constraints muted ---")
for n in ("root.x", "spine_01.x", "spine_02.x", "spine_03.x", "neck.x", "head.x",
          "shoulder.l", "arm_stretch.l", "forearm_stretch.l", "hand.l",
          "thigh_stretch.l", "leg_stretch.l", "foot.l", "toes_01.l"):
    b = rig.data.bones.get(n)
    if b is None:
        print("RR   %-20s MISSING" % n)
        continue
    pb = rig.pose.bones[n]
    d = (pb.matrix.to_translation() - b.matrix_local.to_translation()).length
    print("RR   %-20s dLoc=%.5f  len=%.4f  deform=%s" % (n, d, b.length, b.use_deform))

restore_all()
report("F. restored baseline again (must equal A)")
print("DONE_RR")
