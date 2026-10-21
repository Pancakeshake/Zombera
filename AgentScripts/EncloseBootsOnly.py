"""Re-run ONLY the boot foot-enclosure pass on an existing build, and save it as a copy.

Why this exists: once a garment has been hand-shaped and baked as ABSOLUTE world positions, the pipeline's
own fit passes no longer touch it - which is the point, but it also means `enclose_foot` stops correcting
the few body vertices a slimmer boot leaves outside. This pass does that one correction and nothing else: it
moves boot vertices only where a vertex of the body's foot is still outside the boot shell, so the hand-
authored silhouette survives everywhere the foot is already covered.

Writes a NEW file; the input is never modified.

  blender --background <build.blend> --python AgentScripts/EncloseBootsOnly.py -- \
      --body UMA_Human_Male --boots Camo_boots_M --out <copy.blend> --report <txt>
"""

import argparse
import json
import math
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as eq                     # noqa: E402 - needs the path first

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--boots", default="Camo_boots_M")
p.add_argument("--out", required=True)
p.add_argument("--report", required=True)
p.add_argument("--reach", type=float, default=0.055)
p.add_argument("--rounds", type=int, default=6)
opts = p.parse_args(args)

# keep the pipeline's own report file out of this: log() appends to it on every line
eq.REPORT = opts.report
eq.log("=" * 90)
eq.log("ENCLOSE BOOTS ONLY  (%s on %s)" % (opts.boots, opts.body))
eq.log("file : %s" % bpy.data.filepath)
eq.log("out  : %s" % opts.out)
eq.log("=" * 90)

body = bpy.data.objects.get(opts.body)
boots = bpy.data.objects.get(opts.boots)
if body is None or boots is None:
    raise SystemExit("missing body or boots object")

idx_to_name = {g.index: g.name for g in body.vertex_groups}


def dominant(v):
    best, best_w = None, -1.0
    for g in v.groups:
        if g.weight > best_w:
            best, best_w = g.group, g.weight
    return idx_to_name.get(best)


mw_body = body.matrix_world
foot_pts = {}
for side, groups in (("L", {"LeftFoot", "LeftToeBase"}), ("R", {"RightFoot", "RightToeBase"})):
    foot_pts[side] = [mw_body @ v.co for v in body.data.vertices if dominant(v) in groups]
    eq.log("foot %s: %d vertices" % (side, len(foot_pts[side])))

centre_x = 0.0
allf = foot_pts["L"] + foot_pts["R"]
if allf:
    centre_x = 0.5 * (min(q.x for q in allf) + max(q.x for q in allf))
eq.log("split between the feet at x = %.5f" % centre_x)

mw = boots.matrix_world
mwi = mw.inverted()
comps = eq.islands(boots.data)
anchors = [eq.centroid([mw @ boots.data.vertices[i].co for i in c]) for c in comps[:2]]
owner = {}
for gi, comp in enumerate(comps):
    c = eq.centroid([mw @ boots.data.vertices[i].co for i in comp])
    owner[gi] = min(range(len(anchors)), key=lambda bi: (c - anchors[bi]).length)

points = [mw @ v.co for v in boots.data.vertices]
before = list(points)
report = {}
for gi, comp in enumerate(comps):
    if len(comp) < 50:
        continue                                      # the heel pull-tabs ride along with their boot
    members = [i for gi2, g in enumerate(comps) if owner[gi2] == owner[gi] for i in g]
    members = sorted(set(members))
    if not members:
        continue
    here = eq.centroid([points[i] for i in comp])
    side = "L" if here.x >= centre_x else "R"
    remap = {g: k for k, g in enumerate(members)}
    adj = [[] for _ in members]
    for edge in boots.data.edges:
        a, b = edge.vertices
        ka, kb = remap.get(a), remap.get(b)
        if ka is not None and kb is not None:
            adj[ka].append(kb)
            adj[kb].append(ka)
    sub = []
    for ply in boots.data.polygons:
        tri = [remap[k] for k in ply.vertices if k in remap]
        if len(tri) == len(ply.vertices):
            sub.append(tuple(tri))
    cloud = [points[i] for i in members]
    moved, stats = eq.enclose_foot(cloud, adj, sub, foot_pts[side],
                                   reach=opts.reach, rounds=opts.rounds)
    worst = max(((moved[k] - cloud[k]).length for k in range(len(cloud))), default=0.0)
    eq.log("boot island %d verts -> side %s: %d pushes, largest move %.4f m"
           % (len(comp), side, stats["pushed"], worst))
    for k, g in enumerate(members):
        points[g] = moved[k]
    report[side] = {"island_verts": len(comp), "pushes": stats["pushed"], "worst": round(worst, 6)}

changed = [(i, (points[i] - before[i]).length) for i in range(len(points))
           if (points[i] - before[i]).length > 1e-6]
eq.log("total vertices moved: %d of %d, largest %.4f m"
       % (len(changed), len(points), max((d for _i, d in changed), default=0.0)))
for i, d in sorted(changed, key=lambda t: -t[1])[:8]:
    q = before[i]
    eq.log("   vertex %4d at (%+.4f, %+.4f, %+.4f) moved %.4f m" % (i, q.x, q.y, q.z, d))

for i, q in enumerate(points):
    boots.data.vertices[i].co = mwi @ q
boots.data.update()
bpy.context.view_layer.update()

bpy.ops.wm.save_as_mainfile(filepath=opts.out, compress=True)
eq.log("SAVED %s" % opts.out)
eq.log("SUMMARY " + json.dumps(report))
