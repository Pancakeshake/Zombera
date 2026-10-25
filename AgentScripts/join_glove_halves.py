"""Join the two glove halves back into ONE `Swat Gloves` object, on a COPY, and prove the world geometry
is unchanged.

  blender -b clothes-fit\build75.blend --python AgentScripts\join_glove_halves.py -- \
      --out clothes-fit\build75-joined.blend

Refuses to write to the input file. Reports before/after vertex and island counts so a silent vertex-count
change (the join collapsing the parent transform, a stray duplicate) cannot pass as success.
"""
import sys

import bmesh
import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
out = args[args.index("--out") + 1] if "--out" in args else ""

MAIN = "Swat Gloves"
OTHER = "Swat Gloves.001"
COLLECTION = "Clothes Source"

if not out:
    raise SystemExit("--out is required")
if bpy.path.abspath(out) == bpy.path.abspath(bpy.data.filepath):
    raise SystemExit("refusing to write over the input file")


def layer_collection_for(name):
    def walk(lc):
        if lc.collection.name == name:
            return lc
        for child in lc.children:
            got = walk(child)
            if got is not None:
                return got
        return None
    return walk(bpy.context.view_layer.layer_collection)


def world_points(obj):
    mw = obj.matrix_world
    return [mw @ v.co for v in obj.data.vertices]


def islands(mesh):
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.verts.ensure_lookup_table()
    seen, count = set(), 0
    for v in bm.verts:
        if v.index in seen:
            continue
        count += 1
        stack = [v]
        seen.add(v.index)
        while stack:
            cur = stack.pop()
            for e in cur.link_edges:
                nxt = e.other_vert(cur)
                if nxt.index not in seen:
                    seen.add(nxt.index)
                    stack.append(nxt)
    boundary = sum(1 for e in bm.edges if len(e.link_faces) == 1)
    bm.free()
    return count, boundary


lc = layer_collection_for(COLLECTION)
if lc is not None:
    lc.exclude = False
    lc.hide_viewport = False
    lc.collection.hide_viewport = False

main = bpy.data.objects.get(MAIN)
other = bpy.data.objects.get(OTHER)
if main is None:
    raise SystemExit("no %r" % MAIN)
if other is None:
    raise SystemExit("no %r - already joined?" % OTHER)

before = [p.copy() for p in world_points(main)] + [p.copy() for p in world_points(other)]
print("JOIN|before|%s=%d verts, %s=%d verts, total=%d"
      % (MAIN, len(main.data.vertices), OTHER, len(other.data.vertices), len(before)))

for ob in (main, other):
    ob.hide_viewport = False
    ob.hide_set(False)
    ob.hide_render = False

if main.parent is not None:
    # Clear the parent WITHOUT moving the mesh (Ctrl+P -> Keep Transform put it there); a join would
    # otherwise have to reconcile two different parent chains.
    mw = main.matrix_world.copy()
    main.parent = None
    main.matrix_world = mw

for ob in bpy.context.view_layer.objects:
    ob.select_set(False)
main.select_set(True)
other.select_set(True)
bpy.context.view_layer.objects.active = main

bpy.ops.object.join()

joined = bpy.context.view_layer.objects.active
after = world_points(joined)
print("JOIN|after|name=%s|verts=%d|polys=%d" % (joined.name, len(joined.data.vertices), len(joined.data.polygons)))

count, boundary = islands(joined.data)
print("JOIN|shape|islands=%d|boundary_edges=%d|materials=%d|uv_layers=%d|parent=%s|scale=(%.4f,%.4f,%.4f)"
      % (count, boundary, len(joined.data.materials), len(joined.data.uv_layers),
         joined.parent.name if joined.parent else "-",
         joined.scale.x, joined.scale.y, joined.scale.z))

# WORLD-SPACE IDENTITY: every point before must still exist after, and vice versa.
def keyed(pts, tol=1e-5):
    return sorted((round(p.x / tol), round(p.y / tol), round(p.z / tol)) for p in pts)


a, b = keyed(before), keyed(after)
same = a == b
worst = 0.0
if not same and len(a) == len(b):
    for pa, pb in zip(sorted(before, key=lambda p: (p.x, p.y, p.z)),
                      sorted(after, key=lambda p: (p.x, p.y, p.z))):
        worst = max(worst, (pa - pb).length)
print("JOIN|world_identity|same=%s|count_before=%d|count_after=%d|worst_point_delta=%.6f m"
      % (same, len(before), len(after), worst))

col = bpy.data.collections.get(COLLECTION)
print("JOIN|collection|%s" % (", ".join(sorted(o.name for o in col.objects)) if col else "MISSING"))

bpy.ops.wm.save_as_mainfile(filepath=bpy.path.abspath(out))
print("JOIN|saved|%s" % out)
