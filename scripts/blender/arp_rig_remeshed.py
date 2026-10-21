"""Auto-Rig Pro on an already-retopologised mesh, from a .blend.

WHY THIS IS A SEPARATE SCRIPT from arp_rig_nurse.py. That one started from the raw Nurse_Zombie.fbx and
had to strip the original 24-bone armature, its modifier and its vertex groups. Here the input is a
Quad Remesher output that already has clean quad topology, a Smart-UV-Projected layout and baked
textures that MUST SURVIVE - so nothing is stripped and the material is left untouched.

The three constraints established earlier still hold and are not re-derived here:
  * GUI mode is required - ARP's Smart entry points need a real area/region context, and a timer
    callback has neither until the window is up.
  * The body markers do not exist until something creates them, and _auto_detect ray-casts outward
    from hand_loc, so they are seeded here from measured geometry.
  * Markers must be seeded in the space ARP detects in, which for an FBX-derived mesh is its OWN space
    (Y = height), not Blender world space.

Usage (GUI mode is automatic - this defers itself one tick and quits unless --keep-open):

    blender --factory-startup <file.blend> --python arp_rig_remeshed.py -- ^
        [--object NAME] --output <out.blend> [--keep-open] [--report PATH]

THE INPUT .blend IS A LAUNCH ARGUMENT, not a --input flag, and that is deliberate. ARP needs GUI mode,
so this script runs from a timer, and `bpy.ops.wm.open_mainfile` inside a timer callback is UNSAFE -
measured twice: it stalled the bake script for nine minutes, and here it produced
"Error: EXCEPTION_ACCESS_VIOLATION ... Module: blender.exe". Handing the file to Blender on the command
line loads it before any script runs, which sidesteps the whole class of failure. The script asserts it
was given the right file instead of opening it.
"""
import argparse
import contextlib
import json
import os
import sys
import traceback
from mathutils import Vector

import bpy

STATE = {"phase": "init", "report": {}, "started": 0.0}


def log(message):
    print("[arp-rig] %s" % message, flush=True)
    sys.stdout.flush()


def parse_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="arp_rig_remeshed")
    parser.add_argument("--object", default=None)
    parser.add_argument("--output", required=True)
    parser.add_argument("--keep-open", action="store_true")
    parser.add_argument("--expect", default=None,
                        help="filename the .blend argument should have; asserted when given")
    parser.add_argument("--report", default=None)
    return parser.parse_args(args)


@contextlib.contextmanager
def ui_context():
    """A context carrying window/screen/area/region; ARP's wrappers need all of them."""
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


