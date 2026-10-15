"""Rig the nurse with Auto-Rig Pro (headless-driven, GUI context).

WHY THIS SCRIPT IS SHAPED LIKE THIS - three constraints were measured, not assumed:

1. ARP's Smart entry points need a real area/region context. Under --background
   bpy.context.area is None and every wrapper dies on "'NoneType' object has no attribute 'spaces'";
   a temp_override carrying a borrowed area fails view_axis's poll. So this runs Blender in GUI mode
   and defers work to a timer, when the window's own VIEW_3D area and WINDOW region are live.

2. The body markers do not exist until something creates them. _auto_detect ray-casts outward from
   hand_loc, so with no markers it failed on "'NoneType' object has no attribute 'location'". The
   markers below are seeds, positioned from measured mesh geometry; detection refines them.

3. read_factory_settings cannot be used once the GUI event loop is running - it leaves no active
   object and the next operator poll fails. The scene is emptied through the data API instead.

Outputs: artifacts/arp-rig/nurse-rigged.blend and nurse-rig.json. The source files are never written.
"""
import bpy
import contextlib
import json
import math
import os
import sys
import traceback
from mathutils import Vector

FBX = r"A:\Zombera\Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx"
OUT_DIR = r"A:\Zombera\artifacts\arp-rig"
OUT_BLEND = os.path.join(OUT_DIR, "nurse-rigged.blend")
REPORT = os.path.join(OUT_DIR, "nurse-rig.json")

os.makedirs(OUT_DIR, exist_ok=True)

report = {"steps": [], "markers": {}, "ok": False}
log = []


def say(text):
    log.append(text)
    # Flush explicitly: in GUI mode stdout goes to a file and an unflushed buffer is lost if
    # Blender exits abnormally.
    print(text, flush=True)
    sys.stdout.flush()


class _SuppressProgress:
    """Swallow ARP's per-vertex progress chatter.

    Binding prints a running "Verts NN%" line per vertex - tens of thousands of lines that bury the
    actual result. Only those lines are filtered; everything else still reaches stdout.
    """

    def __init__(self, stream):
        self._stream = stream

    def write(self, text):
        stripped = text.strip()
        if stripped.startswith("Verts ") and stripped.endswith("%"):
            return len(text)
        return self._stream.write(text)

    def flush(self):
        self._stream.flush()

    def __getattr__(self, name):
        return getattr(self._stream, name)


def step(name, fn):
    """Run one ARP step, recording success or the exact exception."""
    entry = {"step": name}
    try:
        result = fn()
        entry["ok"] = True
        entry["result"] = str(result)
        say("STEP_OK   %-28s -> %s" % (name, result))
    except Exception as exc:  # noqa: BLE001
        entry["ok"] = False
        entry["error"] = "%s: %s" % (type(exc).__name__, exc)
        entry["trace"] = traceback.format_exc()
        say("STEP_FAIL %-28s -> %s: %s" % (name, type(exc).__name__, exc))
        print(entry["trace"], flush=True)
    report["steps"].append(entry)
    return entry["ok"]


@contextlib.contextmanager
def view3d_context():
    """Enter a context whose AREA is a real, initialised VIEW_3D area with a WINDOW region."""
    window = bpy.context.window
    screen = window.screen
    area = next((a for a in screen.areas if a.type == "VIEW_3D"), None)
    if area is None:
        raise RuntimeError("no VIEW_3D area available")
    region = next((r for r in area.regions if r.type == "WINDOW"), None) or area.regions[0]
    with bpy.context.temp_override(window=window, screen=screen, area=area, region=region):
        yield


def clear_scene():
    """Empty the scene through the data API (read_factory_settings breaks a live GUI context)."""
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for coll in list(bpy.data.collections):
        bpy.data.collections.remove(coll)


