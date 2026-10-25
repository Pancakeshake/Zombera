"""Rig the retopologised mesh by transferring the authored weights onto it.

WHY THIS SHAPE. Every earlier attempt failed for a reason now known and measured:

  1. The FBX armature imports at object scale 0.01 with the skeleton in armature-local space 100x larger,
     so mesh and bones were 100x apart in the modifier's space.
  2. The armature imports POSED, not at rest - Hips matrix_basis was (-0.30, 1.85, 0.25), which displaced
     the whole mesh by ~2 m and made every bind look broken (rest deviation 2.07 on a 1.9 m character).
  3. Auto-weighting (bone heat) is ONE-SIDED on this mesh - measured left-mass 901.1 vs right-mass 25.8,
     ratio 34.95 - and envelope weighting assigned nothing at all.

So this script does NOT re-solve weights and does NOT rely on heat. It keeps the FBX's own mesh as the
weight source and copies its authored vertex groups onto the retopo mesh with a Data Transfer modifier,
which is deterministic and cannot fail on one side. Both meshes occupy the same space, so the
nearest-face correspondence is valid without any transform juggling.

Then it verifies by posing single bones, measuring displacement per side, and requiring the two sides to
carry comparable weight mass (max/min <= MAX_SIDE_RATIO), so a one-sided bind cannot pass silently the
way it did before.

Usage: blender -b --factory-startup --python rig_transfer_weights.py -- ^
    --base <nurse_Zombie.fbx> --mesh <retopo.blend> --output <out.blend> ^
    [--object Nurse] [--keep-open]
"""
import argparse
import contextlib
import json
import os
import sys

import bpy
from mathutils import Matrix, Vector

STATE = {"report": {}}

# Side-balance gate on the transferred weights, max(left, right) / max(min(left, right), epsilon).
# 2.0 is not a taste: the sibling riggers gate the identical quantity there (rig_autoweight.py falls back
# to envelopes outside 0.5..2.0; arp-limb-deform-check.py flags a ratio > 2.0 as ASYMMETRIC), and the
# retopo runbook records the failure this script exists to prevent as left-mass 901.1 / right-mass 25.8
# (ratio 34.95) against the good Data Transfer result of 0.94. 2.0 passes 0.94 and fails 34.95.
MAX_SIDE_RATIO = 2.0


def log(m):
    print("[rig] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="rig_transfer_weights")
    p.add_argument("--base", required=True)
    p.add_argument("--mesh", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--object", default="Nurse")
    p.add_argument("--keep-open", action="store_true")
    return p.parse_args(args)


@contextlib.contextmanager
def ui_context():
    wm = bpy.context.window_manager
    window = bpy.context.window or (wm.windows[0] if len(wm.windows) else None)
    if window is None:
        raise RuntimeError("no Blender window")
    screen = window.screen
    area = next((a for a in screen.areas if a.type == "VIEW_3D"), screen.areas[0])
    region = next((r for r in area.regions if r.type == "WINDOW"), area.regions[0])
    with bpy.context.temp_override(window=window, screen=screen, area=area, region=region):
        yield


def bounds(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    return (Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts))),
            Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts))))


def side_mass(obj):
    """Total weight per side - the check that caught the one-sided heat bind."""
    left = right = 0.0
    for v in obj.data.vertices:
        for g in v.groups:
            if g.weight <= 1e-6:
                continue
            n = obj.vertex_groups[g.group].name
            if n.startswith("Left") or n.endswith(("_l", ".l")):
                left += g.weight
            elif n.startswith("Right") or n.endswith(("_r", ".r")):
                right += g.weight
    return left, right


def deform_test(target, arm, label):
    """Pose one bone per side and measure how many vertices actually move."""
    results = {}
    for bone in ("LeftArm", "RightArm", "LeftUpLeg", "RightUpLeg"):
        pb = arm.pose.bones.get(bone)
        if pb is None:
            continue
        for other in arm.pose.bones:
            other.matrix_basis = Matrix.Identity(4)
        bpy.context.view_layer.update()
        deps = bpy.context.evaluated_depsgraph_get()
        ev = target.evaluated_get(deps)
        before = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]

        pb.rotation_mode = "XYZ"
        pb.rotation_euler = (0.0, 0.0, 0.6)          # 34 degrees
        bpy.context.view_layer.update()
        deps = bpy.context.evaluated_depsgraph_get()
        ev = target.evaluated_get(deps)
        after = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]

        moved = sum(1 for a, b in zip(before, after) if (a - b).length > 0.005)
        worst = max(((a - b).length for a, b in zip(before, after)), default=0.0)
        results[bone] = {"moved": moved, "worst": round(worst, 4)}
        log("  %-12s %-18s moved=%4d/%d  worst=%.4f"
            % (label, bone, moved, len(before), worst))

    for other in arm.pose.bones:
        other.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()
    return results


