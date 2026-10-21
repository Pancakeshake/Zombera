"""Measure whether an ARP-bound mesh actually deforms correctly. Read-only.

WHY THIS EXISTS. `arp_rig_remeshed.py` sets `ok = weighted > 0 and groups > 0`, which is true for a rig
that binds every vertex to the wrong bone. The Data Transfer route has real gates (rest deviation, side
balance, per-side deform), and the ARP route has none - so a broken ARP rig reports success. This script
is those gates for the ARP route.

It deliberately does NOT reuse arp_verify_deform.py's REST_SPAN: that script's own docstring records that
REST_SPAN is not a rest measurement when an action is applied. Everything here is measured from
`matrix_basis` and from rest bone positions instead, so the numbers mean what they say.

Stage 1 (bind health, no posing) answers "is the bind broken?":
  * is the saved rig actually at rest          -> clears any leftover pose before measuring
  * REST deviation, evaluated vs rest mesh     -> an unposed armature modifier must move nothing
  * side balance, left vs right weight mass    -> the check that caught heat weighting at ratio 34.95
  * limb layout, hand-chain Z vs foot-chain Z  -> the check that caught fingers bound to the feet

Stage 2 (single-bone poses) answers "is it broken in a way posing reveals?":
  * per test bone: poses by a real rotation, measures vertices moved and worst displacement
  * a bone whose chain was detected in the wrong place moves the wrong vertices, which shows as a
    worst-displacement far above the bone's own reach.

Usage:
    blender --background --factory-startup --python arp-rig-probe.py -- ^
        --blend <file.blend> --mesh <name> --rig <name> [--report <path>] [--camera <outdir>]

`--camera` additionally renders rest + one pose per test bone, because a numeric pass can still be a
visually mangled torso. Renders need a GUI-capable build; skip it when running headless.
"""
import argparse
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

STATE = {"report": {}}

# (label, candidate bone names, degrees to rotate about local Z). Candidates are tried in order because
# ARP names chains `arm.l` while the FBX names them `LeftArm`, and either may be the deform bone.
TEST_BONES = [
    ("upper_arm", ("upper_arm.l", "arm.l", "LeftArm"), 55.0),
    ("forearm", ("forearm.l", "ForeArm"), 60.0),
    ("upper_leg", ("thigh.l", "upper_leg.l", "upleg.l", "LeftUpLeg"), 45.0),
    ("lower_leg", ("leg.l", "LowerLeg"), 70.0),
    ("spine", ("spine_02.x", "spine_02", "spine_01.x", "Spine"), 25.0),
]

# Chains used for the hand-vs-foot layout check. Prefixed match so both ARP (`hand.l`) and FBX
# (`LeftHand`) conventions resolve.
HAND_HINTS = ("hand", "index", "thumb", "middle", "ring", "pinky")
FOOT_HINTS = ("foot", "toe", "heel")


def log(msg):
    print("[probe] %s" % msg, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="arp-rig-probe")
    p.add_argument("--blend", required=True)
    p.add_argument("--mesh", required=True)
    p.add_argument("--rig", required=True)
    p.add_argument("--report", default=None)
    p.add_argument("--camera", default=None)
    return p.parse_args(args)


def evaluated_points(obj, deps=None):
    """World-space vertices with modifiers applied.

    The depsgraph is re-fetched HERE rather than passed in, and that is load-bearing. Measured the hard
    way: an earlier version captured the depsgraph once and reused it, and every pose test then returned
    an identical `worst` equal to the rest deviation - because evaluating a stale depsgraph returns the
    previous state, so "rest" and "posed" were the same mesh. Every measurement here goes through this
    function so there is exactly one place that can get it wrong.
    """
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(deps)
    me = ev.to_mesh()
    try:
        return [ev.matrix_world @ v.co for v in me.vertices]
    finally:
        ev.to_mesh_clear()


def rest_points(obj):
    return [obj.matrix_world @ v.co for v in obj.data.vertices]


def span(points):
    return Vector((max(p.x for p in points) - min(p.x for p in points),
                   max(p.y for p in points) - min(p.y for p in points),
                   max(p.z for p in points) - min(p.z for p in points)))


def clear_pose(rig):
    """Force every pose bone to identity and report how far it had to travel.

    A non-identity rest pose is finding 3 of the pipeline runbook: the armature modifier evaluates
    pose MINUS rest, so a leftover pose displaces the whole mesh and every later measurement is a lie.
    """
    worst = 0.0
    offenders = []
    for pb in rig.pose.bones:
        dev = pb.matrix_basis.to_translation().length
        rot = pb.matrix_basis.to_quaternion().angle
        score = max(dev, abs(rot))
        if score > 1e-4:
            offenders.append((pb.name, round(dev, 4), round(math.degrees(rot), 2)))
        worst = max(worst, score)
        pb.matrix_basis = Matrix.Identity(4)
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()
    return worst, offenders


