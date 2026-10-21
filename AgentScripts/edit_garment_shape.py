"""Edit a garment's SHAPE: tighten the neck opening, shorten and narrow the sleeves.

WHY SHAPE EDITING AND NOT FITTING. Every transform-based fit failed on this shirt for one reason: it
carries far more fabric around the shoulders than the body needs (measured sleeve-span-to-hem 2.27 against
the reference's 1.42) and its neck hole is much larger than the body's neck. Excess fabric has to go
somewhere - a drape pushes it out of the body correctly and then it buckles at the collar into rolls -
and tightening the garment first makes that WORSE, because the same pinch points then have more slack per
unit area. Fabric that exists cannot be tuned away; it has to be removed.

WHAT THIS DOES. It works in the garment's own T-posed orientation, where the sleeves are clean tubes along
+/-X, and edits three things:
  * SLEEVE LENGTH - the |x| offset beyond the shoulder seam is scaled, so the sleeve ends nearer the arm.
  * SLEEVE GIRTH  - each sleeve vertex's offset from its own local tube axis is scaled, so the sleeve is
                    slimmer without moving where it sits.
  * NECK OPENING  - the rim vertices at the top are pulled in toward the garment's centre axis.

The cross-section centre is recomputed PER BAND rather than taken as one global point, because a sleeve
that is not perfectly axis-aligned would otherwise be sheared as much as it was narrowed.

Usage:
    blender --background --factory-startup --python edit_garment_shape.py -- <file.blend>
        --garment Shirt_Retopo [--sleeve-x-min auto] [--shorten 0.55] [--narrow 0.78]
        [--neck-tighten 0.70] [--neck-band 0.06] [--report <txt>] [--dry-run]
"""
import argparse
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="edit_garment_shape")
p.add_argument("file")
p.add_argument("--garment", required=True)
p.add_argument("--sleeve-x-min", default="auto",
               help="|x| where the torso ends and the sleeve begins; 'auto' detects it from the profile")
p.add_argument("--shorten", type=float, default=0.35,
               help="scale on the sleeve's |x| extent beyond the seam; 1.0 leaves it alone. 0.35 brings "
                    "the span to ~1.5x the hem, which is what a short-sleeve tee measures")
p.add_argument("--narrow", type=float, default=0.70,
               help="scale on the sleeve's cross-section about its own axis")
p.add_argument("--neck-tighten", type=float, default=0.72,
               help="scale on the top rim's offset from the centre axis; 1.0 leaves it alone")
p.add_argument("--neck-band", type=float, default=0.06,
               help="fraction of the garment's height, from the top, treated as the neck rim")
p.add_argument("--neck-x-max", type=float, default=0.15,
               help="only vertices within this |x| of the centre count as the neck rim. The top of the "
                    "garment is the collar AND both shoulder tops; tightening by height alone would drag "
                    "the shoulders in and stop the shirt reaching the arms.")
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
ys = [q.y for q in world]
zs = [q.z for q in world]
x_lo, x_hi = min(xs), max(xs)
y_lo, y_hi = min(ys), max(ys)
z_lo, z_hi = min(zs), max(zs)
log("EDIT garment=%r verts=%d  x %.4f..%.4f  y %.4f..%.4f  z %.4f..%.4f"
    % (obj.name, len(world), x_lo, x_hi, y_lo, y_hi, z_lo, z_hi))
log("EDIT box=(%.4f, %.4f, %.4f)" % (x_hi - x_lo, y_hi - y_lo, z_hi - z_lo))

# --- profile along |x|: the torso is tall (its Z extent spans chest to hem) and a sleeve is short (just
# the tube's diameter). That contrast is what locates the shoulder seam without a bone or a guess.
half = max(abs(x_lo), abs(x_hi))
step = half / opts.bands
log("EDIT --- |x| profile: z extent falls off where the torso ends and the sleeve begins ---")
profile = []
for b in range(opts.bands):
    a0, a1 = b * step, (b + 1) * step
    band = [q for q in world if a0 <= abs(q.x) < a1]
    if len(band) < 4:
        profile.append(None)
        continue
    bz = max(q.z for q in band) - min(q.z for q in band)
    by = max(q.y for q in band) - min(q.y for q in band)
    profile.append((a0, a1, len(band), bz, by))
    log("EDIT   |x| %.4f..%.4f  verts=%-5d  z extent=%.4f  y extent=%.4f" % (a0, a1, len(band), bz, by))