def run(opts):
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.mesh)
    target = bpy.data.objects.get(opts.object)
    if target is None:
        raise SystemExit("object %r not found" % opts.object)

    for m in list(target.modifiers):
        if m.type in {"ARMATURE", "DATA_TRANSFER"}:
            target.modifiers.remove(m)
    if target.vertex_groups:
        target.vertex_groups.clear()
    target.parent = None
    tlo, thi = bounds(target)
    log("retopo mesh %r verts=%d uv=%s mats=%s" % (
        target.name, len(target.data.vertices),
        [u.name for u in target.data.uv_layers],
        [m.name if m else None for m in target.data.materials]))
    log("  bounds %s .. %s" % (tuple(round(v, 3) for v in tlo), tuple(round(v, 3) for v in thi)))
    rep["target"] = {"verts": len(target.data.vertices),
                     "uv_layers": [u.name for u in target.data.uv_layers],
                     "materials": [m.name if m else None for m in target.data.materials]}

    # ---- import the authored rig WITH its mesh, which is the weight source
    objs_before = set(bpy.data.objects)
    with ui_context():
        bpy.ops.import_scene.fbx(filepath=opts.base, use_anim=False)
    new = [o for o in bpy.data.objects if o not in objs_before]
    arm = next((o for o in new if o.type == "ARMATURE"), None)
    src = next((o for o in new if o.type == "MESH" and o.vertex_groups), None)
    if arm is None or src is None:
        raise SystemExit("base FBX gave armature=%r weighted mesh=%r" % (arm, src))
    log("weight source %r verts=%d groups=%d" % (src.name, len(src.data.vertices),
                                                 len(src.vertex_groups)))
    slo, shi = bounds(src)
    log("  bounds %s .. %s" % (tuple(round(v, 3) for v in slo), tuple(round(v, 3) for v in shi)))
    rep["source"] = {"mesh": src.name, "verts": len(src.data.vertices),
                     "groups": len(src.vertex_groups)}

    # ---- fit the retopo mesh into the WEIGHT SOURCE's space before transferring.
    #
    # MEASURED: the two meshes are the same character 0.854 apart - the retopo came out of the merged
    # scene with its origin at the body centre (Z -0.954..0.947) while the FBX mesh sits with its origin
    # at the feet (Z 0..1.7). A Data Transfer across that offset would map every vertex to the wrong
    # surface. The fit is derived from the two bounding boxes and applied as a real transform, then baked,
    # so both meshes and the armature end up in one space with identity object transforms.
    #
    # The scale uses HEIGHT only. The X/Y extents are not comparable between these two meshes (1.61 vs
    # 1.77 across) because the FBX mesh is a different build of the character, and fitting all three axes
    # stretched it.
    s_fit = (shi.z - slo.z) / (thi.z - tlo.z)
    fit = (Matrix.Translation(Vector(slo)) @
           Matrix.Diagonal(Vector((s_fit, s_fit, s_fit)).to_4d()) @
           Matrix.Translation(-Vector(tlo)))
    target.matrix_world = fit @ target.matrix_world
    bpy.context.view_layer.update()
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    target.select_set(True)
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    target.parent = None
    bpy.context.view_layer.update()

    tlo, thi = bounds(target)
    delta = ((tlo + thi) * 0.5) - ((slo + shi) * 0.5)
    log("fitted retopo into source space: scale=%.6f  bounds %s .. %s"
        % (s_fit, tuple(round(v, 3) for v in tlo), tuple(round(v, 3) for v in thi)))
    log("centre delta now %s" % (tuple(round(v, 4) for v in delta),))
    rep["fit"] = {"scale": s_fit, "centre_delta": list(delta),
                  "target_bounds": [list(tlo), list(thi)]}
    if delta.length > max(shi - slo) * 0.05:
        raise SystemExit("still %.3f apart after fitting - transfer would be wrong" % delta.length)

    # ---- normalise the armature transform, then force REST pose.
    # Both are required; without them the bind displaces the mesh (measured rest deviation 2.07 m).
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if arm.animation_data is not None:
        arm.animation_data.action = None
    for pb in arm.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()
    worst_bone = max((pb.matrix.to_translation() - pb.bone.matrix_local.to_translation()).length
                     for pb in arm.pose.bones)
    log("armature scale now %s   pose-vs-rest deviation %.6f"
        % (tuple(round(v, 4) for v in arm.scale), worst_bone))

    # ---- transfer weights: nearest face on the source mesh, interpolated
    mod = target.modifiers.new("WeightTransfer", "DATA_TRANSFER")
    mod.object = src
    mod.use_vert_data = True
    mod.data_types_verts = {"VGROUP_WEIGHTS"}
    mod.vert_mapping = "POLYINTERP_NEAREST"
    mod.layers_vgroup_select_src = "ALL"
    mod.layers_vgroup_select_dst = "NAME"
    mod.mix_mode = "REPLACE"
    mod.mix_factor = 1.0
    log("applying Data Transfer (vgroup weights, POLYINTERP_NEAREST) ...")
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    target.select_set(True)
    bpy.context.view_layer.objects.active = target
    with ui_context():
        bpy.ops.object.datalayout_transfer(modifier=mod.name)
        bpy.ops.object.modifier_apply(modifier=mod.name)

    weighted = sum(1 for v in target.data.vertices if any(g.weight > 1e-6 for g in v.groups))
    left, right = side_mass(target)
    # The verdict gate is max/min, not the left/right ratio printed below: a one-sided bind still moves a
    # vertex or two on the weak side, so `moved > 0` alone cannot see it. A dead side makes the ratio huge
    # rather than raising - epsilon is the script's own weight cutoff.
    side_ratio = max(left, right) / max(min(left, right), 1e-6)
    side_balanced = side_ratio <= MAX_SIDE_RATIO
    log("transferred: groups=%d weighted=%d/%d  left=%.1f right=%.1f ratio=%.2f"
        "  balance=max/min=%.2f %s (must be <= %.1f)"
        % (len(target.vertex_groups), weighted, len(target.data.vertices), left, right,
           (left / right) if right else 0.0, side_ratio,
           "ok" if side_balanced else "ONE-SIDED", MAX_SIDE_RATIO))
    rep["transfer"] = {"groups": len(target.vertex_groups), "weighted": weighted,
                       "left_mass": round(left, 1), "right_mass": round(right, 1),
                       "ratio": round((left / right) if right else 0.0, 3),
                       "side_ratio": round(side_ratio, 3),
                       "side_balanced": side_balanced}

    # ---- bind
    target.parent = arm
    target.matrix_parent_inverse = arm.matrix_world.inverted()
    amod = target.modifiers.new("Armature", "ARMATURE")
    amod.object = arm
    amod.use_vertex_groups = True
    amod.use_bone_envelopes = False
    arm.name = "Armature"

    # ---- verify: rest must not move anything
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = target.evaluated_get(deps)
    posed = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
    rest = [target.matrix_world @ v.co for v in target.data.vertices]
    rest_dev = max((a - b).length for a, b in zip(posed, rest))
    log("REST deviation = %.6f (must be ~0)" % rest_dev)

    log("deform test (rotate 34 deg):")
    tests = deform_test(target, arm, "pose")
    rep["rest_deviation"] = round(rest_dev, 6)
    rep["deform"] = tests

    # ---- drop the source mesh now that its weights are on the target
    name = src.name
    bpy.data.objects.remove(src, do_unlink=True)
    log("removed weight source %r" % name)

    arm_moved = all(t["moved"] > 0 for t in tests.values()) if tests else False
    rep["ok"] = weighted > 0 and rest_dev < 0.01 and arm_moved and side_balanced
    if not side_balanced:
        log("ONE-SIDED BIND: left=%.1f right=%.1f max/min=%.2f > %.1f"
            % (left, right, side_ratio, MAX_SIDE_RATIO))
    log("BOUND %r -> %r bones=%d groups=%d weighted=%d/%d"
        % (target.name, arm.name, len(arm.data.bones), len(target.vertex_groups),
           weighted, len(target.data.vertices)))
    log("DONE_RIG ok=%s" % rep["ok"])
    return arm, target