def mesh_bounds(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi, pts


def derive_marker_positions(body):
    """Seed the ARP markers from measured geometry, in the space ARP detects in.

    MEASURED, and the reason the first attempt put markers in the wrong place: ARP's prep builds
    "body_temp" in the FBX's OWN space, not Blender world space. For Nurse_Zombie.fbx that is
    Y = height (0..170, i.e. centimetres), X = width (-80..+80), Z = depth (-14.6..+14.6). Blender
    world space for the same mesh is Z-up metres, so any position derived there lands nowhere near
    the anatomy.

    Axes are therefore identified by measurement (tallest span = height, narrowest = depth) rather
    than assumed, and every marker is a cross-section CENTROID of real vertices. Seed accuracy
    matters because _auto_detect ray-casts outward from these points.
    """
    lo, hi, pts = mesh_bounds(body)
    size = [hi[i] - lo[i] for i in range(3)]
    order = sorted(range(3), key=lambda i: size[i], reverse=True)
    H, W, D = order[0], order[1], order[2]

    h_lo, h_hi = lo[H], hi[H]
    h = h_hi - h_lo
    centre_w = (lo[W] + hi[W]) * 0.5

    def band(frac0, frac1):
        z0, z1 = h_lo + h * frac0, h_lo + h * frac1
        return [p for p in pts if z0 <= p[H] <= z1]

    def centroid(points):
        n = len(points)
        return Vector((sum(p.x for p in points) / n,
                       sum(p.y for p in points) / n,
                       sum(p.z for p in points) / n))

    def side_centroid(points, side):
        """Centroid of the outermost quarter on one side of the width axis."""
        if not points:
            return Vector((0.0, 0.0, 0.0))
        srt = sorted(points, key=lambda p: p[W])
        k = max(1, len(srt) // 4)
        return centroid(srt[:k] if side < 0 else srt[-k:])

    def closest_to(points, ref):
        return centroid([min(points, key=lambda p: (p - ref).length)]) if points else ref

    # ---- hands: the extreme width points of the arm band (this model is A-posed, arms angled down)
    arm_band = band(0.40, 0.72)
    hand_l = side_centroid(arm_band, +1)
    hand_r = side_centroid(arm_band, -1)

    # ---- feet: outermost points of the bottom band
    foot_band = band(0.0, 0.10)
    foot_l = side_centroid(foot_band, +1)

    # ---- shoulders: outermost of the band just under the neck
    shoulder_band = band(0.76, 0.86)
    shoulder_l = side_centroid(shoulder_band, +1)

    # ---- torso landmarks: cross-section centroids of a narrow band at each height
    def at_height(frac, width=None):
        z0, z1 = h_lo + h * (frac - 0.02), h_lo + h * (frac + 0.02)
        sel = [p for p in pts if z0 <= p[H] <= z1]
        if width is not None:
            sel = [p for p in sel if abs(p[W] - width) < h * 0.12]
        return centroid(sel) if sel else Vector((centre_w, h_lo + h * frac, 0.0))

    def make(hpos, wpos, dpos):
        """Assemble a vector from per-axis values."""
        v = [0.0, 0.0, 0.0]
        v[H], v[W], v[D] = hpos, wpos, dpos
        return Vector(v)

    torso_root = at_height(0.50)
    torso_neck = at_height(0.84)

    # Arm mid-point (elbow) and knee: centre of the limb, found near the hand's / foot's width.
    elbow_h = h_lo + h * 0.60
    elbow_band = [p for p in pts if abs(p[H] - elbow_h) < h * 0.05
                  and abs(p[W] - hand_l[W]) < h * 0.18]
    elbow = centroid(elbow_band) if elbow_band else make(elbow_h, (shoulder_l[W] + hand_l[W]) * 0.5, 0.0)

    knee_h = h_lo + h * 0.24
    leg_band = [p for p in pts if abs(p[H] - knee_h) < h * 0.05
                and abs(p[W] - foot_l[W]) < h * 0.18]
    leg = centroid(leg_band) if leg_band else make(knee_h, foot_l[W], 0.0)

    thigh_h = h_lo + h * 0.42
    thigh_band = [p for p in pts if abs(p[H] - thigh_h) < h * 0.05
                  and abs(p[W] - foot_l[W]) < h * 0.20]
    thigh = centroid(thigh_band) if thigh_band else make(thigh_h, foot_l[W], 0.0)

    # Ankle, not sole: a marker on the sole makes foot detection ambiguous.
    foot = make(h_lo + h * 0.04, foot_l[W], foot_l[D])

    # Hand tip extends past the wrist along the limb's outward direction.
    hand_tip = hand_l + (hand_l - shoulder_l).normalized() * (h * 0.06)
    # Foot tip is the forward-most point of the bottom band.
    foot_band_sorted = sorted(foot_band, key=lambda p: p[D])
    the_foot_band = foot_band_sorted[-max(1, len(foot_band_sorted) // 5):]
    foot_tip = centroid(the_foot_band) if the_foot_band else foot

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
        "knee": leg,
        "elbow": elbow,
    }
    roles = {"height": "XYZ"[H], "width": "XYZ"[W], "depth": "XYZ"[D]}
    return positions, (lo, hi, h, centre_w), roles


def create_markers(positions):
    """Create every marker _auto_detect depends on.

    _add_marker also builds the mirrored '*_loc_sym' twin (with a COPY_LOCATION constraint and an
    X-limit) for bilateral parts, so creating the left-side marker is enough to get both.
    """
    import bl_ext.user_default.auto_rig_pro.src.auto_rig_smart as smart

    created = []
    for name, pos in positions.items():
        smart._add_marker(name, bpy.context.scene.arp_smart_sym)
        obj = bpy.data.objects.get(name + "_loc")
        if obj:
            obj.location = pos
            created.append(name)
            report["markers"][name] = tuple(round(v, 4) for v in pos)
    bpy.context.view_layer.update()
    return created


def run():
    # ---------------------------------------------------------------- clean + import
    clear_scene()
    with view3d_context():
        bpy.ops.import_scene.fbx(filepath=FBX)

    import addon_utils

    addon_utils.enable("bl_ext.user_default.auto_rig_pro", default_set=True, persistent=True)
    import bl_ext.user_default.auto_rig_pro.src.auto_rig_smart as smart
    say("ARP enabled; go_detect=%s" % smart.ARP_OT_go_detect.bl_idname)

    src_mesh = next(o for o in bpy.data.objects if o.type == "MESH")
    src_arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    say("imported mesh=%r verts=%d" % (src_mesh.name, len(src_mesh.data.vertices)))

    # ---------------------------------------------------------------- isolate a clean body
    # ARP rigs from scratch: drop the original armature, its modifier, its groups and any parenting.
    body = src_mesh.copy()
    body.data = src_mesh.data.copy()
    body.name = "Nurse"
    bpy.context.scene.collection.objects.link(body)
    bpy.data.objects.remove(src_mesh, do_unlink=True)
    if src_arm:
        bpy.data.objects.remove(src_arm, do_unlink=True)
    body.parent = None
    for mod in list(body.modifiers):
        body.modifiers.remove(mod)
    body.vertex_groups.clear()
    body.matrix_world.identity()

    verts_before = len(body.data.vertices)
    report["verts_before"] = verts_before
    say("body ready: verts=%d groups=%d mods=%d"
        % (len(body.data.vertices), len(body.vertex_groups), len(body.modifiers)))

    def activate(obj):
        """Make obj active with a valid object-mode context.

        Measured: after arp.match_to_rig the context can be left without an active object, and both
        bpy.ops.object.select_all and mode_set then fail their poll. Forcing OBJECT mode first (and
        retrying once) is what makes the following step reliable.
        """
        if bpy.context.mode != "OBJECT":
            try:
                bpy.ops.object.mode_set(mode="OBJECT")
            except RuntimeError:
                pass
        try:
            bpy.ops.object.select_all(action="DESELECT")
        except RuntimeError:
            view_layer = bpy.context.view_layer
            for o in view_layer.objects:
                if o.select_get():
                    o.select_set(False)
        obj.hide_select = False
        obj.hide_viewport = False
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj

    activate(body)

    scene = bpy.context.scene
    scene.arp_smart_type = "BODY"
    scene.arp_fingers_enable = True
    scene.arp_fingers_to_detect = 5
    scene.arp_smart_sym = True
    scene.arp_smart_overwrite = True
    scene.arp_smart_AI_is_installed = False
    scene.arp_engine_type = "UNITY"
    say("settings type=%s fingers=%s sym=%s overwrite=%s engine=%s"
        % (scene.arp_smart_type, scene.arp_fingers_enable, scene.arp_smart_sym,
           scene.arp_smart_overwrite, scene.arp_engine_type))

    with view3d_context():
        if not step("id.get_selected_objects", lambda: bpy.ops.id.get_selected_objects()):
            return
        report["verts_after_prep"] = len(body.data.vertices)
        report["body_name"] = scene.arp_body_name
        say("verts %d -> %d after ARP prep" % (verts_before, len(body.data.vertices)))

        # Markers are seeded AFTER the prep step, because that is where ARP applies transforms and
        # merges doubles - positions computed before it would be in a stale space. ARP also renames
        # the object it detects on (measured: "body_temp"), so seed from the object it points at.
        detect_target = bpy.data.objects.get(scene.arp_body_name) or body
        report["detect_target"] = detect_target.name
        say("detect target: %r verts=%d" % (detect_target.name, len(detect_target.data.vertices)))
        positions, geom, roles = derive_marker_positions(detect_target)
        lo, hi, h, cx = geom
        report["geom"] = {"lo": [round(v, 4) for v in lo], "hi": [round(v, 4) for v in hi],
                          "height": round(h, 4), "centre_x": round(cx, 4)}
        report["axis_roles"] = roles
        say("axis roles: %s  height=%.2f" % (roles, h))
        created = create_markers(positions)
        say("markers created: %s" % created)

        if not step("id.go_detect", lambda: bpy.ops.id.go_detect()):
            return

    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    report["armatures_after_detect"] = [(o.name, len(o.data.bones)) for o in arms]
    say("armatures after detect: %s" % report["armatures_after_detect"])
    if not arms:
        say("NO ARMATURE WAS CREATED - detection did not complete")
        return

    with view3d_context():
        if not step("arp.match_to_rig", lambda: bpy.ops.arp.match_to_rig()):
            return

    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    report["armatures_after_match"] = [(o.name, len(o.data.bones)) for o in arms]
    say("armatures after match: %s" % report["armatures_after_match"])

    # arp.bind_to_rig's poll() requires the ARMATURE to be the active object, and its docstring is
    # explicit: "Select first the meshes, then the armature". Selecting the mesh alone fails the poll.
    rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    with view3d_context():
        if bpy.context.mode != "OBJECT":
            try:
                bpy.ops.object.mode_set(mode="OBJECT")
            except RuntimeError:
                pass
        bpy.ops.object.select_all(action="DESELECT")
        body.select_set(True)
        rig.select_set(True)
        bpy.context.view_layer.objects.active = rig
        say("bind: active=%r selected=%s" % (bpy.context.active_object.name,
                                             [o.name for o in bpy.context.selected_objects]))
        if not step("arp.bind_to_rig", lambda: bpy.ops.arp.bind_to_rig()):
            return

    bound = bpy.data.objects.get(body.name) or body
    groups = [g.name for g in bound.vertex_groups]
    weighted = sum(1 for v in bound.data.vertices if any(g.weight > 1e-6 for g in v.groups))
    report["vert_groups"] = len(groups)
    report["group_names"] = groups
    report["weighted_verts"] = weighted
    report["total_verts"] = len(bound.data.vertices)
    report["bound_object"] = bound.name
    say("after bind: object=%r groups=%d weighted=%d/%d"
        % (bound.name, len(groups), weighted, len(bound.data.vertices)))
    report["ok"] = True


def run_and_report():
    sys.stdout = _SuppressProgress(sys.__stdout__)
    try:
        run()
    except Exception:  # noqa: BLE001
        report["fatal"] = traceback.format_exc()
        say("FATAL\n" + report["fatal"])

    try:
        bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
        say("saved %s" % OUT_BLEND)
    except Exception as exc:  # noqa: BLE001
        say("SAVE_FAIL %s: %s" % (type(exc).__name__, exc))

    with open(REPORT, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    say("report -> %s" % REPORT)
    say("DONE_RIG ok=%s" % report["ok"])


def _deferred():
    """One-shot timer body: run, then quit.

    In GUI mode a --python script runs BEFORE the window areas finish initialising; the FBX importer
    then dies on "Context missing active object" and Blender crashes with EXCEPTION_ACCESS_VIOLATION.
    A timer fires on the first event-loop tick, when the context is real.
    """
    try:
        run_and_report()
    finally:
        bpy.ops.wm.quit_blender()
    return None


if bpy.app.background:
    run_and_report()
else:
    bpy.app.timers.register(_deferred, first_interval=0.5)
