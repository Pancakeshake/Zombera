"""Rotate a T-posed garment's sleeves down into the UMA skeleton's A-pose, BEFORE any remeshing.

WHY ORDER MATTERS HERE, AND WHY IT WAS WRONG. The UMA body's rest pose has its arms hanging ~44 degrees
below horizontal, while a Meshy garment is scanned in a T-pose with the sleeves straight out sideways.
Dropping the sleeves is unavoidable - but doing it by rotating vertices AFTER the retopo shears every quad
through the shoulder and bends the edge loops, which is exactly what "the loops are all bent" describes.

Run on the DENSE source instead, before Quad Remesher: the rotation still moves the same vertices, but at
5,600 triangles the shear is a sub-millimetre distortion of a smooth surface rather than the shape of the
topology, and the remesh that follows generates loops that follow the real, posed form.

The sleeve is located from the garment's own profile - the |x| at which its vertical extent collapses from
the torso's height to a tube's diameter - so no rig or bone is needed on a bare source mesh.

Usage:
    blender --background --factory-startup --python pose_sleeves_to_apose.py -- <file.blend>
        --garment Shirt [--angle 44] [--seam-x auto] [--report <txt>] [--dry-run]
"""
import argparse
import math
import os
import sys

import bpy
from mathutils import Quaternion, Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="pose_sleeves_to_apose")
p.add_argument("file")
p.add_argument("--garment", required=True)
p.add_argument("--angle", type=float, default=44.0,
               help="degrees below horizontal the arms hang in the target pose; 44 measured on the UMA rig")
p.add_argument("--seam-x", default="auto")
p.add_argument("--bands", type=int, default=20)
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
obj = bpy.data.objects.get(opts.garment)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh %r" % opts.garment)

M = obj.matrix_world.copy()
Minv = M.inverted()
world = [M @ v.co for v in obj.data.vertices]

xs = [q.x for q in world]
zs = [q.z for q in world]
half = max(abs(min(xs)), abs(max(xs)))
log("APOSE garment=%r verts=%d  x %.4f..%.4f  z %.4f..%.4f"
    % (obj.name, len(world), min(xs), max(xs), min(zs), max(zs)))

# --- locate the shoulder seam from the profile: the torso spans the full height, a sleeve is a tube.
step = half / opts.bands
profile = []
for b in range(opts.bands):
    a0, a1 = b * step, (b + 1) * step
    band = [q for q in world if a0 <= abs(q.x) < a1]
    if len(band) < 4:
        continue
    profile.append((a0, max(q.z for q in band) - min(q.z for q in band)))
if opts.seam_x == "auto":
    torso_z = max(v for _, v in profile)
    seam = next((a for a, v in profile if v < 0.55 * torso_z), 0.0)
    log("APOSE torso z extent=%.4f -> auto sleeve seam at |x|=%.4f" % (torso_z, seam))
else:
    seam = float(opts.seam_x)
    log("APOSE sleeve seam given as |x|=%.4f" % seam)

for side, label in ((1, "left (+x)"), (-1, "right (-x)")):
    sleeve = [q for q in world if (q.x * side) > seam]
    if len(sleeve) < 8:
        log("APOSE %s: no sleeve vertices beyond |x|=%.4f - skipped" % (label, seam))
        continue

    # Pivot: on the seam, at the sleeve tube's own axis height and depth.
    axis_y = sum(q.y for q in sleeve) / len(sleeve)
    axis_z = sum(q.z for q in sleeve) / len(sleeve)
    pivot = Vector((side * seam, axis_y, axis_z))

    tip = max(abs(q.x) for q in sleeve)
    span = max(tip - seam, 1e-9)
    # Rotate about Y so the sleeve swings down in the XZ plane, onto the arm's measured direction.
    q_full = Quaternion(Vector((0.0, 1.0, 0.0)), math.radians(opts.angle * side))
    log("APOSE %s verts=%d pivot=(%.4f, %.4f, %.4f) tip |x|=%.4f  rotating %.1f deg down"
        % (label, len(sleeve), pivot.x, pivot.y, pivot.z, tip, opts.angle))

    if opts.dry_run:
        continue

    identity = Quaternion((1.0, 0.0, 0.0, 0.0))
    for i, q in enumerate(world):
        if (q.x * side) <= seam:
            continue
        t = min(1.0, (abs(q.x) - seam) / span)
        t = t * t * (3.0 - 2.0 * t)          # smoothstep, so the shoulder seam blends
        world[i] = pivot + (identity.slerp(q_full, t) @ (q - pivot))

if not opts.dry_run:
    for v, q in zip(obj.data.vertices, world):
        v.co = Minv @ q
    obj.data.update()
    nx = [q.x for q in world]
    nz = [q.z for q in world]
    log("APOSE after: x %.4f..%.4f  z %.4f..%.4f" % (min(nx), max(nx), min(nz), max(nz)))

if opts.dry_run:
    log("APOSE dry-run: nothing changed")
else:
    bpy.ops.wm.save_mainfile()
    log("APOSE SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
print("DONE_APOSE")
