"""Executed inside the LIVE Blender session via the BlenderMCP addon.

Answers Quad Remesher's exact test - len(context.selected_objects) != 1 - and reports the state that
determines whether the Nurse can be selected at all. Writes a report next to the other artifacts so
the result survives regardless of how the addon returns stdout.

Read-only: selects, deselects and hides NOTHING.
"""
import json
import os

import bpy

OUT = r"A:\Zombera\artifacts\arp-rig\live-selection.json"

data = {
    "file": bpy.data.filepath,
    "blender": bpy.app.version_string,
    "scene": bpy.context.scene.name,
    "view_layer": bpy.context.view_layer.name,
}

sel = list(bpy.context.selected_objects)
data["selected_count"] = len(sel)
data["selected"] = [{"name": o.name, "type": o.type} for o in sel]

active = bpy.context.active_object
data["active"] = active.name if active else None
data["mode"] = bpy.context.mode

# Every view layer: selection is per layer, so an object selected in another layer still counts if
# that layer is the context.
layers = []
for scene in bpy.data.scenes:
    for vl in scene.view_layers:
        names = [o.name for o in vl.objects if o.select_get()]
        layers.append({
            "scene": scene.name,
            "view_layer": vl.name,
            "selected": names,
            "active": vl.objects.active.name if vl.objects.active else None,
            "is_current": (scene == bpy.context.scene and vl == bpy.context.view_layer),
        })
data["view_layers"] = layers

# Objects that are selected but hidden would be invisible to the user; and hide_select objects
# cannot be clicked, which is the likely reason the Nurse never gets selected.
data["hidden_and_selected"] = [
    o.name for o in bpy.data.objects
    if o.select_get() and (o.hide_viewport or o.hide_get())
]
data["hide_select_objects"] = [
    o.name for o in bpy.data.objects if o.hide_select
]

nurse = bpy.data.objects.get("Nurse")
if nurse:
    data["nurse"] = {
        "selected": nurse.select_get(),
        "type": nurse.type,
        "hide_select": nurse.hide_select,
        "hide_viewport": nurse.hide_viewport,
        "hide_get": nurse.hide_get(),
        "collections": [c.name for c in nurse.users_collection],
        "verts": len(nurse.data.vertices),
        "polys": len(nurse.data.polygons),
    }

data["all_objects"] = [
    {
        "name": o.name,
        "type": o.type,
        "selected": o.select_get(),
        "hide_select": o.hide_select,
        "hide_viewport": o.hide_viewport,
        "collections": [c.name for c in o.users_collection],
    }
    for o in sorted(bpy.data.objects, key=lambda x: x.name)
]

data["verdict"] = (
    "VALID" if (len(sel) == 1 and sel[0].type == "MESH")
    else ("ONE_NOT_MESH" if len(sel) == 1 else "COUNT_%d" % len(sel))
)

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as handle:
    json.dump(data, handle, indent=2)

print("LIVE_SELECTED_COUNT=%d" % len(sel))
print("LIVE_SELECTED=%s" % [o.name for o in sel])
print("LIVE_ACTIVE=%r" % (active.name if active else None))
print("LIVE_MODE=%s" % bpy.context.mode)
print("LIVE_HIDE_SELECT=%s" % data["hide_select_objects"])
print("LIVE_VERDICT=%s" % data["verdict"])
print("LIVE_REPORT=%s" % OUT)
