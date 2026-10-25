"""THE SHIFT YOUR SCULPT ENCODES, measured per digit against the glove the pipeline produced.

The sculpted glove in `clothes-fit/glove-position.blend` (`Swat_Gloves_M.002`) has the SAME 512-face topology the
retopo produced - the artist grabbed the tubes and moved them. So the fix is not a new mesh or a bigger poly
budget: it is a translation per digit tube, which is what this measures and what a fit pass then applies.

WHY CENTROIDS AND NOT NEAREST-NEIGHBOUR. Fingers on this hand are ~20 mm apart and the tubes being compared are the
same tubes moved, so a per-vertex nearest search would happily pair the index finger's vertices with the middle
finger's - and would report a shift of whatever the spacing happens to be. Each tube's centroid, matched to the
digital tube whose TIP is nearest, is the quantity a rigid per-digit translation actually needs.

Both meshes are decomposed the same way `probe_finger_enclosure.py` does it: geodesic distance from the cuff, tips
as local maxima of that field, and each vertex belongs to the tip that reaches it first. The source object may hold
BOTH gloves (the pipeline's fit does), so the island under test is the one nearest the target - never the first.

    blender --background <fitted.blend> --python AgentScripts\\probe_digit_shift.py -- \
        --object Swat_Gloves_M --target clothes-fit/glove-position.blend --target-object Swat_Gloves_M.002
"""
import argparse
import collections
import heapq
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--object", required=True)
parser.add_argument("--target", required=True)
parser.add_argument("--target-object", required=True)
parser.add_argument("--merge", type=float, default=0.015, help="tips closer than this are one digit")
parser.add_argument("--out", default="", help="write the shift vectors here as Python literals")
opt = parser.parse_args(argv)


