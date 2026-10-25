"""List a boot mesh's boundary loops: the top openings are expected, anything else is a hole.

  blender --background <fitted.blend> --python AgentScripts/probe_boot_holes.py -- --object "Swat Boots_M"

Read-only.
"""

import argparse
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as eq  # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", default="Swat Boots_M")
opts = p.parse_args(args)

obj = bpy.data.objects[opts.object]
mw = obj.matrix_world
pts = [mw @ v.co for v in obj.data.vertices]
tris = [tuple(ply.vertices) for ply in obj.data.polygons]
rings = eq.boundary_rings(tris)
print("HOLES %s  verts=%d faces=%d boundary_loops=%d" % (opts.object, len(pts), len(tris), len(rings)))
for i, ring in enumerate(rings):
    c = sum((pts[k] for k in ring), Vector()) / len(ring)
    e = eq.extents([pts[k] for k in ring])
    print("  loop %d  verts=%d  centre=(%.4f, %.4f, %.4f)  z %.4f..%.4f  x %.4f..%.4f  y %.4f..%.4f"
          % (i, len(ring), c.x, c.y, c.z, e[4], e[5], e[0], e[1], e[2], e[3]))
