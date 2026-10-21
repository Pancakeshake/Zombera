"""Plane-fit every boundary loop of a garment and report its centre, normal and radius.

WHY NOT PCA ON "THE SLEEVE VERTS": that was tried and it lied. Thresholding |x| > f*max|x| to isolate a
sleeve also catches the whole flank of the torso, and the dominant variance of a tall thin slab is
vertical -- so a T-posed shirt measured "83 degrees below horizontal". A boundary LOOP is unambiguous:
a cuff is exactly one closed boundary loop, and the normal of its best-fit plane IS the arm axis.

Usage:
    blender --background --factory-startup --python probe_loops.py -- <file.blend>
        [--objs A,B] [--min-edges 20]
"""
import math
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [--objs A,B] [--min-edges N]")


def opt(name, default=None):
    return args[args.index(name) + 1] if name in args else default


PATH = args[0]
WANT = opt("--objs")
MIN_EDGES = int(opt("--min-edges", "20"))

bpy.ops.wm.open_mainfile(filepath=PATH)

if WANT:
    names = [n.strip() for n in WANT.split(",") if n.strip()]
    obs = [bpy.data.objects[n] for n in names if n in bpy.data.objects]
else:
    obs = [o for o in bpy.data.objects if o.type == "MESH"]

print("LOOPS file=%s objects=%d" % (PATH, len(obs)))

for ob in obs:
    me = ob.data
    mw = ob.matrix_world
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()

    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    if not boundary:
        print("LOOPS --- %s: no boundary edges (closed solid)" % ob.name)
        bm.free()
        continue

    adj = {}
    for e in boundary:
        for v in e.verts:
            adj.setdefault(v.index, []).append(e)
    loops, used = [], set()
    for e in boundary:
        if e.index in used:
            continue
        comp, stack = [], [e]
        used.add(e.index)
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for v in cur.verts:
                for ne in adj.get(v.index, []):
                    if ne.index not in used:
                        used.add(ne.index)
                        stack.append(ne)
        loops.append(comp)
    loops.sort(key=len, reverse=True)

    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    print("LOOPS --- %s  verts=%d tris=%d  boundary_edges=%d loops=%d"
          % (ob.name, len(me.vertices), tris, len(boundary), len(loops)))

    for i, comp in enumerate(loops):
        if len(comp) < MIN_EDGES:
            continue
        vs = sorted({v.index for e in comp for v in e.verts})
        P = np.array([[*(mw @ bm.verts[j].co)] for j in vs], dtype=float)
        c = P.mean(axis=0)
        d = P - c
        cov = d.T @ d / max(1, len(P))
        w, vecs = np.linalg.eigh(cov)
        nrm = vecs[:, 0]                       # smallest eigenvalue -> plane normal
        if nrm[2] > 0:
            nrm = -nrm                         # point it downward-ish for readability
        if nrm[0] < 0:                         # and outward on +x for the left sleeve
            nrm = -nrm
        rad = float(np.linalg.norm(d, axis=1).mean())
        ang = math.degrees(math.asin(max(-1.0, min(1.0, -nrm[2]))))
        # signed area -> how planar the loop is
        planarity = float(math.sqrt(max(0.0, w[0])) / max(1e-9, math.sqrt(max(1e-12, w[1]))))
        print("LOOPS   loop[%d] edges=%-4d nverts=%-4d centre=(%+.3f, %+.3f, %+.3f) radius=%.3f"
              % (i, len(comp), len(vs), c[0], c[1], c[2], rad))
        print("LOOPS            normal=(%+.3f, %+.3f, %+.3f)  -> %.1f deg below horizontal | planarity=%.3f"
              % (nrm[0], nrm[1], nrm[2], ang, planarity))

    bm.free()

print("DONE_LOOPS")
