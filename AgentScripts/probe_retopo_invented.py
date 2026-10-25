"""Find retopo faces that have NO authored surface under them - geometry the remesher invented.

Quad Remesher returns a closed surface, so where an authored shell is open or doubled it can stretch a membrane across
a gap. Such a face is far from every authored face, and the faces that make up one membrane are CONNECTED, which is
what separates an invented sheet from a few faces that are merely far because the authored mesh is coarse there.

For each retopo face: exact distance from its centre to the authored surface (BVH), then connected patches of the faces
over `--far`, each reported with size, height, footprint and how far it sits.

Usage:
  blender -b <Item>_padded.blend --python AgentScripts/probe_retopo_invented.py -- --item Police_Hat --far 0.03 --out <txt>
"""
import argparse
import sys
from collections import defaultdict

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser(prog="probe_retopo_invented")
parser.add_argument("--item", required=True)
parser.add_argument("--far", type=float, default=0.03, help="source units; the cap is ~0.45 tall here")
parser.add_argument("--out", required=True)
parser.add_argument("--json", default="", help="also write per-face distances for plotting")
opts = parser.parse_args(argv)


def world(obj):
    return [obj.matrix_world @ v.co for v in obj.data.vertices], [tuple(p.vertices) for p in obj.data.polygons]


src_pts, src_polys = world(bpy.data.objects[opts.item + "_source"])
ret_pts, ret_polys = world(bpy.data.objects[opts.item])
bvh = BVHTree.FromPolygons(src_pts, src_polys, all_triangles=False)
z0 = min(p.z for p in ret_pts)

dist = []
for poly in ret_polys:
    c = sum((ret_pts[i] for i in poly), Vector()) / len(poly)
    loc, _n, _i, d = bvh.find_nearest(c, 10.0)
    dist.append(d if loc is not None else 9.9)

far = [d > opts.far for d in dist]
edge_faces = defaultdict(list)
for index, poly in enumerate(ret_polys):
    for k in range(len(poly)):
        a, b = poly[k], poly[(k + 1) % len(poly)]
        edge_faces[(min(a, b), max(a, b))].append(index)
seen, patches = set(), []
for start in range(len(ret_polys)):
    if not far[start] or start in seen:
        continue
    stack, patch = [start], []
    seen.add(start)
    while stack:
        f = stack.pop()
        patch.append(f)
        poly = ret_polys[f]
        for k in range(len(poly)):
            a, b = poly[k], poly[(k + 1) % len(poly)]
            for g in edge_faces[(min(a, b), max(a, b))]:
                if far[g] and g not in seen:
                    seen.add(g)
                    stack.append(g)
    patches.append(sorted(patch))

ordered = sorted(dist)
lines = ["%s retopo: %d faces; distance to the authored surface median %.4f, p95 %.4f, max %.4f; %d over %.3f"
         % (opts.item, len(dist), ordered[len(ordered) // 2], ordered[int(0.95 * len(ordered))], ordered[-1],
            sum(far), opts.far)]
for n, patch in enumerate(sorted(patches, key=len, reverse=True)):
    cs = [sum((ret_pts[i] for i in ret_polys[f]), Vector()) / len(ret_polys[f]) for f in patch]
    ds = sorted(dist[f] for f in patch)
    up = sum(1 for f in patch if (ret_pts[ret_polys[f][1]] - ret_pts[ret_polys[f][0]]).cross(
        ret_pts[ret_polys[f][2]] - ret_pts[ret_polys[f][0]]).z > 0)
    lines.append("P%-2d faces=%3d  dist median %.4f max %.4f  z %.3f..%.3f  x %+.3f..%+.3f  y %+.3f..%+.3f  up-facing %d"
                 % (n + 1, len(patch), ds[len(ds) // 2], ds[-1], min(c.z for c in cs) - z0, max(c.z for c in cs) - z0,
                    min(c.x for c in cs), max(c.x for c in cs), min(c.y for c in cs), max(c.y for c in cs), up))
    lines.append("   FACES %s" % " ".join(str(f) for f in patch))
with open(opts.out, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
if opts.json:
    import json
    with open(opts.json, "w", encoding="utf-8") as handle:
        json.dump({"dist": dist, "verts": [list(p) for p in ret_pts], "polys": [list(p) for p in ret_polys],
                   "patches": patches}, handle)
print("\n".join(l for l in lines if not l.strip().startswith("FACES")), flush=True)
print("DONE_PROBE_INVENTED", flush=True)