def geometry(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ob.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


def graph(pts, polys):
    adj = collections.defaultdict(list)
    for poly in polys:
        for k in range(len(poly)):
            a, b = poly[k], poly[(k + 1) % len(poly)]
            w = (pts[a] - pts[b]).length
            adj[a].append((b, w))
            adj[b].append((a, w))
    return adj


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


def dijkstra(adj, seeds, island):
    dist, label = {}, {}
    heap = []
    for v, lab in seeds.items():
        dist[v] = 0.0
        label[v] = lab
        heapq.heappush(heap, (0.0, v))
    while heap:
        d, v = heapq.heappop(heap)
        if d > dist.get(v, 1e30) + 1e-12:
            continue
        for u, w in adj[v]:
            if u not in island:
                continue
            nd = d + w
            if nd < dist.get(u, 1e30):
                dist[u] = nd
                label[u] = label[v]
                heapq.heappush(heap, (nd, u))
    return dist, label


def decompose(pts, polys):
    """Islands, each with its cuff distance field, its digit tips and the tube label of every vertex."""
    adj = graph(pts, polys)
    loops = loops_of(polys)
    islands, seen = [], set()
    for loop in loops:
        start = loop[0]
        if start in seen:
            continue
        comp, stack = set(loop), list(loop)
        seen.update(loop)
        while stack:
            v = stack.pop()
            for u, _w in adj[v]:
                if u not in comp:
                    comp.add(u)
                    seen.add(u)
                    stack.append(u)
        cuff = [l for l in loops if l[0] in comp]
        cuff = max(cuff, key=len) if cuff else loop
        g, _lab = dijkstra(adj, {v: 0 for v in cuff}, comp)
        if not g:
            continue
        gmax = max(g.values())
        raw = [v for v in comp
               if g.get(v, 0.0) >= 0.60 * gmax
               and all(g.get(u, 0.0) <= g[v] + 1e-9 for u, _w in adj[v])]
        raw.sort(key=lambda v: -g[v])
        tips = []
        for v in raw:
            if all((pts[v] - pts[r]).length > opt.merge for r in tips):
                tips.append(v)
        if not tips:
            continue
        seeds = {v: k for k, v in enumerate(tips)}
        for v in cuff:
            seeds.setdefault(v, -1)
        dist, lab = dijkstra(adj, seeds, comp)
        centroid = sum((pts[v] for v in comp), Vector()) / len(comp)
        islands.append({"verts": comp, "tips": tips, "lab": lab, "dist": dist, "g": g,
                        "centroid": centroid})
    return islands


src_ob = bpy.data.objects.get(opt.object)
if src_ob is None:
    raise SystemExit("no object %r in this file" % opt.object)
spts, spolys = geometry(src_ob)

path = os.path.abspath(opt.target)
# APPEND, not `libraries.load`. The fitted glove is PARENTED to the rig and deformed by an ARMATURE modifier, so
# loading the object alone loses its parent and its world transform collapses to the local basis - measured, the
# target's centroid came back at (-0.260, -0.615, -0.272) instead of (0.668, 0.022, 1.163), which turned every
# shift into a four-metre translation. `wm.append` resolves the object's dependencies with it.
if not os.path.exists(path):
    raise SystemExit("%s does not exist" % path)
bpy.ops.wm.append(filepath=os.path.join(path, "Object", opt.target_object),
                  directory=os.path.join(path, "Object") + os.sep, filename=opt.target_object)
bpy.context.view_layer.update()
tgt_ob = bpy.data.objects.get(opt.target_object)
if tgt_ob is None:
    raise SystemExit("append produced no object %r" % opt.target_object)
tpts, tpolys = geometry(tgt_ob)

s_islands = decompose(spts, spolys)
t_islands = decompose(tpts, tpolys)
if not s_islands or not t_islands:
    raise SystemExit("could not decompose a glove into tubes (source %d, target %d)"
                     % (len(s_islands), len(t_islands)))

# the island nearest the target: the fit puts BOTH gloves in one object, so "the first" is a coin toss
s = min(s_islands, key=lambda i: (i["centroid"] - t_islands[0]["centroid"]).length)
t = min(t_islands, key=lambda i: (i["centroid"] - s["centroid"]).length)
print("SOURCE %-20s island %3d verts  %d tip(s)  centroid (%.3f, %.3f, %.3f)"
      % (opt.object, len(s["verts"]), len(s["tips"]), s["centroid"].x, s["centroid"].y, s["centroid"].z))
print("TARGET %-20s island %3d verts  %d tip(s)  centroid (%.3f, %.3f, %.3f)"
      % (opt.target_object, len(t["verts"]), len(t["tips"]), t["centroid"].x, t["centroid"].y, t["centroid"].z))

# MATCH ONE-TO-ONE, by optimum assignment, not nearest-per-tube. Nearest-per-tube paired two source tubes with the
# SAME target tube on the real data (d1 and d2 both to 3) and handed the largest "shift" to a pair that was simply
# wrong - on this hand adjacent fingertips are ~25 mm apart and a sculpt moves digits more than that. Six digits is
# 720 permutations, so an exhaustive assignment is exact and free.
def best_assignment(cost):
    import itertools
    n = len(cost)
    best, order = None, None
    for perm in itertools.permutations(range(n)):
        total = sum(cost[i][perm[i]] for i in range(n))
        if best is None or total < best:
            best, order = total, perm
    return order


rows, shift_map = [], {}
cost = [[(tpts[t["tips"][j]] - spts[s["tips"][i]]).length for j in range(len(t["tips"]))]
        for i in range(len(s["tips"]))]
assignment = best_assignment(cost) if len(s["tips"]) == len(t["tips"]) else None
print("MATCHING    %s"
      % ("one-to-one over %d tips" % len(cost) if assignment else
         "NOT one-to-one (%d source tips against %d target) - falling back to nearest per tube"
         % (len(s["tips"]), len(t["tips"]))))
for k, tip in enumerate(s["tips"]):
    if s["lab"].get(tip) != k:
        continue
    mine = [v for v in s["verts"] if s["lab"].get(v) == k]
    if len(mine) < 8:
        continue
    sc = sum((spts[v] for v in mine), Vector()) / len(mine)
    if assignment is not None:
        best = assignment[k]
    else:
        best = min(range(len(t["tips"])), key=lambda j: (tpts[t["tips"][j]] - spts[tip]).length)
    theirs = [v for v in t["verts"] if t["lab"].get(v) == best]
    if len(theirs) < 8:
        continue
    tc = sum((tpts[v] for v in theirs), Vector()) / len(theirs)
    d = tc - sc
    shift_map[k] = d
    rows.append((k, best, len(mine), len(theirs), sc, d))

rows.sort(key=lambda r: -r[5].length)
print("%-6s %6s %6s %9s %9s %9s %9s   %s"
      % ("tube", "verts", "match", "shift dX", "shift dY", "shift dZ", "length", "from (x, y, z)"))
for k, best, nm, nt, sc, d in rows:
    print("%-6s %6d %6d %+9.2f %+9.2f %+9.2f %9.2f   (%.3f, %.3f, %.3f)"
          % ("d%d" % (k + 1), nm, best + 1, d.x * 1000, d.y * 1000, d.z * 1000, d.length * 1000,
             sc.x, sc.y, sc.z))
if rows:
    worst = rows[0]
    mean = sum((r[5] for r in rows), Vector()) / len(rows)
    print("MEAN SHIFT  (%+.1f, %+.1f, %+.1f) mm over %d tube(s); the largest is %s at %.1f mm"
          % (mean.x * 1000, mean.y * 1000, mean.z * 1000, len(rows), "d%d" % (worst[0] + 1),
             worst[5].length * 1000))
    spread = max((r[5] - mean).length for r in rows)
    print("SPREAD      tubes differ from that mean by up to %.1f mm, which is why one rigid move cannot do it"
          % (spread * 1000))

if opt.out and shift_map:
    with open(opt.out, "w") as out:
        out.write("# per-digit shift, metres, measured from a hand sculpt\n")
        out.write("DIGIT_SHIFT = {\n")
        for k in sorted(shift_map):
            d = shift_map[k]
            out.write("    %d: (%.5f, %.5f, %.5f),\n" % (k, d.x, d.y, d.z))
        out.write("}\n")
    print("WROTE %s" % opt.out)
