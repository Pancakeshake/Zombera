"""List every closing patch the cut step sees on an authored source, with the cut's own verdict, and render the
patches on the source so the one(s) to remove can be told from the ones to keep.

Runs the SAME `cut_report.find_closing_patches` the pipeline's cut uses, on `<Item>_source` from the padded blend.

Usage:
  blender -b <Item>_padded.blend --python AgentScripts/probe_cut_patches.py -- --item Police_Hat --out <txt>
"""
import argparse
import os
import sys

import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "scripts", "complete-asset"))
import cut_report  # noqa: E402

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser(prog="probe_cut_patches")
parser.add_argument("--item", required=True)
parser.add_argument("--out", required=True)
opts = parser.parse_args(argv)

source = bpy.data.objects.get(opts.item + "_source")
if source is None:
    raise SystemExit("no %s_source in this blend" % opts.item)
points = cut_report.world_points(source)
polys = cut_report.faces(source)
areas = [cut_report.polygon_area(points, face) for face in polys]
zs = [p.z for p in points]
z0, z1 = min(zs), max(zs)
lines = ["%s_source: %d faces, height %.4f, surface %.4f m2" % (opts.item, len(polys), z1 - z0, sum(areas))]
for cap in cut_report.find_closing_patches(points, polys):
    up = sum(1 for f in cap["faces"] if cut_report.face_normal(points, polys[f]).z > 0)
    lines.append("%s faces=%3d (%d up / %d down) area=%.4f round=%.3f planar=%.4f along=%.2f centre=(%+.3f, %+.3f, z %.3f)"
                 " ring=%d loops=%d verdict=%s - %s"
                 % (cap["id"], cap["face_count"], up, cap["face_count"] - up, sum(areas[f] for f in cap["faces"]),
                    cap["roundness"], cap["planar"], cap["along"], cap["centre"].x, cap["centre"].y,
                    cap["centre"].z - z0, cap["verts_on_ring"], cap["loops"], cap["verdict"], cap["why"]))
    lines.append("   FACES %s" % " ".join(str(f) for f in sorted(cap["faces"])))
with open(opts.out, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
print("\n".join(lines), flush=True)
print("DONE_PROBE_PATCHES", flush=True)
