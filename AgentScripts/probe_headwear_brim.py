"""Measure where a headwear source's BRIM points, from its geometry alone - no assumption about which axis is front.

WHY. `place_headwear_cap` used to pick the brim with "the brim is the THIN end along Y" (`tall()` heights of the two
Y ends). The police cap's front carries a tall badge plate as well as the peak, so its front reads TALLER and the rule
turned the peak backwards on both bodies (build 218: `brim -Y` logged, peak at the back in the render). This probe
measures the alternative before it becomes placement code:

  crown axis   = horizontal centroid of the TOP slab (a crown is near-symmetric about its own axis)
  brim         = the BOTTOM band's farthest points from that axis - a peak sticks out one way, a band ring does not
  asymmetry    = length of the mean unit direction of those farthest points: ~0 for a ring, ~1 for one-sided overhang

Usage:
  blender -b <file.blend> --python AgentScripts/probe_headwear_brim.py -- --objects "Police_Hat,Camo_Hat" [--out <txt>]
"""
import argparse
import math
import sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser(prog="probe_headwear_brim")
parser.add_argument("--objects", required=True, help="comma-separated object names")
parser.add_argument("--top", type=float, default=0.60, help="top slab starts at this fraction of the height")
parser.add_argument("--band", type=float, default=0.35, help="bottom band ends at this fraction of the height")
parser.add_argument("--tip", type=float, default=0.90, help="farthest-point percentile that defines the brim tip")
parser.add_argument("--out", default="")
opts = parser.parse_args(argv)

lines = []


def say(text):
    print(text, flush=True)
    lines.append(text)


def measure(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    zs = [p.z for p in pts]
    z0, z1 = min(zs), max(zs)
    h = z1 - z0
    top = [p for p in pts if p.z >= z0 + opts.top * h]
    band = [p for p in pts if p.z <= z0 + opts.band * h]
    cx = sum(p.x for p in top) / len(top)
    cy = sum(p.y for p in top) / len(top)
    say("%s: %d verts, height %.4f m, x %.4f..%.4f, y %.4f..%.4f"
        % (obj.name, len(pts), h, min(p.x for p in pts), max(p.x for p in pts),
           min(p.y for p in pts), max(p.y for p in pts)))
    say("  crown axis (top %d verts) at (%+.4f, %+.4f)" % (len(top), cx, cy))

    radial = []
    for p in band:
        dx, dy = p.x - cx, p.y - cy
        d = math.hypot(dx, dy)
        if d > 1e-9:
            radial.append((d, dx / d, dy / d, p))
    radial.sort(key=lambda item: item[0])
    cut = radial[int(opts.tip * (len(radial) - 1))][0]
    tips = [item for item in radial if item[0] >= cut]
    mx = sum(item[1] for item in tips) / len(tips)
    my = sum(item[2] for item in tips) / len(tips)
    asym = math.hypot(mx, my)
    heading = math.degrees(math.atan2(my, mx))
    say("  bottom band %d verts, radius median %.4f, p%.0f %.4f, max %.4f"
        % (len(radial), radial[len(radial) // 2][0], opts.tip * 100, cut, radial[-1][0]))
    say("  BRIM direction (%+.3f, %+.3f) heading %+.1f deg, asymmetry %.3f over %d tip verts"
        % (mx / max(asym, 1e-9), my / max(asym, 1e-9), heading, asym, len(tips)))
    # the opposite side's reach, so "a peak" and "a uniformly wide band" can be told apart in numbers
    opp = [item[0] for item in radial if item[1] * mx + item[2] * my < -0.7 * asym]
    fwd = [item[0] for item in radial if item[1] * mx + item[2] * my > 0.7 * asym]
    if opp and fwd:
        say("  reach along the brim %.4f m, opposite %.4f m, overhang %.4f m"
            % (max(fwd), max(opp), max(fwd) - max(opp)))
    tip_z = sum(item[3].z for item in tips) / len(tips)
    say("  brim tip height %.4f m above the bottom (%.0f%% of the height)" % (tip_z - z0, 100 * (tip_z - z0) / h))

    # the OLD rule, for the record: heights of the two Y ends
    ylo, yhi = min(p.y for p in pts), max(p.y for p in pts)
    slab = (yhi - ylo) * 0.22
    lo = [p for p in pts if p.y < ylo + slab]
    hi = [p for p in pts if p.y > yhi - slab]
    lo_z = max(p.z for p in lo) - min(p.z for p in lo)
    hi_z = max(p.z for p in hi) - min(p.z for p in hi)
    say("  old thin-end rule: -Y end height %.4f, +Y end height %.4f -> would flip: %s"
        % (lo_z, hi_z, lo_z > hi_z))


for name in [n.strip() for n in opts.objects.split(",") if n.strip()]:
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        say("%s: NOT FOUND (or not a mesh)" % name)
        continue
    measure(obj)

if opts.out:
    with open(opts.out, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")
print("DONE_PROBE_BRIM", flush=True)
