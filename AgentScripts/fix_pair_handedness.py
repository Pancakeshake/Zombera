"""CHIRALITY TEST for a glove pair, and the mirror that fixes a duplicated one.

WHY THE EARLIER TEST WAS WRONG. It compared each island's thumb LEAN and called opposite leans "mirrored". A
duplicated glove laid out as a pair - one copy turned 180 degrees in the layout plane - leans its thumb the other
way too, so that measurement cannot tell a real pair from one glove twice, and it reported the wrong one.

WHAT ACTUALLY SEPARATES THEM. The triple product `((middle_tip - cuff) x (thumb_tip - cuff)) . palm_normal` is a
PSEUDO-scalar: a reflection flips its sign, a rotation cannot. Two islands with the SAME sign are the same hand -
a duplicate - and no placement can fit the second. Opposite signs are a genuine pair and need nothing.

MIRRORING, when it is needed: reflect the island across the plane through its own centroid normal to the palm
normal. That is the plane that swaps handedness while leaving the wrist where it is, so the cuff still seats. A
reflection inverts every triangle, so the winding is reversed in the same pass - the gate's `surface faces outward`
is what catches it if that is ever forgotten.

    blender --background <pair blend> --python AgentScripts/fix_pair_handedness.py -- \
        --object Fire_Mans_Gloves [--fix] [--out <new blend>]
"""
import argparse
import collections
import heapq
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--object", required=True)
parser.add_argument("--fix", action="store_true", help="mirror the island that duplicates the other")
parser.add_argument("--out", default="", help="save the corrected file here")
parser.add_argument("--merge", type=float, default=0.015)
opt = parser.parse_args(argv)

ob = bpy.data.objects.get(opt.object)
if ob is None:
    raise SystemExit("no object %r" % opt.object)
mw = ob.matrix_world
pts = [mw @ v.co for v in ob.data.vertices]
polys = [tuple(p.vertices) for p in ob.data.polygons]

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


def loops():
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
    return sorted(out, key=len, reverse=True)


def dijkstra(seeds):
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


islands = []
for loop in loops():
    comp, stack = set(loop), list(loop)
    while stack:
        v = stack.pop()
        for u, _w in adj[v]:
            if u not in comp:
                comp.add(u)
                stack.append(u)
    if len(comp) < 40:
        continue
    g = dijkstra(loop)
    gmax = max(g.values())
    raw = [v for v in comp if g.get(v, 0.0) >= 0.60 * gmax
           and all(g.get(u, 0.0) <= g[v] + 1e-9 for u, _w in adj[v])]
    raw.sort(key=lambda v: -g[v])
    tips = []
    for v in raw:
        if all((pts[v] - pts[r]).length > opt.merge for r in tips):
            tips.append(v)
    if len(tips) < 3:
        continue
    cuff = sum((pts[v] for v in loop), Vector()) / len(loop)
    dirs = {t: (pts[t] - cuff).normalized() for t in tips}
    mean_dir = sum(dirs.values(), Vector()) / len(dirs)
    thumb = max(tips, key=lambda t: (dirs[t] - mean_dir).length)
    middle = max(tips, key=lambda t: (pts[t] - cuff).length)
    # outward normal: area-weighted over the island's own faces
    normal = Vector((0.0, 0.0, 0.0))
    for poly in polys:
        if not all(i in comp for i in poly) or len(poly) < 3:
            continue
        a, b, c = pts[poly[0]], pts[poly[1]], pts[poly[2]]
        normal += (b - a).cross(c - a)
    if normal.length < 1e-9:
        continue
    normal.normalize()
    sign = (pts[middle] - cuff).cross(pts[thumb] - cuff).dot(normal)
    centre = sum((pts[v] for v in comp), Vector()) / len(comp)
    islands.append({"verts": comp, "sign": sign, "normal": normal, "centre": centre,
                    "tips": len(tips), "thumb": thumb, "middle": middle})

print("CHIRALITY (positive and negative are opposite hands; equal signs are the same hand twice)")
for n, isl in enumerate(islands, start=1):
    print("  island %d: %3d verts, %d tips, triple product %+0.5f -> %s hand"
          % (n, len(isl["verts"]), isl["tips"], isl["sign"],
             "this" if isl["sign"] > 0 else "that"))

if len(islands) < 2:
    raise SystemExit("need two islands - found %d" % len(islands))
same = (islands[0]["sign"] > 0) == (islands[1]["sign"] > 0)
print("VERDICT: %s" % ("SAME hand twice - the second island must be mirrored"
                       if same else "a genuine left/right pair - the source is correct"))

if same and opt.fix:
    target = islands[1]
    n = target["normal"]
    c = target["centre"]
    verts = list(target["verts"])
    vert_index = {g: i for i, g in enumerate(verts)}
    for v in verts:
        p = pts[v]
        ob.data.vertices[v].co = mw.inverted() @ (p - 2.0 * ((p - c).dot(n)) * n)
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.faces.ensure_lookup_table()
    faces = [f for f in bm.faces if all(v.index in vert_index for v in f.verts)]
    bmesh.ops.reverse_faces(bm, faces=faces)
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()
    bpy.context.view_layer.update()
    print("MIRRORED island 2 about its own palm plane (%d vertices moved, %d faces reversed)"
          % (len(verts), len(faces)))
    if opt.out:
        bpy.ops.wm.save_as_mainfile(filepath=opt.out)
        print("WROTE %s" % opt.out)
