"""HOW FAR OFF IS THE ROLL? Measures the angle between the glove's own thumb and the hand's thumb side.

`place_gloves` still carries `glove_roll = 270` as a hand-tuned constant, and its own comment names the reason: an
automatic attempt read +129.5 deg and looked worse because it took the glove's farthest-radial vertex, which is the
cuff corner rather than the thumb. The measured symptom in that comment is "the most-radial vertex sits 139-140 deg
from the hand's thumb on BOTH sides". This probe tests exactly that claim, with the thumb taken from the glove's
TUBES instead of from a radius maximum.

BOTH SIDES ARE MEASURED AS DIRECTIONS PERPENDICULAR TO THE HAND'S OWN AXIS, because roll is that: a rotation in the
plane across the wrist.

  * the hand axis is cuff -> farthest hand skin, both within reach of the glove
  * the HAND's thumb side is the hand-skin vertex farthest from that axis line (a thumb sticks out sideways; the
    fingers do not, they continue along it)
  * the GLOVE's thumb is the one tube whose direction deviates most from the other tubes' mean - four fingers lie
    roughly parallel and a thumb does not
  * the angle between those two directions, projected into the plane across the axis, is the roll error

    blender --background <fitted.blend> --python AgentScripts\\probe_glove_thumb.py -- \
        --body UMA_Human_Male --object Swat_Gloves_M
"""
import argparse
import collections
import heapq
import math
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--body", required=True)
parser.add_argument("--object", required=True)
parser.add_argument("--reach", type=float, default=0.030, help="how far from the glove still counts as hand skin")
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


body = bpy.data.objects.get(opt.body)
glove = bpy.data.objects.get(opt.object)
if body is None or glove is None:
    raise SystemExit("need %r and %r in this file" % (opt.body, opt.object))
bpts, bpolys = geometry(body)
gpts, gpolys = geometry(glove)

adj = collections.defaultdict(list)
use = collections.Counter()
for poly in gpolys:
    for k in range(len(poly)):
        a, b = poly[k], poly[(k + 1) % len(poly)]
        use[(a, b) if a < b else (b, a)] += 1
for (a, b) in use:
    w = (gpts[a] - gpts[b]).length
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
if not loops:
    raise SystemExit("%s has no cuff opening" % opt.object)

btree = BVHTree.FromPolygons(bpts, bpolys, all_triangles=False)
results = []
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
    raw = [v for v in island
           if g.get(v, 0.0) >= 0.60 * gmax
           and all(g.get(u, 0.0) <= g[v] + 1e-9 for u, _w in adj[v])]
    raw.sort(key=lambda v: -g[v])
    tips = []
    for v in raw:
        if all((gpts[v] - gpts[r]).length > opt.merge for r in tips):
            tips.append(v)
    if len(tips) < 3:
        continue
    cuff_ctr = sum((gpts[v] for v in loop), Vector()) / len(loop)
    dirs = [(gpts[t] - cuff_ctr).normalized() for t in tips]
    mean_dir = sum(dirs, Vector()) / len(dirs)
    thumb_k = max(range(len(dirs)), key=lambda k: (dirs[k] - mean_dir).length)
    glove_thumb_pt = gpts[tips[thumb_k]]

    # the hand this island sits on
    skin = [p for p in bpts if btree.find_nearest(p, opt.reach)[0] is not None]
    if len(skin) < 8:
        continue
    skin_ctr = sum(skin, Vector()) / len(skin)
    axis = max((p for p in skin), key=lambda p: (p - cuff_ctr).length) - cuff_ctr
    if axis.length < 1e-6:
        continue
    axis.normalize()

    def perp(v):
        return v - v.dot(axis) * axis

    hand_side = perp(max(skin, key=lambda p: perp(p - skin_ctr).length) - skin_ctr)
    glove_side = perp(glove_thumb_pt - skin_ctr)
    if hand_side.length < 1e-6 or glove_side.length < 1e-6:
        continue
    hand_side.normalize()
    glove_side.normalize()
    ang = math.degrees(math.acos(max(-1.0, min(1.0, hand_side.dot(glove_side)))))
    results.append((len(island), len(tips), ang))

print("ISLAND  verts  tips  hand-thumb vs glove-thumb")
for verts, tips_n, ang in results:
    print("        %5d %5d   %6.1f deg" % (verts, tips_n, ang))
if results:
    mean = sum(r[2] for r in results) / len(results)
    print("MEAN ROLL ERROR %.1f deg over %d island(s) - the correction to add to the roll is %+.1f deg"
          % (mean, len(results), -mean if mean < 180.0 else 360.0 - mean))