def side_mass(obj):
    """Weight mass per side. Names both conventions: ARP `arm.l` and FBX `LeftArm`."""
    left = right = 0.0
    unknown = 0.0
    for v in obj.data.vertices:
        for g in v.groups:
            if g.weight <= 1e-6:
                continue
            n = obj.vertex_groups[g.group].name.lower()
            if n.endswith(".l") or n.endswith("_l") or n.startswith("left"):
                left += g.weight
            elif n.endswith(".r") or n.endswith("_r") or n.startswith("right"):
                right += g.weight
            else:
                unknown += g.weight
    return left, right, unknown


def chain_heights(rig):
    """Mean world Z of the hand-ish and foot-ish deform bones.

    The original failure was finger bones at z = -0.923 on a character whose feet are near z = -0.95,
    i.e. the two chains collapsed onto each other. Comparing their mean heights detects that directly.
    """
    mw = rig.matrix_world
    hand, foot, hand_names, foot_names = [], [], [], []
    for b in rig.data.bones:
        if not b.use_deform:
            continue
        n = b.name.lower()
        if any(h in n for h in HAND_HINTS):
            hand.append((mw @ b.head_local).z)
            hand_names.append(b.name)
        elif any(f in n for f in FOOT_HINTS):
            foot.append((mw @ b.head_local).z)
            foot_names.append(b.name)
    mean = lambda xs: (sum(xs) / len(xs)) if xs else None
    return mean(hand), mean(foot), hand_names, foot_names


def weight_mass(obj):
    mass = {}
    for v in obj.data.vertices:
        for g in v.groups:
            if g.weight > 1e-6:
                n = obj.vertex_groups[g.group].name
                mass[n] = mass.get(n, 0.0) + g.weight
    return mass


def find_bone(rig, candidates):
    for n in candidates:
        if rig.pose.bones.get(n) is not None:
            return n
    return None


def pose_test(obj, rig, rest_before, candidates, degrees):
    """Rotate one bone; report how many vertices move and the worst single displacement."""
    name = find_bone(rig, candidates)
    if name is None:
        return None
    clear_pose(rig)
    pb = rig.pose.bones[name]
    pb.rotation_mode = "XYZ"
    pb.rotation_euler = (0.0, 0.0, math.radians(degrees))
    after = evaluated_points(obj)

    moved = 0
    worst = 0.0
    worst_at = -1
    for i, (a, b) in enumerate(zip(rest_before, after)):
        d = (a - b).length
        if d > 0.005:
            moved += 1
        if d > worst:
            worst = d
            worst_at = i

    # The bone's own reach: a rotation cannot legitimately move a vertex further than the bone is long
    # plus the distance from the bone to the furthest vertex it drives. Displacement far beyond the
    # character's size means the bind is driving the wrong geometry.
    bone = rig.data.bones.get(name)
    length = (bone.tail_local - bone.head_local).length if bone else 0.0
    clear_pose(rig)
    return {"bone": name, "degrees": degrees, "moved": moved, "worst": round(worst, 4),
            "worst_vertex": worst_at, "bone_length": round(length, 4),
            "reach_ratio": round(worst / length, 3) if length > 1e-6 else None}


