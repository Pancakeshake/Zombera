"""WHAT THE SCULPT CHANGED, measured against the copy the retopo was actually built from.

The artist sculpted `Swat_Gloves` in the master. The pipeline's glove was retopo'd from a copy taken BEFORE that
sculpt, so "reproduce it" starts with knowing exactly what moved - and the two files share topology (2,107 verts,
4,206 tris, identical centroid), so the difference is an exact per-vertex delta rather than an alignment guess.

WHAT IS PRINTED, and why each line exists:

  * the counts and boundary loops of both, because a sculpt that added or removed a cuff opening changes what the
    cut step can do, and that is a different problem from a shape
  * the moved set: how many vertices, how far, and over what extent
  * per CONNECTED REGION of the moved set: how many vertices, the mean displacement, its direction, and how far
    the region sits from the glove's own extremities - a region at the far end of a digit is a digit
  * the digits, from the same geodesic-from-the-cuff field `probe_finger_enclosure.py` uses, so the two probes
    speak about the same parts

    blender --background <sculpted.blend> --python AgentScripts\\probe_glove_sculpt.py -- \
        --object Swat_Gloves --against <pre-sculpt.blend> [--move-eps 0.0005]
"""
import argparse
import collections
import heapq
import sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--object", required=True)
parser.add_argument("--against", required=True)
parser.add_argument("--against-object", default="")
parser.add_argument("--move-eps", type=float, default=0.0005, help="metres; smaller deltas are not a move")
parser.add_argument("--merge", type=float, default=0.015)
opt = parser.parse_args(argv)

new = bpy.data.objects.get(opt.object)
if new is None:
    raise SystemExit("no object %r in this file" % opt.object)
name = opt.against_object or opt.object
with bpy.data.libraries.load(opt.against, link=False) as (src, dst):
    if name not in src.objects:
        raise SystemExit("%r holds no object %r; it has %s" % (opt.against, name, ", ".join(src.objects[:8])))
    dst.objects = [name]
old = dst.objects[0]
if old is None:
    raise SystemExit("could not load %r from %r" % (name, opt.against))


