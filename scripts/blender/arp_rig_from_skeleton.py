"""Auto-Rig Pro onto the retopologised mesh, with the arm axis derived instead of assumed.

WHY THIS EXISTS - the measured failure it removes.

`arp_rig_remeshed.py` seeded ARP's markers from silhouette geometry, and every marker it produced was
correct EXCEPT the elbow:

    shoulder   (0.6317, 0.0530, 0.5180)   correct - sits on the arm
    hand       (0.8320, 0.0288, 0.5096)   correct
    knee       (0.0897, 0.0697, -0.4996)  correct
    foot       (0.2049,-0.0252, -0.8778)  correct
    elbow      (0.7318, 0.0000,  0.1864)  WRONG - 0.3303 m off the arm axis (dz = 0.3274)

The elbow was seeded from a VERTICAL band at 60% of height (`abs(p[H] - elbow_h) < 0.05h`) filtered to
`abs(p[W] - hand_x) < 0.18h`. This character is in T-pose, so the arms are horizontal at Z 0.51; the band
at Z 0.19 holds 15 vertices spanning x -0.166..0.164 - the torso - so the X filter matched NOTHING and
the fallback placed the elbow at the band's height with the hand's X. Measured against the mesh: 0
vertices within 0.09 of that point, 24 within 0.09 of the correct one.

ARP then built an arm whose forearm ran from Z 0.34 down to Z 0.17, about 0.35 m below the shoulder and
hand, and the resulting bind left 62 wrist vertices displaced by up to 0.150 m at rest (7.9% of body
height) before any animation played.

THE FIX. The elbow is not a measurable anatomy on a T-posed silhouette - it is the midpoint of the
shoulder-to-hand segment, so it is COMPUTED from the two markers that are reliable, then snapped to the
nearest mesh surface so it sits on the arm rather than inside it. The arm axis is found from the hand,
not from a height band, so the pose cannot break it.

A SKELETON-BASED FIT WAS TRIED FIRST AND IS WRONG HERE. Importing `Nurse_Zombie.fbx` and fitting its
24-bone skeleton onto this mesh produced scale 1.1179 (verified correct against the hand, knee and foot
Z coordinates) but an anchoring ~0.15 m high, because the FBX skeleton and the retopo mesh do not share
consistent proportions - the landmark-implied scales disagree (hand 1.1345, knee 0.9446, foot 0.6342).
No single scale+offset maps one onto the other, so that route cannot place the hip or root correctly.
Geometry-derived markers are the right instrument for this mesh; only the elbow needed replacing.

Usage (GUI mode - ARP needs a real area/region context, and the input .blend must be a LAUNCH ARGUMENT
because `bpy.ops.wm.open_mainfile` inside a timer callback crashes Blender):

    blender --factory-startup <retopo.blend> --python arp_rig_from_skeleton.py -- ^
        --output <out.blend> [--object Nurse] [--seed-only] [--keep-open] [--report <json>]

`--seed-only` stops after detection and reports the markers, the elbow gate and ARP's limb chain without
binding - the cheap way to check the seeding first.
"""
import argparse
import contextlib
import json
import math
import os
import sys
import traceback
from mathutils import Vector

import bpy
from mathutils import Matrix

STATE = {"report": {}, "opts": None}

# How far the elbow may sit from the shoulder-hand axis before the run is refused. A correct arm is
# within a few centimetres; the failure this script exists to prevent measured 0.3303 m.
ELBOW_AXIS_TOLERANCE = 0.06

# A fallback elbow is built on the axis, so the off-axis gate can never refuse it. The number that
# separated the recorded wrong elbow from the correct one was mesh support - 0 vertices within 0.09 of
# the wrong point, 24 within 0.09 of the correct one - so mesh support is gated instead.
ELBOW_MIN_NEIGHBOURS = 1

# The arm chain's mid-forearm must sit near hand height. The working rig measured 0.0419 m
# (docs/zombie-retopo-pipeline.md:1086); the failure this script exists to prevent ran the forearm
# ~0.35 m below the shoulder and hand (lines 1075-1077). 10% of body height (0.19 m on a 1.9 m
# character) passes the former and refuses the latter.
ARM_HEIGHT_FRACTION = 0.10