def setup_render(obj, outdir):
    pts = rest_points(obj)
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    centre = (lo + hi) * 0.5
    size = hi - lo

    for o in bpy.data.objects:
        if o.type == "MESH":
            o.hide_render = (o is not obj)

    world = bpy.data.worlds.new("probeW")
    bpy.context.scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.08, 0.08, 0.09, 1)
    bg.inputs[1].default_value = 0.6

    for name, offset, energy in (("key", (1.8, -2.4, 2.0), 900.0),
                                 ("fill", (-2.4, -1.4, 0.6), 350.0),
                                 ("rim", (0.4, 2.6, 1.6), 600.0)):
        ld = bpy.data.lights.new(name, type="AREA")
        ld.energy = energy
        ld.size = 2.5
        lamp = bpy.data.objects.new(name, ld)
        lamp.location = centre + Vector(offset)
        bpy.context.scene.collection.objects.link(lamp)

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 640
    scene.render.resolution_y = 880

    cam_data = bpy.data.cameras.new("probeCam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = max(size) * 1.3
    cam = bpy.data.objects.new("probeCam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam.location = centre + Vector((-0.6, -0.78, 0.12)).normalized() * (max(size) * 2.2)
    cam.rotation_euler = (cam.location - centre).normalized().to_track_quat("Z", "Y").to_euler()
    return scene


def shoot(scene, outdir, name):
    scene.render.filepath = os.path.join(outdir, name)
    bpy.ops.render.render(write_still=True)
    log("RENDERED %s" % scene.render.filepath)


def run(opts):
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.blend)
    obj = bpy.data.objects.get(opts.mesh)
    rig = bpy.data.objects.get(opts.rig)
    if obj is None or rig is None:
        raise SystemExit("mesh %r or rig %r not found (have %s)"
                         % (opts.mesh, opts.rig, [o.name for o in bpy.data.objects]))

    log("mesh %r verts=%d uv=%s" % (obj.name, len(obj.data.vertices),
                                    [u.name for u in obj.data.uv_layers]))
    log("rig  %r bones=%d deform=%d" % (rig.name, len(rig.data.bones),
                                        len([b for b in rig.data.bones if b.use_deform])))
    rep["mesh"] = {"name": obj.name, "verts": len(obj.data.vertices),
                   "uv_layers": [u.name for u in obj.data.uv_layers]}
    rep["rig"] = {"name": rig.name, "bones": len(rig.data.bones),
                  "deform_bones": len([b for b in rig.data.bones if b.use_deform])}

    # ---- 1. was the file saved at rest?
    worst_pose, offenders = clear_pose(rig)
    log("saved pose deviation %.6f (%d bones were posed)" % (worst_pose, len(offenders)))
    if offenders:
        for n, d, r in offenders[:10]:
            log("   posed bone %-20s loc=%.4f rot=%.2fdeg" % (n, d, r))
    rep["saved_pose_deviation"] = round(worst_pose, 6)
    rep["saved_posed_bones"] = offenders[:20]

    # ---- 2. rest deviation: an unposed armature modifier must move nothing
    rest = rest_points(obj)
    deformed = evaluated_points(obj)
    if len(rest) != len(deformed):
        raise SystemExit("evaluated vertex count %d != rest %d" % (len(deformed), len(rest)))
    rest_dev = max((a - b).length for a, b in zip(rest, deformed))
    log("REST deviation = %.6f   (must be ~0)" % rest_dev)
    rep["rest_deviation"] = round(rest_dev, 6)

    # A rest deviation that is not zero has two possible causes that look identical in the number, and
    # they need different fixes - so distinguish them here rather than guessing later:
    #   * the ARMATURE modifier itself is displacing the mesh  (a real bind error)
    #   * the object is parented to the armature with a stale matrix_parent_inverse, which offsets the
    #     whole object regardless of skinning
    mods = [(m.type, getattr(getattr(m, "object", None), "name", None)) for m in obj.modifiers]
    log("modifiers %s   parent=%r" % (mods, obj.parent.name if obj.parent else None))
    rep["modifiers"] = mods
    rep["parent"] = obj.parent.name if obj.parent else None
    if obj.parent is not None:
        offs = obj.matrix_parent_inverse @ obj.parent.matrix_world
        log("parent-inverse %s world is %s" % (obj.parent.name, "identity" if offs == Matrix.Identity(4)
                                               else "NOT identity"))
        rep["parent_offset"] = [round(v, 6) for row in offs for v in row]
    unparented = None
    if rest_dev > 0.01:
        keep_parent = obj.parent
        keep_pinv = obj.matrix_parent_inverse.copy()
        obj.parent = None
        unparented = max((a - b).length for a, b in zip(rest, evaluated_points(obj)))
        obj.parent = keep_parent
        obj.matrix_parent_inverse = keep_pinv
        log("same deviation with parenting removed = %.6f  -> %s"
            % (unparented, "the ARMATURE modifier is displacing the mesh"
               if unparented > 0.01 else "the PARENT offset is the cause, not the skinning"))
    rep["rest_deviation_unparented"] = None if unparented is None else round(unparented, 6)

    # ---- 3. side balance
    left, right, unknown = side_mass(obj)
    ratio = (left / right) if right > 1e-9 else float("inf")
    log("side mass left=%.1f right=%.1f ratio=%.2f  unlabelled=%.1f" % (left, right, ratio, unknown))
    rep["side_mass"] = {"left": round(left, 1), "right": round(right, 1),
                        "ratio": round(ratio, 3) if ratio != float("inf") else None,
                        "unlabelled": round(unknown, 1)}

    # ---- 4. limb layout: fingers must not sit at foot height
    hand_z, foot_z, hand_names, foot_names = chain_heights(rig)
    lo_z = min(p.z for p in rest)
    hi_z = max(p.z for p in rest)
    log("mesh Z %.3f .. %.3f" % (lo_z, hi_z))
    log("hand-chain Z mean=%s (%d bones)   foot-chain Z mean=%s (%d bones)"
        % (None if hand_z is None else round(hand_z, 3), len(hand_names),
           None if foot_z is None else round(foot_z, 3), len(foot_names)))
    collapsed = (hand_z is not None and foot_z is not None and abs(hand_z - foot_z) < 0.25)
    log("LIMB_LAYOUT %s" % ("**COLLAPSED** hand and foot chains at the same height" if collapsed
                            else "ok - chains at different heights"))
    rep["limb_layout"] = {
        "hand_chain_z": None if hand_z is None else round(hand_z, 4),
        "foot_chain_z": None if foot_z is None else round(foot_z, 4),
        "hand_bones": hand_names[:12], "foot_bones": foot_names[:12],
        "collapsed": collapsed, "mesh_z": [round(lo_z, 4), round(hi_z, 4)],
    }

    # ---- 5. per-bone pose tests
    log("pose tests (single bone rotated):")
    tests = {}
    for label, candidates, deg in TEST_BONES:
        res = pose_test(obj, rig, rest, candidates, deg)
        if res is None:
            log("   %-10s SKIPPED - no bone among %s" % (label, list(candidates)))
            continue
        tests[label] = res
        log("   %-10s bone=%-14s moved=%4d/%d worst=%.4f boneLen=%.3f reach=%.2fx"
            % (label, res["bone"], res["moved"], len(rest), res["worst"],
               res["bone_length"], res["reach_ratio"] or 0.0))
    rep["pose_tests"] = tests

    # ---- 6. which bones carry weight (a limb that got no mass is visible here)
    mass = weight_mass(obj)
    top = sorted(mass.items(), key=lambda kv: kv[1], reverse=True)[:20]
    log("top weight mass: %s" % [(n, round(w, 1)) for n, w in top])
    rep["top_weight_mass"] = [(n, round(w, 1)) for n, w in top]

    # ---- 7. optional renders
    if opts.camera:
        os.makedirs(opts.camera, exist_ok=True)
        scene = setup_render(obj, opts.camera)
        clear_pose(rig)
        shoot(scene, opts.camera, "rest.png")
        for label, res in tests.items():
            clear_pose(rig)
            pb = rig.pose.bones[res["bone"]]
            pb.rotation_mode = "XYZ"
            pb.rotation_euler = (0.0, 0.0, math.radians(res["degrees"]))
            bpy.context.view_layer.update()
            shoot(scene, opts.camera, "pose-%s.png" % label)
        clear_pose(rig)

    # ---- verdict
    checks = {
        "rest_at_identity": rest_dev < 0.01,
        "side_balanced": 0.5 <= ratio <= 2.0,
        "limbs_separated": not collapsed,
        "every_test_moves_something": bool(tests) and all(t["moved"] > 0 for t in tests.values()),
        "no_movement_beyond_reach": all((t["reach_ratio"] or 0.0) < 4.0 for t in tests.values()),
    }
    rep["checks"] = checks
    rep["ok"] = all(checks.values())
    for k, v in checks.items():
        log("CHECK %-28s %s" % (k, "PASS" if v else "**FAIL**"))
    log("PROBE_OK=%s" % rep["ok"])
    return rep


def main():
    opts = parse_opts()
    try:
        run(opts)
    except Exception:  # noqa: BLE001
        import traceback
        STATE["report"]["fatal"] = traceback.format_exc()
        log("FATAL\n" + STATE["report"]["fatal"])
    path = opts.report or (os.path.splitext(opts.blend)[0] + ".probe.json")
    # Write via a temp file then replace. Measured: a direct write here failed with
    # `Permission denied` on a path the same process had just been told to use, and a half-written
    # report is worse than none because it parses. Replace is atomic on Windows and reports the
    # real error instead of leaving a truncated file behind.
    try:
        tmp = path + ".tmp"
        with open(tmp, "w", encoding="utf-8") as fh:
            json.dump(STATE["report"], fh, indent=2)
        os.replace(tmp, path)
        log("report: %s" % path)
    except Exception as exc:  # noqa: BLE001
        log("REPORT FAILED for %r: %s: %s" % (path, type(exc).__name__, exc))
        fallback = os.path.join(os.path.expanduser("~"), "arp-rig-probe-last.json")
        try:
            with open(fallback, "w", encoding="utf-8") as fh:
                json.dump(STATE["report"], fh, indent=2)
            log("report (fallback): %s" % fallback)
        except Exception as exc2:  # noqa: BLE001
            log("FALLBACK REPORT ALSO FAILED: %s" % exc2)
    if not opts.camera:
        log("DONE_PROBE")


main()
