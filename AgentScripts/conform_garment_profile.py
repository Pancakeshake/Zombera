"""Conform a garment to the body's PROFILE - one girth correction per height band, not one for the shirt.

WHY A SINGLE SCALE CANNOT WORK. A garment's fitting error is not uniform down its length. Measured on
Shirt_Retopo against the UMA torso, one uniform girth scale left it 9 cm too loose at the hem and 7.6 cm
too TIGHT at the chest - so the correction that fixes the bottom makes the top worse, and the body comes
through the fabric exactly where the reference garment has its largest margin.

WHAT THE REFERENCE ACTUALLY PROVES. Shirt_Fix was cut from the body, so it is not "scaled well" - it has a
positive margin at EVERY band (measured +0.008 m at its tightest, +0.170 at the shoulders). That is the
whole property that makes it work, and it is reproducible: at each height, make the garment's
cross-section equal the body's plus a clearance.

Bands are measured from the body's TORSO vertex groups only. A whole-body cross-section includes the arms
and reports a torso twice as deep as it is, which is what made the earlier region fit oversize the shirt.

Usage:
    blender --background --factory-startup --python conform_garment_profile.py -- <file.blend>
        --body UMA_Human_Male --garment Shirt_Retopo [--clearance 0.02] [--bands 16]
        [--group torso] [--report <txt>] [--dry-run]
"""
import argparse
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="conform_garment_profile")
p.add_argument("file")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--garment", required=True)
p.add_argument("--clearance", type=float, default=0.02,
               help="metres of fabric the garment must stand off the body at every band")
p.add_argument("--bands", type=int, default=16)
p.add_argument("--group", default="torso", choices=["torso", "legs", "head"])
p.add_argument("--min-scale", type=float, default=0.45)
p.add_argument("--max-scale", type=float, default=1.8)
p.add_argument("--report", default=None)
p.add_argument("--dry-run", action="store_true")
opts = p.parse_args(args)

GROUPS = {
    "torso": {"SpineAdjust", "Spine1Adjust", "LowerBackAdjust", "LeftTrapezius", "RightTrapezius"},
    "legs":  {"LeftUpLegAdjust", "RightUpLegAdjust", "LeftLegAdjust", "RightLegAdjust"},
    "head":  {"HeadAdjust", "NeckAdjust"},
}

lines = []


def log(text):
    print(text, flush=True)
    lines.append(text)
    if opts.report:
        with open(opts.report, "w") as fh:
            fh.write("\n".join(lines) + "\n")


bpy.ops.wm.open_mainfile(filepath=opts.file)
body = bpy.data.objects.get(opts.body)
obj = bpy.data.objects.get(opts.garment)
if body is None or obj is None:
    raise SystemExit("need body %r and garment %r" % (opts.body, opts.garment))

names = {g.index: g.name for g in body.vertex_groups}
want = GROUPS[opts.group]
MB = body.matrix_world
ref_pts = []
for v in body.data.vertices:
    if not v.groups:
        continue
    top = max(v.groups, key=lambda g: g.weight)
    if names.get(top.group) in want:
        ref_pts.append(MB @ v.co)
if len(ref_pts) < 50:
    raise SystemExit("only %d body vertices in group %r" % (len(ref_pts), opts.group))

M = obj.matrix_world
world = [M @ v.co for v in obj.data.vertices]
log("PROFILE body=%r group=%s ref verts=%d   garment=%r verts=%d"
    % (body.name, opts.group, len(ref_pts), obj.name, len(world)))

z_lo = min(q.z for q in world)
z_hi = max(q.z for q in world)
step = (z_hi - z_lo) / opts.bands

