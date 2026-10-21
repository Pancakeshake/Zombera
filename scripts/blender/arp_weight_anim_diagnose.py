"""Find which vertices actually break during an ANIMATION, and what weights cause it.

WHY THIS IS DIFFERENT FROM A REST-POSE WEIGHT CHECK. The clothing-weight pass in step 3 measured
displacement with the rig at rest, where a bad weight is only visible as a small offset. Under animation
the same weight is a long lever arm and the vertex flies. This measures the thing that matters:

    for each vertex, the change in its distance to its NEIGHBOURS across the clip

A correctly weighted vertex keeps its local shape; a mis-weighted one is dragged away from the surface it
belongs to, so its edge lengths to adjacent vertices grow. That is scale-independent, needs no reference
mesh, and points at the culprit weights directly.

Usage: blender -b --factory-startup --python arp_weight_anim_diagnose.py -- <blend> <mesh> <rig>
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
print("MESH %r verts=%d   RIG %r   ACTION %r   frames %d..%d"
      % (mesh.name, len(mesh.data.vertices), rig.name, act.name if act else None, f0, f1))

# Rest-pose edge lengths, used as the yardstick.
scn.frame_set(f0)
mod = next((m for m in mesh.modifiers if m.type == "ARMATURE"), None)
if mod is None:
    raise SystemExit("mesh has no armature modifier")
mod.show_viewport = False
bpy.context.view_layer.update()
deps = bpy.context.evaluated_depsgraph_get()
ev = mesh.evaluated_get(deps)
rest_pts = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
mod.show_viewport = True

edges = [(e.vertices[0], e.vertices[1]) for e in mesh.data.edges]
rest_len = [(rest_pts[a] - rest_pts[b]).length for a, b in edges]
print("EDGES %d" % len(edges))

# Worst relative edge stretch per vertex across the clip.
worst = [0.0] * len(mesh.data.vertices)
worst_frame = [0] * len(mesh.data.vertices)

step = max(1, (f1 - f0) // 12)
for f in range(f0, f1 + 1, step):
    scn.frame_set(f)
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = mesh.evaluated_get(deps)
    pts = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
    for i, (a, b) in enumerate(edges):
        rl = rest_len[i]
        if rl < 1e-6:
            continue
        ratio = (pts[a] - pts[b]).length / rl
        for v in (a, b):
            if ratio > worst[v]:
                worst[v] = ratio
                worst_frame[v] = f

order = sorted(range(len(worst)), key=lambda i: worst[i], reverse=True)
print("WORST STRETCHED VERTICES (ratio = posed edge length / rest edge length):")
for i in order[:20]:
    v = mesh.data.vertices[i]
    p = rest_pts[i]
    groups = sorted(((mesh.vertex_groups[g.group].name, g.weight)
                     for g in v.groups if g.weight > 1e-6),
                    key=lambda kv: -kv[1])
    print("   v%-5d stretch=%5.2fx @f%-3d  restPos=(%6.3f,%6.3f,%6.3f)  weights=%s"
          % (i, worst[i], worst_frame[i], p.x, p.y, p.z,
             [(n, round(w, 2)) for n, w in groups[:4]]))

# Which GROUPS dominate the badly stretched vertices? That names the culprit bones.
THRESH = 1.5
blame = {}
bad_verts = [i for i in range(len(worst)) if worst[i] > THRESH]
for i in bad_verts:
    for g in mesh.data.vertices[i].groups:
        if g.weight > 1e-6:
            n = mesh.vertex_groups[g.group].name
            blame[n] = blame.get(n, 0.0) + g.weight
print("VERTS over %.1fx stretch: %d of %d (%.1f%%)"
      % (THRESH, len(bad_verts), len(worst), 100.0 * len(bad_verts) / len(worst)))
print("WEIGHT MASS on those vertices, by group (the culprit list):")
for n, w in sorted(blame.items(), key=lambda kv: -kv[1])[:15]:
    print("   %-24s %.1f" % (n, w))

print("DONE_ANIMDIAG")
