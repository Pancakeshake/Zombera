"""Per-band cross-sections of the BODY, a REFERENCE garment and a TARGET garment, side by side.

THE MEASUREMENT THAT WAS MISSING. Matching a target to a reference's girth makes it look like the
reference, but says nothing about whether it still ENCLOSES the body - and a reference that was cut from
the body is very nearly skin-tight, so matching it exactly leaves the target's front surface INSIDE the
chest. Measured, that is exactly what happened: the shirt matched to 0.408 m deep against a torso 0.402 m
deep, a 6 mm margin, and the chest came through the fabric.

This prints the three profiles at the same heights so the required clearance is read off directly instead
of guessed, and it reports the body from its TORSO vertex groups only - a whole-body cross-section would
include the arms and make the torso look twice as deep as it is.

Usage:
    blender --background --factory-startup --python probe_band_profiles.py -- <file.blend>
        --body UMA_Human_Male --garments Shirt_Fix,Shirt_Retopo [--bands 14]
"""
import argparse
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="probe_band_profiles")
p.add_argument("file")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--garments", required=True)
p.add_argument("--bands", type=int, default=14)
opts = p.parse_args(args)

bpy.ops.wm.open_mainfile(filepath=opts.file)
body = bpy.data.objects.get(opts.body)
if body is None:
    raise SystemExit("no body %r" % opts.body)

TORSO = {"SpineAdjust", "Spine1Adjust", "LowerBackAdjust", "LeftTrapezius", "RightTrapezius"}
names = {g.index: g.name for g in body.vertex_groups}
MB = body.matrix_world
torso_pts = []
for v in body.data.vertices:
    if not v.groups:
        continue
    top = max(v.groups, key=lambda g: g.weight)
    if names.get(top.group) in TORSO:
        torso_pts.append(MB @ v.co)

if not torso_pts:
    raise SystemExit("no torso vertices found - check the vertex group names")
print("BANDS body torso verts=%d" % len(torso_pts))


def load(name):
    o = bpy.data.objects.get(name)
    if o is None or o.type != "MESH":
        return None
    M = o.matrix_world
    return [M @ v.co for v in o.data.vertices]


garments = {}
for n in [s.strip() for s in opts.garments.split(",") if s.strip()]:
    pts = load(n)
    if pts:
        garments[n] = pts
    else:
        print("BANDS MISSING %r" % n)

z_lo = min(q.z for q in torso_pts)
z_hi = max(q.z for q in torso_pts)
for pts in garments.values():
    z_lo = min(z_lo, min(q.z for q in pts))
    z_hi = max(z_hi, max(q.z for q in pts))
step = (z_hi - z_lo) / opts.bands

hdr = "%-16s %-17s" % ("z band", "BODY torso w/d")
for n in garments:
    hdr += " %-22s" % (n[:22] + " w/d")
print("BANDS " + hdr)

for b in range(opts.bands):
    a, c = z_lo + b * step, z_lo + (b + 1) * step
    tb = [q for q in torso_pts if a <= q.z < c]
    if len(tb) < 6:
        continue
    bw = max(q.x for q in tb) - min(q.x for q in tb)
    bd = max(q.y for q in tb) - min(q.y for q in tb)
    row = "%-16s %6.4f / %6.4f  " % ("%.3f..%.3f" % (a, c), bw, bd)
    for n, pts in garments.items():
        gb = [q for q in pts if a <= q.z < c]
        if len(gb) < 6:
            row += " %-22s" % "-"
            continue
        gw = max(q.x for q in gb) - min(q.x for q in gb)
        gd = max(q.y for q in gb) - min(q.y for q in gb)
        # The margin is what decides whether the body shows through: negative means the body is OUTSIDE
        # the garment in that axis at that height.
        row += " %6.4f/%6.4f %+5.3f/%+5.3f" % (gw, gd, gw - bw, gd - bd)
    print("BANDS " + row)

print("DONE_BANDS")
