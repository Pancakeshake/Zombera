"""Measure a boot object's plan-form in its OWN sole frame, per island.

The fit places each boot island with ONE uniform scale chosen to satisfy the longer of the two
footprint gains. If the authored sole is much longer and narrower than a foot, that couples the two:
hitting the width target makes the boot too long. This probe prints the per-island sole length and
width so that coupling is visible before any placement happens.

  blender --background <padded blend> --python AgentScripts/probe_boot_plan.py -- --object "Swat Boots"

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
p.add_argument("--object", default="Swat Boots")
p.add_argument("--body", default="")
opts = p.parse_args(args)

obj = bpy.data.objects[opts.object]
mw = obj.matrix_world
pts = [mw @ v.co for v in obj.data.vertices]
groups = eq.islands(obj.data)
print("OBJECT %s  verts=%d islands=%d" % (opts.object, len(pts), len(groups)))
e = eq.extents(pts)
print("  world bounds x %.4f..%.4f  y %.4f..%.4f  z %.4f..%.4f"
      % (e[0], e[1], e[2], e[3], e[4], e[5]))
for gi, grp in enumerate(groups):
    gp = [pts[i] for i in grp]
    frame = eq.boot_sole_frame(gp)
    u = frame["toe_dir"]
    v = Vector((-u.y, u.x, 0.0))
    c = frame["sole_centre"]
    ge = eq.extents(gp)
    z_lo, z_hi = ge[4], ge[5]
    sole = [q for q in gp if q.z <= z_lo + 0.14 * (z_hi - z_lo)]
    if not sole:
        sole = gp
    along = [(q - c).dot(u) for q in sole]
    wide = [(q - c).dot(v) for q in sole]
    length = max(along) - min(along)
    width = max(wide) - min(wide)
    print("  island %d  verts=%d  z %.4f..%.4f  sole %.4f x %.4f  aspect %.2f"
          % (gi, len(gp), z_lo, z_hi, length, width, length / max(width, 1e-9)))
    print("      along %.4f..%.4f  wide %.4f..%.4f  toe_dir (%.3f, %.3f)  shaft_c (%s)"
          % (min(along), max(along), min(wide), max(wide), u.x, u.y,
             ", ".join("%.3f" % q for q in frame["shaft_centre"])))

if opts.body:
    body = bpy.data.objects[opts.body]
    rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None
    L = eq.measure_body(body, rig)
    for tag in ("L", "R"):
        foot = L["foot"][tag]
        print("FOOT %s  sole_along %.4f  sole_across %.4f  along %.4f..%.4f  across %.4f..%.4f"
              % (tag, foot["sole_along"], foot["sole_across"], foot["along"][0], foot["along"][1],
                 foot["across_range"][0], foot["across_range"][1]))
        print("      boot target length %.4f  width %.4f  (x1.12 / x1.24)"
              % (foot["sole_along"] * 1.12, foot["sole_across"] * 1.24))