# Per-band target: the body's cross-section plus clearance, and the body's band centre so the garment
# follows the body's centreline rather than its own.
bands = []
for b in range(opts.bands):
    a, c = z_lo + b * step, z_lo + (b + 1) * step
    rb = [q for q in ref_pts if a <= q.z < c]
    gb = [q for q in world if a <= q.z < c]
    if len(rb) < 6 or len(gb) < 6:
        bands.append(None)
        continue
    rw = max(q.x for q in rb) - min(q.x for q in rb)
    rd = max(q.y for q in rb) - min(q.y for q in rb)
    rc = Vector(((min(q.x for q in rb) + max(q.x for q in rb)) / 2,
                 (min(q.y for q in rb) + max(q.y for q in rb)) / 2, 0.0))
    gw = max(q.x for q in gb) - min(q.x for q in gb)
    gd = max(q.y for q in gb) - min(q.y for q in gb)
    gc = Vector(((min(q.x for q in gb) + max(q.x for q in gb)) / 2,
                 (min(q.y for q in gb) + max(q.y for q in gb)) / 2, 0.0))
    sx = (rw + 2 * opts.clearance) / max(gw, 1e-9)
    sy = (rd + 2 * opts.clearance) / max(gd, 1e-9)
    sx = max(opts.min_scale, min(opts.max_scale, sx))
    sy = max(opts.min_scale, min(opts.max_scale, sy))
    bands.append({"z": (a + c) / 2, "sx": sx, "sy": sy, "ref_c": rc, "gar_c": gc,
                  "rw": rw, "rd": rd, "gw": gw, "gd": gd})
    log("PROFILE z %.3f  body %.4f/%.4f  garment %.4f/%.4f  margin %+.4f/%+.4f  -> scale %.3f/%.3f"
        % ((a + c) / 2, rw, rd, gw, gd, gw - rw, gd - rd, sx, sy))

valid = [b for b in bands if b]
if not valid:
    raise SystemExit("no usable bands")
log("PROFILE usable bands=%d" % len(valid))

if opts.dry_run:
    log("PROFILE dry-run: nothing changed")
    print("DONE_PROFILE")
    raise SystemExit(0)


def at_z(z):
    """Nearest bands either side, linearly interpolated."""
    below = [b for b in valid if b["z"] <= z]
    above = [b for b in valid if b["z"] > z]
    if not below:
        return above[0]
    if not above:
        return below[-1]
    lo, hi = below[-1], above[0]
    t = (z - lo["z"]) / max(hi["z"] - lo["z"], 1e-9)
    return {"sx": lo["sx"] + (hi["sx"] - lo["sx"]) * t,
            "sy": lo["sy"] + (hi["sy"] - lo["sy"]) * t,
            "ref_c": lo["ref_c"].lerp(hi["ref_c"], t)}


new_world = []
for q in world:
    band = at_z(q.z)
    c = band["ref_c"]
    new_world.append(Vector((c.x + (q.x - band["ref_c"].x) * band["sx"],
                             c.y + (q.y - band["ref_c"].y) * band["sy"],
                             q.z)))

for v, w in zip(obj.data.vertices, new_world):
    v.co = M.inverted() @ w
obj.data.update()


def box(pts):
    return (Vector((min(q.x for q in pts), min(q.y for q in pts), min(q.z for q in pts))),
            Vector((max(q.x for q in pts), max(q.y for q in pts), max(q.z for q in pts))))


lo, hi = box(new_world)
log("PROFILE garment now box=(%.4f, %.4f, %.4f)" % (hi.x - lo.x, hi.y - lo.y, hi.z - lo.z))

# Re-measure the margins, because "the scale was applied" is not "the body is now enclosed".
log("PROFILE --- resulting margins (positive = body is inside the garment) ---")
worst = None
for b in valid:
    a = b["z"] - step / 2
    c = b["z"] + step / 2
    gb = [q for q in new_world if a <= q.z < c]
    if len(gb) < 6:
        continue
    gw = max(q.x for q in gb) - min(q.x for q in gb)
    gd = max(q.y for q in gb) - min(q.y for q in gb)
    mx, my = gw - b["rw"], gd - b["rd"]
    if worst is None or min(mx, my) < worst:
        worst = min(mx, my)
    log("PROFILE   z %.3f  margin %+.4f / %+.4f%s"
        % (b["z"], mx, my, "   <- NEGATIVE, body pokes through" if min(mx, my) < 0 else ""))
log("PROFILE worst margin = %+.4f m %s" % (worst, "(OK)" if worst > 0 else "(STILL POKING THROUGH)"))

bpy.ops.wm.save_mainfile()
log("PROFILE SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
print("DONE_PROFILE")
