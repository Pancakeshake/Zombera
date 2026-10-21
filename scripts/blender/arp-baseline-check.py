"""Is the 0.1499 "rest deviation" real, and which bones actually drive the deform chain?

The stack audit produced a contradiction that has to be resolved before any verdict is trustworthy:
with ALL modifiers disabled the evaluated mesh equals `obj.data.vertices` exactly, and with ONLY the
armature modifier enabled it ALSO equals it exactly - yet with the full stack it differs by 0.149914.
Same single modifier either way. So the baseline is being read differently between the two calls, and
the "rest deviation" is a measurement artifact, not a bind error.

  1. Print the rest bounds from `obj.data.vertices` repeatedly, interleaved with evaluations, to see
     whether the baseline itself is stable - and compare `v.co` against `v.co` read with `.copy()`.
  2. Identify constraint-driven bones: ARP makes the bones the user poses (`c_*` controllers) DRIVE the
     deform bones through COPY_TRANSFORMS, so assigning a rotation to a deform bone is silently
     discarded by its own constraint. Find the bones that actually propagate.
  3. Pose the real control bones and measure deformation.

Usage: blender --background --factory-startup --python arp-baseline-check.py -- <blend> <mesh> <rig>
"""
import math
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, MESH_NAME, RIG_NAME = args[0], args[1], args[2]

bpy.ops.wm.open_mainfile(filepath=SRC)
obj = bpy.data.objects[MESH_NAME]
rig = bpy.data.objects[RIG_NAME]


def raw():
    return [obj.matrix_world @ v.co for v in obj.data.vertices]


def pts():
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(deps)
    me = ev.to_mesh()
    try:
        return [ev.matrix_world @ v.co for v in me.vertices]
    finally:
        ev.to_mesh_clear()


def maxdiff(a, b):
    return max((p - q).length for p, q in zip(a, b))


base1 = raw()
print("BASE first read   z-range %.6f .. %.6f"
      % (min(p.z for p in base1), max(p.z for p in base1)))
ev1 = pts()
base2 = raw()
print("BASE second read  z-range %.6f .. %.6f   raw1_vs_raw2=%.9f   raw1_vs_eval=%.9f"
      % (min(p.z for p in base2), max(p.z for p in base2), maxdiff(base1, base2), maxdiff(base1, ev1)))
base3 = raw()
print("BASE third read   z-range %.6f .. %.6f   raw1_vs_raw3=%.9f"
      % (min(p.z for p in base3), max(p.z for p in base3), maxdiff(base1, base3)))

# Where is the 0.1499 concentrated? If it is the BASELINE moving, the same vertices will not repeat.
ev2 = pts()
d = [((a - b).length, i) for i, (a, b) in enumerate(zip(base1, ev2))]
d.sort(reverse=True)
print("BASE worst 5 differences raw->eval: %s" % [(round(x, 6), i) for x, i in d[:5]])
print("BASE count over 0.005 = %d" % sum(1 for x, _ in d if x > 0.005))
ev3 = pts()
d2 = [((a - b).length, i) for i, (a, b) in enumerate(zip(ev2, ev3))]
print("BASE eval->eval (idempotent?) max=%.9f" % max(x for x, _ in d2))

# ---- which bones are constraint-driven, and which drive them?
print("CTRL constraint summary:")
driven = {}
for b in rig.data.bones:
    pb = rig.pose.bones[b.name]
    if not pb.constraints:
        continue
    for c in pb.constraints:
        if c.type == "COPY_TRANSFORMS" and getattr(c, "subtarget", ""):
            driven[b.name] = c.subtarget
print("CTRL %d bones are COPY_TRANSFORMS-driven; sample: %s"
      % (len(driven), list(driven.items())[:8]))
free_controls = [b.name for b in rig.data.bones
                 if not rig.pose.bones[b.name].constraints and b.name.startswith("c_")]
print("CTRL unconstrained c_* controls = %d, sample %s" % (len(free_controls), free_controls[:12]))

targets = [n for n in ("c_spine_02.x", "c_spine_01.x", "c_thigh_fk.l", "c_leg_fk.l",
                       "c_arm_fk.l", "c_forearm_fk.l", "c_root.x", "root.x")
           if rig.pose.bones.get(n) is not None]
print("CTRL candidate drivers present: %s" % targets)
print("CTRL who drives what (driven->driver) subset: %s"
      % {k: v for k, v in driven.items() if k in ("spine_02.x", "thigh_stretch.l", "arm_stretch.l")})


def clear_all():
    for pb in rig.pose.bones:
        pb.matrix_basis = __import__("mathutils").Matrix.Identity(4)
    bpy.context.view_layer.update()


def try_pose(name, deg=45.0, loc=0.0):
    clear_all()
    before = pts()
    pb = rig.pose.bones[name]
    had = [(c.type, c.name) for c in pb.constraints]
    pb.rotation_mode = "XYZ"
    pb.rotation_euler = (0.0, 0.0, math.radians(deg))
    if loc:
        pb.location = (0.0, loc, 0.0)
    after = pts()
    moved = sum(1 for p, q in zip(before, after) if (p - q).length > 0.005)
    print("POSE %-18s deg=%-5.0f constraints=%-28s verts_moved=%4d  worst=%.4f"
          % (name, deg, had if had else "none", moved, maxdiff(before, after)))
    clear_all()
    return moved


print("POSE TESTS on control bones:")
for n in targets:
    try_pose(n)
print("DONE_BASE")
