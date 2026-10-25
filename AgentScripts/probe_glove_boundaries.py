"""Count the fitted glove's OPEN BOUNDARY LOOPS and NON-MANIFOLD edges, and say where they are.

A pink slash through a glove can be one of two things and they need opposite fixes:

  * SKIN IN FRONT OF CLOTH  - the mesh is closed, the body simply pokes through a coarse face. More clearance
    or better tube centring fixes it, and no topology work will.
  * A HOLE / TEAR           - the surface itself is open. That is a placement problem (two adjacent vertices
    moved by very different amounts) or a source problem, and pushing the surface out only hides it.

Eyeballing the render cannot tell them apart on a dark cloth: with the body hidden, "skin through a gap" and
"the inside of the shell seen through a fold" both read as a dark patch. Counting boundary edges can.

    blender -b <fitted.blend> --python AgentScripts/probe_glove_boundaries.py -- --object Swat_Gloves_F

The source glove is expected to be OPEN AT THE CUFF ONLY - one boundary loop per hand at the cuff, where the
arm enters. Anything else is a tear.
"""
import sys
from collections import Counter

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


NAME = opt("--object", "Swat_Gloves_M")


def reopen():
    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        for kid in lc.children:
            walk(kid)
    walk(bpy.context.view_layer.layer_collection)
    bpy.context.view_layer.update()


reopen()
ob = bpy.data.objects[NAME]
depsgraph = bpy.context.evaluated_depsgraph_get()
ev = ob.evaluated_get(depsgraph)
mesh = ev.to_mesh()
matrix = ev.matrix_world
pts = [matrix @ v.co for v in mesh.vertices]
edges = [tuple(e.vertices) for e in mesh.edges]
faces = [tuple(p.vertices) for p in mesh.polygons]
ev.to_mesh_clear()

# how many faces touch each edge
use = Counter()
for face in faces:
    for i in range(len(face)):
        a, b = face[i], face[(i + 1) % len(face)]
        use[(min(a, b), max(a, b))] += 1

boundary = [e for e in edges if use[(min(e), max(e))] == 1]
nonmanifold = [e for e in edges if use[(min(e), max(e))] > 2]

# group boundary edges into loops so a single cuff opening does not read as 40 separate holes
parent = {v: v for e in boundary for v in e}


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


for a, b in boundary:
    ra, rb = find(a), find(b)
    if ra != rb:
        parent[ra] = rb

loops = {}
for a, b in boundary:
    loops.setdefault(find(a), []).append((a, b))

print("BND|%s|verts=%d|faces=%d|boundary_edges=%d|nonmanifold_edges=%d|loops=%d"
      % (NAME, len(pts), len(faces), len(boundary), len(nonmanifold), len(loops)))
for root, members in sorted(loops.items(), key=lambda kv: -len(kv[1])):
    verts = sorted({v for e in members for v in e})
    xs = [pts[v] for v in verts]
    lo = (min(p.x for p in xs), min(p.y for p in xs), min(p.z for p in xs))
    hi = (max(p.x for p in xs), max(p.y for p in xs), max(p.z for p in xs))
    print("BND|loop|edges=%d|verts=%d|lo=(%.3f, %.3f, %.3f)|hi=(%.3f, %.3f, %.3f)"
          % (len(members), len(verts), lo[0], lo[1], lo[2], hi[0], hi[1], hi[2]))
for e in nonmanifold[:10]:
    p = pts[e[0]]
    print("BND|nonmanifold|v=%d,%d|at=(%.3f, %.3f, %.3f)" % (e[0], e[1], p.x, p.y, p.z))
print("BND_END")
