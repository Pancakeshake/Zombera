"""Test whether the retopo mesh's vertices are SPLIT (shared positions, separate vertices).

WHY THIS COMES FIRST. A smart_project produced 2,005 UV islands over 1,499 faces - about 1.3 faces per
island. An unwrapper behaves that way when the mesh is a triangle soup: if every face owns its own copy of
each corner vertex, no face is topologically adjacent to any other, so every face MUST become its own
island no matter how good the projection is. That would make the fragmentation a MESH problem, not an
unwrapping problem, and the fix is completely different.

MEASURING: merge by distance and compare. If a small merge collapses thousands of vertices and the island
count falls off a cliff, the mesh was split.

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


def island_stats(mesh):
    layer = mesh.uv_layers.active
    if layer is None:
        return None, None
    key_to_loop = {}
    for li, loop in enumerate(mesh.loops):
        u, v = layer.data[li].uv
        key_to_loop.setdefault((loop.vertex_index, round(u, 5), round(v, 5)), []).append(li)
    parent = list(range(len(mesh.loops)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for loops in key_to_loop.values():
        for other in loops[1:]:
            ra, rb = find(loops[0]), find(other)
            if ra != rb:
                parent[rb] = ra
    sizes = {}
    for li in range(len(mesh.loops)):
        sizes[find(li)] = sizes.get(find(li), 0) + 1
    got = sorted(sizes.values(), reverse=True)
    return len(got), got[:6]


def position_dupes(mesh):
    """Vertices that share a rounded position with another vertex."""
    seen = {}
    for v in mesh.vertices:
        key = (round(v.co.x, 5), round(v.co.y, 5), round(v.co.z, 5))
        seen[key] = seen.get(key, 0) + 1
    return sum(c - 1 for c in seen.values() if c > 1), len(seen)


def edge_stats(mesh):
    """How many edges are used by exactly ONE face (boundary) vs two."""
    from collections import Counter
    use = Counter()
    for p in mesh.polygons:
        vs = list(p.vertices)
        for i in range(len(vs)):
            e = tuple(sorted((vs[i], vs[(i + 1) % len(vs)])))
            use[e] += 1
    boundary = sum(1 for c in use.values() if c == 1)
    return len(use), boundary


print("=" * 88)
print(f"MESH {obj.name!r} verts={len(me.vertices)} polys={len(me.polygons)} edges={len(me.edges)}")
print("=" * 88)

dupes, unique_pos = position_dupes(me)
edges, boundary = edge_stats(me)
n0, top0 = island_stats(me)
print(f"vertices sharing a position with another : {dupes}  (unique positions {unique_pos})")
print(f"edges total={edges}  used by ONE face (boundary)={boundary}  "
      f"({100.0*boundary/max(edges,1):.1f}%)")
print(f"UV islands BEFORE merge: {n0}  top6={top0}")

# ---- merge by distance and re-measure ---------------------------------------------------------
bpy.ops.object.select_all(action="DESELECT")
obj.select_set(True)
bpy.context.view_layer.objects.active = obj

bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.mesh.remove_doubles(threshold=0.0001)
bpy.ops.object.mode_set(mode="OBJECT")

dupes2, unique2 = position_dupes(me)
edges2, boundary2 = edge_stats(me)
n1, top1 = island_stats(me)
print()
print(f"AFTER remove_doubles(0.0001):")
print(f"  verts      {len(me.vertices)}")
print(f"  polys      {len(me.polygons)}")
print(f"  boundary edges {boundary2}  ({100.0*boundary2/max(edges2,1):.1f}%)")
print(f"  UV islands {n1}  top6={top1}")

# ---- a fresh unwrap on the merged mesh --------------------------------------------------------
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.uv.smart_project(angle_limit=1.15, island_margin=0.004)
bpy.ops.object.mode_set(mode="OBJECT")
n2, top2 = island_stats(me)
print()
print(f"AFTER merge + smart_project: UV islands {n2}  top6={top2}")
print()
print(f"loops={len(me.loops)}  faces={len(me.polygons)}")
print(f"faces per island: before={len(me.polygons)/max(n0,1):.2f}  after merge={len(me.polygons)/max(n1,1):.2f}  "
      f"after both={len(me.polygons)/max(n2,1):.2f}")
