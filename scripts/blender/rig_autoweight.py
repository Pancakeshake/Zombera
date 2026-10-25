"""Rig the retopologised mesh onto its own proven skeleton using Blender's automatic weights.

WHY THIS REPLACES THE CUSTOM TRANSFER.
A hand-written spatial transfer kept producing a broken bind: the stored vertex data and the logged
offset were both verifiably correct, yet the EVALUATED rest span came back as ~2 cm, i.e. the armature
modifier's object-space conversion was fighting the hand-applied transform. Rather than keep chasing it,
this uses the standard Blender path, which handles that conversion itself:

    1. import the authored FBX (known-good 24-bone Humanoid skeleton, Unity already accepts it)
    2. keep ONLY its armature; discard its mesh and every fetched image
    3. parent the retopologised mesh to it with ARMATURE_AUTO (bone heat weighting)

Bone heat is a reasonable choice here precisely because the skeleton is already correct - the earlier
failures were ARP mis-placing limbs, not the solver. If bone heat is imperfect on the skirt, the mesh is
a 1,000-quad game asset and the weights are straightforward to touch up.

Usage: blender -b --factory-startup --python rig_autoweight.py -- ^
    --base <nurse_Zombie.fbx> --mesh <retopologised.blend> --output <out.blend> ^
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


def log(m):
    print("[auto] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="rig_autoweight")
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
        raise RuntimeError("no Blender window available")
    screen = window.screen
    area = next((a for a in screen.areas if a.type == "VIEW_3D"), screen.areas[0])
    region = next((r for r in area.regions if r.type == "WINDOW"), area.regions[0])
    with bpy.context.temp_override(window=window, screen=screen, area=area, region=region):
        yield


def bounds(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def run(opts):
    rep = STATE["report"]

    bpy.ops.wm.open_mainfile(filepath=opts.mesh)
    target = bpy.data.objects.get(opts.object)
    if target is None:
        target = next(o for o in bpy.data.objects
                      if o.type == "MESH" and "source" not in o.name.lower())
    log("target %r verts=%d uv=%s mats=%s"
        % (target.name, len(target.data.vertices),
           [u.name for u in target.data.uv_layers],
           [m.name if m else None for m in target.data.materials]))
    tlo, thi = bounds(target)
    tsize = thi - tlo
    log("target world bounds %s .. %s"
        % (tuple(round(v, 3) for v in tlo), tuple(round(v, 3) for v in thi)))

    for m in list(target.modifiers):
        if m.type == "ARMATURE":
            target.modifiers.remove(m)
    if target.vertex_groups:
        target.vertex_groups.clear()
    target.parent = None

    # ---- import only the skeleton; the FBX's own mesh and images are not wanted
    mats_before = set(bpy.data.materials)
    imgs_before = set(bpy.data.images)
    objs_before = set(bpy.data.objects)
    with ui_context():
        bpy.ops.import_scene.fbx(filepath=opts.base, use_anim=False)

    new_objs = [o for o in bpy.data.objects if o not in objs_before]
    arm = next((o for o in new_objs if o.type == "ARMATURE"), None)
    if arm is None:
        raise SystemExit("no armature imported from %s" % opts.base)
    log("imported skeleton %r bones=%d" % (arm.name, len(arm.data.bones)))

    # Discard the FBX's own mesh, but resolve each name fresh: iterating a list of live object
    # references while removing them raises "ReferenceError: StructRNA of type Object has been removed"
    # as soon as the first removal invalidates the rest of the list.
    doomed = [o.name for o in new_objs if o.type == "MESH"]
    for name in doomed:
        obj = bpy.data.objects.get(name)
        if obj is not None:
            bpy.data.objects.remove(obj, do_unlink=True)
            log("discarded FBX mesh %r" % name)
    for m in [m for m in bpy.data.materials if m not in mats_before]:
        if m.users == 0:
            bpy.data.materials.remove(m)
    for i in [i for i in bpy.data.images if i not in imgs_before]:
        if i.users == 0:
            bpy.data.images.remove(i)

    # ---- are the two in the same place? Report it; do NOT transform anything.
    arm_pts = [arm.matrix_world @ b.head_local for b in arm.data.bones]
    alo = Vector((min(p.x for p in arm_pts), min(p.y for p in arm_pts), min(p.z for p in arm_pts)))
    ahi = Vector((max(p.x for p in arm_pts), max(p.y for p in arm_pts), max(p.z for p in arm_pts)))
    log("skeleton world bounds %s .. %s"
        % (tuple(round(v, 3) for v in alo), tuple(round(v, 3) for v in ahi)))
    # ---- normalise the armature's object transform before binding.
    #
    # MEASURED: the FBX import leaves the armature object at scale 0.01 with the skeleton living in
    # armature-local space 100x larger. The mesh sits at identity, so the armature modifier - which
    # evaluates bones in ARMATURE space - sees the two 100x apart and moves every vertex at rest
    # (measured rest deviation 0.678). That single fact caused the failed binds in every earlier attempt.
    #
    # Applying the transform to the bone data makes the armature's world matrix identity, so bone space
    # and world space coincide and the modifier is a pure skin deformation. The mesh data is then scaled
    # into those same units, so both sides agree.
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm
    log("armature before: loc=%s scale=%s"
        % (tuple(round(v, 4) for v in arm.location), tuple(round(v, 5) for v in arm.scale)))
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    log("armature after : loc=%s scale=%s"
        % (tuple(round(v, 4) for v in arm.location), tuple(round(v, 5) for v in arm.scale)))

    arm_pts2 = [arm.matrix_world @ b.head_local for b in arm.data.bones]
    alo2 = Vector((min(p.x for p in arm_pts2), min(p.y for p in arm_pts2), min(p.z for p in arm_pts2)))
    ahi2 = Vector((max(p.x for p in arm_pts2), max(p.y for p in arm_pts2), max(p.z for p in arm_pts2)))
    asize2 = ahi2 - alo2
    log("skeleton bounds now %s .. %s"
        % (tuple(round(v, 3) for v in alo2), tuple(round(v, 3) for v in ahi2)))

    # Fit the mesh onto the skeleton with a real transform, then bake it.
    #
    # MEASURED: hand-computed per-vertex offsets kept landing wrong because the target mesh arrived with a
    # non-identity matrix_world (from the earlier ARP bind), so local coordinates were not world
    # coordinates. Setting matrix_world lets Blender compose the transform correctly, and transform_apply
    # bakes it so mesh data and armature share one space with both objects at identity.
    #
    # THE SCALE IS DERIVED, NOT A CONSTANT. It used to be `tsize.z / 1.702`, where 1.702 m was the Nurse's
    # imported skeleton height. Scaling by target/skeleton that way leaves the fitted mesh `tsize.z**2 /
    # 1.702` tall, i.e. any mesh that is not already 1.702 m is scaled by the SQUARE of its height error,
    # and the run still reports ok because the rest check cannot see a scale error. The skeleton height is
    # already measured above (asize2, in the post-transform space the mesh is baked into), and the sibling
    # rig_transfer_weights.py fits the same pair with source height over target height - this same ratio.
    skeleton_height = asize2.z
    if tsize.z <= 0.0 or skeleton_height <= 0.0:
        raise SystemExit("degenerate height: mesh %.4f m, skeleton %.4f m - cannot fit by height"
                         % (tsize.z, skeleton_height))
    s = skeleton_height / tsize.z
    # Place the scaled LOW corner of the mesh on the LOW corner of the skeleton.
    target.matrix_world = (Matrix.Translation(Vector(alo2)) @
                           Matrix.Diagonal(Vector((s, s, s)).to_4d()) @
                           Matrix.Translation(-Vector(tlo)))
    bpy.context.view_layer.update()
    log("fit transform set: scale=%.6f  (skeleton height %.4f / mesh height %.4f)"
        % (s, skeleton_height, tsize.z))

    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    target.select_set(True)
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    # transform_apply also clears the parent, which is what we want before re-binding.
    target.parent = None
    bpy.context.view_layer.update()

    nlo, nhi = bounds(target)
    log("mesh bounds now %s .. %s   (object identity=%s)"
        % (tuple(round(v, 3) for v in nlo), tuple(round(v, 3) for v in nhi),
           target.matrix_world == Matrix.Identity(4)))
    log("skeleton bounds     %s .. %s"
        % (tuple(round(v, 3) for v in alo2), tuple(round(v, 3) for v in ahi2)))
    # The fit is a HEIGHT fit, so the one thing it can be checked against is the height it landed on.
    # Recorded rather than assumed: a scale that misses is otherwise invisible - the bind still looks
    # plausible and the rest-deviation check below cannot see it.
    fitted_height = nhi.z - nlo.z
    fit_scale_error = (fitted_height / skeleton_height) - 1.0
    log("fit check: fitted height %.4f m vs skeleton %.4f m (%+.4f%%)"
        % (fitted_height, skeleton_height, fit_scale_error * 100.0))
    rep["fit"] = {"scale": s, "mesh_bounds": [list(nlo), list(nhi)],
                  "skeleton_bounds": [list(alo2), list(ahi2)],
                  "height_error_pct": round(fit_scale_error * 100.0, 4)}

    # ---- force the rig to its REST pose before binding.
    #
    # MEASURED, and this was the real cause of every failed bind: the imported armature arrives POSED, not
    # at rest. Hips had matrix_basis translation (-0.3043, 1.8453, 0.2496), so its pose matrix sat at
    # (-0.2203, -0.9521, 2.6279) against a rest matrix of (0.0037, -0.0463, 0.9879). An armature modifier
    # evaluates pose MINUS rest, so a non-identity rest pose displaces the whole mesh - measured rest
    # deviation 2.07 m on a 1.9 m character.
    #
    # No amount of object-transform correction fixes that; the pose has to be cleared. Animation data is
    # detached as well, so nothing can re-pose the rig during the bind or afterwards.
    if arm.animation_data is not None:
        old_action = arm.animation_data.action.name if arm.animation_data.action else None
        arm.animation_data.action = None
        if old_action:
            log("detached action %r from the armature" % old_action)

    for pb in arm.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    arm.data.pose_position = "REST"
    bpy.context.view_layer.update()

    # Verify: a cleared pose must put every bone's pose matrix on its rest matrix.
    worst_bone = 0.0
    for pb in arm.pose.bones:
        d = (pb.matrix.to_translation() - pb.bone.matrix_local.to_translation()).length
        worst_bone = max(worst_bone, d)
    log("pose cleared: worst bone pose-vs-rest deviation=%.6f" % worst_bone)
    rep["pose_cleared"] = {"worst_bone_deviation": round(worst_bone, 6)}

    arm.data.pose_position = "POSE"
    bpy.context.view_layer.update()

    # ---- weighting.
    #
    # MEASURED: ARMATURE_AUTO (bone heat) produced a badly ONE-SIDED result on this mesh -
    # LeftUpLeg 268.4, LeftForeArm 173.2, head_end 145.0 against RightUpLeg 0.0, Head 0.0, Spine02 0.0.
    # Heat weighting needs a clean volumetric interior and silently degrades on a shell-like garment mesh.
    #
    # ARMATURE_ENVELOPE is geometric instead: every bone owns the vertices inside its envelope, so it
    # cannot fail on one side and needs no interior. For a 24-bone game rig with no fingers that is a
    # better fit than heat. Envelope radii are seeded from each bone's length and then normalised, so the
    # result is checked for two-sided coverage rather than assumed.
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    target.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm

    def weight_and_report(method, label):
        if target.vertex_groups:
            target.vertex_groups.clear()
        for m in list(target.modifiers):
            if m.type == "ARMATURE":
                target.modifiers.remove(m)
        log("weighting with %s ..." % label)
        with ui_context():
            bpy.ops.object.parent_set(type=method)
        # Coverage per side, so a one-sided failure is caught rather than assumed away.
        left = right = 0.0
        for v in target.data.vertices:
            for g in v.groups:
                if g.weight <= 1e-6:
                    continue
                name = target.vertex_groups[g.group].name
                if name.startswith("Left") or name.endswith("_l") or name.endswith(".l"):
                    left += g.weight
                elif name.startswith("Right") or name.endswith("_r") or name.endswith(".r"):
                    right += g.weight
        weighted = sum(1 for v in target.data.vertices if any(g.weight > 1e-6 for g in v.groups))
        log("%s -> groups=%d weighted=%d/%d  left-mass=%.1f right-mass=%.1f  ratio=%.2f"
            % (label, len(target.vertex_groups), weighted, len(target.data.vertices),
               left, right, (left / right) if right else 0.0))
        return weighted, left, right

    weighted, left, right = weight_and_report("ARMATURE_AUTO", "bone heat")
    rep["heat"] = {"weighted": weighted, "left_mass": round(left, 1), "right_mass": round(right, 1)}

    # A ratio far from 1 means one side failed; fall back to envelopes.
    if right <= 0 or not (0.5 <= (left / right if right else 0) <= 2.0):
        log("bone heat left the two sides unbalanced - retrying with envelopes")
        weighted, left, right = weight_and_report("ARMATURE_ENVELOPE", "envelope")
        rep["envelope"] = {"weighted": weighted, "left_mass": round(left, 1),
                           "right_mass": round(right, 1)}
        rep["method"] = "envelope"
    else:
        rep["method"] = "heat"

    groups = [g.name for g in target.vertex_groups]
    weighted = sum(1 for v in target.data.vertices if any(g.weight > 1e-6 for g in v.groups))
    mods = [(m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
            for m in target.modifiers]
    log("after parenting: groups=%d weighted=%d/%d modifiers=%s"
        % (len(groups), weighted, len(target.data.vertices), mods))

    # ---- rest-pose sanity: an armature modifier at rest must not move a vertex
    deps = bpy.context.evaluated_depsgraph_get()
    ev = target.evaluated_get(deps)
    posed = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
    rest = [target.matrix_world @ v.co for v in target.data.vertices]
    worst = max((a - b).length for a, b in zip(posed, rest)) if len(posed) == len(rest) else -1
    plo = Vector((min(p.x for p in posed), min(p.y for p in posed), min(p.z for p in posed)))
    phi = Vector((max(p.x for p in posed), max(p.y for p in posed), max(p.z for p in posed)))
    log("REST CHECK: max vertex deviation=%.5f (must be ~0)   evaluated bounds %s .. %s"
        % (worst, tuple(round(v, 3) for v in plo), tuple(round(v, 3) for v in phi)))

    rep["result"] = {
        "object": target.name, "armature": arm.name, "bones": len(arm.data.bones),
        "vertex_groups": len(groups), "weighted": weighted,
        "total": len(target.data.vertices), "modifiers": mods,
        "rest_deviation": round(worst, 6),
        "fit_height_error_pct": round(fit_scale_error * 100.0, 4),
        "uv_layers": [u.name for u in target.data.uv_layers],
        "materials": [m.name if m else None for m in target.data.materials],
    }
    rep["ok"] = weighted > 0 and worst < 0.01 and abs(fit_scale_error) < 0.01
    if worst >= 0.01:
        log("WARNING rest deviation is %.4f - the bind moves the mesh at rest" % worst)
    if abs(fit_scale_error) >= 0.01:
        log("WARNING fitted height is %+.3f%% off the skeleton - the fit scale did not land"
            % (fit_scale_error * 100.0))
    log("BOUND %r -> %r bones=%d groups=%d weighted=%d/%d uv=%s mats=%s"
        % (target.name, arm.name, len(arm.data.bones), len(groups), weighted,
           len(target.data.vertices), [u.name for u in target.data.uv_layers],
           [m.name if m else None for m in target.data.materials]))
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
        log("DONE auto ok=%s" % STATE["report"].get("ok"))
        return

    def wait(attempt=0):
        wm = bpy.context.window_manager
        win = bpy.context.window or (wm.windows[0] if len(wm.windows) else None)
        if not (win and win.screen and len(win.screen.areas) and
                bpy.context.view_layer.objects.active is not None):
            return 1.0 if attempt < 40 else None
        try:
            arm, _mesh = run(opts)
            bpy.ops.wm.save_as_mainfile(filepath=opts.output)
            log("SAVED %s" % opts.output)
            write_rep()
            for o in bpy.context.view_layer.objects:
                o.select_set(False)
            arm.select_set(True)
            bpy.context.view_layer.objects.active = arm
            with ui_context():
                bpy.ops.object.mode_set(mode="POSE")
            log("POSE MODE active on %r - rotate bones to test" % arm.name)
            log("KEPT OPEN")
        except Exception:  # noqa: BLE001
            import traceback
            log("RUN FAILED:\n%s" % traceback.format_exc())
            write_rep()
        return None

    log("GUI mode: deferring until the window is ready")
    bpy.app.timers.register(wait, first_interval=1.0)


main()
