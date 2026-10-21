"""Final corrected probe for an ARP-bound mesh: rest displacement + real deform validation.

WHY THIS REPLACES THE EARLIER PROBES. Three measurement flaws were found and are fixed here, each of
which produced a wrong answer first:

  1. MODIFIER TOGGLING IS NOT SAFE. `show_viewport = False` followed immediately by an evaluation reads
     the PREVIOUS state, which made the armature modifier look innocent of a 0.1499 m rest deviation.
     This script never toggles modifiers while measuring.
  2. THE DEFORM BONES ARE NOT THE DRIVER BONES. ARP wires `root.x <- c_root.x`, `spine_02.x <-
     c_spine_02.x` with COPY_TRANSFORMS, so assigning a rotation to a deform bone is silently
     discarded. Measured: posing `root.x` moves 0 vertices, posing `c_root.x` moves 761. Only
     unconstrained `c_*` controls are posed here.
  3. LIMBS ARE IK BY DEFAULT. `c_thigh_fk.l` and `c_arm_fk.l` moved nothing; the live drivers are the
     `*_ik` controls. Both are tested, and a control that moves nothing is reported rather than assumed
     to be a failure - it means that control is not the active one, not that the rig is broken.

Usage:
    blender --background --factory-startup --python arp-probe2.py -- ^
        --blend <file.blend> --mesh <name> --rig <name> [--report <path>]
"""
import argparse
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

STATE = {"report": {}}

# label -> candidate control bones, tried in order. FK and IK are both listed so whichever mode ARP
# left the rig in is exercised.
POSE_TESTS = [
    ("root",     (("c_root.x", "c_root_master.x", "root.x"), 30.0)),
    ("spine",    (("c_spine_02.x", "c_spine_01.x", "spine_02.x"), 30.0)),
    ("arm_ik_l", (("c_hand_ik.l", "hand_ik.l", "c_arm_ik.l"), 60.0)),
    ("arm_fk_l", (("c_arm_fk.l", "c_forearm_fk.l"), 60.0)),
    ("arm_ik_r", (("c_hand_ik.r", "hand_ik.r", "c_arm_ik.r"), 60.0)),
    ("leg_ik_l", (("c_foot_ik.l", "foot_ik.l", "c_leg_ik.l"), 50.0)),
    ("leg_fk_l", (("c_thigh_fk.l", "c_leg_fk.l"), 50.0)),
    ("leg_ik_r", (("c_foot_ik.r", "foot_ik.r", "c_leg_ik.r"), 50.0)),
]


def log(msg):
    print("[p2] %s" % msg, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="arp-probe2")
    p.add_argument("--blend", required=True)
    p.add_argument("--mesh", required=True)
    p.add_argument("--rig", required=True)
    p.add_argument("--report", default=None)
    return p.parse_args(args)


def raw_points(obj):
    """Rest points straight off the mesh data - the armature modifier is not involved."""
    return [obj.matrix_world @ v.co for v in obj.data.vertices]


def eval_points(obj):
    """Evaluated points. The depsgraph is re-fetched every call, after an explicit update."""
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(deps)
    me = ev.to_mesh()
    try:
        return [ev.matrix_world @ v.co for v in me.vertices]
    finally:
        ev.to_mesh_clear()


def maxdiff(a, b):
    return max((p - q).length for p, q in zip(a, b))


def clear_pose(rig):
    for pb in rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()


def unconstrained(rig, candidates):
    """First candidate that exists and carries no constraints - a constrained bone discards our value."""
    for n in candidates:
        pb = rig.pose.bones.get(n)
        if pb is not None and not pb.constraints:
            return n
    return None


