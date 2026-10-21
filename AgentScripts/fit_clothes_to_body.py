"""Fit garments to the UMA body and bind them to its rig (parent + armature modifier, no weights yet).

WHY THE TARGET SIZES COME FROM THE BODY AND NOT FROM REAL-WORLD NUMBERS. The garments are Meshy-AI
output normalised into a unit cube, so each one's scale error is different and none of them is
human-proportioned as authored - the retopo set measures a 1.9 m "cap" and a 1.4 m "t-shirt". Guessing a
real-world size per garment means guessing at proportions that are already wrong. Instead each garment is
scaled to the body region it is meant to cover, and those regions are measured from the body's OWN vertex
weights: the head region is the vertices the skeleton says belong to Head/Neck, the torso region the ones
belonging to the spine and shoulders, and so on. That makes the fit self-consistent with the body in the
file rather than with an assumption about it.

WHY THE VERTICES ARE REBASED INTO THE BODY'S SPACE. A skinned mesh must evaluate in its armature's space.
The body's vertices live in one local space and its object matrix maps that to the world; dropping a
garment in with its own unrelated object transform and an armature modifier would deform it about the
wrong origin. So the fit is computed in WORLD space, then written back as `body_matrix^-1 @ world`, and the
garment's object matrix is set equal to the body's. Mesh and armature then agree by construction.

Usage:
    blender --background --factory-startup --python fit_clothes_to_body.py -- <file.blend>
        --body UMA_Human_Male --rig Hips --garments Shirt_Retopo,Camo_pants_Retopo,Camo_Hat_Retopo,BackPack_Retopo
        [--report <txt>] [--dry-run]
"""
import argparse
import os
import sys

import bpy
from mathutils import Matrix, Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="fit_clothes_to_body")
p.add_argument("file")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--rig", default="Hips")
p.add_argument("--garments", required=True)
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
log("FIT file=%s" % opts.file)

body = bpy.data.objects.get(opts.body)
rig = bpy.data.objects.get(opts.rig)
if body is None or rig is None:
    raise SystemExit("need body %r and rig %r" % (opts.body, opts.rig))

MB = body.matrix_world.copy()
body_world = [MB @ v.co for v in body.data.vertices]
log("FIT body world matrix scale=%s  verts=%d"
    % (tuple(round(v, 4) for v in MB.to_scale()), len(body.data.vertices)))

# --- regions, measured from the body's own weights.
#
# THE NAMES ARE THE `*Adjust` BONES, and that is not cosmetic: UMA puts the dominant weight on
# `HeadAdjust` / `Spine1Adjust` / `LeftUpLegAdjust` and leaves the plain `Head` / `Spine` / `LeftUpLeg`
# bones carrying none. A region filter written against the plain names matches ZERO vertices - measured,
# which is how this set was found (probe-body-groups.py prints the groups that actually dominate).
REGIONS = {
    "head":  {"HeadAdjust", "NeckAdjust"},
    "torso": {"SpineAdjust", "Spine1Adjust", "LowerBackAdjust"},
    "legs":  {"LeftUpLegAdjust", "RightUpLegAdjust", "LeftLegAdjust", "RightLegAdjust"},
}

group_name = {g.index: g.name for g in body.vertex_groups}
bones_present = {b.name for b in rig.data.bones}
for region, names in REGIONS.items():
    unknown = sorted(n for n in names if n not in bones_present)
    if unknown:
        log("FIT   NOTE region %s references bones not on the rig: %s" % (region, unknown))

region_boxes = {}
for region, names in REGIONS.items():
    pts = []
    for i, v in enumerate(body.data.vertices):
        if not v.groups:
            continue
        top = max(v.groups, key=lambda g: g.weight)
        if group_name.get(top.group) in names:
            pts.append(body_world[i])
    if not pts:
        log("FIT   region %s: NO vertices - cannot use as a target" % region)
        continue
    lo = Vector((min(q.x for q in pts), min(q.y for q in pts), min(q.z for q in pts)))
    hi = Vector((max(q.x for q in pts), max(q.y for q in pts), max(q.z for q in pts)))
    region_boxes[region] = (lo, hi)
    log("FIT region %-6s verts=%-5d size=(%.4f, %.4f, %.4f)  y %.4f..%.4f  z %.4f..%.4f"
        % (region, len(pts), hi.x - lo.x, hi.y - lo.y, hi.z - lo.z, lo.y, hi.y, lo.z, hi.z))

