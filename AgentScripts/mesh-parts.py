"""Break a mesh into its connected components and report each one's size and extent.

WHY THIS EXISTS. A remesh of a mesh with NON-MANIFOLD junctions has to cut somewhere, and one way it fails
is by returning the surface as many loose shells. A count alone cannot tell debris from a legitimate part -
a backpack's buckles and straps are separate shells on purpose - so this reports each component's FACE
COUNT and its bounding box, which is what separates "a 3-face flake floating off the shoulder" from "the
second strap".

Usage:
    blender --background --factory-startup --python mesh-parts.py -- <file.blend> <object> [--min-faces N]
"""
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <file.blend> <object> [--min-faces N]")

PATH, NAME = args[0], args[1]
MIN_FACES = int(args[args.index("--min-faces") + 1]) if "--min-faces" in args else 1

bpy.ops.wm.open_mainfile(filepath=PATH)
obj = bpy.data.objects.get(NAME)
if obj is None:
    raise SystemExit("no object %r in %s" % (NAME, PATH))

bm = bmesh.new()
bm.from_mesh(obj.data)
bm.verts.ensure_lookup_table()
bm.faces.ensure_lookup_table()

# Flood the face graph, not the vertex graph: two shells that share only a vertex are separate parts.
seen = set()
parts = []
for f in bm.faces:
    if f.index in seen:
        continue
    stack = [f]
    seen.add(f.index)
    faces = []
    while stack:
        cur = stack.pop()
        faces.append(cur)
        for e in cur.edges:
            for nb in e.link_faces:
                if nb.index not in seen:
                    seen.add(nb.index)
                    stack.append(nb)
    co = [obj.matrix_world @ v.co for fa in faces for v in fa.verts]
    lo = Vector((min(c.x for c in co), min(c.y for c in co), min(c.z for c in co)))
    hi = Vector((max(c.x for c in co), max(c.y for c in co), max(c.z for c in co)))
    parts.append((len(faces), (hi - lo).length, (lo + hi) / 2.0))

parts.sort(key=lambda p: -p[0])
total = sum(p[0] for p in parts)
print("PARTS file=%s object=%r faces=%d components=%d" % (PATH, NAME, total, len(parts)))
cume = 0
for i, (n, span, centre) in enumerate(parts):
    cume += n
    flag = "" if n >= MIN_FACES else "  <- below --min-faces"
    if i < 20 or n >= MIN_FACES:
        print("PARTS  #%-3d faces=%-6d (%5.2f%%)  span=%.4f  centre=(%+.3f, %+.3f, %+.3f)%s"
              % (i + 1, n, 100.0 * n / total, span, centre.x, centre.y, centre.z, flag))
    elif i == 20:
        print("PARTS  ... %d more component(s) below the listing threshold" % (len(parts) - 20))
small = [p for p in parts if p[0] < MIN_FACES]
print("PARTS  SUMMARY components=%d  largest=%d faces (%.1f%%)  components<%d faces: %d (%.1f%% of faces)"
      % (len(parts), parts[0][0], 100.0 * parts[0][0] / total, MIN_FACES, len(small),
         100.0 * sum(p[0] for p in small) / total))
print("DONE_PARTS")
