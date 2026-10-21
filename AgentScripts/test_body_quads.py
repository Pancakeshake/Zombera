"""Can the UMA body be turned back into quads, and do its natural edge loops sit where a shirt needs them?

This is the test that decides the whole pipeline. A garment cut from the body's own faces inherits clean
loops (neck, arm holes, hem) AND the body's vertex weights -- which is the only way to satisfy "arms in the
loops, neck in loops, body in the bottom loop" without a remesher guessing. But the body is stored as
triangles. If each triangle pair is really a quad, `tris_convert_to_quads` recovers it losslessly and the
ring walk below becomes unambiguous.

A "ring" here is the standard edge ring: within a quad, the two edges opposite each other continue the
ring. Around a tube (torso, limb) a ring is a closed cycle -- exactly the loop a garment boundary wants.

Usage:
    blender --background --factory-startup --python test_body_quads.py -- <file.blend>
        [--obj UMA_Human_Male] [--seeds "1.00,1.10,1.20,1.30,1.40,1.50,1.60,1.70"]
"""
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [--obj NAME] [--seeds z,z,z]")


def opt(name, default=None):
    return args[args.index(name) + 1] if name in args else default


PATH = args[0]
OBJ = opt("--obj", "UMA_Human_Male")
SEEDS = [float(s) for s in opt("--seeds", "0.90,1.00,1.10,1.20,1.30,1.40,1.50,1.60,1.70").split(",")]

bpy.ops.wm.open_mainfile(filepath=PATH)
src = bpy.data.objects[OBJ]

# Duplicate so the master is untouched, then convert to quads.
bpy.ops.object.select_all(action="DESELECT")
src.select_set(True)
bpy.context.view_layer.objects.active = src
bpy.ops.object.duplicate()
ob = bpy.context.view_layer.objects.active
ob.name = "Quad_Test"
ob.data.name = "Quad_Test"

print("QUAD obj=%s verts=%d faces=%d" % (ob.name, len(ob.data.vertices), len(ob.data.polygons)))

bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.mesh.tris_convert_to_quads(face_threshold=0.698132, shape_threshold=0.698132)
bpy.ops.object.mode_set(mode="OBJECT")

me = ob.data
quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
tri_f = sum(1 for p in me.polygons if len(p.vertices) == 3)
ngons = sum(1 for p in me.polygons if len(p.vertices) > 4)
print("QUAD after tris_convert_to_quads: faces=%d quads=%d(%.1f%%) tris=%d ngons=%d"
      % (len(me.polygons), quads, 100.0 * quads / max(1, len(me.polygons)), tri_f, ngons))

bm = bmesh.new()
bm.from_mesh(me)
bm.verts.ensure_lookup_table()
bm.faces.ensure_lookup_table()
bm.edges.ensure_lookup_table()

# valence census -- a clean quad mesh has almost every vertex at valence 4
val = {}
for v in bm.verts:
    val[len(v.link_edges)] = val.get(len(v.link_edges), 0) + 1
tot = sum(val.values())
print("QUAD valence census: " + "  ".join("%d:%d(%.0f%%)" % (k, v, 100.0 * v / tot)
                                          for k, v in sorted(val.items())))
non4 = sum(v for k, v in val.items() if k != 4)
print("QUAD non-valence-4 verts = %d / %d (%.1f%%)" % (non4, tot, 100.0 * non4 / tot))


def opposite_edge(face, edge):
    """The single edge of a quad that shares no vertex with `edge`."""
    ev = set(edge.verts)
    opp = [e for e in face.edges if not (set(e.verts) & ev)]
    return opp[0] if len(opp) == 1 else None


def walk_ring(edge, face, limit=4000):
    """Standard edge ring: e -> opposite edge in the quad -> next quad -> ... until it closes."""
    chain = []
    e, f = edge, face
    start = (e.index, f.index)
    while True:
        chain.append(e)
        opp = opposite_edge(f, e)
        if opp is None:
            break
        nf = [x for x in opp.link_faces if x is not f]
        if not nf:
            break
        e, f = opp, nf[0]
        if (e.index, f.index) == start or len(chain) > limit:
            break
    return chain


mw = ob.matrix_world
wco = {v.index: mw @ v.co for v in bm.verts}
maxabsx = max(abs(c.x) for c in wco.values())

print("QUAD --- ring walk from the front-centre vertex nearest each target height ---")
for z_target in SEEDS:
    # front-centre of the TORSO only: |x| small, y most negative (the model faces -Y), near z_target
    cands = [v for v in bm.verts
             if abs(wco[v.index].x) < 0.10 and abs(wco[v.index].z - z_target) < 0.05]
    if not cands:
        print("QUAD   z=%.2f  no torso vertex within 0.05" % z_target)
        continue
    seed = min(cands, key=lambda v: (wco[v.index].y, abs(wco[v.index].z - z_target)))
    # start on a roughly horizontal edge at the seed
    best, bestf = None, None
    for e in seed.link_edges:
        f = e.link_faces[0] if e.link_faces else None
        if f is None:
            continue
        dz = abs(wco[e.verts[0].index].z - wco[e.verts[1].index].z)
        if best is None or dz < best:
            best, bestf = dz, (e, f)
    if bestf is None:
        print("QUAD   z=%.2f  seed has no face" % z_target)
        continue
    chain = walk_ring(bestf[0], bestf[1])
    zs = [wco[v.index].z for e in chain for v in e.verts]
    xs = [wco[v.index].x for e in chain for v in e.verts]
    closed = "CLOSED" if len(chain) > 2 else "open"
    print("QUAD   z=%.2f  seed=(%+.3f, %+.3f, %+.3f)  ring_edges=%-4d %s  z=[%.3f..%.3f] x=[%+.3f..%+.3f]"
          % (z_target, wco[seed.index].x, wco[seed.index].y, wco[seed.index].z,
             len(chain), closed, min(zs), max(zs), min(xs), max(xs)))

bm.free()
print("DONE_QUAD")