valid = [q for q in profile if q]
if opts.sleeve_x_min == "auto":
    torso_z = max(q[3] for q in valid)
    # The seam is the first band whose Z extent has collapsed well below the torso's.
    seam = None
    for a0, a1, n, bz, by in valid:
        if bz < 0.55 * torso_z:
            seam = a0
            break
    if seam is None:
        seam = 0.0
    log("EDIT torso max z extent=%.4f -> auto sleeve seam at |x|=%.4f" % (torso_z, seam))
else:
    seam = float(opts.sleeve_x_min)
    log("EDIT sleeve seam given as |x|=%.4f" % seam)

x_max = half
sleeve_idx = [i for i, q in enumerate(world) if abs(q.x) > seam]
log("EDIT sleeve vertices beyond the seam: %d/%d" % (len(sleeve_idx), len(world)))

# --- neck rim. Bounded in |x| as well as in height: the topmost slice of a shirt is the collar AND both
# shoulder tops, and pulling the shoulders in by the same factor would stop the garment reaching the arms.
neck_cut = z_hi - opts.neck_band * (z_hi - z_lo)
neck_idx = [i for i, q in enumerate(world)
            if q.z >= neck_cut and abs(q.x) <= opts.neck_x_max]
shoulder_top = sum(1 for q in world if q.z >= neck_cut) - len(neck_idx)
log("EDIT neck rim (z >= %.4f and |x| <= %.4f): %d vertices  (%d top verts excluded as shoulder)"
    % (neck_cut, opts.neck_x_max, len(neck_idx), shoulder_top))

if opts.dry_run:
    log("EDIT dry-run: nothing changed")
    print("DONE_EDIT")
    raise SystemExit(0)

new = [q.copy() for q in world]

# --- sleeves: per-band axis, so narrowing does not shear an angled tube.
seam_span = max(x_max - seam, 1e-9)
band_of = {}
for i in sleeve_idx:
    a = int(((abs(world[i].x) - seam) / seam_span) * 10.0)
    band_of.setdefault(a, []).append(i)
axes = {}
for a, idxs in band_of.items():
    axes[a] = Vector((0.0, sum(world[i].y for i in idxs) / len(idxs),
                      sum(world[i].z for i in idxs) / len(idxs)))

for i in sleeve_idx:
    q = world[i]
    a = int(((abs(q.x) - seam) / seam_span) * 10.0)
    axis = axes[a]
    ax = abs(q.x)
    new_ax = seam + (ax - seam) * opts.shorten
    # ASSIGN BY INDEX. Appending here instead grows `new` past the vertex count, and the later
    # zip(vertices, new) then writes the untouched leading entries back - an edit that reports success
    # and changes nothing, which is exactly what the span/hem ratio caught.
    new[i] = Vector((
        (1.0 if q.x >= 0 else -1.0) * new_ax,
        axis.y + (q.y - axis.y) * opts.narrow,
        axis.z + (q.z - axis.z) * opts.narrow,
    ))

# --- neck rim: pull in toward the garment's own centre axis.
cx = (x_lo + x_hi) / 2.0
cy = (y_lo + y_hi) / 2.0
for i in neck_idx:
    q = new[i]
    new[i] = Vector((cx + (q.x - cx) * opts.neck_tighten,
                     cy + (q.y - cy) * opts.neck_tighten,
                     q.z))

for v, q in zip(obj.data.vertices, new):
    v.co = Minv @ q
obj.data.update()

nx = [q.x for q in new]
ny = [q.y for q in new]
nz = [q.z for q in new]
log("EDIT edited box=(%.4f, %.4f, %.4f)  x %.4f..%.4f"
    % (max(nx) - min(nx), max(ny) - min(ny), max(nz) - min(nz), min(nx), max(nx)))

# The ratio that was wrong to begin with, so the edit can be judged against the reference's 1.42 rather
# than against a feeling.
def hem_width(pts):
    a, c = min(q.z for q in pts), max(q.z for q in pts)
    lo = a + 0.10 * (c - a)
    band = [q for q in pts if q.z <= lo]
    if len(band) < 4:
        return None
    return max(q.x for q in band) - min(q.x for q in band)


for label, pts in (("before", world), ("after", new)):
    hw = hem_width(pts)
    span = max(q.x for q in pts) - min(q.x for q in pts)
    if hw:
        log("EDIT %-6s hem width=%.4f  span=%.4f  span/hem=%.3f" % (label, hw, span, span / hw))

bpy.ops.wm.save_mainfile()
log("EDIT SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
print("DONE_EDIT")
