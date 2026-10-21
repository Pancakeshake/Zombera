"""Count UV islands using BLENDER'S OWN selection, not a reimplementation.

Three hand-rolled counters disagreed with each other and with geometry (one reported 0.46 faces per
island, which cannot happen since a face's own loops share an island). The arithmetic was the problem,
not the mesh. `bpy.ops.uv.select_linked` walks Blender's own connectivity, so it is the authoritative
answer, and the only price is one loop per island.

Run:
  blender --background <rigged.blend> --python <this> [-- --object NAME]
"""

import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
obj_name = args[args.index("--object") + 1] if "--object" in args else None

obj = bpy.data.objects.get(obj_name) if obj_name else None
if obj is None:
    obj = [o for o in bpy.data.objects if o.type == "MESH"][0]
me = obj.data

print("=" * 88)
print(f"MESH {obj.name!r} verts={len(me.vertices)} edges={len(me.edges)} "
      f"loops={len(me.loops)} polys={len(me.polygons)}")
print("=" * 88)

# Seam edges: edges whose two adjacent faces disagree on UVs. Computed from polygons (reliable).
from collections import defaultdict

layer = me.uv_layers.active
uv = [(round(layer.data[li].uv[0], 5), round(layer.data[li].uv[1], 5)) for li in range(len(me.loops))]

edge_faces = defaultdict(list)
for p in me.polygons:
    vs = list(p.vertices)
    ls = list(p.loop_indices)
    for i in range(len(vs)):
        a, b = vs[i], vs[(i + 1) % len(vs)]
        edge_faces[(min(a, b), max(a, b))].append((a, b, ls[i], ls[(i + 1) % len(vs)]))


def uv_for(entry, vert):
    a, b, la, lb = entry
    return uv[la] if a == vert else uv[lb]


seams = 0
shared = 0
for key, entries in edge_faces.items():
    if len(entries) < 2:
        continue
    shared += 1
    va, vb = key
    e0 = entries[0]
    e1 = entries[1]
    if uv_for(e0, va) != uv_for(e1, va) or uv_for(e0, vb) != uv_for(e1, vb):
        seams += 1

print(f"edges                 {len(me.edges)}")
print(f"edges with 2 faces    {shared}")
print(f"SEAM edges            {seams}  ({100.0 * seams / max(shared,1):.1f}% of shared edges)")

bpy.ops.object.select_all(action="DESELECT")
obj.select_set(True)
bpy.context.view_layer.objects.active = obj


def count_islands_blender(label):
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="DESELECT")
    bpy.ops.mesh.select_mode(type="FACE")
    # Select every face, then peel one island at a time.
    bpy.ops.object.mode_set(mode="OBJECT")
    for p in me.polygons:
        p.select = True
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.uv.select_all(action="DESELECT")
    bpy.context.scene.tool_settings.use_uv_select_sync = True

    islands = 0
    sizes = []
    guard = 0
    while guard < 20000:
        guard += 1
        # Find an unselected face.
        bpy.ops.object.mode_set(mode="OBJECT")
        seed = next((p.index for p in me.polygons if not p.select), None)
        if seed is None:
            break
        me.polygons[seed].select = True
        bpy.ops.object.mode_set(mode="EDIT")
        before = sum(1 for p in me.polygons if p.select)
        bpy.ops.uv.select_linked()
        bpy.ops.mesh.select_linked()
        after = sum(1 for p in me.polygons if p.select)
        islands += 1
        sizes.append(after - before + 1)
    bpy.ops.object.mode_set(mode="OBJECT")
    sizes.sort(reverse=True)
    print(f"{label}: islands={islands}  largest={sizes[:8]}  median={sizes[len(sizes)//2] if sizes else 0}")
    return islands, sizes


n, sizes = count_islands_blender("BLENDER select_linked (face mode)")

# The same thing in UV space, which is what actually governs texturing.
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.uv.select_all(action="DESELECT")
bpy.ops.object.mode_set(mode="OBJECT")
for p in me.polygons:
    p.select = True
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.uv.select_all(action="DESELECT")
bpy.ops.object.mode_set(mode="OBJECT")
bpy.ops.object.mode_set(mode="EDIT")
bpy.context.scene.tool_settings.use_uv_select_sync = False
bpy.ops.uv.select_all(action="DESELECT")

uv_islands = 0
uv_sizes = []
guard = 0
while guard < 20000:
    guard += 1
    bpy.ops.object.mode_set(mode="OBJECT")
    seed = next((li for li in range(len(me.loops))
                 if not layer.data[li].select), None)
    if seed is None:
        break
    layer.data[seed].select = True
    bpy.ops.object.mode_set(mode="EDIT")
    before = sum(1 for li in range(len(me.loops)) if layer.data[li].select)
    bpy.ops.uv.select_linked()
    after = sum(1 for li in range(len(me.loops)) if layer.data[li].select)
    uv_islands += 1
    uv_sizes.append(after - before + 1)
bpy.ops.object.mode_set(mode="OBJECT")
uv_sizes.sort(reverse=True)
print(f"BLENDER select_linked (uv mode): islands={uv_islands} "
      f"largest={uv_sizes[:8]} median={uv_sizes[len(uv_sizes)//2] if uv_sizes else 0}")

print()
print(f"loops per UV island  = {len(me.loops) / max(uv_islands,1):.2f}")
print(f"faces per UV island  = {len(me.polygons) / max(uv_islands,1):.2f}")
print("DONE_ISLANDS")