# --- per-garment rules.
#
# `axis` is the garment axis scaled to the region's matching axis, and `fill` is how much of that region
# the garment covers. `fill` is a real parameter and not a fudge: a torso region runs hip-to-neck-base,
# while a t-shirt ends at the shoulder, so a shirt scaled to the full region overshoots by ~7%; and a
# backpack covers only part of the back rather than all of it.
#
# `mul` is a PER-AXIS girth correction. Scaling a garment by its length alone is not enough, because
# length says nothing about girth and a garment that is too narrow makes the BODY poke through it - which
# is exactly what happened on the first pass: the shirt's depth came out 0.368 against the torso's 0.402,
# and the pants' 0.264 against the legs' 0.409, so both pinched. Each garment's Meshy proportions are its
# own (the pants are slimmer than this body's legs, the shirt wider in the sleeve than the arms), so the
# correction is per axis and per garment rather than one global rule.
#
# `girth` measures the garment's REAL cross-section instead of inferring it from its bounding box, and
# that distinction is what broke the first two attempts. A t-shirt's bounding box is 1.85 wide because of
# its SLEEVES, while the tube that has to fit the torso is roughly half that - so scaling by the box and
# then shrinking X to tame the sleeve span shrank the torso below the body's width and the body poked
# through the shirt. Sampling a band at the hem (below the sleeves) or the waist measures the part that
# actually has to enclose the body.
#
# `slack` is how much bigger than the body region the garment is scaled to sit, which is what puts the
# fabric OUTSIDE the skin rather than coincident with it.
RULES = {
    "Shirt_Retopo":      {"region": "torso", "axis": "Z", "fill": 0.93, "place": "centre",
                          "girth": {"band": "bottom", "x": 1.16, "y": 1.15}, "offset": (0.0, 0.0, 0.0)},
    "Camo_pants_Retopo": {"region": "legs",  "axis": "Z", "fill": 1.02, "place": "centre",
                          "girth": {"band": "top", "x": 1.10, "y": 1.18}, "offset": (0.0, 0.0, -0.01)},
    "Camo_Hat_Retopo":   {"region": "head",  "axis": "X", "fill": 1.00, "place": "crown",
                          "mul": (1.00, 1.00, 1.00), "offset": (0.0, 0.0, 0.042)},
    "BackPack_Retopo":   {"region": "torso", "axis": "Z", "fill": 0.55, "place": "back",
                          "mul": (1.00, 1.00, 1.00), "offset": (0.0, 0.0, 0.0)},
}

