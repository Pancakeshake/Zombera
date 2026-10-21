# CountLooseParts.py
# IS THE GARMENT ALREADY SHREDDED IN THE MASTER, OR WAS IT SPLIT DURING EXPORT?
#
# Unity reported Shirt_White as 87 disconnected components with none larger than 11% of the mesh, which is what
# turns a garment into shards once posed. That number alone cannot say WHERE it came from: the mesh may be many
# panels in the master, or the export may have unwelded it.
#
# The distinction decides the fix:
#   * shredded in the master -> repair the mesh there (merge coincident vertices) and release a new export.
#   * whole in the master     -> the exporter is splitting it, and the fix belongs in the export settings.
#
# Counts loose parts both on the raw mesh and on the same mesh with coincident vertices welded, so the amount that
# welding alone would recover is visible before anything is changed.
#
# Run:
#   blender --background <master>.blend --python scripts/blender/CountLooseParts.py -- "Shirt_Shell"
import bpy
import sys


def parse_args():
    if "--" not in sys.argv:
        return []
    return sys.argv[sys.argv.index("--") + 1:]


def components(mesh):
    """Union-find over mesh edges; returns a sorted list of component vertex counts."""
    parent = list(range(len(mesh.vertices)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    for e in mesh.edges:
        union(e.vertices[0], e.vertices[1])

    counts = {}
    for i in range(len(mesh.vertices)):
        root = find(i)
        counts[root] = counts.get(root, 0) + 1

    return sorted(counts.values(), reverse=True)


def loose_parts(mesh):
    """Loose parts as Blender sees them - compares against the union-find result as a cross-check."""
    parent = list(range(len(mesh.vertices)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    for e in mesh.edges:
        a, b = find(e.vertices[0]), find(e.vertices[1])
        if a != b:
            parent[b] = a

    return len({find(i) for i in range(len(mesh.vertices))})


def report(obj):
    mesh = obj.data
    print("=" * 78)
    print("OBJECT %s  verts=%d  edges=%d  polys=%d" % (
        obj.name, len(mesh.vertices), len(mesh.edges), len(mesh.polygons)))

    comps = components(mesh)
    print("  connected components (union-find over edges): %d" % len(comps))
    print("  largest: %s" % comps[:10])
    if comps:
        print("  largest covers %.1f%% of vertices" % (100.0 * comps[0] / len(mesh.vertices)))
    print("  components under 20 verts: %d" % sum(1 for c in comps if c < 20))

    # Coincident-but-unwelded vertices are the usual cause of a garment coming apart after export.
    # Measured by position only, which is what a merge-by-distance would join.
    seen = {}
    duplicates = 0
    for v in mesh.vertices:
        key = (round(v.co.x, 4), round(v.co.y, 4), round(v.co.z, 4))
        if key in seen:
            duplicates += 1
        else:
            seen[key] = True
    print("  vertices sharing a position with an earlier vertex (1e-4): %d (%.1f%%)" % (
        duplicates, 100.0 * duplicates / len(mesh.vertices)))

    # How many this WOULD become if welded - reported from a copy so nothing is modified.
    copy = obj.copy()
    copy.data = obj.data.copy()
    bpy.context.collection.objects.link(copy)
    try:
        bpy.context.view_layer.objects.active = copy
        for o in bpy.context.selected_objects:
            o.select_set(False)
        copy.select_set(True)
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.remove_doubles(threshold=0.0001)
        bpy.ops.object.mode_set(mode="OBJECT")

        welded = components(copy.data)
        print("  IF WELDED at 1e-4: verts=%d  components=%d  largest=%s" % (
            len(copy.data.vertices), len(welded), welded[:10]))
        if welded:
            print("    largest would cover %.1f%% of vertices" % (100.0 * welded[0] / len(copy.data.vertices)))
    finally:
        bpy.data.objects.remove(copy, do_unlink=True)


def main():
    wanted = parse_args() or ["Shirt_Shell"]
    for name in wanted:
        if name not in bpy.data.objects:
            print("NOT FOUND: %s" % name)
            print("meshes present: %s" % sorted(o.name for o in bpy.data.objects if o.type == "MESH")[:40])
            continue
        report(bpy.data.objects[name])
    print("=" * 78)


main()
