"""List a fitted garment's OPEN BOUNDARY LOOPS with their height and span.

A hem is an EDGE, and which edge is the hem is not obvious on an imported garment: a shirt can carry a hem loop,
two cuff loops, a neck loop AND a separate front-panel edge. Anything that moves "the hem" has to pick the right
one, so this prints them: size, mean/lowest z, and the y span that says whether a loop runs around the body (a
hem) or sits on one face of it (a panel edge).

    blender -b <fitted.blend> --python AgentScripts/probe_garment_loops.py -- --object Police_Shirt_M
"""
import sys
from collections import Counter

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


NAME = opt("--object", "Police_Shirt_M")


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
dg = bpy.context.evaluated_depsgraph_get()
ev = ob.evaluated_get(dg)
mesh = ev.to_mesh()
mw = ev.matrix_world
pts = [mw @ v.co for v in mesh.vertices]
tris = [tuple(p.vertices) for p in mesh.polygons]
ev.to_mesh_clear()

use = Counter()
for face in tris:
    for i in range(len(face)):
        a, b = face[i], face[(i + 1) % len(face)]
        use[(min(a, b), max(a, b))] += 1
boundary = [e for e, n in use.items() if n == 1]
print("LOOP|%s|verts=%d|faces=%d|boundary_edges=%d" % (NAME, len(pts), len(tris), len(boundary)))
if not boundary:
    print("LOOP_END")
    raise SystemExit(0)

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
    loops.setdefault(find(a), set()).update((a, b))
for verts in sorted(loops.values(), key=lambda vs: sum(pts[v].z for v in vs) / len(vs)):
    zs = [pts[v].z for v in verts]
    ys = [pts[v].y for v in verts]
    xs = [pts[v].x for v in verts]
    print("LOOP|n=%3d|z_mean=%.4f|z_min=%.4f|z_max=%.4f|y=%.3f..%.3f|width=%.3f"
          % (len(verts), sum(zs) / len(zs), min(zs), max(zs), min(ys), max(ys), max(xs) - min(xs)))
print("LOOP_END")