def run(opts):
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.blend)
    obj = bpy.data.objects.get(opts.mesh)
    rig = bpy.data.objects.get(opts.rig)
    if obj is None or rig is None:
        raise SystemExit("mesh %r / rig %r not found" % (opts.mesh, opts.rig))

    rep["mesh"] = {"name": obj.name, "verts": len(obj.data.vertices),
                   "uv_layers": [u.name for u in obj.data.uv_layers],
                   "parent": obj.parent.name if obj.parent else None}
    rep["rig"] = {"name": rig.name, "bones": len(rig.data.bones)}
    log("mesh %r verts=%d uv=%s" % (obj.name, len(obj.data.vertices),
                                    [u.name for u in obj.data.uv_layers]))
    log("rig  %r bones=%d deform=%d" % (rig.name, len(rig.data.bones),
                                        len([b for b in rig.data.bones if b.use_deform])))

    clear_pose(rig)
    rest = raw_points(obj)
    deformed = eval_points(obj)
    devs = [((a - b).length, i) for i, (a, b) in enumerate(zip(rest, deformed))]
    moved = [(d, i) for d, i in devs if d > 0.005]
    rest_dev = max(d for d, _ in devs)
    log("REST deviation = %.6f over %d/%d vertices" % (rest_dev, len(moved), len(rest)))
    rep["rest_deviation"] = round(rest_dev, 6)
    rep["rest_moved_count"] = len(moved)

    # WHICH vertices, and what are they weighted to? A constant rest displacement concentrated on a few
    # vertices is a localised bind error, not a pose problem, and the groups name the culprit bone.
    offenders = []
    for d, i in sorted(moved, reverse=True)[:20]:
        v = obj.data.vertices[i]
        gs = [(obj.vertex_groups[g.group].name, round(g.weight, 3))
              for g in v.groups if g.weight > 1e-6]
        gs.sort(key=lambda kv: -kv[1])
        offenders.append({"vert": i, "dev": round(d, 5),
                          "rest": [round(c, 4) for c in rest[i]],
                          "groups": gs[:4]})
    rep["rest_offenders"] = offenders
    log("worst displaced vertices:")
    for o in offenders[:8]:
        log("   v%-5d dev=%.4f rest=%s groups=%s"
            % (o["vert"], o["dev"], o["rest"], o["groups"]))
    tally = {}
    for o in offenders:
        for n, w in o["groups"]:
            tally[n] = tally.get(n, 0) + 1
    log("bones implicated in the displacement: %s"
        % sorted(tally.items(), key=lambda kv: -kv[1])[:8])
    rep["rest_offender_bones"] = sorted(tally.items(), key=lambda kv: -kv[1])[:10]

    # ---- pose tests against unconstrained control bones
    log("pose tests (unconstrained controls only):")
    tests = {}
    for label, (candidates, deg) in POSE_TESTS:
        clear_pose(rig)
        before = eval_points(obj)
        name = unconstrained(rig, candidates)
        if name is None:
            log("   %-9s SKIPPED (no unconstrained bone among %s)" % (label, list(candidates)))
            tests[label] = {"skipped": True, "candidates": list(candidates)}
            continue
        pb = rig.pose.bones[name]
        pb.rotation_mode = "XYZ"
        pb.rotation_euler = (0.0, 0.0, math.radians(deg))
        after = eval_points(obj)
        n_moved = sum(1 for p, q in zip(before, after) if (p - q).length > 0.005)
        worst = maxdiff(before, after)
        tests[label] = {"bone": name, "degrees": deg, "moved": n_moved,
                        "worst": round(worst, 4)}
        log("   %-9s bone=%-16s %.0fdeg  moved=%4d/%d  worst=%.4f"
            % (label, name, deg, n_moved, len(before), worst))
    clear_pose(rig)
    rep["pose_tests"] = tests

    # ---- side balance, both naming conventions
    left = right = unlabelled = 0.0
    for v in obj.data.vertices:
        for g in v.groups:
            if g.weight <= 1e-6:
                continue
            n = obj.vertex_groups[g.group].name.lower()
            if n.endswith((".l", "_l")) or n.startswith("left"):
                left += g.weight
            elif n.endswith((".r", "_r")) or n.startswith("right"):
                right += g.weight
            else:
                unlabelled += g.weight
    ratio = (left / right) if right > 1e-9 else None
    log("side mass left=%.1f right=%.1f ratio=%s unlabelled=%.1f"
        % (left, right, None if ratio is None else round(ratio, 2), unlabelled))
    rep["side_mass"] = {"left": round(left, 1), "right": round(right, 1),
                        "ratio": None if ratio is None else round(ratio, 3),
                        "unlabelled": round(unlabelled, 1)}

    # ---- limb layout: fingers must not sit at foot height
    mw = rig.matrix_world
    hand = [(mw @ b.head_local).z for b in rig.data.bones
            if b.use_deform and any(h in b.name.lower()
                                    for h in ("hand", "index", "thumb", "middle", "ring", "pinky"))]
    foot = [(mw @ b.head_local).z for b in rig.data.bones
            if b.use_deform and any(f in b.name.lower() for f in ("foot", "toe", "heel"))]
    hz = sum(hand) / len(hand) if hand else None
    fz = sum(foot) / len(foot) if foot else None
    collapsed = hz is not None and fz is not None and abs(hz - fz) < 0.25
    log("hand-chain Z=%s (%d)  foot-chain Z=%s (%d)  -> %s"
        % (None if hz is None else round(hz, 3), len(hand),
           None if fz is None else round(fz, 3), len(foot),
           "COLLAPSED" if collapsed else "separated"))
    rep["limb_layout"] = {"hand_z": None if hz is None else round(hz, 4),
                          "foot_z": None if fz is None else round(fz, 4),
                          "collapsed": collapsed}

    # ---- verdict. `pose_tests` counts SKIPPED as not-a-failure: an inactive control proves nothing
    # about the rig, so it must not be scored as a pass or a fail.
    live = [t for t in tests.values() if not t.get("skipped")]
    checks = {
        "rest_at_identity": rest_dev < 0.01,
        "side_balanced": ratio is not None and 0.5 <= ratio <= 2.0,
        "limbs_separated": not collapsed,
        "at_least_one_control_deforms": any(t["moved"] > 0 for t in live),
        "no_movement_beyond_reach": all(t["worst"] < 2.0 for t in live),
    }
    rep["checks"] = checks
    rep["ok"] = all(checks.values())
    for k, v in checks.items():
        log("CHECK %-30s %s" % (k, "PASS" if v else "**FAIL**"))
    log("PROBE2_OK=%s" % rep["ok"])
    return rep


def main():
    opts = parse_opts()
    try:
        run(opts)
    except Exception:  # noqa: BLE001
        import traceback
        STATE["report"]["fatal"] = traceback.format_exc()
        log("FATAL\n" + STATE["report"]["fatal"])
    path = opts.report or (os.path.splitext(opts.blend)[0] + ".probe2.json")
    try:
        with open(path, "w", encoding="utf-8") as fh:
            json.dump(STATE["report"], fh, indent=2)
        log("report: %s" % path)
    except Exception as exc:  # noqa: BLE001
        log("REPORT FAILED for %r: %s: %s" % (path, type(exc).__name__, exc))
    log("DONE_PROBE2")


main()
