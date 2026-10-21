"""Verify a batch of retopo results against their own pre-remesh sources, in one launch.

Stage 1 preserves the source transform and replaces the geometry, so the two things that can silently go
wrong are a SCALE/POSE shift (the remesh targeted the wrong space) and lost or shrunken surface. Both are
visible by comparing the retopo object against the `<name>_source` copy that `--keep-source` left beside
it in the same file - which is why this reads one file per garment rather than two.

Boundary/non-manifold counts are reported on BOTH sides on purpose: a remesher reproduces an open boundary
faithfully and never closes one, so a hole present in both is an input property, not a retopo defect.

Usage:
    blender --background --factory-startup --python verify-clothes-retopo.py -- <work-dir> <quads> <names...>
"""
import os
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 3:
    raise SystemExit("usage: ... -- <work-dir> <quads> <name> [name...]")

WORK, QUADS = args[0], args[1]
NAMES = args[2:]


def stats(me):
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
    return tris, quads


def topology(obj):
    """Boundary and non-manifold edge counts, via bmesh so they reflect the evaluated mesh."""
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    boundary = sum(1 for e in bm.edges if len(e.link_faces) == 1)
    nonman = sum(1 for e in bm.edges if len(e.link_faces) > 2)
    wire = sum(1 for e in bm.edges if len(e.link_faces) == 0)
    parts = 0
    seen = set()
    for v in bm.verts:
        if v.index in seen:
            continue
        parts += 1
        stack = [v]
        seen.add(v.index)
        while stack:
            cur = stack.pop()
            for e in cur.link_edges:
                o = e.other_vert(cur)
                if o.index not in seen:
                    seen.add(o.index)
                    stack.append(o)
    bm.free()
    return boundary, nonman, wire, parts


def dims(obj):
    world = [obj.matrix_world @ v.co for v in obj.data.vertices]
    lo = Vector((min(c.x for c in world), min(c.y for c in world), min(c.z for c in world)))
    hi = Vector((max(c.x for c in world), max(c.y for c in world), max(c.z for c in world)))
    return hi - lo, lo, hi


print("VERIFY work=%s quads=%s" % (WORK, QUADS))
for name in NAMES:
    path = os.path.join(WORK, "%s_%s.blend" % (name, QUADS))
    print("VERIFY ---")
    if not os.path.exists(path):
        print("VERIFY %-11s MISSING %s" % (name, path))
        continue
    bpy.ops.wm.open_mainfile(filepath=path)

    retopo = bpy.data.objects.get(name)
    source = bpy.data.objects.get("%s_source" % name)
    if retopo is None:
        print("VERIFY %-11s no object %r in %s" % (name, name, path))
        continue

    r_tris, r_quads = stats(retopo.data)
    r_polys = len(retopo.data.polygons)
    r_dim, r_lo, r_hi = dims(retopo)
    r_uv = [uv.name for uv in retopo.data.uv_layers]
    r_b, r_nm, r_w, r_parts = topology(retopo)
    print("VERIFY %-11s RETOPO  verts=%-6d polys=%-6d tris=%-6d quads=%-5d(%.1f%%) uv=%s"
          % (name, len(retopo.data.vertices), r_polys, r_tris, r_quads,
             100.0 * r_quads / max(1, r_polys), r_uv or "NONE"))
    print("VERIFY %-11s   dims=(%.4f, %.4f, %.4f)  z %.4f..%.4f  boundary=%d nonmanifold=%d wire=%d parts=%d"
          % ("", r_dim.x, r_dim.y, r_dim.z, r_lo.z, r_hi.z, r_b, r_nm, r_w, r_parts))

    if source is None:
        print("VERIFY %-11s   NO SOURCE COPY - cannot compare" % "")
        continue

    s_tris, s_quads = stats(source.data)
    s_polys = len(source.data.polygons)
    s_dim, s_lo, s_hi = dims(source)
    s_uv = [uv.name for uv in source.data.uv_layers]
    s_b, s_nm, s_w, s_parts = topology(source)
    print("VERIFY %-11s SOURCE  verts=%-6d polys=%-6d tris=%-6d uv=%s"
          % ("", len(source.data.vertices), s_polys, s_tris, s_uv or "NONE"))
    print("VERIFY %-11s   dims=(%.4f, %.4f, %.4f)  z %.4f..%.4f  boundary=%d nonmanifold=%d wire=%d parts=%d"
          % ("", s_dim.x, s_dim.y, s_dim.z, s_lo.z, s_hi.z, s_b, s_nm, s_w, s_parts))

    # A scale or pose error shows up here first: the remesh should not change how big the garment is.
    dd = (r_dim - s_dim)
    pct = 100.0 * dd.length / max(1e-9, s_dim.length)
    centre_shift = ((r_lo + r_hi) / 2.0 - (s_lo + s_hi) / 2.0).length
    print("VERIFY %-11s   DELTA dims=(%+.4f, %+.4f, %+.4f) |d|=%.4f (%.2f%%)  centre_shift=%.5f  reduction=%.1fx"
          % ("", dd.x, dd.y, dd.z, dd.length, pct, centre_shift,
             float(s_polys) / max(1, r_polys)))
    verdict = "OK" if pct < 2.0 and centre_shift < 0.01 else "SUSPECT"
    print("VERIFY %-11s   VERDICT %s" % ("", verdict))
print("DONE_VERIFY")
