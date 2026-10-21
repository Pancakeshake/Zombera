"""Yaw a character about the world Z axis to square its PELVIS to the file's convention.

WHY THE PELVIS AND NOT THE FEET. A character's facing is not one direction. Measured in this file, the UMA
body's feet are splayed 51 degrees apart (left ankle->toe -90, right -141) while its pelvis and shoulders
agree to 0.00 degrees - so squaring it to a FOOT yawed the entire body 25.7 degrees off, which is visible
as "the character is rotated left". The pelvis is the axis a body squares to, and it is what every other
rig in this file already reads 0 on:

    Hips              pelvis -25.71   shoulders -25.71
    Nurse_RetopoRig   pelvis  +0.02   shoulders  +0.05
    Swat_RetopoRig    pelvis  +0.19   shoulders  +0.06

The rotation is applied about the rig's own origin in XY, and any free-standing objects passed in are
rotated about the SAME pivot - a garment that has been unparented from the rig does not follow it, so
rotating the rig alone would leave the clothes behind.

Usage:
    blender --background --factory-startup --python yaw_correct.py -- <file.blend>
        --rig Hips --degrees 25.71 [--also Shirt_Retopo,Shirt_Fix] [--report <txt>] [--dry-run]
"""
import argparse
import math
import os
import sys

import bpy
from mathutils import Matrix

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="yaw_correct")
p.add_argument("file")
p.add_argument("--rig", default="Hips")
p.add_argument("--degrees", type=float, required=True,
               help="rotation about +Z; use the NEGATIVE of the pelvis yaw to square it")
p.add_argument("--also", default="", help="extra objects to rotate about the same pivot")
p.add_argument("--report", default=None)
p.add_argument("--dry-run", action="store_true")
opts = p.parse_args(args)

lines = []


def log(text):
    print(text, flush=True)
    lines.append(text)
    if opts.report:
        with open(opts.report, "w") as fh:
            fh.write("\n".join(lines) + "\n")


bpy.ops.wm.open_mainfile(filepath=opts.file)
rig = bpy.data.objects.get(opts.rig)
if rig is None:
    raise SystemExit("no object %r" % opts.rig)

pivot = rig.matrix_world.translation.copy()
R = Matrix.Translation(pivot) @ Matrix.Rotation(math.radians(opts.degrees), 4, "Z") \
    @ Matrix.Translation(-pivot)
log("YAWFIX rig=%r pivot=(%.4f, %.4f, %.4f) rotating %+.3f deg about Z"
    % (rig.name, pivot.x, pivot.y, pivot.z, opts.degrees))

targets = [rig]
for name in [n.strip() for n in opts.also.split(",") if n.strip()]:
    o = bpy.data.objects.get(name)
    if o is None:
        log("YAWFIX   %r not found - skipped" % name)
        continue
    targets.append(o)

if opts.dry_run:
    log("YAWFIX dry-run: %d object(s) would rotate" % len(targets))
    print("DONE_YAWFIX")
    raise SystemExit(0)

for o in targets:
    before = o.matrix_world.translation.copy()
    o.matrix_world = R @ o.matrix_world
    after = o.matrix_world.translation.copy()
    log("YAWFIX   %-22s loc (%+.3f, %+.3f, %+.3f) -> (%+.3f, %+.3f, %+.3f)"
        % (o.name, before.x, before.y, before.z, after.x, after.y, after.z))

bpy.context.view_layer.update()
bpy.ops.wm.save_mainfile()
log("YAWFIX SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
print("DONE_YAWFIX")
