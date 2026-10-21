"""Match a garment's girth and placement to a REFERENCE garment that is already known to fit.

WHY A REFERENCE BEATS A BODY REGION. Fitting to a region measured from bone weights uses ONE box for a
whole body part, and a torso's widest point is the shoulders while a shirt's hem sits at the hips - so a
shirt scaled to the region's box comes out loose at the hem and the garment reads as oversized. A garment
that already fits has the answer per HEIGHT, so this samples both objects' cross-sections in horizontal
bands, derives the scale that would make the target's profile match the reference's, and applies it.

Bands dominated by sleeves are excluded from the average. A sleeved tee is far wider than a sleeveless
shell at shoulder height (measured: 1.16 against 0.57), and letting that band vote would drag the whole
garment narrower than the body it has to enclose.

Usage:
    blender --background --factory-startup --python match_garment_to_reference.py -- <file.blend>
        --reference Shirt_Fix --target Shirt_Retopo [--slack 1.0] [--bands 12]
        [--match-z] [--report <txt>] [--dry-run]
"""
import argparse
import os
import sys
from statistics import median

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="match_garment_to_reference")
p.add_argument("file")
p.add_argument("--reference", required=True)
p.add_argument("--target", required=True)
p.add_argument("--slack", type=float, default=1.0,
               help="multiplier on the matched girth; >1 leaves the garment looser than the reference")
p.add_argument("--bands", type=int, default=12)
p.add_argument("--match-z", action="store_true", help="also match height and vertical placement")
p.add_argument("--width-ratio-cap", type=float, default=1.4,
               help="bands where the target is this much wider than the reference are treated as sleeve")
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
ref = bpy.data.objects.get(opts.reference)
tgt = bpy.data.objects.get(opts.target)
if ref is None or tgt is None:
    raise SystemExit("need reference %r and target %r" % (opts.reference, opts.target))


def world_pts(obj):
    M = obj.matrix_world
    return [M @ v.co for v in obj.data.vertices]


def box(pts):
    lo = Vector((min(q.x for q in pts), min(q.y for q in pts), min(q.z for q in pts)))
    hi = Vector((max(q.x for q in pts), max(q.y for q in pts), max(q.z for q in pts)))
    return lo, hi


rpts, tpts = world_pts(ref), world_pts(tgt)
rlo, rhi = box(rpts)
tlo, thi = box(tpts)
log("MATCH reference=%r box=(%.4f, %.4f, %.4f) centre=(%.4f, %.4f, %.4f)"
    % (ref.name, rhi.x - rlo.x, rhi.y - rlo.y, rhi.z - rlo.z,
       (rlo.x + rhi.x) / 2, (rlo.y + rhi.y) / 2, (rlo.z + rhi.z) / 2))
log("MATCH target   =%r box=(%.4f, %.4f, %.4f) centre=(%.4f, %.4f, %.4f)"
    % (tgt.name, thi.x - tlo.x, thi.y - tlo.y, thi.z - tlo.z,
       (tlo.x + thi.x) / 2, (tlo.y + thi.y) / 2, (tlo.z + thi.z) / 2))

# Sample the overlapping height range, so the comparison is like-for-like.
z_lo = max(rlo.z, tlo.z)
z_hi = min(rhi.z, thi.z)
if z_hi <= z_lo:
    raise SystemExit("the two objects do not overlap in height")
step = (z_hi - z_lo) / opts.bands

ratios = []
log("MATCH --- per-band cross sections (shared z %.4f..%.4f) ---" % (z_lo, z_hi))
for b in range(opts.bands):
    a = z_lo + b * step
    c = a + step
    rb = [q for q in rpts if a <= q.z < c]
    tb = [q for q in tpts if a <= q.z < c]
    if len(rb) < 6 or len(tb) < 6:
        continue
    rw = max(q.x for q in rb) - min(q.x for q in rb)
    rd = max(q.y for q in rb) - min(q.y for q in rb)
    tw = max(q.x for q in tb) - min(q.x for q in tb)
    td = max(q.y for q in tb) - min(q.y for q in tb)
    rw_ratio = (rw / tw) if tw else 0.0
    rd_ratio = (rd / td) if td else 0.0
    sleeve = (tw / rw) > opts.width_ratio_cap if rw else False
    tag = "  <- sleeve-dominated, excluded" if sleeve else ""
    log("MATCH   z %6.3f..%6.3f  ref w/d %.4f/%.4f  tgt w/d %.4f/%.4f  ratio %.3f/%.3f%s"
        % (a, c, rw, rd, tw, td, rw_ratio, rd_ratio, tag))
    if not sleeve and rw_ratio > 0 and rd_ratio > 0:
        ratios.append((rw_ratio + rd_ratio) / 2.0)

if not ratios:
    raise SystemExit("no usable bands to derive a girth scale from")

girth = median(ratios) * opts.slack
log("MATCH usable bands=%d  median girth ratio=%.4f  x slack %.2f  -> girth scale=%.4f"
    % (len(ratios), median(ratios), opts.slack, girth))

rz_scale = (rhi.z - rlo.z) / max(thi.z - tlo.z, 1e-9)
log("MATCH height: ref=%.4f target=%.4f -> z scale %.5f" % (rhi.z - rlo.z, thi.z - tlo.z, rz_scale))

if opts.dry_run:
    log("MATCH dry-run: nothing changed")
    print("DONE_MATCH")
    raise SystemExit(0)

# Apply: scale the target's X/Y about its own centroid, optionally match its height, then move its centre
# onto the reference's. X and Y share one factor so the garment's proportions and its UVs are preserved.
tcentre = Vector(((tlo.x + thi.x) / 2, (tlo.y + thi.y) / 2, (tlo.z + thi.z) / 2))
rcentre = Vector(((rlo.x + rhi.x) / 2, (rlo.y + rhi.y) / 2, (rlo.z + rhi.z) / 2))
z_scale = rz_scale if opts.match_z else 1.0

M = tgt.matrix_world.copy()
Mw_inv = M.inverted()
new_world = []
for q in tpts:
    rel = q - tcentre
    new_world.append(Vector((tcentre.x + rel.x * girth,
                             tcentre.y + rel.y * girth,
                             tcentre.z + rel.z * z_scale))
                     + (rcentre - Vector((tcentre.x, tcentre.y, tcentre.z))))

for v, w in zip(tgt.data.vertices, new_world):
    v.co = Mw_inv @ w
tgt.data.update()

nlo, nhi = box(new_world)
log("MATCH applied girth=%.4f z_scale=%.5f" % (girth, z_scale))
log("MATCH target now box=(%.4f, %.4f, %.4f) centre=(%.4f, %.4f, %.4f)"
    % (nhi.x - nlo.x, nhi.y - nlo.y, nhi.z - nlo.z,
       (nlo.x + nhi.x) / 2, (nlo.y + nhi.y) / 2, (nlo.z + nhi.z) / 2))
log("MATCH reference     box=(%.4f, %.4f, %.4f) centre=(%.4f, %.4f, %.4f)"
    % (rhi.x - rlo.x, rhi.y - rlo.y, rhi.z - rlo.z,
       (rlo.x + rhi.x) / 2, (rlo.y + rhi.y) / 2, (rlo.z + rhi.z) / 2))

bpy.ops.wm.save_mainfile()
log("MATCH SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
print("DONE_MATCH")
