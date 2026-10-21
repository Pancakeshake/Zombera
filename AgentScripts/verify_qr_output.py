"""Verify a Quad Remesher result against the mesh it replaced.

The FBX round trip through xremesh.exe is a documented scale hazard on this project (the
importer brings objects in at object scale 0.01), and QR regenerates ALL topology, so it
also destroys vertex groups. Both facts are checked here rather than assumed:

  * world bounding box of the result vs the pre-remesh source -- proves scale and pose
  * polygon loop-length histogram -- proves it is actually quads, not tris
  * vertex-group count -- QR drops weights, which is expected and must be visible

Usage:
  blender --background <file.blend> --python AgentScripts\verify_qr_output.py \
      -- --mesh UMA_Human_Male --source UMA_Human_Male_source [--json out.json]
"""

import argparse
import json
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="verify_qr_output")
p.add_argument("--mesh", required=True)
p.add_argument("--source", default=None, help="pre-remesh copy to compare against")
p.add_argument("--tol", type=float, default=0.005, help="bbox tolerance in metres")
p.add_argument("--json", default=None)
opts = p.parse_args(raw)


def describe(obj):
    mw = obj.matrix_world
    pts = [mw @ v.co for v in obj.data.vertices]
    lo = [min(q[i] for q in pts) for i in range(3)]
    hi = [max(q[i] for q in pts) for i in range(3)]
    hist = {}
    for poly in obj.data.polygons:
        n = len(poly.vertices)
        hist[n] = hist.get(n, 0) + 1
    total = sum(hist.values())
    return {
        "name": obj.name,
        "verts": len(obj.data.vertices),
        "polys": len(obj.data.polygons),
        "loop_histogram": dict(sorted(hist.items())),
        "quad_fraction": round(hist.get(4, 0) / total, 4) if total else 0.0,
        "vertex_groups": len(obj.vertex_groups),
        "uv_layers": [uv.name for uv in obj.data.uv_layers],
        "materials": [m.name if m else None for m in obj.data.materials],
        "matrix_world_scale": [round(c, 6) for c in obj.matrix_world.to_scale()],
        "bbox_min": [round(c, 6) for c in lo],
        "bbox_max": [round(c, 6) for c in hi],
        "world_size": [round(hi[i] - lo[i], 6) for i in range(3)],
    }


target = bpy.data.objects.get(opts.mesh)
if target is None:
    raise SystemExit("no mesh %r" % opts.mesh)

report = {"target": describe(target)}
failures = []

source = bpy.data.objects.get(opts.source) if opts.source else None
if source is not None:
    report["source"] = describe(source)
    t, s = report["target"], report["source"]
    for key in ("bbox_min", "bbox_max", "world_size"):
        delta = max(abs(t[key][i] - s[key][i]) for i in range(3))
        report["%s_delta" % key] = round(delta, 6)
        if delta > opts.tol:
            failures.append("%s differs by %.4f m (limit %.4f)" % (key, delta, opts.tol))

    if t["quad_fraction"] < 0.99:
        failures.append("only %.1f%% quads" % (t["quad_fraction"] * 100))
    report["weights_dropped_by_qr"] = {
        "before": s["vertex_groups"], "after": t["vertex_groups"]}

report["failures"] = failures
print("VERIFY_QR_JSON_BEGIN")
print(json.dumps(report, indent=2))
print("VERIFY_QR_JSON_END")

if opts.json:
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=2)

if failures:
    raise SystemExit("VERIFY_QR FAILED: %s" % "; ".join(failures))
print("VERIFY_QR OK")
