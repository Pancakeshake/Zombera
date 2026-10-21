"""Print the object scale and the LOCAL bounding box of named meshes.

Built to calibrate another probe: `probe_edge_rings.py` reports ring lengths in the mesh's own coordinates, and
a number like "1.434 m" is only meaningful next to the size of the thing it belongs to. These garments were
normalised so each one's longest dimension is ~0.95 m, and the fitted copies inherit the body's 0.0100 object
scale, so a ring length quoted without the object's extent is not interpretable.

  blender --background <file.blend> --python AgentScripts/probe_extents.py -- --objects "Swat Boots,Swat Pants"
"""

import argparse
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="probe_extents")
p.add_argument("--objects", required=True)
opts = p.parse_args(args)

print("CALIB local space is what a mesh's v.co holds; scale/dimensions are world")
for name in [n.strip() for n in opts.objects.split(",") if n.strip()]:
    o = bpy.data.objects.get(name)
    if o is None or o.type != "MESH":
        print("  %-14s MISSING" % name)
        continue
    vs = o.data.vertices
    xs = [v.co.x for v in vs]
    ys = [v.co.y for v in vs]
    zs = [v.co.z for v in vs]
    print("  %-14s scale=(%.4f, %.4f, %.4f)  local extent=(%.3f, %.3f, %.3f)  world dim=(%.3f, %.3f, %.3f)  %d v"
          % (name, o.scale.x, o.scale.y, o.scale.z,
             max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs),
             o.dimensions.x, o.dimensions.y, o.dimensions.z, len(vs)))
print("DONE_EXTENTS")