# Bind gates. These are the sibling riggers' own measures and limits, not new ones:
#   * side mass max/min <= 2.0 - rig_transfer_weights.py:41, and arp-rig-probe.py:394 gates 0.5..2.0
#   * a posed bone must move vertices > 0.005 m - arp-rig-probe.py:200, arp-limb-deform-check.py:111
#   * no movement beyond reach (worst / bone length < 4.0) - arp-rig-probe.py:397
#   * a bone must cover >= 5% of its own weighted vertices - arp-limb-deform-check.py:165
MAX_SIDE_RATIO = 2.0
MOVE_EPS = 0.005
MIN_GROUP_COVERAGE_PCT = 5.0
MAX_REACH_RATIO = 4.0

# ARP's arm/leg deform bones (arp-limb-deform-check.py:42-55). ARP wires them to the c_* controls with
# COPY_TRANSFORMS, so a rotation assigned to the deform bone is discarded unless its constraints are
# muted first (arp-probe2.py:9-12, arp-limb-deform-check.py:100-109).
POSE_TESTS = (("arm_stretch.l", 45.0), ("thigh_stretch.l", 45.0))


def log(msg):
    print("[arpskel] %s" % msg, flush=True)
    sys.stdout.flush()


def parse_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="arp_rig_from_skeleton")
    p.add_argument("--output", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--seed-only", action="store_true")
    p.add_argument("--keep-open", action="store_true")
    p.add_argument("--expect", default=None,
                   help="filename the .blend argument should have; asserted when given")
    p.add_argument("--report", default=None)
    return p.parse_args(args)


@contextlib.contextmanager
def ui_context():
    """A context carrying window/screen/area/region; ARP's operators need all of them."""
    wm = bpy.context.window_manager
    window = bpy.context.window or (wm.windows[0] if len(wm.windows) else None)
    if window is None:
        raise RuntimeError("no Blender window available")
    screen = window.screen
    area = next((a for a in screen.areas if a.type == "VIEW_3D"), screen.areas[0])
    region = next((r for r in area.regions if r.type == "WINDOW"), area.regions[0])
    with bpy.context.temp_override(window=window, screen=screen, area=area, region=region):
        yield


def ensure_addon():
    import addon_utils
    for module in ("auto_rig_pro", "bl_ext.user_default.auto_rig_pro"):
        try:
            addon_utils.enable(module, default_set=True, persistent=True)
        except Exception:  # noqa: BLE001
            continue
        enabled = addon_utils.check(module)
        if enabled[1] or enabled[0] or "auto_rig_pro" in sys.modules:
            log("add-on enabled: %s" % module)
            return True
    if not hasattr(bpy.context.scene, "arp_smart_type"):
        raise SystemExit("Auto-Rig Pro is not available (scene.arp_smart_type missing)")
    return True


def mesh_points(obj):
    return [obj.matrix_world @ v.co for v in obj.data.vertices]


def point_to_segment(p, a, b):
    """Distance from p to segment ab, and the normalised parameter t of the closest point."""
    ab = b - a
    denom = ab.length_squared
    t = max(0.0, min(1.0, (p - a).dot(ab) / denom)) if denom else 0.0
    foot = a + ab * t
    return (p - foot).length, t


def derive_marker_positions(body):
    """Seed ARP's markers from the mesh, in ARP's detection space.

    Axes are identified by measurement (tallest span is height) rather than assumed, because ARP detects
    on a working copy in the mesh's own space. Every marker below except `elbow` reproduces the derivation
    that was verified correct against the built rig; the elbow is computed from the arm axis.
    """
    pts = mesh_points(body)
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    size = [hi[i] - lo[i] for i in range(3)]
    order = sorted(range(3), key=lambda i: size[i], reverse=True)
    H, W, D = order[0], order[1], order[2]

    h_lo, h_hi = lo[H], hi[H]
    h = h_hi - h_lo
    centre_w = (lo[W] + hi[W]) * 0.5

    def band(f0, f1):
        a, b = h_lo + h * f0, h_lo + h * f1
        return [p for p in pts if a <= p[H] <= b]

    def centroid(points):
        n = len(points)
        return Vector((sum(p.x for p in points) / n,
                       sum(p.y for p in points) / n,
                       sum(p.z for p in points) / n))

    def side(points, sign):
        if not points:
            return Vector((0.0, 0.0, 0.0))
        srt = sorted(points, key=lambda p: p[W])
        k = max(1, len(srt) // 4)
        return centroid(srt[:k] if sign < 0 else srt[-k:])

    def make(hpos, wpos, dpos):
        v = [0.0, 0.0, 0.0]
        v[H], v[W], v[D] = hpos, wpos, dpos
        return Vector(v)

    # ---- hands. Found at SHOULDER height, not from a mid-body band: on an A-posed character the widest
    # X over 40-72% of height is the SKIRT (measured x=0.882 while the hand sits near x=0.55), and feeding
    # ARP that marker once sent the arm chain down through the body and the finger bones onto the FEET.
    shoulder_band = band(0.74, 0.84)
    body_half_width = None
    if shoulder_band:
        widths = sorted(abs(p[W] - centre_w) for p in shoulder_band)
        body_half_width = widths[int(len(widths) * 0.60)]
    arm_band = [p for p in shoulder_band if abs(p[W] - centre_w) > body_half_width] \
        if body_half_width is not None else []

    if arm_band:
        hand_l = side(arm_band, +1)
        hand_r = side(arm_band, -1)
    else:
        hand_l = side(band(0.70, 0.86), +1)
        hand_r = side(band(0.70, 0.86), -1)

    hip_h = h_lo + h * 0.45

    def clamp_to_arm(point, sign):
        candidates = [p for p in band(0.45, 0.90)
                      if (p[W] - centre_w) * sign > (body_half_width or 0.0) * 0.8 and p[H] > hip_h]
        if not candidates:
            return point
        return min(candidates, key=lambda p: (p - point).length)

    if body_half_width is not None:
        hand_l = clamp_to_arm(hand_l, +1)
        hand_r = clamp_to_arm(hand_r, -1)

    foot_band = band(0.0, 0.10)
    foot_l = side(foot_band, +1)
    shoulder_l = side(band(0.76, 0.86), +1)

    def at_height(frac, width=None):
        a, b = h_lo + h * (frac - 0.02), h_lo + h * (frac + 0.02)
        sel = [p for p in pts if a <= p[H] <= b]
        if width is not None:
            sel = [p for p in sel if abs(p[W] - width) < h * 0.12]
        return centroid(sel) if sel else Vector((centre_w, h_lo + h * frac, 0.0))

    # ---- ELBOW, THE ONE MARKER THAT MUST NOT COME FROM A HEIGHT BAND.
    #
    # The elbow is the midpoint of the shoulder-to-hand segment. On a T-posed character nothing about the
    # silhouette at 60% of height has anything to do with the arm, which is exactly what produced the
    # measured 0.3303 m error. Computing it from the two markers that ARE reliable makes the result
    # pose-independent: A-pose, T-pose and everything between give the same arm.
    arm_axis = hand_l - shoulder_l
    elbow_mid = shoulder_l + arm_axis * 0.5

    # Snap it to the mesh surface so it lands ON the arm rather than at the axis centre inside it. The
    # candidates are restricted to the MIDDLE of the segment (t 0.30..0.70), and that restriction is
    # load-bearing: an unqualified "nearest vertex within 0.12h of the axis" search selects a vertex at
    # t=1.00 - the HAND - because the hand is where the arm surface is closest to the axis. Measured, that
    # put the elbow marker on top of the hand marker. Bounding t to the mid-arm keeps the snap local to
    # where an elbow can actually be.
    nearest, nearest_d = None, None
    for p in pts:
        d, t = point_to_segment(p, shoulder_l, hand_l)
        if 0.30 <= t <= 0.70 and d < h * 0.12 and (nearest_d is None or d < nearest_d):
            nearest, nearest_d = p, d
    elbow = nearest if nearest is not None else elbow_mid

    elbow_off_axis, elbow_t = point_to_segment(elbow, shoulder_l, hand_l)
    elbow_axis_source = "mesh snap (mid-arm)" if nearest is not None else "computed midpoint"

    # ---- remaining joints, unchanged from the derivation that measured correct on the built rig
    knee_b = [p for p in pts if abs(p[H] - (h_lo + h * 0.24)) < h * 0.05
              and abs(p[W] - foot_l[W]) < h * 0.18]
    knee = centroid(knee_b) if knee_b else make(h_lo + h * 0.24, foot_l[W], 0.0)

    thigh_b = [p for p in pts if abs(p[H] - (h_lo + h * 0.42)) < h * 0.05
               and abs(p[W] - foot_l[W]) < h * 0.20]
    thigh = centroid(thigh_b) if thigh_b else make(h_lo + h * 0.42, foot_l[W], 0.0)

    foot = make(h_lo + h * 0.04, foot_l[W], foot_l[D])
    hand_tip = hand_l + (hand_l - shoulder_l).normalized() * (h * 0.06)

    fb = sorted(band(0.0, 0.10), key=lambda p: p[D])
    foot_tip = centroid(fb[-max(1, len(fb) // 5):]) if fb else foot

    torso_root = at_height(0.50)
    torso_neck = at_height(0.84)

    positions = {
        "root": make(h_lo + h * 0.50, centre_w, torso_root[D]),
        "neck": make(h_lo + h * 0.84, centre_w, torso_neck[D]),
        "chin": make(h_lo + h * 0.88, centre_w, torso_neck[D] - h * 0.02),
        "head_tip": make(h_hi, centre_w, torso_neck[D]),
        "shoulder": shoulder_l,
        "hand": hand_l,
        "hand_tip": hand_tip,
        "elbow": elbow,
        "foot": foot,
        "foot_tip": foot_tip,
        "thigh": thigh,
        "knee": knee,
    }
    roles = {"height": "XYZ"[H], "width": "XYZ"[W], "depth": "XYZ"[D]}
    diag = {"elbow_off_axis": elbow_off_axis, "elbow_t": elbow_t,
            "elbow_axis_source": elbow_axis_source,
            "elbow_midpoint": [round(v, 4) for v in elbow_mid],
            "arm_axis_len": arm_axis.length,
            "elbow_neighbours_within_0_09": sum(1 for p in pts if (p - elbow).length < 0.09)}
    return positions, (lo, hi, h, centre_w), roles, diag


def create_markers(positions):
    import bl_ext.user_default.auto_rig_pro.src.auto_rig_smart as smart
    created = []
    for name, pos in positions.items():
        smart._add_marker(name, bpy.context.scene.arp_smart_sym)
        obj = bpy.data.objects.get(name + "_loc")
        if obj is None:
            log("WARNING marker %r was not created by _add_marker" % name)
            continue
        obj.location = pos
        created.append(name)
    bpy.context.view_layer.update()
    return created


def activate(obj):
    if bpy.context.mode != "OBJECT":
        try:
            bpy.ops.object.mode_set(mode="OBJECT")
        except RuntimeError:
            pass
    try:
        bpy.ops.object.select_all(action="DESELECT")
    except RuntimeError:
        for o in bpy.context.view_layer.objects:
            if o.select_get():
                o.select_set(False)
    obj.hide_select = False
    obj.hide_viewport = False
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


def evaluated_points(obj):
    """World-space vertices with modifiers applied.

    The depsgraph is re-fetched per call. Reusing a captured one measures the previous state, which made
    every pose test in arp-rig-probe.py read as the rest deviation (its docstring, lines 74-91).
    """
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(deps)
    me = ev.to_mesh()
    try:
        return [ev.matrix_world @ v.co for v in me.vertices]
    finally:
        ev.to_mesh_clear()


def side_mass(obj):
    """Total weight per side. ARP names its chains `.l`/`.r`; the FBX prefix convention also counts."""
    left = right = 0.0
    for v in obj.data.vertices:
        for g in v.groups:
            if g.weight <= 1e-6:
                continue
            n = obj.vertex_groups[g.group].name.lower()
            if n.endswith(".l") or n.endswith("_l") or n.startswith("left"):
                left += g.weight
            elif n.endswith(".r") or n.endswith("_r") or n.startswith("right"):
                right += g.weight
    return left, right


def pose_deform(obj, rig, bone, degrees):
    """Pose one deform bone with its constraints muted and report what followed it.

    The mute is load-bearing: ARP's deform bones are driven by COPY_TRANSFORMS from the c_* controls, so
    a rotation set on the deform bone itself is silently discarded otherwise (arp-probe2.py:9-12). This
    is the pure skinning test of arp-limb-deform-check.py:100-123, including its rest-X side rule.
    """
    pb = rig.pose.bones.get(bone)
    if pb is None or obj.vertex_groups.get(bone) is None:
        return {"bone": bone, "skipped": "bone or vertex group missing"}
    gi = obj.vertex_groups[bone].index
    members = {i for i, v in enumerate(obj.data.vertices)
               if any(g.group == gi and g.weight > 1e-6 for g in v.groups)}
    saved = [(c, c.mute) for c in pb.constraints]
    saved_mode = pb.rotation_mode
    for c, _ in saved:
        c.mute = True
    try:
        rest = [obj.matrix_world @ v.co for v in obj.data.vertices]
        before = evaluated_points(obj)
        pb.rotation_mode = "XYZ"
        pb.rotation_euler = (0.0, 0.0, math.radians(degrees))
        after = evaluated_points(obj)
    finally:
        pb.matrix_basis = Matrix.Identity(4)
        pb.rotation_mode = saved_mode
        for c, mute in saved:
            c.mute = mute
        for other in rig.pose.bones:
            other.matrix_basis = Matrix.Identity(4)
        bpy.context.view_layer.update()

    deltas = [(a - b).length for a, b in zip(before, after)]
    moved = [i for i, d in enumerate(deltas) if d > MOVE_EPS]
    expect_left = bone.endswith(".l")
    # A cross-side bind shows up as a left bone moving right-side vertices (arp-limb-deform-check.py:120).
    wrong_side = [i for i in moved
                  if (rest[i].x > 0.02 and not expect_left) or (rest[i].x < -0.02 and expect_left)]
    length = (rig.data.bones[bone].tail_local - rig.data.bones[bone].head_local).length
    worst = max(deltas, default=0.0)
    driven = sum(1 for i in moved if i in members)
    return {"bone": bone, "degrees": degrees, "moved": len(moved),
            "group_verts": len(members),
            "coverage_pct": round((100.0 * driven / len(members)) if members else 0.0, 1),
            "worst": round(worst, 4), "wrong_side": len(wrong_side),
            "bone_length": round(length, 4),
            "reach_ratio": round(worst / length, 3) if length > 1e-6 else None}


def run(opts, rep):
    ensure_addon()
    if not bpy.data.filepath:
        raise SystemExit("no .blend loaded - pass the retopo file as a launch argument, not a flag")
    if opts.expect and os.path.basename(bpy.data.filepath).lower() != opts.expect.lower():
        raise SystemExit("expected %r but Blender has %r loaded"
                         % (opts.expect, os.path.basename(bpy.data.filepath)))
    log("opened file: %s (%d objects)" % (bpy.data.filepath, len(bpy.data.objects)))

    body = bpy.data.objects.get(opts.object) if opts.object else next(
        (o for o in bpy.data.objects if o.type == "MESH" and o.data.uv_layers), None)
    if body is None or body.type != "MESH":
        raise SystemExit("no mesh to rig (object=%r)" % opts.object)
    rep["target"] = {"object": body.name, "verts": len(body.data.vertices),
                     "uv_layers": [uv.name for uv in body.data.uv_layers],
                     "materials": [m.name if m else None for m in body.data.materials]}
    log("target %r verts=%d uv=%s mats=%s"
        % (body.name, len(body.data.vertices),
           [uv.name for uv in body.data.uv_layers],
           [m.name if m else None for m in body.data.materials]))

    # Clean riggable state WITHOUT touching UVs or materials - the point of having baked first.
    body.parent = None
    removed = [m.type for m in body.modifiers if m.type == "ARMATURE"]
    for m in list(body.modifiers):
        if m.type == "ARMATURE":
            body.modifiers.remove(m)
    if body.vertex_groups:
        body.vertex_groups.clear()
    body.matrix_world.identity()
    log("cleared armature modifiers=%s (UVs and materials untouched)" % removed)

    positions, geom, roles, diag = derive_marker_positions(body)
    lo, hi, h, cx = geom
    rep["axis_roles"] = roles
    log("axis roles %s   height=%.4f   body centre W=%.4f" % (roles, h, cx))

    log("marker positions (in ARP's detection space):")
    for name in sorted(positions):
        p = positions[name]
        idx = 1 if roles["height"] == "Y" else 2
        base = lo[1 if roles["height"] == "Y" else 2]
        frac = (p[idx] - base) / h if h else 0.0
        log("   %-10s pos=(%8.4f,%8.4f,%8.4f)  heightFrac=%.2f" % (name, p.x, p.y, p.z, frac))
    rep["markers"] = {k: [round(v, 4) for v in val] for k, val in positions.items()}

    # ---- the gate the previous seeding lacked. Report it, and refuse to rig if it fails: a wrong elbow
    # rebuilds the whole arm chain ~0.35 m off and the resulting bind cannot be fixed by weighting.
    log("elbow: %s, %.4f from the shoulder-hand axis (t=%.2f), %d mesh verts within 0.09"
        % (diag["elbow_axis_source"], diag["elbow_off_axis"], diag["elbow_t"],
           diag["elbow_neighbours_within_0_09"]))
    log("       arm axis length=%.4f  computed midpoint=%s"
        % (diag["arm_axis_len"], diag["elbow_midpoint"]))
    rep["elbow_check"] = {k: (round(v, 4) if isinstance(v, float) else v)
                          for k, v in diag.items() if k != "elbow_midpoint"}
    if diag["elbow_off_axis"] > ELBOW_AXIS_TOLERANCE:
        raise SystemExit("elbow marker is %.4f m off the arm axis (tolerance %.3f) - refusing to rig"
                         % (diag["elbow_off_axis"], ELBOW_AXIS_TOLERANCE))
    # The gate above cannot refuse the fallback: `elbow_mid` is built on the same axis, so it reads
    # 0.0000 off-axis by construction. The number that discriminated the recorded failure is mesh
    # support (0 vertices within 0.09 of the wrong elbow, 24 of the correct one), so gate that instead.
    if diag["elbow_neighbours_within_0_09"] < ELBOW_MIN_NEIGHBOURS:
        raise SystemExit("elbow marker has %d mesh vertices within 0.09 (need >= %d) - nothing supports "
                         "it; refusing to rig"
                         % (diag["elbow_neighbours_within_0_09"], ELBOW_MIN_NEIGHBOURS))

    scene = bpy.context.scene
    scene.arp_smart_type = "BODY"
    scene.arp_fingers_enable = True
    scene.arp_fingers_to_detect = 5
    scene.arp_smart_sym = True
    scene.arp_smart_overwrite = True
    scene.arp_smart_AI_is_installed = False
    scene.arp_engine_type = "UNITY"

    activate(body)

    def step(name, fn):
        entry = {"step": name}
        try:
            result = fn()
            entry["ok"] = True
            entry["result"] = str(result)
            log("STEP_OK   %-26s -> %s" % (name, result))
        except Exception as exc:  # noqa: BLE001
            entry["ok"] = False
            entry["error"] = "%s: %s" % (type(exc).__name__, exc)
            entry["trace"] = traceback.format_exc()
            log("STEP_FAIL %-26s -> %s: %s" % (name, type(exc).__name__, exc))
            print(entry["trace"], flush=True)
        rep.setdefault("steps", []).append(entry)
        return entry["ok"]

    with ui_context():
        if not step("id.get_selected_objects", lambda: bpy.ops.id.get_selected_objects()):
            return
        target_name = scene.arp_body_name
        detect = bpy.data.objects.get(target_name) or body
        rep["detect_target"] = detect.name
        log("detect target %r verts=%d" % (detect.name, len(detect.data.vertices)))
        created = create_markers(positions)
        log("markers created: %s" % created)
        rep["markers_created"] = created
        if not step("id.go_detect", lambda: bpy.ops.id.go_detect()):
            return

    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    rep["armatures_after_detect"] = [(o.name, len(o.data.bones)) for o in arms]
    log("armatures after detect: %s" % rep["armatures_after_detect"])
    if not arms:
        rep["error"] = "no armature created - detection did not complete"
        return

    # Where ARP actually put the limb chains. This is the check that would have caught the forearm
    # sitting 0.35 m below the arm, and it needs no binding to be meaningful.
    rig = arms[0]
    mw = rig.matrix_world
    watch = ("root.x", "spine_01.x", "shoulder.l", "arm.l", "forearm.l", "hand.l",
             "thigh.l", "leg.l", "foot.l")
    log("ARP limb chain after detection:")
    chain = {}
    for n in watch:
        b = rig.data.bones.get(n)
        if b is None:
            log("   %-12s MISSING" % n)
            continue
        head = mw @ b.head_local
        tail = mw @ b.tail_local
        chain[n] = {"head": [round(v, 4) for v in head], "tail": [round(v, 4) for v in tail],
                    "len": round((tail - head).length, 4)}
        log("   %-12s head=(%7.4f,%7.4f,%7.4f) tail=(%7.4f,%7.4f,%7.4f) len=%.4f"
            % (n, head.x, head.y, head.z, tail.x, tail.y, tail.z, (tail - head).length))
    rep["limb_chain"] = chain

    # Does the arm chain now sit at arm height? The failure signature is a forearm near foot height,
    # so the delta is tested, not just logged: the working rig measured 0.0419 m, the failure ~0.35 m low.
    hand_z = (mw @ rig.data.bones["hand.l"].head_local).z if rig.data.bones.get("hand.l") else None
    fore = rig.data.bones.get("forearm.l")
    if hand_z is not None and fore is not None:
        fore_mid_z = ((mw @ fore.head_local).z + (mw @ fore.tail_local).z) * 0.5
        arm_height_delta = abs(hand_z - fore_mid_z)
        log("arm-height check: hand z=%.4f  forearm mid z=%.4f  delta=%.4f (limit %.4f)"
            % (hand_z, fore_mid_z, arm_height_delta, h * ARM_HEIGHT_FRACTION))
        rep["arm_height_delta"] = round(arm_height_delta, 4)
        if arm_height_delta > h * ARM_HEIGHT_FRACTION:
            raise SystemExit("forearm mid is %.4f m from hand height (> %.0f%% of body height %.4f) - "
                             "the arm chain was not detected at arm height; refusing to rig"
                             % (arm_height_delta, 100.0 * ARM_HEIGHT_FRACTION, h))

    if opts.seed_only:
        log("--seed-only: stopping before match/bind")
        rep["ok"] = True
        return

    with ui_context():
        if not step("arp.match_to_rig", lambda: bpy.ops.arp.match_to_rig()):
            return
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    rig = arms[0]
    rep["deform_bones"] = len([b for b in rig.data.bones if b.use_deform])
    log("after match: %s (deform=%d)"
        % ([(o.name, len(o.data.bones)) for o in arms], rep["deform_bones"]))

    activate(body)
    with ui_context():
        try:
            bpy.ops.object.select_all(action="DESELECT")
        except RuntimeError:
            pass
        body.select_set(True)
        rig.select_set(True)
        bpy.context.view_layer.objects.active = rig
        if not step("arp.bind_to_rig", lambda: bpy.ops.arp.bind_to_rig()):
            return

    bounded = bpy.data.objects.get(body.name) or body
    groups = [g.name for g in bounded.vertex_groups]
    weighted = sum(1 for v in bounded.data.vertices if any(g.weight > 1e-6 for g in v.groups))
    rep["after"] = {
        "object": bounded.name, "verts": len(bounded.data.vertices),
        "vertex_groups": len(groups), "weighted_verts": weighted,
        "uv_layers": [uv.name for uv in bounded.data.uv_layers],
        "materials": [m.name if m else None for m in bounded.data.materials],
        "modifiers": [(m.type, getattr(getattr(m, "object", None), "name", None))
                      for m in bounded.modifiers],
        "parent": bounded.parent.name if bounded.parent else None,
    }
    log("after bind: %r groups=%d weighted=%d/%d uv=%s mats=%s"
        % (bounded.name, len(groups), weighted, len(bounded.data.vertices),
           rep["after"]["uv_layers"], rep["after"]["materials"]))

    # ---- rest gate. The previous script scored `ok` as (weighted>0 and groups>0), which is true for a
    # rig bound entirely to the wrong bones. Rest deviation alone is no better: with the pose cleared the
    # armature modifier evaluates to identity whatever owns the vertices. The moving gates below test it.
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = bounded.evaluated_get(deps)
    me = ev.to_mesh()
    try:
        posed = [ev.matrix_world @ v.co for v in me.vertices]
    finally:
        ev.to_mesh_clear()
    rest = [bounded.matrix_world @ v.co for v in bounded.data.vertices]
    devs = [((a - b).length) for a, b in zip(rest, posed)]
    rest_dev = max(devs)
    n_moved = sum(1 for d in devs if d > 0.005)
    height = max(p.z for p in rest) - min(p.z for p in rest)
    pct = (100.0 * rest_dev / height) if height else 0.0
    log("REST deviation = %.6f m  (%.3f%% of height %.4f)  over %d/%d verts"
        % (rest_dev, pct, height, n_moved, len(rest)))
    rep["rest_deviation"] = round(rest_dev, 6)
    rep["rest_deviation_pct_height"] = round(pct, 4)
    rep["rest_moved_count"] = n_moved

    # ---- side balance. A one-sided bind still moves a vertex or two on the weak side, so a moved count
    # cannot see it; the weight mass per side can. 2.0 is the limit both sibling riggers use
    # (rig_transfer_weights.py:41, arp-rig-probe.py:394), and the ARP rig measured 1.009.
    left, right = side_mass(bounded)
    side_ratio = max(left, right) / max(min(left, right), 1e-6)
    side_balanced = (left + right) > 0 and side_ratio <= MAX_SIDE_RATIO
    log("side mass left=%.1f right=%.1f balance=max/min=%.2f %s (must be <= %.1f)"
        % (left, right, side_ratio, "ok" if side_balanced else "ONE-SIDED", MAX_SIDE_RATIO))
    rep["side_mass"] = {"left": round(left, 1), "right": round(right, 1),
                        "side_ratio": round(side_ratio, 3), "side_balanced": side_balanced}

    # ---- the deform gate. Pose one ARP deform bone per limb (constraints muted, or ARP discards the
    # rotation), then require it to move its own weighted vertices, none of them on the other side of the
    # body, and the displacement to stay within the bone's reach. A bind to the wrong bones fails these
    # gates where rest deviation cannot; they are the sibling riggers' measures, not new ones.
    deform = {}
    for bone, degrees in POSE_TESTS:
        res = pose_deform(bounded, rig, bone, degrees)
        deform[bone] = res
        if "skipped" in res:
            log("deform test %-18s SKIPPED (%s)" % (bone, res["skipped"]))
            continue
        log("deform test %-18s %.0fdeg moved=%d (%.0f%% of %d group verts) worst=%.4f reach=%.2fx "
            "wrongSide=%d"
            % (bone, degrees, res["moved"], res["coverage_pct"], res["group_verts"], res["worst"],
               res["reach_ratio"] or 0.0, res["wrong_side"]))
    rep["deform_tests"] = deform
    deform_ok = bool(deform) and all(
        ("skipped" not in t and t["moved"] > 0
         and t["coverage_pct"] >= MIN_GROUP_COVERAGE_PCT
         and t["wrong_side"] == 0
         and (t["reach_ratio"] or 0.0) < MAX_REACH_RATIO)
        for t in deform.values())

    rep["ok"] = (weighted > 0 and len(groups) > 0 and rest_dev < 0.01
                 and side_balanced and deform_ok)
    log("BIND_CHECK rest_dev=%.6f (<0.01) side_balance=%.2f (<=%.1f) deform=%s"
        % (rest_dev, side_ratio, MAX_SIDE_RATIO, "ok" if deform_ok else "**FAILED**"))
    log("BOUND %r -> %r bones=%d groups=%d weighted=%d/%d"
        % (bounded.name, rig.name, len(rig.data.bones), len(groups), weighted,
           len(bounded.data.vertices)))


def run_and_report():
    opts = STATE["opts"]
    rep = STATE["report"]
    try:
        run(opts, rep)
    except Exception:  # noqa: BLE001
        rep["fatal"] = traceback.format_exc()
        log("FATAL\n" + rep["fatal"])

    try:
        if rep.get("after") or opts.seed_only:
            bpy.ops.wm.save_as_mainfile(filepath=opts.output)
            log("saved %s" % opts.output)
    except Exception as exc:  # noqa: BLE001
        log("SAVE FAILED %s: %s" % (type(exc).__name__, exc))

    path = opts.report or (os.path.splitext(opts.output)[0] + ".arpskel.json")
    try:
        with open(path, "w", encoding="utf-8") as fh:
            json.dump(rep, fh, indent=2)
        log("report: %s" % path)
    except Exception as exc:  # noqa: BLE001
        log("REPORT FAILED for %r: %s: %s" % (path, type(exc).__name__, exc))

    log("DONE_ARPSKEL ok=%s" % rep.get("ok"))
    if opts.keep_open and not bpy.app.background:
        log("--keep-open: leaving Blender open; result saved to %s" % opts.output)
        return
    bpy.ops.wm.quit_blender()


def main():
    STATE["opts"] = parse_args()
    log("Blender %s (GUI mode required by ARP)" % bpy.app.version_string)
    if bpy.app.background:
        run_and_report()
    else:
        bpy.app.timers.register(run_and_report, first_interval=0.5)


main()
