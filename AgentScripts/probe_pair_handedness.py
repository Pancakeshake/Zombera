"""IS THE SOURCE PAIR MIRRORED, OR TWO COPIES OF THE SAME GLOVE?

The placer moves each island onto a hand, but it cannot make a right glove into a left one. A pair that is two
translated COPIES of one glove will therefore seat both cuffs correctly and still be wrong on one hand, which is
what the render shows: both gloves lie across the backs of the hands instead of one mirroring the other.

The test needs no reference. In a real pair the two thumbs point to OPPOSITE sides of the pair's own centre; in a
duplicated pair they point the SAME way. The thumb is taken from the glove's own tubes, which is the one reading
that survived the work on `Swat_Gloves`: four fingers run roughly parallel and the thumb does not, so the tube whose
direction deviates most from the mean is the thumb.

    blender --background <cut or assembled blend> --python AgentScripts/probe_pair_handedness.py -- \
        --object Fire_Mans_Gloves_M [--merge 0.015]
"""
import argparse
import collections
import heapq
import math
import sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--object", required=True)
parser.add_argument("--merge", type=float, default=0.015)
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


def dijkstra(adj, seeds):
    dist = {v: 0.0 for v in seeds}
    heap = [(0.0, v) for v in seeds]
    heapq.heapify(heap)
    while heap:
        d, v = heapq.heappop(heap)
        if d > dist.get(v, 1e30) + 1e-12:
            continue
        for u, w in adj[v]:
            nd = d + w
            if nd < dist.get(u, 1e30):
                dist[u] = nd
                heapq.heappush(heap, (nd, u))
    return dist


ob = bpy.data.objects.get(opt.object)
if ob is None:
    raise SystemExit("no object %r" % opt.object)
pts, polys = geometry(ob)

adj = collections.defaultdict(list)
use = collections.Counter()
for poly in polys:
    for k in range(len(poly)):
        a, b = poly[k], poly[(k + 1) % len(poly)]
        use[(a, b) if a < b else (b, a)] += 1
for (a, b) in use:
    w = (pts[a] - pts[b]).length
    adj[a].append((b, w))
    adj[b].append((a, w))

bnd = collections.defaultdict(list)
for (a, b), c in use.items():
    if c == 1:
        bnd[a].append(b)
        bnd[b].append(a)
loops, seen = [], set()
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
    loops.append(group)
loops.sort(key=len, reverse=True)

centres = []
thumbs = []
for loop in loops:
    island, stack = set(loop), list(loop)
    while stack:
        v = stack.pop()
        for u, _w in adj[v]:
            if u not in island:
                island.add(u)
                stack.append(u)
    if len(island) < 40:
        continue
    g = dijkstra(adj, {v: 0 for v in loop})
    if not g:
        continue
    gmax = max(g.values())
    raw = [v for v in island if g.get(v, 0.0) >= 0.60 * gmax
           and all(g.get(u, 0.0) <= g[v] + 1e-9 for u, _w in adj[v])]
    raw.sort(key=lambda v: -g[v])
    tips = []
    for v in raw:
        if all((pts[v] - pts[r]).length > opt.merge for r in tips):
            tips.append(v)
    if len(tips) < 3:
        continue
    cuff_ctr = sum((pts[v] for v in loop), Vector()) / len(loop)
    dirs = [(pts[t] - cuff_ctr).normalized() for t in tips]
    mean_dir = sum(dirs, Vector()) / len(dirs)
    k = max(range(len(dirs)), key=lambda i: (dirs[i] - mean_dir).length)
    thumbs.append((pts[tips[k]] - cuff_ctr).normalized())
    centres.append(sum((pts[v] for v in island), Vector()) / len(island))
    print("island %d: %d verts, %d tips, thumb direction (%+.2f, %+.2f, %+.2f)"
          % (len(centres), len(island), len(tips), thumbs[-1].x, thumbs[-1].y, thumbs[-1].z))

if len(thumbs) < 2:
    raise SystemExit("need two islands with tubes - found %d" % len(thumbs))

# THE LATERAL COMPONENT IS THE WHOLE SIGNAL, so it must NOT be projected out. The first version removed the
# component along the line between the two islands - which for a pair laid out side by side is exactly the axis a
# mirrored thumb leans on - and reported DUPLICATED for a pair whose thumbs point opposite ways. Handedness lives in
# the signed lateral offset, so that is what is compared.
axis = centres[1] - centres[0]
if axis.length > 1e-6:
    axis.normalize()
if axis.length > 1e-6:
    sides = [t.dot(axis) for t in thumbs]
    dot = thumbs[0].dot(thumbs[1])
    angle = math.degrees(math.acos(max(-1.0, min(1.0, dot))))
    print("VERDICT: thumbs differ by %.1f deg; lateral offsets %+0.2f and %+0.2f along the pair's own axis"
          % (angle, sides[0], sides[1]))
    if sides[0] * sides[1] < 0.0:
        print("         MIRRORED - the thumbs lean to opposite sides, so this is a real left/right pair and the")
        print("         source needs no mirror. A glove that then sits wrong is the placer's roll, not the mesh.")
    else:
        print("         DUPLICATED - both thumbs lean the SAME way, so these are two copies of one glove and no")
        print("         placement can make the second one fit: the source needs a mirror, not a re-fit")
else:
    print("VERDICT: the two islands share a centre - cannot define a pair axis")
