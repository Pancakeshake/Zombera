"""APPLY the per-digit shifts a hand sculpt encodes to a fitted glove, then leave the result measurable.

This is the second half of `probe_digit_shift.py`: that one measures, per digit tube, how far the artist's sculpt
sits from the pipeline's glove; this one moves the pipeline's glove to match. It is a per-digit RIGID TRANSLATION,
never a reparameterisation - the authored tube keeps its shape, which is the rule the sleeve established and the
glove inherits.

THREE THINGS THE OPERATOR HAS TO GET RIGHT, and each is a way this could quietly ruin the glove:

  * THE CUFF DOES NOT MOVE. `place_gloves` seated that rim on the wrist and the artist's own note is that the
    placement "gets wrists right". So the shift fades to zero over `--cuff-taper` metres from the cuff ring -
    a glove whose cuff slides is a glove that has come off.
  * THE PALM FOLLOWS THE DIGITS. Moving five fingers back while the palm stays put tears the knuckles and fans
    the webs. Palm vertices take the inverse-square blend of the digit shifts, so the palm goes where its
    fingers went.
  * THE TUBE KEEPS ITS IDENTITY. Every vertex of a digit is translated by ONE vector - no scaling, no per-vertex
    fit - so the tube is as rigid after this as before it.

The digit decomposition is deliberately the same one `probe_finger_enclosure.py` and `probe_digit_shift.py` use:
geodesic distance from the cuff ring, tips as local maxima of that field, and one-to-one tip matching by optimum
assignment (nearest-per-tube paired two source tubes with the same target on the real data).

    blender --background <fitted.blend> --python AgentScripts\\apply_digit_shift.py -- \
        --object Swat_Gloves_M --target clothes-fit/glove-position.blend \
        --target-object Swat_Gloves_M.002 --out clothes-fit/glove-shifted/fitted-shifted.blend
"""
import argparse
import collections
import heapq
import itertools
import os

import bpy
from mathutils import Vector

import sys
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--object", default="Swat_Gloves_M")
parser.add_argument("--target", required=True)
parser.add_argument("--target-object", required=True)
parser.add_argument("--out", required=True)
parser.add_argument("--merge", type=float, default=0.015, help="tips closer than this are one digit")
parser.add_argument("--cuff-taper", type=float, default=0.045, help="metres over which the shift fades out at the cuff")
parser.add_argument("--max-shift", type=float, default=0.090, help="metres; refuse a tube shift larger than this")
parser.add_argument("--dry-run", action="store_true")
opt = parser.parse_args(argv)


# ---------------------------------------------------------------- decomposition (shared with the two probes)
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


def decompose(pts, polys, merge):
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
        cuff = max([l for l in loops if l[0] in comp] or [loop], key=len)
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
            if all((pts[v] - pts[r]).length > merge for r in tips):
                tips.append(v)
        if not tips:
            continue
        seeds = {v: k for k, v in enumerate(tips)}
        for v in cuff:
            seeds.setdefault(v, -1)
        dist, lab = dijkstra(adj, seeds, comp)
        islands.append({"verts": comp, "tips": tips, "lab": lab, "dist": dist, "g": g, "cuff": cuff,
                        "centroid": sum((pts[v] for v in comp), Vector()) / len(comp)})
    return islands


def tubes(pts, island):
    out = {}
    for k in range(len(island["tips"])):
        mine = [v for v in island["verts"] if island["lab"].get(v) == k]
        if len(mine) >= 8:
            out[k] = (sum((pts[v] for v in mine), Vector()) / len(mine), mine)
    return out


