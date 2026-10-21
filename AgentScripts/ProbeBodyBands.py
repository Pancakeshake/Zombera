"""Horizontal slices of the body, for routing a strap over a shoulder and down a chest.

Per slice: the body's x extent, the front-most and back-most y at that height, and - for the band that
contains the shoulder - the outer x of the shoulder. Read-only.

  blender --background <file.blend> --python AgentScripts/ProbeBodyBands.py -- \
      --body UMA_Human_Male --from 1.10 --to 1.78 --step 0.04
"""

import argparse
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--from", dest="z_from", type=float, default=1.10)
p.add_argument("--to", dest="z_to", type=float, default=1.78)
p.add_argument("--step", type=float, default=0.04)
p.add_argument("--half", type=float, default=0.010)
opts = p.parse_args(args)

body = bpy.data.objects[opts.body]
mw = body.matrix_world
pts = [mw @ v.co for v in body.data.vertices]

print("BANDS %s  (%d verts)" % (body.name, len(pts)))
print("BANDS     z    x_min   x_max   y_min   y_max   |  +X side: y_front  y_back  x_out")
z = opts.z_from
while z <= opts.z_to + 1e-9:
    band = [q for q in pts if abs(q.z - z) <= opts.half]
    if band:
        xs = [q.x for q in band]
        ys = [q.y for q in band]
        plus = [q for q in band if q.x > 0.0]
        if plus:
            print("BANDS %6.3f  %+6.3f  %+6.3f  %+6.3f  %+6.3f   |  %+6.3f  %+6.3f  %+6.3f"
                  % (z, min(xs), max(xs), min(ys), max(ys),
                     min(q.y for q in plus), max(q.y for q in plus), max(q.x for q in plus)))
        else:
            print("BANDS %6.3f  %+6.3f  %+6.3f  %+6.3f  %+6.3f   |  -" % (z, min(xs), max(xs), min(ys), max(ys)))
    z += opts.step