def geometry(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ob.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


npts, npolys = geometry(new)
opts_, opolys = geometry(old)


def loops_of(polys):
    use = collections.Counter()
    for poly in polys:
        for k in range(len(poly)):
            a, b = poly[k], poly[(k + 1) % len(poly)]
            use[(a, b) if a < b else (b, a)] += 1
    bnd = collections.defaultdict(list)
    for (a, b), c in use.items():
        if c == 1:
            bnd[a].append(b)
            bnd[b].append(a)
    seen, out = set(), []
    for start in bnd:
        if start in seen:
            continue
        stack, group = [start], []
        seen.add(start)
        while stack:
            v = stack.pop()
            group.append(v)
            for u in bnd[v]:
                if u not in seen:
                    seen.add(u)
                    stack.append(u)
        out.append(group)
    out.sort(key=len, reverse=True)
    return out


def bbox(pts):
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


for label, pts, polys in (("sculpted", npts, npolys), ("retopo source", opts_, opolys)):
    lo, hi = bbox(pts)
    lp = loops_of(polys)
    print("%-14s %5d verts %5d faces  bbox %.3f x %.3f x %.3f m at (%.3f, %.3f, %.3f)  %d boundary loop(s) %s"
          % (label, len(pts), len(polys), (hi - lo).x, (hi - lo).y, (hi - lo).z,
             (lo.x + hi.x) / 2, (lo.y + hi.y) / 2, (lo.z + hi.z) / 2,
             len(lp), ",".join(str(len(g)) for g in lp[:4])))

if len(npts) != len(opts_):
    raise SystemExit("topologies differ (%d against %d vertices) - a per-index diff would be a lie"
                     % (len(npts), len(opts_)))

# ---- the vertex delta
delta = [npts[i] - opts_[i] for i in range(len(npts))]
moved = [i for i, d in enumerate(delta) if d.length > opt.move_eps]
worst = max(delta, key=lambda d: d.length)
mean = sum(delta, Vector()) / max(1, len(delta))
print("MOVED          %d of %d vertices by more than %.1f mm; mean delta (%+.1f, %+.1f, %+.1f) mm, worst %.1f mm"
      % (len(moved), len(npts), opt.move_eps * 1000.0, mean.x * 1000, mean.y * 1000, mean.z * 1000,
         worst.length * 1000.0))
if not moved:
    print("               nothing moved - this file and %s hold the same shape" % opt.against)
    raise SystemExit(0)

# ---- connected regions of the moved set, so a digit can be named as a region
adj = collections.defaultdict(set)
for poly in npolys:
    for k in range(len(poly)):
        a, b = poly[k], poly[(k + 1) % len(poly)]
        adj[a].add(b)
        adj[b].add(a)
mset = set(moved)
seen, regions = set(), []
for start in moved:
    if start in seen:
        continue
    stack, group = [start], []
    seen.add(start)
    while stack:
        v = stack.pop()
        group.append(v)
        for u in adj[v]:
            if u in mset and u not in seen:
                seen.add(u)
                stack.append(u)
    regions.append(group)
regions.sort(key=lambda g: -sum(delta[i].length for i in g))

# ---- the digits, by the same field the enclosure probe uses: local maxima of the cuff distance
def tips_of(pts, polys):
    adj2 = collections.defaultdict(list)
    for poly in polys:
        for k in range(len(poly)):
            a, b = poly[k], poly[(k + 1) % len(poly)]
            w = (pts[a] - pts[b]).length
            adj2[a].append((b, w))
            adj2[b].append((a, w))
    lp = loops_of(polys)
    if not lp:
        return [], adj2
    cuff = lp[0]
    island, stack = set(cuff), list(cuff)
    while stack:
        v = stack.pop()
        for u, _w in adj2[v]:
            if u not in island:
                island.add(u)
                stack.append(u)
    dist = {v: 0.0 for v in cuff}
    heap = [(0.0, v) for v in cuff]
    heapq.heapify(heap)
    while heap:
        d, v = heapq.heappop(heap)
        if d > dist.get(v, 1e30) + 1e-12:
            continue
        for u, w in adj2[v]:
            if u not in island:
                continue
            nd = d + w
            if nd < dist.get(u, 1e30):
                dist[u] = nd
                heapq.heappush(heap, (nd, u))
    if not dist:
        return [], adj2
    gmax = max(dist.values())
    raw = [v for v in island
           if dist.get(v, 0.0) >= 0.60 * gmax
           and all(dist.get(u, 0.0) <= dist[v] + 1e-9 for u, _w in adj2[v])]
    raw.sort(key=lambda v: -dist[v])
    out = []
    for v in raw:
        if all((pts[v] - pts[r]).length > opt.merge for r in out):
            out.append(v)
    return out, adj2


old_tips, _adj2 = tips_of(opts_, opolys)
new_tips, _adj2n = tips_of(npts, npolys)
print("DIGITS         %d tip(s) before, %d after (%d vertices each, same topology)"
      % (len(old_tips), len(new_tips), len(npts)))
for k, tip in enumerate(old_tips):
    near_new = min(new_tips, key=lambda t: (npts[t] - opts_[tip]).length) if new_tips else None
    if near_new is None:
        continue
    shift = npts[near_new] - opts_[tip]
    print("  tip %-2d      before (%.3f, %.3f, %.3f) -> after (%.3f, %.3f, %.3f)   moved %+6.1f %+6.1f %+6.1f mm"
          "  (%.1f mm)%s"
          % (k + 1, opts_[tip].x, opts_[tip].y, opts_[tip].z, npts[near_new].x, npts[near_new].y,
             npts[near_new].z, shift.x * 1000, shift.y * 1000, shift.z * 1000, shift.length * 1000,
             "" if k < len(new_tips) else "  (matched to another tip)"))

print("REGIONS        %d connected region(s) of moved vertices, largest first" % len(regions))
for k, group in enumerate(regions[:8]):
    dsum = sum((delta[i] for i in group), Vector())
    dmean = dsum / len(group)
    centroid = sum((opts_[i] for i in group), Vector()) / len(group)
    reach = min((opts_[i] - opts_[t]).length for i in group for t in old_tips) if old_tips else 0.0
    print("  region %-2d    %4d verts  mean move (%+6.1f, %+6.1f, %+6.1f) mm  |%5.1f| mm  at (%.3f, %.3f, %.3f)  "
          "%.0f mm from the nearest digit tip"
          % (k + 1, len(group), dmean.x * 1000, dmean.y * 1000, dmean.z * 1000, dmean.length * 1000,
             centroid.x, centroid.y, centroid.z, reach * 1000.0))