def main():
    opts = parse_opts()

    def write_rep():
        path = os.path.splitext(opts.output)[0] + ".rig.json"
        with open(path, "w", encoding="utf-8") as fh:
            json.dump(STATE["report"], fh, indent=2)
        log("report: %s" % path)

    if bpy.app.background or not opts.keep_open:
        run(opts)
        bpy.ops.wm.save_as_mainfile(filepath=opts.output)
        log("SAVED %s" % opts.output)
        write_rep()
        return

    def wait(attempt=0):
        wm = bpy.context.window_manager
        win = bpy.context.window or (wm.windows[0] if len(wm.windows) else None)
        if not (win and win.screen and len(win.screen.areas) and
                bpy.context.view_layer.objects.active is not None):
            return 1.0 if attempt < 40 else None
        try:
            arm, _t = run(opts)
            bpy.ops.wm.save_as_mainfile(filepath=opts.output)
            log("SAVED %s" % opts.output)
            write_rep()
            for o in bpy.context.view_layer.objects:
                o.select_set(False)
            arm.select_set(True)
            bpy.context.view_layer.objects.active = arm
            with ui_context():
                bpy.ops.object.mode_set(mode="POSE")
            log("POSE MODE active on %r" % arm.name)
            log("KEPT OPEN")
        except Exception:  # noqa: BLE001
            import traceback
            log("RUN FAILED:\n%s" % traceback.format_exc())
            write_rep()
        return None

    log("GUI mode: deferring until the window is ready")
    bpy.app.timers.register(wait, first_interval=1.0)


main()