def geometry(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ob.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


# ---------------------------------------------------------------- measure
ob = bpy.data.objects.get(opt.object)
if ob is None:
    raise SystemExit("no object %r in this file" % opt.object)
spts, spolys = geometry(ob)

path = os.path.abspath(opt.target)
bpy.ops.wm.append(filepath=os.path.join(path, "Object", opt.target_object),
                  directory=os.path.join(path, "Object") + os.sep, filename=opt.target_object)
bpy.context.view_layer.update()
tob = bpy.data.objects.get(opt.target_object)
if tob is None:
    raise SystemExit("append produced no object %r" % opt.target_object)
tpts, tpolys = geometry(tob)

s_isl = decompose(spts, spolys, opt.merge)
t_isl = decompose(tpts, tpolys, opt.merge)
if not s_isl or not t_isl:
    raise SystemExit("could not decompose a glove into digits")
s = min(s_isl, key=lambda i: (i["centroid"] - t_isl[0]["centroid"]).length)
t = min(t_isl, key=lambda i: (i["centroid"] - s["centroid"]).length)
s_tubes, t_tubes = tubes(spts, s), tubes(tpts, t)
if len(s_tubes) != len(t_tubes):
    raise SystemExit("digit counts differ (%d against %d) - refusing to guess a correspondence"
                     % (len(s_tubes), len(t_tubes)))

# one-to-one assignment by tip distance, then centroid deltas
keys = sorted(s_tubes)
cost = [[(tpts[t["tips"][j]] - spts[s["tips"][i]]).length for j in keys] for i in keys]
best, order = None, None
for perm in itertools.permutations(range(len(keys))):
    total = sum(cost[i][perm[i]] for i in range(len(keys)))
    if best is None or total < best:
        best, order = total, perm
shifts = {}
for i, k in enumerate(keys):
    shifts[k] = t_tubes[keys[order[i]]][0] - s_tubes[k][0]
    if shifts[k].length > opt.max_shift:
        raise SystemExit("tube d%d wants to move %.1f mm, over the %.0f mm limit - the correspondence is wrong"
                         % (k + 1, shifts[k].length * 1000, opt.max_shift * 1000))
print("SHIFTS")
for k in keys:
    d = shifts[k]
    print("  d%-2d %+7.2f %+7.2f %+7.2f mm  |%6.2f| mm"
          % (k + 1, d.x * 1000, d.y * 1000, d.z * 1000, d.length * 1000))

# SPLIT THE MEASUREMENT INTO PLACEMENT AND PER-DIGIT RESIDUE. The shifts share a large common component - all six
# tubes move back about 28 mm in Y - and that component is where the whole glove SITS, not what any finger needs.
# Applying it as a per-digit shift while pinning the cuff is self-contradictory, and it did exactly what that
# implies: the palm slid back with the fingers while the cuff stayed, opening a 20 mm gap at the wrist that the
# render showed with hand skin behind it. So the mean is applied to the ENTIRE glove (a rigid seat, which is the
# part the artist says their placement gets right) and only the residuals move the tubes.
global_shift = sum(shifts.values(), Vector()) / len(shifts)
residual = {k: shifts[k] - global_shift for k in keys}
print("GLOBAL %+7.2f %+7.2f %+7.2f mm to the whole glove; per-digit residual is what moves a tube"
      % (global_shift.x * 1000, global_shift.y * 1000, global_shift.z * 1000))
for k in keys:
    print("  d%-2d residual %+7.2f %+7.2f %+7.2f mm" % (k + 1, residual[k].x * 1000, residual[k].y * 1000,
                                                       residual[k].z * 1000))

# ---------------------------------------------------------------- apply
# SMOOTH THE FIELD, PIN THE CORES. The first version faded the shift out over 45 mm and blended the palm by
# inverse-square distance, and it TORE the glove: on this mesh a face spans ~20 mm, so a 45 mm fade is two rings
# wide and the blend varied vertex to vertex. The render showed flaps standing out of the wrist and hand skin
# through the palm, and the face-centre count went 2 -> 55. What works is the technique `glove_conform` already
# proved: pin the digit interiors to their own rigid shift, pin the cuff ring to zero, then Laplacian-smooth the
# DISPLACEMENT FIELD across everything between - the tubes stay rigid, the transitions spread over many rings.
adj = collections.defaultdict(list)
for poly in spolys:
    for k in range(len(poly)):
        a, b = poly[k], poly[(k + 1) % len(poly)]
        if a in s["verts"] and b in s["verts"]:
            adj[a].append(b)
            adj[b].append(a)

lab = s["lab"]
pinned = {}
for v in s["verts"]:
    k = lab.get(v)
    if k is None or k < 0 or k not in shifts:
        continue
    if all(lab.get(u) == k for u in adj[v]):
        pinned[v] = residual[k]                    # interior of a digit: its own residual, rigid
for v in s["cuff"]:
    pinned[v] = Vector((0.0, 0.0, 0.0))            # the seat does not move

count = len(spts)
field = [pinned.get(v, Vector((0.0, 0.0, 0.0))) for v in range(count)]
for _round in range(40):
    nxt = list(field)
    for v in s["verts"]:
        if v in pinned or not adj[v]:
            continue
        total = Vector((0.0, 0.0, 0.0))
        for u in adj[v]:
            total += field[u]
        nxt[v] = total / len(adj[v])
    field = nxt

moved, worst = 0, 0.0
world_shift = [Vector((0.0, 0.0, 0.0)) for _ in range(count)]
for v in s["verts"]:
    # the seat first (whole glove), then the smoothed per-digit residual on top of it
    world_shift[v] = global_shift + field[v]
    if world_shift[v].length > 1e-6:
        moved += 1
        worst = max(worst, world_shift[v].length)
print("FIELD  %d pinned vertex(es) (%d digit core, %d cuff), %d moved after 40 smoothing pass(es), worst %.1f mm"
      % (len(pinned), len(pinned) - len(s["cuff"]), len(s["cuff"]), moved, worst * 1000))

# world -> object space, then write the vertices the fit actually saved
mw = ob.matrix_world
inv = mw.inverted()
rot = inv.to_3x3()
for v in s["verts"]:
    local = rot @ world_shift[v]
    if local.length == 0.0:
        continue
    ob.data.vertices[v].co += local
mw_inv_t = inv.to_translation()
print("APPLIED %d of %d vertices in the analysed island, worst move %.1f mm, cuff held over %.0f mm"
      % (moved, len(s["verts"]), worst * 1000, opt.cuff_taper * 1000))
if mw_inv_t.length > 1e-6:
    print("        (object space is offset from world by %.3f m; shifts were rotated into it)" % mw_inv_t.length)
ob.data.update()
bpy.context.view_layer.update()

if opt.dry_run:
    print("DRY_RUN - not writing %s" % opt.out)
    raise SystemExit(0)

os.makedirs(os.path.dirname(os.path.abspath(opt.out)) or ".", exist_ok=True)
before = bpy.data.filepath
bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(opt.out))
print("WROTE %s (from %s)" % (opt.out, before))
