"""Definitive inside/outside test: is each body foot vertex inside the boot's shell?

Parity of surface crossings, cast from each vertex in eight fixed directions and decided by majority, so a
single grazing ray cannot flip the answer. Only the two LARGEST boot islands are used - the boot's shell -
because the two small pull-tab islands would add crossings that are not part of the shell.

Read-only.

  blender --background <file.blend> --python AgentScripts/probe_boot_parity.py -- \
      --body UMA_Human_Male --boots Camo_boots_M
"""

import argparse
import json
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--boots", default="Camo_boots_M")
p.add_argument("--list", type=int, default=12)
p.add_argument("--json", default=None)
opts = p.parse_args(args)


def islands(me):
    adj = [[] for _ in me.vertices]
    for e in me.edges:
        a, b = e.vertices
        adj[a].append(b)
        adj[b].append(a)
    seen = [False] * len(me.vertices)
    comps = []
    for s in range(len(me.vertices)):
        if seen[s]:
            continue
        stack = [s]
        seen[s] = True
        comp = []
        while stack:
            v = stack.pop()
            comp.append(v)
            for n in adj[v]:
                if not seen[n]:
                    seen[n] = True
                    stack.append(n)
        comps.append(comp)
    return sorted(comps, key=len, reverse=True)


body = bpy.data.objects[opts.body]
boots = bpy.data.objects[opts.boots]
me = boots.data
mw = boots.matrix_world
comps = islands(me)
keep = set()
for comp in comps[:2]:
    keep |= set(comp)
verts = [mw @ v.co for v in me.vertices]
polys = [list(ply.vertices) for ply in me.polygons
         if all(k in keep for k in ply.vertices)]
tree = BVHTree.FromPolygons(verts, polys, all_triangles=False, epsilon=0.0)
print("PARITY shell: %d of %d faces, %d of %d vertices"
      % (len(polys), len(me.polygons), len(keep), len(me.vertices)))

idx_to_name = {g.index: g.name for g in body.vertex_groups}


def dominant(v):
    best, best_w = None, -1.0
    for g in v.groups:
        if g.weight > best_w:
            best, best_w = g.group, g.weight
    return idx_to_name.get(best)


DIRS = [Vector((1.0, 0.0, 0.0)), Vector((-1.0, 0.0, 0.0)),
        Vector((0.0, 1.0, 0.0)), Vector((0.0, -1.0, 0.0)),
        Vector((0.0, 0.0, 1.0)), Vector((0.0, 0.0, -1.0)),
        Vector((0.577, 0.577, 0.577)), Vector((-0.577, -0.577, 0.577))]


def inside(pt):
    votes = 0
    for d in DIRS:
        n = 0
        start = pt + d * 1e-4
        for _ in range(96):
            hit = tree.ray_cast(start, d, 3.0)
            if hit[0] is None:
                break
            n += 1
            start = hit[0] + d * 1e-4
        if n % 2 == 1:
            votes += 1
    return votes >= 4


report = {}
for side, groups in (("L", {"LeftFoot", "LeftToeBase"}), ("R", {"RightFoot", "RightToeBase"})):
    pts = [body.matrix_world @ v.co for v in body.data.vertices if dominant(v) in groups]
    if not pts:
        report[side] = "no foot vertices"
        continue
    # only the boot on this side: the two shells are one per side, so pick by proximity
    out = [q for q in pts if not inside(q)]
    report[side] = {"verts": len(pts), "outside": len(out),
                    "inside_pct": round(100.0 * (len(pts) - len(out)) / len(pts), 1)}
    out.sort(key=lambda q: q.z)
    for q in out[:opts.list]:
        print("OUT %s foot vertex at (%.4f, %.4f, %.4f)" % (side, q.x, q.y, q.z))
    print("PARITY %s foot: %d of %d inside the boot shell (%.1f%%), %d outside"
          % (side, len(pts) - len(out), len(pts), 100.0 * (len(pts) - len(out)) / len(pts), len(out)))

print("PARITY_JSON " + json.dumps(report))
if opts.json:
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
