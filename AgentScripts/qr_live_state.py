"""State check after the save that appeared to hang.

Reports whether step 1 completed: is the file saved, does Nurse_original exist, and is the Nurse the
sole selection. Read-only.
"""
import json
import os

import bpy

OUT = r"A:\Zombera\artifacts\arp-rig\qr-state.json"

data = {
    "filepath": bpy.data.filepath,
    "is_dirty": bpy.data.is_dirty,
    "object_count": len(bpy.data.objects),
    "objects": sorted(o.name for o in bpy.data.objects),
    "selected": [o.name for o in bpy.context.selected_objects],
    "active": bpy.context.active_object.name if bpy.context.active_object else None,
}

nurse = bpy.data.objects.get("Nurse")
if nurse:
    data["nurse"] = {
        "verts": len(nurse.data.vertices),
        "polys": len(nurse.data.polygons),
        "uv_layers": [uv.name for uv in nurse.data.uv_layers],
        "hide_select": nurse.hide_select,
        "materials": [m.name if m else None for m in nurse.data.materials],
    }

orig = bpy.data.objects.get("Nurse_original")
if orig:
    data["nurse_original"] = {
        "verts": len(orig.data.vertices),
        "polys": len(orig.data.polygons),
        "uv_layers": [uv.name for uv in orig.data.uv_layers],
        "hide_render": orig.hide_render,
        "collections": [c.name for c in orig.users_collection],
    }
else:
    data["nurse_original"] = None

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as handle:
    json.dump(data, handle, indent=2)

print("STATE_filepath=%s" % data["filepath"])
print("STATE_is_dirty=%s" % data["is_dirty"])
print("STATE_object_count=%d" % data["object_count"])
print("STATE_objects=%s" % data["objects"])
print("STATE_selected=%s" % data["selected"])
print("STATE_active=%r" % data["active"])
print("STATE_nurse=%s" % data.get("nurse"))
print("STATE_nurse_original=%s" % data.get("nurse_original"))
print("STATE_report=%s" % OUT)
