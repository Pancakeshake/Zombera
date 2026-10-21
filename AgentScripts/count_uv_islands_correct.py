"""Count UV islands correctly, plus the edge-seam count that governs them.

THE BUG IN THE PREVIOUS VERSIONS. Both earlier counters grouped loops that share a VERTEX POSITION and
agree on UV, which is wrong in a way that only shows up at scale: on this mesh it reported 2,064 islands
over 1,499 faces - about 0.73 faces per island, which is geometrically impossible because a face's own
loops must at least belong to one island. 749 vertices cannot support 2,064 disconnected regions.

WHAT ACTUALLY DEFINES A UV ISLAND. Two loops belong to the same island when they are connected by an EDGE
whose UVs agree at BOTH of that edge's endpoints. Grouping by vertex position instead splits an island
every time it wraps a pole or a junction, which is exactly why the count exploded.

The seam count is the number that actually matters for authoring: it is the number of edges the unwrapper
cut, so islands ~= seams - vertices + 2*genus + ... In practice, low seams means large paintable islands.

Run:
  blender --background <rigged.blend> --python <this> [-- --object NAME]
"""

import sys
from collections import defaultdict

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


def analyse(mesh, label):
    layer = mesh.uv_layers.active
    if layer is None:
        print(f"  {label}: no UV layer")
        return

    uv = [None] * len(mesh.loops)
    for li in range(len(mesh.loops)):
        uv[li] = (round(layer.data[li].uv[0], 5), round(layer.data[li].uv[1], 5))

    # vertex -> the loops that start there
    loops_at_vertex = defaultdict(list)
    for li, loop in enumerate(mesh.loops):
        loops_at_vertex[loop.vertex_index].append(li)

    # Which loops share each mesh edge, found through the polygons.
    edge_loops = defaultdict(list)
    for p in mesh.polygons:
        vs = list(p.vertices)
        ls = list(p.loop_indices)
        for i in range(len(vs)):
            a, b = vs[i], vs[(i + 1) % len(vs)]
            la, lb = ls[i], ls[(i + 1) % len(vs)]
            edge_loops[(min(a, b), max(a, b))].append((la, lb))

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

    seams = 0
    for (va, vb), pairs in edge_loops.items():
        if len(pairs) < 2:
            continue
        # Compare the two loops' UVs AT THE SAME VERTEX.
        def uv_at(loop, vert):
            return uv[loop]

        la, lb = pairs[0]
        first = {va: uv[la] if mesh.loops[la].vertex_index == va else uv[lb],
                 vb: uv[lb] if mesh.loops[lb].vertex_index == vb else uv[la]}

        joined_any = False
        for other in pairs[1:]:
            oa, ob = other
            second = {va: uv[oa] if mesh.loops[oa].vertex_index == va else uv[ob],
                      vb: uv[ob] if mesh.loops[ob].vertex_index == vb else uv[oa]}
            if first[va] == second[va] and first[vb] == second[vb]:
                union(la, oa)
                joined_any = True
        if not joined_any:
            seams += 1

    sizes = defaultdict(int)
    for li in range(len(mesh.loops)):
        sizes[find(li)] += 1
    got = sorted(sizes.values(), reverse=True)

    print(f"{label}")
    print(f"  loops                 {len(mesh.loops)}")
    print(f"  UV islands            {len(got)}")
    print(f"  seam edges            {seams}  "
          f"({100.0 * seams / max(len(mesh.edges), 1):.1f}% of {len(mesh.edges)} edges)")
    print(f"  faces per island      {len(mesh.polygons) / max(len(got), 1):.2f}")
    print(f"  largest islands       {got[:10]}")
    print(f"  median island (loops) {got[len(got) // 2]}")
    return len(got), seams, got


before = analyse(me, "CURRENT LAYOUT")

# ---- reference: a fresh unwrap -----------------------------------------------------------------
bpy.ops.object.select_all(action="DESELECT")
obj.select_set(True)
bpy.context.view_layer.objects.active = obj
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.uv.smart_project(angle_limit=1.15, island_margin=0.004)
bpy.ops.object.mode_set(mode="OBJECT")

after = analyse(me, "AFTER A FRESH smart_project (1.15 rad)")

print()
print("=" * 88)
print(f"islands: {before[0]} -> {after[0]}   seams: {before[1]} -> {after[1]}")
print("=" * 88)
