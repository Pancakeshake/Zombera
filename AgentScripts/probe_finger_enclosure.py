"""PER-FINGER ENCLOSURE: is the glove one tube per digit, and which tube lets the body through?

WHY NOT AN AGGREGATE. `no body through the cloth` pools every face centre on the glove, so "42 of 1,025" cannot
say WHICH finger is wrong. This probe answers the same question - the gate's own test, the gate's own threshold -
but attributes every offending face to the digit tube it belongs to, so the answer is a finger and not an average.

THE TUBES COME FROM THE GLOVE, NOT THE BODY. UMA_Human_Male has 3,328 vertices and only ~119 in a hand, so a
fingertip slab on the skin yields ONE cluster instead of five ("FINGER TIP CLUSTERS 1"). The glove is dense (521
verts per hand at 1,000 quads) and is the thing under test anyway, so the digits are the tips of the glove's own
geodesic distance field, measured from the cuff, and every face is attributed to the tip most of its vertices are
nearest to.

THE CUFF IS ITS OWN CLASS. Left out, the Voronoi partition hands the whole forearm to whichever digit is
geodesically closest - a gauntlet cuff sits ~0.31 m from the fingertips - so forearm faces were scored as finger
faces. The cuff ring is now seeded as `palm`, which separates 155 of 512 faces on the pipeline's glove.

THREE MEASUREMENTS THAT WERE TRIED AND ARE NOT HERE, because each produced a confident number and each was wrong.
Do not re-derive them:

1. SKIN CLUSTERED ON THE BODY - one fingertip cluster for five fingers. See above.
2. "RING RADIUS vs SKIN RADIUS" - for each digit, the glove's cross-section radius along the tube's axis against
   the radius of the skin nearest that tube. It reported WORSE than -100 mm clearances on a glove the artist had
   just accepted, because skin selected as "within 30 mm of the glove's surface" is a neighbourhood and not a
   claim about what should be inside: skin legitimately 30 mm outside the glove scores as a breakout by
   construction. Three formulations failed the same way (geodesic cap, web cut, cuff seeding) and the control
   never separated the accepted fit from the rejected one, so the measurement was removed rather than shipped.
3. A VERDICT FROM AN UNVALIDATED TEST. The pipeline glove and the hand-placed glove both came out "not a glove
   yet" under (2). A test that cannot distinguish them measures nothing, and printing its verdict next to a real
   number is worse than printing nothing.

INSTEAD, EVERY NUMBER HERE IS CHECKABLE, and the TOTAL line is the check: it must reproduce the gate's own
figure for the object (pipeline glove: 42 of 1,025 = 4.10 %, identical to the gate). If it ever stops matching,
this probe is looking at a different mesh than the gate and no row below it means anything.

THE CONTROL, and what it says about the fit. The hand-placed right glove the artist accepted
(`clothes-fit/glove-position.blend`, rigid residual 0.78 mm, "the type of fit we would want") scores 56 of 512
faces (10.94 %) against the pipeline's 20 of its 512 (3.91 %). The pipeline reaches the lower number by ENLARGING
the glove (rigid `glove_scale` 1.08 -> 14.8 %, 1.16 -> 11.1 %, 1.24 -> 8.1 %) and pushing it out with a 20 mm
capped field, not by fitting each finger - which is exactly why it can measure better than the glove the artist
preferred. Poke-through cannot see that difference on its own; the per-tube rows below are what show it
concentrated in particular digits instead of spread evenly.

    blender --background <fitted.blend> --python AgentScripts\\probe_finger_enclosure.py -- \
        --body UMA_Human_Male --object Swat_Gloves_M [--merge 0.015] [--depth 0.002]
"""
import argparse
import collections
import heapq
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--body", required=True)
parser.add_argument("--object", required=True)
parser.add_argument("--merge", type=float, default=0.015,
                    help="fingertips closer than this are one digit")
parser.add_argument("--tip-frac", type=float, default=0.60,
                    help="a tip must be at least this fraction of the cuff-to-farthest-point distance away")
parser.add_argument("--depth", type=float, default=0.002, help="the gate's 'inside the body' threshold")
opt = parser.parse_args(argv)

body = bpy.data.objects.get(opt.body)
glove = bpy.data.objects.get(opt.object)
if body is None or glove is None:
    raise SystemExit("need %r and %r in this file" % (opt.body, opt.object))

# ---------------------------------------------------------------- the glove's surface graph
# THE EVALUATED MESH, not `glove.data.vertices`. The fitted glove hangs off the rig and is deformed by an
# ARMATURE modifier, so the raw mesh is a different surface - it read 1 face against the gate's 2 and broke the
# one claim this probe makes, that its TOTAL equals the gate's number.
gm = glove.matrix_world
gme = glove.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh()
gpts = [gm @ v.co for v in gme.vertices]
gpolys = [tuple(p.vertices) for p in gme.polygons]
glove.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh_clear()
if not gpts:
    raise SystemExit("the glove has no vertices")

adj = collections.defaultdict(list)
use = collections.Counter()
for poly in gpolys:
    for k in range(len(poly)):
        a, b = poly[k], poly[(k + 1) % len(poly)]
        key = (a, b) if a < b else (b, a)
        use[key] += 1
for (a, b) in use:
    w = (gpts[a] - gpts[b]).length
    adj[a].append((b, w))
    adj[b].append((a, w))

# boundary edges are used by exactly one face; on a glove cut at the cuff those are the cuffs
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
    raise SystemExit("%s has no open boundary - there is no cuff to measure from" % opt.object)
