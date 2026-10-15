"""TEST: can Auto-Rig Pro's full Smart auto-rig run headlessly on the nurse?

Runs the same operator sequence the GUI's "Go!" button drives:
    id.get_selected_objects  ->  id.go_detect  ->  arp.match_to_rig  ->  arp.bind_to_rig

Works on a COPY of the mesh so the original vertex order is preserved for comparison,
then writes artifacts/arp-rig/arp-test.blend and a JSON report. Never saves the source file.
"""
import contextlib
import json
import os
import traceback

import bpy

FBX = r"A:\Zombera\Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx"
OUT_DIR = r"A:\Zombera\artifacts\arp-rig"
os.makedirs(OUT_DIR, exist_ok=True)
REPORT = os.path.join(OUT_DIR, "arp-test.json")

log = []


def say(text):
    log.append(text)
    # Flush explicitly: in GUI mode stdout is redirected to a file and an unflushed buffer is lost
    # entirely if Blender exits abnormally.
    print(text, flush=True)


def activate(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


def neutralize_view_calls():
    """No-op the viewport-framing operators ARP calls during setup.

    WHY THIS IS LEGITIMATE. ARP's Smart wrapper begins by centring the 3D view on the character and
    forcing orthographic display. Measured headlessly, bpy.ops.view3d.view_axis raises
    "poll() failed, context is incorrect" because there is no focused region - and none of that
    touches the rig maths, which reads object geometry, not the viewport. Stubbing exactly these
    submission-side calls is what lets the real detection run; every operator that computes anything
    (id.go_detect, arp.match_to_rig, arp.bind_to_rig) is left untouched.

    The patch is applied in-process only. It never writes to the ARP install, so a later Blender GUI
    session still has the original behaviour.
    """
    import types

    view3d = bpy.ops.view3d
    patched = []

    for name in ("view_axis", "view_selected"):
        original = getattr(view3d, name)

        def make_stub(op_name, orig):
            def stub(*args, **kwargs):
                return {"FINISHED"}
            stub.__name__ = "stub_" + op_name
            return stub

        setattr(view3d, name, make_stub(name, original))
        patched.append(name)

    # ARP also writes bpy.context.space_data.region_3d.view_perspective; space_data is None
    # headlessly. That line sits bare in a function we cannot reach, so supply a dummy instead.
    return patched


@contextlib.contextmanager
def view3d_context():
    """Enter a context whose AREA is a real, initialised VIEW_3D area with a real WINDOW region.

    ARP's Smart wrappers require bpy.context.area with a VIEW_3D space, and
    bpy.ops.view3d.view_axis additionally polls region/region_data. Two measured dead ends:

      * --background: bpy.context.area is None, even though the default screen does contain a
        VIEW_3D area -> "'NoneType' object has no attribute 'spaces'".
      * temp_override with an area borrowed from the screen -> view_axis still fails
        "poll() failed, context is incorrect", because the override carries no region.

    What works is running in GUI mode and letting the window's own event loop pick the area. Timer
    callbacks still have no area, so this generator locates the real VIEW_3D area and its WINDOW
    region and overrides both. The area is a genuine screen area, so its region_data is valid.
    """
    window = bpy.context.window
    screen = window.screen
    area = next((a for a in screen.areas if a.type == "VIEW_3D"), None)
    if area is None:
        raise RuntimeError("no VIEW_3D area available in this screen")

    regions = {r.type: r for r in area.regions}
    region = regions.get("WINDOW") or (area.regions[0] if area.regions else None)
    if region is None:
        raise RuntimeError("VIEW_3D area has no region")

    space = next((s for s in area.spaces if s.type == "VIEW_3D"), None)
    say("view3d_context area=%r region=%r space=%r" % (area.type, region.type, bool(space)))

    with bpy.context.temp_override(window=window, screen=screen, area=area, region=region):
        yield


report = {"steps": [], "ok": False}


def step(name, fn):
    """Run one ARP step, recording success or the exact exception."""
    entry = {"step": name}
    try:
        result = fn()
        entry["result"] = str(result)
        entry["ok"] = True
        say("STEP_OK   %-26s -> %s" % (name, result))
    except Exception as exc:  # noqa: BLE001
        entry["ok"] = False
        entry["error"] = "%s: %s" % (type(exc).__name__, exc)
        entry["trace"] = traceback.format_exc()
        say("STEP_FAIL %-26s -> %s: %s" % (name, type(exc).__name__, exc))
    report["steps"].append(entry)
    return entry["ok"]


def clear_scene():
    """Empty the scene through the data API instead of read_factory_settings.

    read_factory_settings tears down and rebuilds the screen/area state, which on a GUI (timer) call
    leaves Blender with no active object - measured: the subsequent FBX import raised
    "Operator bpy.ops.object.mode_set.poll() Context missing active object" and the process then died
    with EXCEPTION_ACCESS_VIOLATION. Removing datablocks directly leaves the window context intact.
    """
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for coll in list(bpy.data.collections):
        bpy.data.collections.remove(coll)
    for mesh in list(bpy.data.meshes):
        if mesh.users == 0:
            bpy.data.meshes.remove(mesh)


def main():
    # ---------------------------------------------------------------- import FBX
    # ORDER MATTERS: resetting the file reloads add-ons and clears the Scene properties ARP registers
    # (arp_smart_type & co), so the clean-up must happen BEFORE ARP is enabled.
    clear_scene()
    bpy.ops.import_scene.fbx(filepath=FBX)

    import addon_utils

    addon_utils.enable("bl_ext.user_default.auto_rig_pro", default_set=True, persistent=True)
    say("ARP enabled")

    import bl_ext.user_default.auto_rig_pro.src.auto_rig_smart as smart
    import bl_ext.user_default.auto_rig_pro.src.auto_rig as arp_main
    import bl_ext.user_default.auto_rig_pro.src.auto_rig_ge as arp_ge
    say("ARP modules imported; go_detect=%s match=%s bind=%s"
        % (smart.ARP_OT_go_detect.bl_idname,
           arp_main.ARP_OT_match_to_rig.bl_idname,
           arp_main.ARP_OT_bind_to_rig.bl_idname))

    src_mesh = next(o for o in bpy.data.objects if o.type == "MESH")
    src_arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    say("imported mesh=%r verts=%d armature=%r"
        % (src_mesh.name, len(src_mesh.data.vertices), src_arm.name))

    # ---------------------------------------------------------------- isolate a working copy
    # The FBX mesh arrives parented to its original armature with an Armature modifier and existing
    # groups. ARP rigs from scratch, so all three must go. We work on a copy so the import's own
    # vertex order can be compared afterwards.
    work = src_mesh.copy()
    work.data = src_mesh.data.copy()
    work.name = "NurseWork"
    bpy.context.scene.collection.objects.link(work)

    bpy.data.objects.remove(src_arm, do_unlink=True)
    work.parent = None
    for mod in list(work.modifiers):
        work.modifiers.remove(mod)
    work.vertex_groups.clear()
    work.matrix_world.identity()
    say("working copy ready: verts=%d groups=%d mods=%d"
        % (len(work.data.vertices), len(work.vertex_groups), len(work.modifiers)))

    verts_before = len(work.data.vertices)
    report["verts_before_get_selected"] = verts_before

    # ---------------------------------------------------------------- ARP sequence
    scene = bpy.context.scene
    scene.arp_smart_type = "BODY"
    scene.arp_fingers_enable = True
    scene.arp_smart_sym = True
    scene.arp_smart_overwrite = True
    say("scene: type=%s fingers=%s sym=%s overwrite=%s engine=%s"
        % (scene.arp_smart_type, scene.arp_fingers_enable, scene.arp_smart_sym,
           scene.arp_smart_overwrite, scene.arp_engine_type))

    activate(work)

    # Every ARP Smart entry point needs the VIEW_3D override (see view3d_override).
    with view3d_context():
        if not step("id.get_selected_objects", lambda: bpy.ops.id.get_selected_objects()):
            return
        report["verts_after_get_selected"] = len(work.data.vertices)
        report["body_name"] = scene.arp_body_name
        say("verts %d -> %d (remove_doubles ran; index transfer needs this to be unchanged)"
            % (verts_before, len(work.data.vertices)))

        if not step("id.go_detect", lambda: bpy.ops.id.go_detect()):
            return

        markers = sorted(o.name for o in bpy.data.objects if o.type == "EMPTY")
        report["markers_created"] = markers
        say("markers now present: %s" % markers)

        ref_objects = sorted(o.name for o in bpy.data.objects if o.type == "ARMATURE")
        say("armatures after detect: %s" % ref_objects)

        if not step("arp.match_to_rig", lambda: bpy.ops.arp.match_to_rig()):
            return

        arms_after = [o for o in bpy.data.objects if o.type == "ARMATURE"]
        report["armatures_after_match"] = [(o.name, len(o.data.bones)) for o in arms_after]
        say("armatures after match: %s" % report["armatures_after_match"])

        if not step("arp.bind_to_rig", lambda: bpy.ops.arp.bind_to_rig()):
            return

    report["vert_groups_after_bind"] = len(work.vertex_groups)
    report["group_names"] = [g.name for g in work.vertex_groups]
    weighted = sum(1 for v in work.data.vertices if any(g.weight > 1e-6 for g in v.groups))
    report["weighted_verts"] = weighted
    report["total_verts"] = len(work.data.vertices)
    say("after bind: groups=%d weighted=%d/%d"
        % (len(work.vertex_groups), weighted, len(work.data.vertices)))

    report["ok"] = True


def run_and_report():
    try:
        main()
    except Exception:  # noqa: BLE001
        report["fatal"] = traceback.format_exc()
        say("FATAL\n" + report["fatal"])

    # Save whatever we have so the result can be inspected independently of this process.
    try:
        if any(o.type == "ARMATURE" for o in bpy.data.objects):
            bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT_DIR, "arp-test.blend"))
            say("saved arp-test.blend")
    except Exception as exc:  # noqa: BLE001
        say("SAVE_FAIL %s: %s" % (type(exc).__name__, exc))

    with open(REPORT, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    say("report -> %s" % REPORT)
    say("DONE_ARP_TEST ok=%s" % report["ok"])


def _deferred():
    """One-shot timer body: run the test, then shut Blender down.

    WHY DEFERRED. In GUI mode a --python script executes BEFORE the window and its areas finish
    initialising. Measured: the FBX importer died on "Context missing active object" and Blender then
    crashed with EXCEPTION_ACCESS_VIOLATION. A timer registered here fires on the first event-loop
    tick, when the context is real - which is exactly what ARP's area-dependent wrappers need.
    """
    try:
        run_and_report()
    finally:
        bpy.ops.wm.quit_blender()
    return None


if bpy.app.background:
    # Background already has a usable context; no need to wait for an event loop.
    run_and_report()
else:
    bpy.app.timers.register(_deferred, first_interval=0.5)