for name in [n.strip() for n in opts.garments.split(",") if n.strip()]:
    obj = bpy.data.objects.get(name)
    log("FIT --- %r ---" % name)
    if obj is None or obj.type != "MESH":
        log("FIT   MISSING or not a mesh")
        continue
    rule = RULES.get(name)
    if rule is None:
        log("FIT   no fitting rule for %r - skipped" % name)
        continue
    box = region_boxes.get(rule["region"])
    if box is None:
        log("FIT   region %r unavailable - skipped" % rule["region"])
        continue
    rlo, rhi = box
    rsize = rhi - rlo

    mg = obj.matrix_world.copy()
    gworld = [mg @ v.co for v in obj.data.vertices]
    glo = Vector((min(q.x for q in gworld), min(q.y for q in gworld), min(q.z for q in gworld)))
    ghi = Vector((max(q.x for q in gworld), max(q.y for q in gworld), max(q.z for q in gworld)))
    gsize = ghi - glo

    axis = rule["axis"]
    target = getattr(rsize, axis.lower()) * rule.get("fill", 1.0)
    current = getattr(gsize, axis.lower())
    if current <= 1e-9:
        log("FIT   garment has no extent on %s - skipped" % axis)
        continue
    scale = target / current
    extra = Vector(rule.get("offset", (0.0, 0.0, 0.0)))

    # Girth: measure the band of the garment that has to enclose the body, and scale X/Y so that band is
    # `slack` times the body region. Falls back to a fixed multiplier when no band is declared.
    girth = rule.get("girth")
    if girth:
        gz = [w.z for w in gworld]
        gzlo, gzhi = min(gz), max(gz)
        gspan = max(gzhi - gzlo, 1e-9)
        if girth["band"] == "bottom":
            band = [w for w in gworld if w.z <= gzlo + 0.25 * gspan]
        else:
            band = [w for w in gworld if w.z >= gzhi - 0.25 * gspan]
        if len(band) < 8:
            band = gworld
        bx = max(w.x for w in band) - min(w.x for w in band)
        by = max(w.y for w in band) - min(w.y for w in band)
        mul = (rsize.x * girth["x"] / max(bx * scale, 1e-9),
               rsize.y * girth["y"] / max(by * scale, 1e-9),
               1.0)
        log("FIT   girth band=%s verts=%d  was (%.4f, %.4f) -> target (%.4f, %.4f)  mul=(%.3f, %.3f)"
            % (girth["band"], len(band), bx * scale, by * scale,
               rsize.x * girth["x"], rsize.y * girth["y"], mul[0], mul[1]))
    else:
        mul = rule.get("mul", (1.0, 1.0, 1.0))

    # Length stays on the single uniform factor so the garment is not stretched vertically to hit a number.
    fitted_size = Vector((gsize.x * scale * mul[0], gsize.y * scale * mul[1], gsize.z * scale * mul[2]))
    centre = (rlo + rhi) / 2.0
    if rule["place"] == "crown":
        # A cap sits ON the crown: lift it so its lower rim clears the head's centre.
        centre = Vector((centre.x, centre.y, rhi.z - fitted_size.z / 2.0 + 0.01 * rsize.z))
    elif rule["place"] == "back":
        # Facing is -Y, so the back is +Y. Put the pack's front face against the torso's back surface,
        # with a small overlap so it reads as worn rather than floating.
        overlap = 0.10 * fitted_size.y
        centre = Vector((centre.x, rhi.y + fitted_size.y / 2.0 - overlap, centre.z))
    centre = centre + extra

    log("FIT   scale=%.5f mul=(%.2f, %.2f, %.2f)  garment size was (%.4f, %.4f, %.4f) -> (%.4f, %.4f, %.4f)"
        % (scale, mul[0], mul[1], mul[2], gsize.x, gsize.y, gsize.z,
           fitted_size.x, fitted_size.y, fitted_size.z))
    log("FIT   placed at world centre (%.4f, %.4f, %.4f)  [region %s centre (%.4f, %.4f, %.4f)]"
        % (centre.x, centre.y, centre.z, rule["region"],
           (rlo.x + rhi.x) / 2, (rlo.y + rhi.y) / 2, (rlo.z + rhi.z) / 2))

    if opts.dry_run:
        log("FIT   dry-run: not moved")
        continue

    # world' = T(centre) @ S(scale * mul) @ T(-garment_centre) applied to the garment's current world verts
    gcentre = (glo + ghi) / 2.0
    M = Matrix.Translation(centre) @ Matrix.Diagonal(
        Vector((scale * mul[0], scale * mul[1], scale * mul[2], 1.0))) @ Matrix.Translation(-gcentre)
    world_new = [M @ w for w in gworld]
    # Rebase into the body's local space, then give the garment the body's object matrix.
    obj.data.transform(MB.inverted() @ M @ mg)
    obj.data.update()
    obj.matrix_world = MB

    # Bind: parent to the rig without moving it, and point an armature modifier at the same rig the body
    # uses. The weights themselves are a separate stage.
    obj.parent = rig
    obj.matrix_parent_inverse = rig.matrix_world.inverted()
    for m in list(obj.modifiers):
        if m.type == "ARMATURE":
            obj.modifiers.remove(m)
    mod = obj.modifiers.new("Armature", "ARMATURE")
    mod.object = rig

    wlo = Vector((min(q.x for q in world_new), min(q.y for q in world_new), min(q.z for q in world_new)))
    whi = Vector((max(q.x for q in world_new), max(q.y for q in world_new), max(q.z for q in world_new)))
    log("FIT   now world z %.4f..%.4f  y %.4f..%.4f  parent=%s modifier->%s"
        % (wlo.z, whi.z, wlo.y, whi.y, obj.parent.name, mod.object.name))

if opts.dry_run:
    log("FIT dry-run: nothing saved")
else:
    bpy.ops.wm.save_mainfile()
    log("FIT SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
log("DONE_FIT")
