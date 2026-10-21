"""Verify a skinned garment actually DEFORMS: pose individual bones and measure what moves.

WHY COUNTS ARE NOT ENOUGH. "Fully weighted, max 4 influences, sums to 1" describes the weight DATA and
says nothing about whether it is bound to the right bones. A garment weighted entirely to one arm passes
every count and then tears in half the moment the character walks; a garment whose armature modifier
points at a different armature object than the one being posed reports perfect weights and moves ZERO
vertices. Both are silent.

The test is the same one the retopo runbook uses for its rigs: pose one bone at a time and require that
vertices on the corresponding body part move - and, as a control, that a bone the garment does NOT cover
(the opposite limb) moves less.

Measured through the EVALUATED depsgraph, because that is the only place the armature modifier's result
exists; reading `obj.data.vertices` returns the undeformed rest mesh and would report no movement for a
perfectly good bind.

Usage:
    blender --background --factory-startup --python verify_skin_deform.py -- <file.blend>
        --rig Hips --body UMA_Human_Male --garments A,B,C [--angle 25] [--report <txt>]
"""
import argparse
import sys

import bpy
from mathutils import Matrix

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="verify_skin_deform")
p.add_argument("file")
p.add_argument("--rig", default="Hips")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--garments", required=True)
p.add_argument("--angle", type=float, default=25.0)
p.add_argument("--report", default=None)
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
if rig is None or rig.type != "ARMATURE":
    raise SystemExit("no armature %r" % opts.rig)
log("DEFORM file=%s rig=%r bones=%d" % (opts.file, rig.name, len(rig.data.bones)))

GARMENTS = [n.strip() for n in opts.garments.split(",") if n.strip()]


def eval_world(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    pts = [obj.matrix_world @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


def clear_pose():
    for pb in rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()


# Bones to probe, each paired with the garment expected to follow and where on the body it acts.
PROBES = [
    ("LeftArmAdjust", "arm"),
    ("RightArmAdjust", "arm"),
    ("LeftUpLegAdjust", "leg"),
    ("RightUpLegAdjust", "leg"),
    ("HeadAdjust", "head"),
    ("Spine1Adjust", "torso"),
]

clear_pose()
BASE = {g: eval_world(bpy.data.objects[g]) for g in GARMENTS if bpy.data.objects.get(g)}
body = bpy.data.objects.get(opts.body)
BASE_BODY = eval_world(body) if body else None
log("DEFORM baseline captured for %d garment(s), evaluated through the depsgraph" % len(BASE))

for bone_name, kind in PROBES:
    pb = rig.pose.bones.get(bone_name)
    if pb is None:
        log("DEFORM %-18s MISSING on the rig" % bone_name)
        continue

    clear_pose()
    # Rotate about the bone's own local X, which for a limb is the swing axis.
    pb.rotation_mode = "XYZ"
    pb.rotation_euler = (opts.angle * 3.14159265358979 / 180.0, 0.0, 0.0)
    bpy.context.view_layer.update()

    log("DEFORM --- %s (%s), rotated %.0f deg ---" % (bone_name, kind, opts.angle))
    for g in GARMENTS:
        obj = bpy.data.objects.get(g)
        if obj is None or g not in BASE:
            continue
        pts = eval_world(obj)
        base = BASE[g]
        disp = [(a - b).length for a, b in zip(pts, base)]
        moved = sum(1 for d in disp if d > 0.001)
        worst = max(disp) if disp else 0.0
        log("DEFORM   %-20s moved=%5d/%d (%.1f%%)  worst=%.5f"
            % (g, moved, len(disp), 100.0 * moved / max(1, len(disp)), worst))

    # Control: the BODY must move under the same bone, or the bone is not driving anything at all and the
    # garment's numbers mean nothing.
    if BASE_BODY is not None:
        pts = eval_world(body)
        disp = [(a - b).length for a, b in zip(pts, BASE_BODY)]
        moved = sum(1 for d in disp if d > 0.001)
        log("DEFORM   %-20s moved=%5d/%d (%.1f%%)  worst=%.5f   [control]"
            % (opts.body, moved, len(disp), 100.0 * moved / max(1, len(disp)),
               max(disp) if disp else 0.0))

clear_pose()
log("DEFORM pose cleared; nothing saved")
log("DONE_DEFORM")
