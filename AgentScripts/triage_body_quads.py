"""Test whether UMA_Human_Male's triangles are a triangulated QUAD mesh, and whether Tris-to-Quads restores it.

WHY THIS MATTERS. The "build the shirt from the body's own faces" approach depends entirely on the body
having quad edge rings - a garment cut from it inherits the arm holes, neck and hem loops, and the weights,
with no remesher guessing. Measured, the body in the master is 100% triangles with ZERO horizontal edge
rings, which makes that approach impossible as-is.

But a triangle-only body is usually a QUAD body that something triangulated - an FBX round trip does exactly
that, and the master was assembled by merging UMA through FBX. If the quads come back under Tris-to-Quads
then the rings come back with them and the approach is viable. If they do not, the body is genuinely
triangular and the approach needs a quad body supplied from elsewhere.

Usage:
    blender --background --factory-startup --python triage_body_quads.py -- <file.blend> [--obj NAME]
"""
import sys

import bmesh
import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [--obj NAME]")

blend = args[0]
obj_name = "UMA_Human_Male"
if "--obj" in args:
    obj_name = args[args.index("--obj") + 1]

bpy.ops.wm.open_mainfile(filepath=blend)
obj = bpy.data.objects.get(obj_name)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh object %r in %s" % (obj_name, blend))


def census(bm, label):
    quads = sum(1 for f in bm.faces if len(f.verts) == 4)
    tris = sum(1 for f in bm.faces if len(f.verts) == 3)
    ngons = sum(1 for f in bm.faces if len(f.verts) > 4)

    # A horizontal ring = a closed loop of edges whose verts share a narrow Z band.
    rings = 0
    ring_edges = []
    seen = set()
    for e in bm.edges:
        if e.index in seen:
            continue
        loop = [e]
        seen.add(e.index)
        v = e.verts[1]
        prev = e
        closed = False
        while True:
            nxt = None
            for cand in v.link_edges:
                if cand is prev or cand.index in seen:
                    continue
                nxt = cand
                break
            if nxt is None:
                break
            # keep walking only while the ring stays horizontal-ish
            seen.add(nxt.index)
            loop.append(nxt)
            v = nxt.other_vert(v)
            prev = nxt
            if v is loop[0].verts[0]:
                closed = True
                break
        if not closed or len(loop) < 6:
            continue
        zs = [vv.co.z for ed in loop for vv in ed.verts]
        if (max(zs) - min(zs)) < 0.02:
            rings += 1
            ring_edges.append(len(loop))

    ring_edges.sort(reverse=True)
    print("CENSUS %-10s faces=%d quads=%d tris=%d ngons=%d horizontal_rings=%d top=%s"
          % (label, len(bm.faces), quads, tris, ngons, rings, ring_edges[:10]))
    return quads


bm = bmesh.new()
bm.from_mesh(obj.data)
bm.faces.ensure_lookup_table()
bm.edges.ensure_lookup_table()
before = census(bm, "BEFORE")

# Tris to Quads, the same operator Alt+J runs.
result = bmesh.ops.join_triangles(
    bm, faces=bm.faces[:], angle_face_threshold=0.698, angle_shape_threshold=0.698,
    cmp_seam=False, cmp_sharp=False, cmp_uvs=False, cmp_materials=False)
bm.faces.ensure_lookup_table()
bm.edges.ensure_lookup_table()
after = census(bm, "AFTER")

print("JOIN faces_created=%d faces_removed=%d" % (len(result.get("faces", [])), 0))
print("VERDICT quads_before=%d quads_after=%d -> %s"
      % (before, after, "QUAD BODY RECOVERABLE" if after > before * 2 else "still triangular"))
bm.free()
print("DONE_TRIAGE")
