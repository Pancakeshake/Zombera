"""Measure the retargeted character's ground alignment and root offset.

The render showed the character far from the ground, and the first measurement said "lowest Z = -1.31".
That is ambiguous between two very different faults: the rig drifting downward as the clip plays, or a
constant vertical offset applied to the whole character. This reports BOTH the lowest vertex and the
root bone per frame, so the two are distinguishable.

Usage: blender -b --factory-startup --python anim_ground_check.py -- <blend> <mesh> <rig>
"""
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 3:
    raise SystemExit("usage: ... -- <blend> <mesh> <rig>")
SRC, MESH_NAME, RIG_NAME = args[0], args[1], args[2]

bpy.ops.wm.open_mainfile(filepath=SRC)
mesh = bpy.data.objects.get(MESH_NAME)
rig = bpy.data.objects.get(RIG_NAME)
if mesh is None or rig is None:
    raise SystemExit("need mesh %r and rig %r" % (MESH_NAME, RIG_NAME))

act = rig.animation_data.action if rig.animation_data else None
f0, f1 = (int(act.frame_range[0]), int(act.frame_range[1])) if act else (1, 1)
scn = bpy.context.scene
print("MESH %r verts=%d   RIG %r   ACTION %r  frames %d..%d"
      % (mesh.name, len(mesh.data.vertices), rig.name, act.name if act else None, f0, f1))
print("MESH matrix_world scale=%s loc=%s"
      % (tuple(round(v, 4) for v in mesh.matrix_world.to_scale()),
         tuple(round(v, 4) for v in mesh.matrix_world.translation)))
print("RIG  matrix_world scale=%s loc=%s"
      % (tuple(round(v, 4) for v in rig.matrix_world.to_scale()),
         tuple(round(v, 4) for v in rig.matrix_world.translation)))

# Rest-pose reference: what does the bound mesh look like with the action removed?
scn.frame_set(f0)

WATCH = ["root.x", "c_root_master.x", "c_pos"]
rows = []
for f in range(f0, f1 + 1, 2):
    scn.frame_set(f)
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = mesh.evaluated_get(deps)
    pts = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
    low = min(p.z for p in pts)
    high = max(p.z for p in pts)
    rigev = rig.evaluated_get(deps)
    roots = {}
    for n in WATCH:
        pb = rigev.pose.bones.get(n)
        if pb is not None:
            roots[n] = (rigev.matrix_world @ pb.head).z
    rows.append((f, low, high, roots))
    print("FRAME %-4d lowestZ=%8.4f highestZ=%8.4f  roots=%s"
          % (f, low, high, {k: round(v, 4) for k, v in roots.items()}))

lows = [r[1] for r in rows]
print("LOWEST_Z range over clip: %.4f .. %.4f  (drift = %.4f)"
      % (min(lows), max(lows), max(lows) - min(lows)))
if rows:
    root_z = [r[3].get("root.x") for r in rows if r[3].get("root.x") is not None]
    if root_z:
        print("ROOT.Z range: %.4f .. %.4f" % (min(root_z), max(root_z)))

# Where should the feet be? Compare against the mesh in its REST pose with the armature disabled.
mod = next((m for m in mesh.modifiers if m.type == "ARMATURE"), None)
if mod:
    mod.show_viewport = False
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = mesh.evaluated_get(deps)
    rest = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
    print("REST (armature OFF) lowestZ=%.4f highestZ=%.4f"
          % (min(p.z for p in rest), max(p.z for p in rest)))
    mod.show_viewport = True

print("DONE_GROUND")
