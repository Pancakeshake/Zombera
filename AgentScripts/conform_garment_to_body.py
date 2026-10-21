"""Conform a garment onto the body surface, so it fits the way a body-cut shell does.

THE INSIGHT THIS ACTS ON. `Shirt_Fix` is not "a shirt scaled well" - it was CUT FROM THE UMA BODY, so it
follows every contour and needs no fitting at all. That is why it works and a scaled Meshy scan does not:
a scan carries its own silhouette, modelled around a T-posed figure of unknown proportions, and no
similarity transform can turn one silhouette into another. Measured on Shirt_Retopo against Shirt_Fix,
six clean torso bands put it 17% oversized and the sleeve bands put its span at nearly twice the
reference's, and those two facts cannot both be fixed by scaling.

Shrinkwrapping moves each vertex onto the body's surface, so the garment adopts the body's own contours -
the same property that makes the reference correct. UVs are untouched by a shrinkwrap (only positions
move), so the baked atlas still maps; the texture stretches where the fabric is pulled, which is what
happens to real cloth too.

The OFFSET is what keeps it from being painted on. It is applied along the surface normal, so the garment
floats a consistent distance off the skin - 0.02 m reads as a t-shirt, 0.05 m as a loose one.

A Smooth modifier follows, because a shrinkwrap alone reproduces the body's every crease and reads as
shrink-wrap plastic rather than cloth.

Usage:
    blender --background --factory-startup --python conform_garment_to_body.py -- <file.blend>
        --body UMA_Human_Male --garment Shirt_Retopo [--offset 0.02] [--smooth 0.5] [--repeat 3]
        [--report <txt>] [--dry-run]
"""
import argparse
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="conform_garment_to_body")
p.add_argument("file")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--garment", required=True)
p.add_argument("--offset", type=float, default=0.02,
               help="metres the garment floats off the skin, along the surface normal")
p.add_argument("--smooth", type=float, default=0.5)
p.add_argument("--repeat", type=int, default=3)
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
body = bpy.data.objects.get(opts.body)
obj = bpy.data.objects.get(opts.garment)
if body is None or obj is None:
    raise SystemExit("need body %r and garment %r" % (opts.body, opts.garment))


def box_world(o):
    M = o.matrix_world
    pts = [M @ v.co for v in o.data.vertices]
    lo = Vector((min(q.x for q in pts), min(q.y for q in pts), min(q.z for q in pts)))
    hi = Vector((max(q.x for q in pts), max(q.y for q in pts), max(q.z for q in pts)))
    return lo, hi, pts


blo, bhi, _ = box_world(body)
tlo, thi, before = box_world(obj)
log("CONFORM body=%r box=(%.4f, %.4f, %.4f)" % (body.name, bhi.x - blo.x, bhi.y - blo.y, bhi.z - blo.z))
log("CONFORM garment=%r box=(%.4f, %.4f, %.4f)  verts=%d  uv=%s"
    % (obj.name, thi.x - tlo.x, thi.y - tlo.y, thi.z - tlo.z, len(before),
       [u.name for u in obj.data.uv_layers]))

if opts.dry_run:
    log("CONFORM dry-run: nothing changed")
    print("DONE_CONFORM")
    raise SystemExit(0)

# The shrinkwrap has to sit ABOVE the armature modifier so it conforms the REST mesh; below it, it would
# conform the already-deformed result and the bind would be baked against the wrong shape.
for m in list(obj.modifiers):
    if m.type in {"SHRINKWRAP", "SMOOTH"}:
        obj.modifiers.remove(m)

sw = obj.modifiers.new("ConformBody", "SHRINKWRAP")
sw.target = body
sw.wrap_method = "NEAREST_SURFACEPOINT"
sw.wrap_mode = "OUTSIDE_SURFACE"
sw.offset = opts.offset
sw.use_negative_direction = True
sw.use_positive_direction = True

# The Smooth pass is added ONLY when requested. It is what destroyed the first attempt at this: smoothing
# averages neighbouring positions, and on a curved surface the average of two points on the surface lies
# INSIDE it - so a conformed shirt was pulled back under the skin and rendered as ragged patches. With no
# smoothing the offset is exact everywhere.
if opts.repeat > 0:
    sm = obj.modifiers.new("ConformSmooth", "SMOOTH")
    sm.factor = opts.smooth
    sm.iterations = opts.repeat
else:
    sm = None
    log("CONFORM smoothing disabled (repeat=0), so the offset is exact")

for o in bpy.context.view_layer.objects:
    o.select_set(False)
obj.select_set(True)
bpy.context.view_layer.objects.active = obj

try:
    bpy.ops.object.modifier_move_to_index(modifier=sw.name, index=0)
    if sm is not None:
        bpy.ops.object.modifier_move_to_index(modifier=sm.name, index=1)
except RuntimeError as exc:
    log("CONFORM note: could not reorder modifiers (%s)" % exc)

for name in ([sw.name] + ([sm.name] if sm else [])):
    try:
        bpy.ops.object.modifier_apply(modifier=name)
        log("CONFORM applied %r" % name)
    except RuntimeError as exc:
        log("CONFORM FAILED to apply %r: %s" % (name, exc))
        raise SystemExit(1)

nlo, nhi, after = box_world(obj)
log("CONFORM garment now box=(%.4f, %.4f, %.4f)" % (nhi.x - nlo.x, nhi.y - nlo.y, nhi.z - nlo.z))

# Sanity: a conform that collapsed the garment would show as a tiny box, and one that did nothing as an
# unchanged box. Both are silent in a render of a dark garment on a dark background.
moved = sum(1 for a, b in zip(after, before) if (a - b).length > 0.001)
worst = max(((a - b).length for a, b in zip(after, before)), default=0.0)
log("CONFORM moved %d/%d vertices, worst displacement %.4f m" % (moved, len(after), worst))

bpy.ops.wm.save_mainfile()
log("CONFORM SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
print("DONE_CONFORM")