print("GLOVE %s  %d verts  %d faces  %d boundary loop(s), widest %d v"
      % (opt.object, len(gpts), len(gpolys), len(loops), len(loops[0])))

# one island only, so a two-hand object cannot merge two hands' digits
cuff = loops[0]
island, stack = set(cuff), list(cuff)
while stack:
    v = stack.pop()
    for u, _w in adj[v]:
        if u not in island:
            island.add(u)
            stack.append(u)
print("       island %d of %d verts, %d island face(s)"
      % (len(island), len(gpts), sum(1 for p in gpolys if all(v in island for v in p))))


def dijkstra(seeds):
    """Geodesic distance over the glove's own surface, metres. Seeded with {vertex: label}."""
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


g, _lab = dijkstra({v: 0 for v in cuff})
gmax = max(g.values())
if gmax <= 0.0:
    raise SystemExit("every vertex is on the cuff - this is not a glove tube")

# digits are the tips of the distance field: local maxima of `g` that are a real way from the wrist
tips = [v for v in island
        if g.get(v, 0.0) >= opt.tip_frac * gmax
        and all(g.get(u, 0.0) <= g[v] + 1e-9 for u, _w in adj[v])]
tips.sort(key=lambda v: -g[v])
merged = []
for v in tips:
    if all((gpts[v] - gpts[r]).length > opt.merge for r in merged):
        merged.append(v)
merged.sort(key=lambda v: -g[v])
print("DIGITS %d from %d tip vertex(es); %.0f mm apart counted as one, cuff %.3f m from the farthest"
      % (len(merged), len(tips), opt.merge * 1000.0, gmax))
if not merged:
    raise SystemExit("no digits found - the distance field has no tips, so the cut did not open a tube")

# the cuff is seeded as its own class (-1 = palm/wrist) so the forearm cannot be handed to a digit
seeds = {v: k for k, v in enumerate(merged)}
for v in cuff:
    seeds.setdefault(v, -1)
dist, lab = dijkstra(seeds)

# ---------------------------------------------------------------- the body it has to enclose
dg = bpy.context.evaluated_depsgraph_get()
ev = body.evaluated_get(dg)
me = ev.to_mesh()
bm = body.matrix_world
bpts = [bm @ v.co for v in me.vertices]
bpolys = [tuple(p.vertices) for p in me.polygons]
ev.to_mesh_clear()
btree = BVHTree.FromPolygons(bpts, bpolys, all_triangles=False)

# ---------------------------------------------------------------- per tube
part_of = {v: ("d%d" % (lab[v] + 1) if lab[v] >= 0 else "palm") for v in island if v in lab}
chords = collections.Counter()
faces = collections.Counter()
deep = collections.defaultdict(float)
for poly in gpolys:
    if all(v in part_of for v in poly):
        # every face belongs to the tube most of its vertices do
        name = collections.Counter(part_of[v] for v in poly).most_common(1)[0][0]
    else:
        # the other glove of a pair, or a strap - kept in the TOTAL so it stays comparable with the gate, which
        # pools every face on the object, but never attributed to a digit of this hand
        name = "other"
    faces[name] += 1
    c = sum((gpts[i] for i in poly), Vector()) / len(poly)
    loc, nor, _idx, _d = btree.find_nearest(c, 1.0)
    if loc is None:
        continue
    signed = (c - loc).dot(nor)
    if signed < -opt.depth:
        chords[name] += 1
        deep[name] = max(deep[name], -signed)

print("  %-6s %6s %6s %8s %9s %8s  %s"
      % ("part", "verts", "faces", "inside", "share", "deepest", "tip distance from cuff"))
for name in sorted(faces, key=lambda n: (n == "other", n)):
    verts = sum(1 for v, p in part_of.items() if p == name)
    tip = ""
    if name.startswith("d") and name[1:].isdigit():
        k = int(name[1:]) - 1
        tip = "%.3f m" % g[merged[k]]
    print("  %-6s %6d %6d %8d %8.2f%% %8s  %s"
          % (name, verts, faces[name], chords[name], 100.0 * chords[name] / max(1, faces[name]),
             "%.1f mm" % (deep[name] * 1000.0) if chords[name] else "-", tip))
tot_c, tot_f = sum(chords.values()), sum(faces.values())
print("  TOTAL  %6d %6d %8d %8.2f%%            <- must equal the gate's own number for this object"
      % (len(part_of), tot_f, tot_c, 100.0 * tot_c / max(1, tot_f)))

# ---------------------------------------------------------------- verdict
tubes = sorted((n for n in faces if n.startswith("d") and n[1:].isdigit()), key=lambda n: int(n[1:]))
worst = max(((chords[n] / max(1, faces[n]), n) for n in tubes), default=(0.0, "-"))
clean = [n for n in tubes if chords[n] == 0]
print("STRUCTURE %d tube(s) from one cuff; 5 digits expected, so %s"
      % (len(tubes), "the count matches" if len(tubes) == 5 else
         "one tube is a split within a digit or the thumb's thenar region - this detector cannot name which"))
print("CLEAN     %s" % (", ".join(clean) if clean else "none - every tube lets the body through"))
print("WORST     %s at %.2f %% of its faces (deepest %.1f mm)"
      % (worst[1], 100.0 * worst[0], deep[worst[1]] * 1000.0 if worst[1] != "-" else 0.0))
print("VERDICT   per-tube enclosure above; the gate pools these into one number and cannot name the tube")
