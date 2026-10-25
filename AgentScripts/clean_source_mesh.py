"""Close an imported garment's holes before it is remeshed, and report what was closed.

WHY THIS EXISTS. The police shirt arrived with **209 open boundary edges** across 19 small loops (all 3-24
vertices, 1-2 mm across) - a ripped or patchwork import, not a closed garment. That single fact explains three
separate symptoms that were being investigated as three separate problems:

  * no hem: the hem solve targets the lowest BOUNDARY LOOP, and this shirt has no large loop at all - what it
    has is a scatter of hole edges, so the "hem" it found was a hole, and the front panel never moved;
  * black smudges in the baked atlas: a hole leaves its neighbourhood unbaked, and the padding floods the gap
    with the nearest dark colour, which is what the render showed as shards on the chest and thighs;
  * poke-through counts that will not improve: the checks sample faces, and a mesh with holes has faces where
    the surface is not.

THE BAKE SOURCE IS NOT TOUCHED. This writes a SEPARATE `<name>_clean.blend`; the bake keeps reading the
original extraction, because the bake transfers colour through the source's own UVs and the faces added here
have no meaningful UV. Retopo reads the cleaned copy, the bake reads the original - each gets the mesh it
needs.

    blender -b <source.blend> --python AgentScripts/clean_source_mesh.py -- \
        --object Police_Shirt --output <clean.blend> [--weld 0.0002]

Reports the boundary-edge count before and after, so "closed" is a measurement rather than a hope.
"""
import sys
from collections import Counter

import bmesh
import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


NAME = opt("--object", "")
OUT = opt("--output", "")
WELD = float(opt("--weld", "0.0002"))
BLEND = opt("--blend", "")

if not NAME or not OUT:
    raise SystemExit("--object and --output are required")

# THE EXTRACTED SOURCE HAS TO BE OPENED HERE. This is launched with `--factory-startup` (an empty scene), so
# without this the lookup fails with `object 'X' is not a mesh in ` - an empty file path, which is exactly what
# the chain reported on its first cleaned run. Opening by argument also keeps the script usable on its own.
if BLEND:
    bpy.ops.wm.open_mainfile(filepath=BLEND)

ob = bpy.data.objects.get(NAME)
if ob is None or ob.type != "MESH":
    raise SystemExit("object %r is not a mesh in %s" % (NAME, BLEND or bpy.data.filepath))


def boundary_edges(mesh):
    use = Counter()
    for face in mesh.polygons:
        vs = list(face.vertices)
        for i in range(len(vs)):
            a, b = vs[i], vs[(i + 1) % len(vs)]
            use[(min(a, b), max(a, b))] += 1
    return sum(1 for n in use.values() if n == 1), sum(1 for n in use.values() if n > 2)


before_edges, before_nonmanifold = boundary_edges(ob.data)
print("CLEAN|%s|before|verts=%d|faces=%d|boundary_edges=%d|nonmanifold_edges=%d"
      % (NAME, len(ob.data.vertices), len(ob.data.polygons), before_edges, before_nonmanifold))

bm = bmesh.new()
bm.from_mesh(ob.data)
bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=WELD)
welded = len(bm.verts)

# Fill every hole. `sides=0` means no limit, and the loops here are 3-24 edges so none is a garment opening
# worth keeping - a shirt's own openings are holes too, and that is exactly what we want closed for remeshing:
# QuadRemesher produces a surface with no boundary, which is what a hem solve and a bake both want.
open_edges = [e for e in bm.edges if len(e.link_faces) == 1]
if open_edges:
    bmesh.ops.holes_fill(bm, edges=open_edges, sides=0)

# `holes_fill` DOES NOT CLOSE THEM ALL, and the measurement said so: 209 open edges -> 136, not 0. What is left
# is not a hole in a surface but a GAP BETWEEN PANELS - edges whose two sides belong to different patches - and
# no hole-filler joins those. A boundary loop can always be closed with one face, so each remaining loop is
# walked and capped. The cap is a single n-gon, which the remesher only needs as "closed"; it is never shaded.
def boundary_loops(bm):
    """Walk the open edges into ordered vertex loops."""
    adj = {}
    for e in bm.edges:
        if len(e.link_faces) == 1:
            for v in e.verts:
                adj.setdefault(v, set()).add(e)
    seen, loops = set(), []
    for start in list(adj):
        if start in seen:
            continue
        loop, current, previous = [], start, None
        while current is not None and current not in seen:
            seen.add(current)
            loop.append(current)
            nxt = None
            for e in adj.get(current, ()):
                other = e.other_vert(current)
                if other is not previous and other not in seen:
                    nxt = other
                    break
            previous, current = current, nxt
        if len(loop) >= 3:
            loops.append(loop)
    return loops


capped = 0
for loop in boundary_loops(bm):
    try:
        bm.faces.new(loop)
        capped += 1
    except ValueError:
        pass          # a face already spans these verts - the loop was closed by a previous cap
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)

bm.to_mesh(ob.data)
bm.free()
ob.data.update()

after_edges, after_nonmanifold = boundary_edges(ob.data)
print("CLEAN|%s|after|verts=%d|faces=%d|boundary_edges=%d|nonmanifold_edges=%d|welded_to=%d|capped=%d"
      % (NAME, len(ob.data.vertices), len(ob.data.polygons), after_edges, after_nonmanifold, welded, capped))

for other in list(bpy.data.objects):
    if other is not ob:
        bpy.data.objects.remove(other, do_unlink=True)
bpy.ops.wm.save_as_mainfile(filepath=OUT)
print("CLEAN|saved=%s" % OUT)
print("CLEAN_END")
