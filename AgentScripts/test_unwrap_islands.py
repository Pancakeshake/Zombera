"""Count UV islands on the retopo mesh, and test whether a re-unwrap would fix fragmentation.

WHY: authoring a new shirt means painting inside a garment's UV region. If the region is 443 islands that
average ONE polygon each, there is nothing coherent to paint - every triangle is its own patch. If a
Blender unwrap collapses that into a couple of dozen islands, the texture-authoring route opens up.

Reports the count BEFORE and AFTER a smart_project unwrap, so the answer is measured rather than assumed.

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


def count_islands(mesh, uv_name):
    """Islands = groups of loops connected through a shared EDGE whose UVs agree at both ends."""
    layer = mesh.uv_layers.get(uv_name) or mesh.uv_layers.active
    if layer is None:
        return None, None, None

    # Map (vertex_index, rounded uv) -> loop ids, so loops that share a position merge.
    key_to_loop = {}
    for li, loop in enumerate(mesh.loops):
        u, v = layer.data[li].uv
        key = (loop.vertex_index, round(u, 5), round(v, 5))
        key_to_loop.setdefault(key, []).append(li)

    parent = list(range(len(mesh.loops)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    for mesh_loop in key_to_loop.values():
        for other in mesh_loop[1:]:
            union(mesh_loop[0], other)

    sizes = {}
    for li in range(len(mesh.loops)):
        sizes[find(li)] = sizes.get(find(li), 0) + 1
    got = sorted(sizes.values(), reverse=True)
    return len(got), got[:6], got[len(got) // 2]


name = me.uv_layers.active.name if me.uv_layers.active else None
n_before, top_before, med_before = count_islands(me, name)
print("=" * 88)
print(f"MESH {obj.name!r} verts={len(me.vertices)} polys={len(me.polygons)} uv_layer={name!r}")
print("=" * 88)
print(f"BEFORE  islands={n_before}  top6={top_before}  median_loops={med_before}")
print(f"        loops per island on average = {len(me.loops) / max(n_before,1):.1f}")

# ---- try a re-unwrap -------------------------------------------------------------------------
bpy.ops.object.select_all(action="DESELECT")
obj.select_set(True)
bpy.context.view_layer.objects.active = obj

bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
# Repo convention for these meshes: smart_project at a 1.15 rad angle limit.
bpy.ops.uv.smart_project(angle_limit=1.15, island_margin=0.004)
bpy.ops.object.mode_set(mode="OBJECT")

n_after, top_after, med_after = count_islands(me, me.uv_layers.active.name)
print()
print(f"AFTER smart_project  islands={n_after}  top6={top_after}  median_loops={med_after}")
print(f"        loops per island on average = {len(me.loops) / max(n_after,1):.1f}")

if n_before and n_after:
    print()
    print(f"IMPROVEMENT: {n_before} -> {n_after} islands "
          f"({100.0 * (n_before - n_after) / n_before:.0f}% fewer)")

# A garment is paintable when its largest islands are substantial. Report the biggest few.
print()
print("largest islands AFTER:", top_after)
print()
if n_after and n_after < 60:
    print("VERDICT: a coherent layout - an artist can paint inside these islands.")
else:
    print("VERDICT: still fragmented - painting a garment is not practical on this layout.")
