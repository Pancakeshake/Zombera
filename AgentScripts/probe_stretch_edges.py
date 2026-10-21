"""Where are the edges that stretch under animation?

Prints the worst-stretching edges of one garment at one animation frame, with positions and the bones each
end is bound to. Distinguishes "a strap crossing a bending torso, which is meant to stretch" from "two
adjacent vertices bound to bones that fly apart", which is a rigging bug.

Read-only.

Run:
  blender --background <blend> --python AgentScripts/probe_stretch_edges.py -- Backpack_M 41
"""

import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else ["Backpack_M", "41"]
name = args[0]
frame = int(args[1]) if len(args) > 1 else 41


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return verts


obj = bpy.data.objects.get(name)
if obj is None:
    print("%s MISSING" % name)
    raise SystemExit(0)
rig = next((m.object for m in obj.modifiers if m.type == "ARMATURE" and m.object), None)

bpy.context.scene.frame_set(1)
bpy.context.view_layer.update()
rest = evaluated(obj)
rest_len = {tuple(sorted((e.vertices[0], e.vertices[1]))):
            (rest[e.vertices[0]] - rest[e.vertices[1]]).length for e in obj.data.edges}

bpy.context.scene.frame_set(frame)
bpy.context.view_layer.update()
posed = evaluated(obj)

groups = {vg.index: vg.name for vg in obj.vertex_groups}


def top_bone(vi):
    v = obj.data.vertices[vi]
    best = None
    for g in v.groups:
        if best is None or g.weight > best[1]:
            best = (groups.get(g.group, "?"), g.weight)
    return best[0] if best else "-"


rows = []
for key, len0 in rest_len.items():
    if len0 < 0.005:
        continue
    a, b = key
    rows.append(((posed[a] - posed[b]).length / len0, key, len0))
rows.sort(reverse=True)

print("=" * 100)
print("%s at frame %d: worst-stretched edges with rest length >= 5 mm" % (name, frame))
print("=" * 100)
for ratio, (a, b), len0 in rows[:10]:
    pa = posed[a]
    print("  x%5.2f  v%-5d(%-12s) v%-5d(%-12s)  rest %.4f -> %.4f m  at (%+.3f, %+.3f, %+.3f)"
          % (ratio, a, top_bone(a), b, top_bone(b), len0, (posed[a] - posed[b]).length,
             pa.x, pa.y, pa.z))
over = sum(1 for r in rows if r[0] > 2.0)
print("  %d of %d edges over x2" % (over, len(rows)))
print("PROBE_DONE")
