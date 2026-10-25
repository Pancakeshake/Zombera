"""Silhouette profile of one glove cluster along its length: where is the thumb? READ-ONLY."""

import os
import sys

import bpy
from mathutils import Vector


def main():
    src = bpy.data.objects["Swat Gloves"]
    raw = [src.matrix_world @ v.co for v in src.data.vertices]
    # left glove is the +x half (split at the 0.0415 gap at x=0.4783)
    for label, sel in (("L", [p for p in raw if p.x > 0.4783]), ("R", [p for p in raw if p.x <= 0.4783])):
        cx = sum(p.x for p in sel) / len(sel)
        cy = sum(p.y for p in sel) / len(sel)
        print("CLUSTER %s n=%d centre=(%+.3f,%+.3f) xspan %.3f..%.3f yspan %.3f..%.3f"
              % (label, len(sel), cx, cy, min(p.x for p in sel), max(p.x for p in sel),
                 min(p.y for p in sel), max(p.y for p in sel)), flush=True)
        # z runs -0.353..0.347; print a silhouette slice every 2 cm
        for k in range(36):
            z = -0.353 + 0.7 * k / 35.0
            band = [p for p in sel if abs(p.z - z) <= 0.012]
            if len(band) < 2:
                continue
            xs = [p.x - cx for p in band]
            ys = [p.y - cy for p in band]
            print("ZLICE z=%+.3f n=%-3d x=[%+.3f,%+.3f] y=[%+.3f,%+.3f]"
                  % (z, len(band), min(xs), max(xs), min(ys), max(ys)), flush=True)
        # the widest lateral points in the wrist half: candidates for a thumb
        low = [p for p in sel if p.z < -0.03]
        if low:
            far = sorted(low, key=lambda p: abs(p.x - cx), reverse=True)[:8]
            print("PROX_LATERAL %s" % ", ".join("(%+.3f,%+.3f,%+.3f)" % (p.x - cx, p.y - cy, p.z) for p in far), flush=True)
    print("PROFILE_DONE", flush=True)


main()