def derive_marker_positions(body):
    """Seed ARP's markers from measured geometry, in the space ARP detects in.

    Axes are identified by measurement - tallest span is height, narrowest is depth - rather than
    assumed, because ARP detects on a working copy in the mesh's own space, which for an FBX-derived
    character is Y-up while the same object's world bounds are Z-up. Every marker is a cross-section
    centroid of real vertices; seed accuracy matters because _auto_detect ray-casts outward from them.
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

    # ---- hands. THIS IS THE PART THAT MATTERS, and the naive version is wrong.
    #
    # MEASURED FAILURE: taking the widest X over a mid-body band (40-72% of height) picks the SKIRT on an
    # A-posed character, not the hand - this mesh is widest at x=0.882 in that band while the actual hand
    # sits nearer x=0.55. Feeding ARP that marker made it detect an arm chain running DOWN through the
    # body: arm.l tail (-0.195, 0.114, 0.313), forearm.l tail (0.165, 0.008, -0.127), and the finger
    # bones landed on the FEET (c_index3.l head z = -0.923). The bind then stretched animated vertices up
    # to 122x and no amount of weight painting could fix it.
    #
    # The hand is found instead from the arm's own geometry: sample the band at SHOULDER height (where a
    # limb is unambiguous), walk outward from the body centre, and take the last point before a sustained
    # gap. That gap is the armpit-to-arm boundary and it exists whatever the pose.
    shoulder_band = band(0.74, 0.84)
    srt_w = sorted(shoulder_band, key=lambda p: abs(p[W] - centre_w))
    body_half_width = None
    if srt_w:
        # Body half-width = where the dense torso mass ends. Use a percentile of |W| in this band so a
        # single outstretched vertex cannot define it.
        widths = sorted(abs(p[W] - centre_w) for p in shoulder_band)
        body_half_width = widths[int(len(widths) * 0.60)]
    arm_band = [p for p in shoulder_band if abs(p[W] - centre_w) > body_half_width] \
        if body_half_width is not None else []

    if arm_band:
        hand_l = side(arm_band, +1)
        hand_r = side(arm_band, -1)
    else:
        # Fallback: outermost of the upper band, which at shoulder height is still arm.
        hand_l = side(band(0.70, 0.86), +1)
        hand_r = side(band(0.70, 0.86), -1)

    # Rid the seed of any vertex that is really skirt or leg: a hand is up beside the body, not below it.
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

    # ---- feet: outermost points of the bottom band
    foot_band = band(0.0, 0.10)
    foot_l = side(foot_band, +1)

    # ---- shoulders: outermost of the band just under the neck
    shoulder_l = side(band(0.76, 0.86), +1)

    def at_height(frac, width=None):
        a, b = h_lo + h * (frac - 0.02), h_lo + h * (frac + 0.02)
        sel = [p for p in pts if a <= p[H] <= b]
        if width is not None:
            sel = [p for p in sel if abs(p[W] - width) < h * 0.12]
        return centroid(sel) if sel else Vector((centre_w, h_lo + h * frac, 0.0))

    def make(hpos, wpos, dpos):
        v = [0.0, 0.0, 0.0]
        v[H], v[W], v[D] = hpos, wpos, dpos
        return Vector(v)

    torso_root = at_height(0.50)
    torso_neck = at_height(0.84)

    elbow_h = h_lo + h * 0.60
    eb = [p for p in pts if abs(p[H] - elbow_h) < h * 0.05 and abs(p[W] - hand_l[W]) < h * 0.18]
    elbow = centroid(eb) if eb else make(elbow_h, (shoulder_l[W] + hand_l[W]) * 0.5, 0.0)

    knee_h = h_lo + h * 0.24
    kb = [p for p in pts if abs(p[H] - knee_h) < h * 0.05 and abs(p[W] - foot_l[W]) < h * 0.18]
    knee = centroid(kb) if kb else make(knee_h, foot_l[W], 0.0)

    thigh_h = h_lo + h * 0.42
    tb = [p for p in pts if abs(p[H] - thigh_h) < h * 0.05 and abs(p[W] - foot_l[W]) < h * 0.20]
    thigh = centroid(tb) if tb else make(thigh_h, foot_l[W], 0.0)

    foot = make(h_lo + h * 0.04, foot_l[W], foot_l[D])
    hand_tip = hand_l + (hand_l - shoulder_l).normalized() * (h * 0.06)

    fb = sorted(band(0.0, 0.10), key=lambda p: p[D])
    foot_tip = centroid(fb[-max(1, len(fb) // 5):]) if fb else foot

    positions = {
        "root": make(h_lo + h * 0.50, centre_w, torso_root[D]),
        "neck": make(h_lo + h * 0.84, centre_w, torso_neck[D]),
        "chin": make(h_lo + h * 0.88, centre_w, torso_neck[D] - h * 0.02),
        "head_tip": make(h_hi, centre_w, torso_neck[D]),
        "shoulder": shoulder_l,
        "hand": hand_l,
        "hand_tip": hand_tip,
        "foot": foot,
        "foot_tip": foot_tip,
        "thigh": thigh,
        "knee": knee,
        "elbow": elbow,
    }
    roles = {"height": "XYZ"[H], "width": "XYZ"[W], "depth": "XYZ"[D]}
    return positions, (lo, hi, h, centre_w), roles


def create_markers(positions):
    import bl_ext.user_default.auto_rig_pro.src.auto_rig_smart as smart
    created = []
    for name, pos in positions.items():
        smart._add_marker(name, bpy.context.scene.arp_smart_sym)
        obj = bpy.data.objects.get(name + "_loc")
        if obj:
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


def run():
    opts = STATE["opts"]
    STATE["started"] = 0
    ensure_addon()

    # The scene is already loaded from the command line - see the module docstring for why opening it
    # here would crash. Verify rather than assume, so a wrong file fails loudly instead of rigging
    # something unexpected.
    log("opened file: %s (%d objects)" % (bpy.data.filepath, len(bpy.data.objects)))
    if not bpy.data.filepath:
        raise SystemExit("no .blend loaded - pass the file as a launch argument, not a flag")
    if opts.expect and os.path.basename(bpy.data.filepath).lower() != opts.expect.lower():
        raise SystemExit("expected %r but Blender has %r loaded"
                         % (opts.expect, os.path.basename(bpy.data.filepath)))

    body = bpy.data.objects.get(opts.object) if opts.object else next(
        (o for o in bpy.data.objects if o.type == "MESH"), None)
    if body is None or body.type != "MESH":
        raise SystemExit("no mesh to rig (object=%r)" % opts.object)

    before = {
        "object": body.name,
        "verts": len(body.data.vertices),
        "polys": len(body.data.polygons),
        "uv_layers": [uv.name for uv in body.data.uv_layers],
        "materials": [m.name if m else None for m in body.data.materials],
        "existing_armatures": [o.name for o in bpy.data.objects if o.type == "ARMATURE"],
    }
    STATE["report"]["before"] = before
    log("target %r verts=%d polys=%d uv=%s mats=%s"
        % (body.name, before["verts"], before["polys"], before["uv_layers"], before["materials"]))

    # Bring the mesh to a clean riggable state WITHOUT touching UVs or materials - those are the whole
    # point of having retopologised and baked first.
    if bpy.context.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    body.parent = None
    removed_mods = [m.type for m in body.modifiers if m.type == "ARMATURE"]
    for m in list(body.modifiers):
        if m.type == "ARMATURE":
            body.modifiers.remove(m)
    had_groups = len(body.vertex_groups)
    if had_groups:
        body.vertex_groups.clear()
    body.matrix_world.identity()
    log("cleared armature modifiers=%s vertex_groups=%d (UVs and materials untouched)"
        % (removed_mods, had_groups))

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
        STATE["report"].setdefault("steps", []).append(entry)
        return entry["ok"]

    with ui_context():
        if not step("id.get_selected_objects", lambda: bpy.ops.id.get_selected_objects()):
            return
        target_name = scene.arp_body_name
        detect = bpy.data.objects.get(target_name) or body
        STATE["report"]["detect_target"] = detect.name
        STATE["report"]["verts_after_prep"] = len(detect.data.vertices)
        log("detect target %r verts=%d" % (detect.name, len(detect.data.vertices)))

        positions, geom, roles = derive_marker_positions(detect)
        STATE["report"]["axis_roles"] = roles
        lo, hi, h, cx = geom
        log("axis roles %s   height=%.4f   body centre W=%.4f" % (roles, h, cx))

        # Print the seeds. A wrong hand marker is what produced an arm chain running down to the feet and
        # a bind that stretched animated vertices 122x, and it was invisible without this.
        log("marker seeds (in ARP's detection space):")
        for name in sorted(positions):
            p = positions[name]
            frac = (p[1 if roles["height"] == "Y" else 2] - lo[1 if roles["height"] == "Y" else 2]) / h if h else 0.0
            log("   %-10s pos=(%8.4f,%8.4f,%8.4f)  heightFrac=%.2f"
                % (name, p.x, p.y, p.z, frac))
        STATE["report"]["marker_seeds"] = {k: [round(v, 4) for v in val]
                                           for k, val in positions.items()}

        created = create_markers(positions)
        log("markers created: %s" % created)
        STATE["report"]["markers"] = created

        if not step("id.go_detect", lambda: bpy.ops.id.go_detect()):
            return

    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    STATE["report"]["armatures_after_detect"] = [(o.name, len(o.data.bones)) for o in arms]
    log("armatures after detect: %s" % STATE["report"]["armatures_after_detect"])
    if not arms:
        STATE["report"]["error"] = "no armature created - detection did not complete"
        return

    with ui_context():
        if not step("arp.match_to_rig", lambda: bpy.ops.arp.match_to_rig()):
            return

    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    rig = arms[0]
    STATE["report"]["armatures_after_match"] = [(o.name, len(o.data.bones)) for o in arms]
    STATE["report"]["deform_bones"] = len([b for b in rig.data.bones if b.use_deform])
    log("armatures after match: %s (deform=%d)"
        % (STATE["report"]["armatures_after_match"], STATE["report"]["deform_bones"]))

    # arp.bind_to_rig requires the ARMATURE active, with meshes selected first.
    activate(body)
    with ui_context():
        try:
            bpy.ops.object.select_all(action="DESELECT")
        except RuntimeError:
            pass
        body.select_set(True)
        rig.select_set(True)
        bpy.context.view_layer.objects.active = rig
        log("bind: active=%r selected=%s"
            % (bpy.context.active_object.name, [o.name for o in bpy.context.selected_objects]))
        if not step("arp.bind_to_rig", lambda: bpy.ops.arp.bind_to_rig()):
            return

    bounded = bpy.data.objects.get(body.name) or body
    groups = [g.name for g in bounded.vertex_groups]
    weighted = sum(1 for v in bounded.data.vertices if any(g.weight > 1e-6 for g in v.groups))
    STATE["report"]["after"] = {
        "object": bounded.name,
        "verts": len(bounded.data.vertices),
        "polys": len(bounded.data.polygons),
        "vertex_groups": len(groups),
        "vertex_groups_sample": groups[:40],
        "weighted_verts": weighted,
        "uv_layers": [uv.name for uv in bounded.data.uv_layers],
        "materials": [m.name if m else None for m in bounded.data.materials],
        "modifiers": [(m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
                      for m in bounded.modifiers],
        "parent": bounded.parent.name if bounded.parent else None,
    }
    log("after bind: %r groups=%d weighted=%d/%d uv=%s mats=%s"
        % (bounded.name, len(groups), weighted, len(bounded.data.vertices),
           STATE["report"]["after"]["uv_layers"], STATE["report"]["after"]["materials"]))
    STATE["report"]["ok"] = weighted > 0 and len(groups) > 0


def run_and_report():
    opts = STATE["opts"]
    try:
        run()
    except Exception:  # noqa: BLE001
        STATE["report"]["fatal"] = traceback.format_exc()
        log("FATAL\n" + STATE["report"]["fatal"])

    try:
        if STATE["report"].get("after"):
            bpy.ops.wm.save_as_mainfile(filepath=opts.output)
            log("saved %s" % opts.output)
    except Exception as exc:  # noqa: BLE001
        log("SAVE FAILED %s: %s" % (type(exc).__name__, exc))

    report_path = opts.report or (os.path.splitext(opts.output)[0] + ".arp.json")
    try:
        with open(report_path, "w", encoding="utf-8") as handle:
            json.dump(STATE["report"], handle, indent=2)
        log("report: %s" % report_path)
    except Exception as exc:  # noqa: BLE001
        log("REPORT FAILED: %s" % exc)

    log("DONE_RIG ok=%s" % STATE["report"].get("ok"))
    if opts.keep_open and not bpy.app.background:
        target = bpy.data.objects.get((STATE["report"].get("after") or {}).get("object", ""))
        if target is not None:
            activate(target)
            log("SELECTED %r" % target.name)
        log("--keep-open: leaving Blender open. Result already saved to %s" % opts.output)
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
