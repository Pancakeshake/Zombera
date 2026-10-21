"""Find and locate the HOLES in a mesh: boundary loops, non-manifold edges, and loose parts.

WHY LOCATION, NOT JUST A COUNT. "This mesh has 34 boundary edges" is not actionable - the question is
whether they are one hole in the dashboard, four holes where the wheels meet the arches, or a single open
edge around the whole underside. This walks the boundary-edge graph into connected loops and reports each
loop's SIZE and CENTROID in world space, so a hole can be attributed to a part of the model.

THREE DISTINCT DEFECTS, and they are not interchangeable:

    boundary edge     a face is missing - an actual hole. `len(link_faces) == 1`.
    non-manifold edge three or more faces share an edge. Remeshers produce these where two shells meet,
                      and they render as z-fighting slivers rather than as a hole.
    wire / loose      an edge or vertex with no faces at all - debris the remesher left behind.

A retopo SHOULD generally be watertight, but a remesher working on a source that is itself open will
faithfully reproduce the opening, so the source is measured too: a hole present in both is an input
problem that no amount of extra polygons will close, and has to be filled before remeshing.

Usage:
    blender -b --factory-startup --python check-mesh-holes.py -- <file.blend> <object> [--top N]
"""
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <file.blend> <object> [--top N]")

PATH, NAME = args[0], args[1]
TOP = int(args[args.index("--top") + 1]) if "--top" in args else 12

bpy.ops.wm.open_mainfile(filepath=PATH)
obj = bpy.data.objects.get(NAME)
if obj is None or obj.type != "MESH":
    raise SystemExit("mesh object %r not found in %s" % (NAME, PATH))

mw = obj.matrix_world
bm = bmesh.new()
bm.from_mesh(obj.data)
bm.edges.ensure_lookup_table()
bm.verts.ensure_lookup_table()

print("HOLES file=%s object=%s verts=%d faces=%d edges=%d"
      % (PATH, NAME, len(bm.verts), len(bm.faces), len(bm.edges)))

boundary = [e for e in bm.edges if len(e.link_faces) == 1]
nonmanifold = [e for e in bm.edges if len(e.link_faces) > 2]
wire = [e for e in bm.edges if len(e.link_faces) == 0]

print("HOLES boundary_edges=%d  non_manifold_edges=%d  wire_edges=%d"
      % (len(boundary), len(nonmanifold), len(wire)))

# Euler characteristic. For a closed orientable surface of genus g, V - E + F = 2 - 2g. Reported because a
# negative chi with zero boundary edges means the mesh self-intersects or has interior shells, which looks
# like a hole from outside and is a different fix.
chi = len(bm.verts) - len(bm.edges) + len(bm.faces)
print("HOLES euler_characteristic=%d  (2 = closed sphere-like, <2 with 0 boundary = extra shells)"
      % chi)


def clusters(edges):
    """Group edges into connected components over shared vertices."""
    remaining = set(edges)
    out = []
    while remaining:
        seed = remaining.pop()
        group = [seed]
        stack = [seed]
        while stack:
            e = stack.pop()
            for v in e.verts:
                for other in v.link_edges:
                    if other in remaining and len(other.link_faces) == len(seed.link_faces):
                        remaining.discard(other)
                        group.append(other)
                        stack.append(other)
        out.append(group)
    return out


if boundary:
    groups = clusters(boundary)
    groups.sort(key=len, reverse=True)
    print("HOLES %d boundary loop(s); largest %d shown:" % (len(groups), min(TOP, len(groups))))
    for i, g in enumerate(groups[:TOP]):
        pts = [mw @ v.co for e in g for v in e.verts]
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        c = (lo + hi) * 0.5
        # The loop's own extent says whether it is a pinhole or a missing panel.
        size = hi - lo
        print("HOLES   loop %-2d edges=%-4d centre=(%7.4f, %7.4f, %7.4f)  size=(%.4f, %.4f, %.4f)"
              % (i + 1, len(g), c.x, c.y, c.z, size.x, size.y, size.z))

if nonmanifold:
    groups = clusters(nonmanifold)
    print("HOLES %d non-manifold group(s):" % len(groups))
    for i, g in enumerate(groups[:TOP]):
        pts = [mw @ v.co for e in g for v in e.verts]
        c = Vector((sum(p.x for p in pts) / len(pts), sum(p.y for p in pts) / len(pts),
                    sum(p.z for p in pts) / len(pts)))
        print("HOLES   nm %-2d edges=%-4d centre=(%7.4f, %7.4f, %7.4f)" % (i + 1, len(g), c.x, c.y, c.z))

bm.free()
print("DONE_HOLES")
