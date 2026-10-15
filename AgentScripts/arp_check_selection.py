"""Diagnose why Quad Remesher reports "multiple objects selected".

Quad Remesher remeshes ONE mesh at a time and refuses when bpy.context.selected_objects holds more
than one. Blender's selection lives per-VIEW-LAYER, so a .blend can genuinely hold several selected
objects that are not visible in the current view - which is what makes this look like a phantom.

This reports, without changing anything:
  * every scene and view layer, and the selection in each
  * the active object and its mode
  * every object in the file with its hide/select flags
  * which objects Quad Remesher would actually be handed

Read-only. Writes artifacts/arp-rig/selection.json. Never saves the .blend.
"""
import json
import os
import sys
import traceback

import bpy

BLEND = r"D:\Downloads\Weapons.blend"
OUT_DIR = r"A:\Zombera\artifacts\arp-rig"
REPORT = os.path.join(OUT_DIR, "selection.json")

report = {}


def say(text):
    print(text, flush=True)
    sys.stdout.flush()


def describe(obj):
    return {
        "name": obj.name,
        "type": obj.type,
        "selected": obj.select_get(),
        "hide_viewport": obj.hide_viewport,
        "hide_select": obj.hide_select,
        "hide_get": obj.hide_get() if obj.name in bpy.context.view_layer.objects else None,
        "collections": [c.name for c in obj.users_collection],
        "verts": len(obj.data.vertices) if obj.type == "MESH" else None,
        "polys": len(obj.data.polygons) if obj.type == "MESH" else None,
    }


def run():
    bpy.ops.wm.open_mainfile(filepath=BLEND)
    say("OPENED %s" % bpy.data.filepath)

    report["scene_count"] = len(bpy.data.scenes)
    report["scenes"] = [s.name for s in bpy.data.scenes]
    say("scenes=%s" % report["scenes"])

    # Selection is per view layer, so check every one of them.
    layers = []
    for scene in bpy.data.scenes:
        for vl in scene.view_layers:
            sel = [o.name for o in vl.objects if o.select_get()]
            active = vl.objects.active.name if vl.objects.active else None
            layers.append({"scene": scene.name, "view_layer": vl.name,
                           "selected": sel, "active": active, "count": len(sel)})
            say("VIEWLAYER scene=%r layer=%r selected=%d %s active=%r"
                % (scene.name, vl.name, len(sel), sel, active))
    report["view_layers"] = layers

    ctx_sel = [o.name for o in bpy.context.selected_objects]
    report["context_selected"] = ctx_sel
    report["context_selected_count"] = len(ctx_sel)
    report["context_active"] = bpy.context.active_object.name if bpy.context.active_object else None
    report["context_mode"] = bpy.context.mode
    say("CONTEXT selected=%d %s active=%r mode=%s"
        % (len(ctx_sel), ctx_sel, report["context_active"], report["context_mode"]))

    # Every object, with the flags that decide whether it can be picked.
    report["objects"] = [describe(o) for o in bpy.data.objects]
    say("TOTAL OBJECTS %d" % len(bpy.data.objects))
    for entry in report["objects"]:
        say("   %-10s %-22r selected=%-5s collections=%s verts=%s"
            % (entry["type"], entry["name"], entry["selected"], entry["collections"], entry["verts"]))

    # Totals that Quad Remesher's check keys off.
    selected_meshes = [o for o in bpy.context.selected_objects if o.type == "MESH"]
    report["selected_meshes"] = [o.name for o in selected_meshes]
    say("SELECTED MESHES (%d): %s" % (len(selected_meshes), [o.name for o in selected_meshes]))

    report["ok"] = True


def run_and_report():
    try:
        run()
    except Exception:  # noqa: BLE001
        report["fatal"] = traceback.format_exc()
        say("FATAL\n" + report["fatal"])
    os.makedirs(OUT_DIR, exist_ok=True)
    with open(REPORT, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    say("-> %s" % REPORT)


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
