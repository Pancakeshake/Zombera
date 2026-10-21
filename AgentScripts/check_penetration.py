"""Signed clearance: is the garment INSIDE the body, or merely touching it?

`BVHTree.find_nearest` returns an unsigned distance, so a vertex 12 mm inside the body and a vertex 12 mm
outside it report the SAME number. The weight verification counted 809 vertices within 2 mm of the skin at
rest and could not say which side they were on -- and the two answers mean completely different things:
touching is a fit that is merely snug, inside is skin poking through the shirt the moment anything moves.

The sign comes from the face normal at the nearest point: if the vector from the surface to the vertex
agrees with that normal the vertex is outside.

Usage:
    blender --background --factory-startup --python check_penetration.py --
        --blend <blend> --garment Shirt [--body UMA_Human_Male] [--out <dir>]
"""
import argparse
import json
import os
import sys

import bpy
from mathutils.bvhtree import BVHTree

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="check_penetration")
p.add_argument("--blend", required=True)
p.add_argument("--garment", required=True)
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--out", default=None)
opts = p.parse_args(raw)

if opts.out:
    os.makedirs(opts.out, exist_ok=True)


def say(t):
    print(t, flush=True)


bpy.ops.wm.open_mainfile(filepath=opts.blend)
g = bpy.data.objects.get(opts.garment)
body = bpy.data.objects.get(opts.body)
if g is None or body is None:
    raise SystemExit("need garment %r and body %r" % (opts.garment, opts.body))

dg = bpy.context.evaluated_depsgraph_get()
ev = body.evaluated_get(dg)
me = ev.to_mesh()
bverts = [body.matrix_world @ v.co for v in me.vertices]
bpolys = [list(pp.vertices) for pp in me.polygons]
tree = BVHTree.FromPolygons(bverts, bpolys, all_triangles=False, epsilon=0.0)
ev.to_mesh_clear()

dg = bpy.context.evaluated_depsgraph_get()
ev = g.evaluated_get(dg)
gme = ev.to_mesh()
gverts = [g.matrix_world @ v.co for v in gme.vertices]
gpolys = [list(pp.vertices) for pp in gme.polygons]
ev.to_mesh_clear()

signed = []
for q in gverts:
    loc, nrm, idx, dist = tree.find_nearest(q)
    if loc is None:
        signed.append((0.0, None))
        continue
    outside = (q - loc).dot(nrm) >= 0.0
    signed.append((dist if outside else -dist, idx))

vals = [s for s, _ in signed]
vals.sort()
n = len(vals)
inside = [i for i, (s, _) in enumerate(signed) if s < 0.0]
deep = [i for i, (s, _) in enumerate(signed) if s < -0.002]

say("PEN garment=%s verts=%d  body=%s verts=%d" % (g.name, len(gverts), body.name, len(bverts)))
say("PEN signed clearance (m): min=%+.5f p05=%+.5f median=%+.5f p95=%+.5f max=%+.5f"
    % (vals[0], vals[int(n * 0.05)], vals[n // 2], vals[int(n * 0.95)], vals[-1]))
say("PEN inside_body=%d/%d (%.1f%%)   deeper_than_2mm=%d" % (len(inside), n,
                                                             100.0 * len(inside) / max(1, n), len(deep)))
if inside:
    zs = [gverts[i].z for i in inside]
    xs = [abs(gverts[i].x) for i in inside]
    ys = [gverts[i].y for i in inside]
    say("PEN   inside verts: z %.3f..%.3f  |x| %.3f..%.3f  y %.3f..%.3f"
        % (min(zs), max(zs), min(xs), max(xs), min(ys), max(ys)))
    # Concentrate the report: which 5 cm z-bands hold them?
    bands = {}
    for i in inside:
        k = round(gverts[i].z / 0.05) * 0.05
        bands[k] = bands.get(k, 0) + 1
    top = sorted(bands.items(), key=lambda kv: -kv[1])[:8]
    say("PEN   worst z-bands: %s" % ", ".join("z=%.2f:%d" % (k, v) for k, v in top))

verdict = "CLEAN" if not deep else ("TOUCHING" if len(deep) < 0.02 * n else "PENETRATING")

# A minimum that repeats to five decimal places across every measurement is a suspicious number: a garment
# that merely grazes the skin should vary. If every low-clearance vertex names the SAME nearest face, the
# reading is a degenerate (zero-area) triangle in the collider rather than real contact -- and then the
# whole "grazing" statistic is an artefact and there is nothing to fix.
near_face = [idx for s, idx in signed if s < 0.002 and idx is not None]
if near_face:
    counts = {}
    for idx in near_face:
        counts[idx] = counts.get(idx, 0) + 1
    top = sorted(counts.items(), key=lambda kv: -kv[1])[:5]
    area = 0.0
    for i, cnt in top:
        p = bpolys[i] if i < len(bpolys) else []
        if len(p) >= 3:
            a, b, c = bverts[p[0]], bverts[p[1]], bverts[p[2]]
            area = (b - a).cross(c - a).length / 2.0
        say("PEN   nearest-face %d hit by %d verts (face area %.8f m2)" % (i, cnt, area))
    say("PEN   distinct nearest faces among near verts = %d / %d"
        % (len(counts), len(near_face)))

say("PEN VERDICT %s (inside=%d, deep=%d of %d)" % (verdict, len(inside), len(deep), n))

if opts.out:
    with open(os.path.join(opts.out, "penetration.json"), "w", encoding="utf-8") as fh:
        json.dump({"garment": g.name, "verts": n, "inside": len(inside), "deep": len(deep),
                   "min": round(vals[0], 6), "p05": round(vals[int(n * 0.05)], 6),
                   "median": round(vals[n // 2], 6), "max": round(vals[-1], 6),
                   "verdict": verdict}, fh, indent=2)
print("DONE_PEN")
