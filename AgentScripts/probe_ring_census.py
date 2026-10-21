"""Complete edge-ring census of a quad mesh: every closed ring, classified by orientation.

Seeding a ring walk from a vertex is unreliable -- on the UMA body it walked a vertical seam instead of a
horizontal ring, because which of a vertex's edges is "the horizontal one" depends on local quad
orientation. So census EVERY ring instead and classify by z-spread. A ring with a small z-spread is a
horizontal loop -- the kind a garment boundary (hem, cuff, collar) must land on.

Usage:
    blender --background --factory-startup --python probe_ring_census.py -- <file.blend>
        [--obj UMA_Human_Male] [--min-edges 6] [--quads]
"""
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [--obj NAME] [--min-edges N] [--quads]")


def opt(name, default=None):
    return args[args.index(name) + 1] if name in args else default


PATH = args[0]
OBJ = opt("--obj", "UMA_Human_Male")
MIN_EDGES = int(opt("--min-edges", "6"))
QUADS = "--quads" in args

bpy.ops.wm.open_mainfile(filepath=PATH)
src = bpy.data.objects[OBJ]

bpy.ops.object.select_all(action="DESELECT")
src.select_set(True)
bpy.context.view_layer.objects.active = src
if QUADS:
    bpy.ops.object.duplicate()
    ob = bpy.context.view_layer.objects.active
    ob.name = "Ring_Test"
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.tris_convert_to_quads(face_threshold=0.698132, shape_threshold=0.698132)
    bpy.ops.object.mode_set(mode="OBJECT")
    me = ob.data
    q = sum(1 for p in me.polygons if len(p.vertices) == 4)
    print("RING quads=%d/%d (%.1f%%)" % (q, len(me.polygons), 100.0 * q / len(me.polygons)))
else:
    ob = src
    me = ob.data

bm = bmesh.new()
bm.from_mesh(me)
bm.verts.ensure_lookup_table()
bm.faces.ensure_lookup_table()
bm.edges.ensure_lookup_table()
for f in bm.faces:
    f.index = f.index  # ensure indices are set

mw = ob.matrix_world
W = {v.index: mw @ v.co for v in bm.verts}


def opposite_edge(face, edge):
    ev = set(edge.verts)
    opp = [e for e in face.edges if not (set(e.verts) & ev)]
    return opp[0] if len(opp) == 1 else None


def walk(edge, face):
    """Edge ring: step to the opposite edge of the quad, through to its other face, repeat."""
    chain = []
    e, f = edge, face
    start = (e.index, f.index)
    while True:
        chain.append(e)
        opp = opposite_edge(f, e)
        if opp is None:
            return chain, False
        nf = [x for x in opp.link_faces if x is not f]
        if not nf:
            return chain, False
        e, f = opp, nf[0]
        if (e.index, f.index) == start:
            return chain, True
        if len(chain) > 6000:
            return chain, False


seen = set()
rings = []
for e in bm.edges:
    for f in e.link_faces:
        if (e.index, f.index) in seen:
            continue
        chain, closed = walk(e, f)
        for i, ce in enumerate(chain):
            cf = f  # mark both directions loosely; duplicates are cheap and harmless here
        for ce in chain:
            for cf in ce.link_faces:
                seen.add((ce.index, cf.index))
        if len(chain) >= MIN_EDGES:
            rings.append((chain, closed))

print("RING total_rings>=%d : %d" % (MIN_EDGES, len(rings)))

horiz, other = [], []
for chain, closed in rings:
    vs = {v.index for e in chain for v in e.verts}
    zs = [W[i].z for i in vs]
    xs = [W[i].x for i in vs]
    ys = [W[i].y for i in vs]
    rec = (len(chain), closed, sum(zs) / len(zs), max(zs) - min(zs),
           min(xs), max(xs), min(ys), max(ys))
    if max(zs) - min(zs) < 0.020:
        horiz.append(rec)
    else:
        other.append(rec)

print("RING horizontal_rings=%d  non_horizontal=%d" % (len(horiz), len(other)))
print("RING --- HORIZONTAL rings, by height (these are the garment-boundary candidates) ---")
for n, closed, zc, zspan, x0, x1, y0, y1 in sorted(horiz, key=lambda r: r[2]):
    kind = "torso" if (x0 < -0.05 and x1 > 0.05) else ("left" if x1 > 0 else "right")
    print("RING   z=%.3f  edges=%-4d %-7s zspan=%.4f x=[%+.3f..%+.3f] y=[%+.3f..%+.3f]"
          % (zc, n, ("CLOSED" if closed else "open") + "/" + kind, zspan, x0, x1, y0, y1))

print("RING --- non-horizontal rings, by edge count ---")
for n, closed, zc, zspan, x0, x1, y0, y1 in sorted(other, key=lambda r: -r[0])[:20]:
    print("RING   edges=%-4d zc=%.3f zspan=%.3f x=[%+.3f..%+.3f]" % (n, zc, zspan, x0, x1))

bm.free()
print("DONE_RING")
