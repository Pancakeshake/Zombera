"""Diagnose: how did ARP orient the nurse mesh after id.get_selected_objects?

Determines the axis convention ARP's detection works in, so the marker seeds can be derived in the
same space rather than guessed. Prints dimensions, per-axis extents and the proportions between them.

Writes artifacts/arp-rig/axis-check.json. Never saves the .blend.
"""
import bpy
import contextlib
import json
import os
import sys
import traceback
from mathutils import Vector

FBX = r"A:\Zombera\Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx"
OUT = r"A:\Zombera\artifacts\arp-rig\axis-check.json"

os.makedirs(os.path.dirname(OUT), exist_ok=True)
report = {}


def say(text):
    print(text, flush=True)
    sys.stdout.flush()


@contextlib.contextmanager
def view3d_context():
    window = bpy.context.window
    screen = window.screen
    area = next((a for a in screen.areas if a.type == "VIEW_3D"), None)
    region = next((r for r in area.regions if r.type == "WINDOW"), None) or area.regions[0]
    with bpy.context.temp_override(window=window, screen=screen, area=area, region=region):
        yield


def clear_scene():
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for coll in list(bpy.data.collections):
        bpy.data.collections.remove(coll)


def extents(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    lo = [min(p[i] for p in pts) for i in range(3)]
    hi = [max(p[i] for p in pts) for i in range(3)]
    return lo, hi


def run():
    clear_scene()
    with view3d_context():
        bpy.ops.import_scene.fbx(filepath=FBX)

    import addon_utils

    addon_utils.enable("bl_ext.user_default.auto_rig_pro", default_set=True, persistent=True)

    src = next(o for o in bpy.data.objects if o.type == "MESH")
    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)

    lo, hi = extents(src)
    report["raw"] = {"lo": [round(v, 3) for v in lo], "hi": [round(v, 3) for v in hi],
                     "size": [round(hi[i] - lo[i], 3) for i in range(3)],
                     "scale": [round(v, 5) for v in src.scale],
                     "rotation_deg": [round(v * 57.2958, 2) for v in src.rotation_euler]}
    say("RAW  lo=%s hi=%s size=%s scale=%s rotDeg=%s"
        % (report["raw"]["lo"], report["raw"]["hi"], report["raw"]["size"],
           report["raw"]["scale"], report["raw"]["rotation_deg"]))

    body = src.copy()
    body.data = src.data.copy()
    body.name = "Nurse"
    bpy.context.scene.collection.objects.link(body)
    bpy.data.objects.remove(src, do_unlink=True)
    if arm:
        bpy.data.objects.remove(arm, do_unlink=True)
    body.parent = None
    for mod in list(body.modifiers):
        body.modifiers.remove(mod)
    body.vertex_groups.clear()
    body.matrix_world.identity()

    def activate(obj):
        if bpy.context.mode != "OBJECT":
            try:
                bpy.ops.object.mode_set(mode="OBJECT")
            except RuntimeError:
                pass
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj

    activate(body)
    scn = bpy.context.scene
    scn.arp_smart_type = "BODY"
    scn.arp_smart_sym = True
    scn.arp_smart_overwrite = True

    with view3d_context():
        bpy.ops.id.get_selected_objects()

    # The prepared body ARP actually detects on lives under a different name.
    target = bpy.data.objects.get(scn.arp_body_name) or body
    lo2, hi2 = extents(target)
    report["after_prep"] = {
        "name": target.name,
        "lo": [round(v, 3) for v in lo2],
        "hi": [round(v, 3) for v in hi2],
        "size": [round(hi2[i] - lo2[i], 3) for i in range(3)],
        "dimensions": [round(v, 3) for v in target.dimensions],
        "rotation_deg": [round(v * 57.2958, 2) for v in target.rotation_euler],
        "scale": [round(v, 5) for v in target.scale],
        "vert_count": len(target.data.vertices),
    }
    say("PREP name=%s lo=%s hi=%s size=%s dims=%s rotDeg=%s scale=%s"
        % (target.name, report["after_prep"]["lo"], report["after_prep"]["hi"],
           report["after_prep"]["size"], report["after_prep"]["dimensions"],
           report["after_prep"]["rotation_deg"], report["after_prep"]["scale"]))

    # Which axis is height? The tallest span is the body axis for a standing humanoid; the narrowest
    # is depth (front-to-back). Report the ranking so the marker seeding can key off it.
    size = report["after_prep"]["size"]
    ranked = sorted(range(3), key=lambda i: size[i], reverse=True)
    report["axis_roles"] = {"height": "XYZ"[ranked[0]], "width": "XYZ"[ranked[1]],
                            "depth": "XYZ"[ranked[2]]}
    say("AXIS_ROLES %s" % report["axis_roles"])

    report["ok"] = True


def run_and_report():
    try:
        run()
    except Exception:  # noqa: BLE001
        report["fatal"] = traceback.format_exc()
        say("FATAL\n" + report["fatal"])
    with open(OUT, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    say("-> %s" % OUT)


def _deferred():
    try:
        run_and_report()
    finally:
        bpy.ops.wm.quit_blender()
    return None


if bpy.app.background:
    run_and_report()
else:
    bpy.app.timers.register(_deferred, first_interval=0.5)
