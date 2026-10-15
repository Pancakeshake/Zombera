"""Fix the Nurse's selection state in the LIVE Blender session, so Quad Remesher can run.

CHANGE MADE (minimal, and reversible): sets hide_select = False on the Nurse only, then makes it the
sole selected + active object. No geometry, transform, material or other object is touched.

WHY: measured in this session, the Nurse was the only object in the file carrying hide_select = True,
which makes it impossible to select by clicking, box-select or A. The user's selection was therefore
empty (COUNT_0), and Quad Remesher reports its "one and only one object" error for 0 as well as for 2+.
"""
import json
import os

import bpy

OUT = r"A:\Zombera\artifacts\arp-rig\live-fix.json"
TARGET = "Nurse"

before = {
    "selected_count": len(bpy.context.selected_objects),
    "selected": [o.name for o in bpy.context.selected_objects],
    "active": bpy.context.active_object.name if bpy.context.active_object else None,
}

obj = bpy.data.objects.get(TARGET)
if obj is None:
    print("TARGET_NOT_FOUND %r" % TARGET)
    raise SystemExit(1)

# 1. Make the target clickable again.
obj.hide_select = False
obj.hide_viewport = False
try:
    obj.hide_set(False)
except Exception:
    pass

# 2. Clear every selection in the view layer. Done with select_set(False) on every object rather
#    than ops.object.select_all, because the operator needs a valid context and this does not.
for o in bpy.context.view_layer.objects:
    o.select_set(False)

# 3. Select only the target and make it active - the state Quad Remesher requires.
obj.select_set(True)
bpy.context.view_layer.objects.active = obj
bpy.context.view_layer.update()

sel = list(bpy.context.selected_objects)
after = {
    "selected_count": len(sel),
    "selected": [o.name for o in sel],
    "selected_types": [o.type for o in sel],
    "active": bpy.context.active_object.name if bpy.context.active_object else None,
    "mode": bpy.context.mode,
    "target_hide_select": obj.hide_select,
}

verdict = "VALID" if (len(sel) == 1 and sel[0].type == "MESH" and sel[0].name == TARGET) else "STILL_WRONG"

data = {"before": before, "after": after, "verdict": verdict, "target": TARGET}
os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as handle:
    json.dump(data, handle, indent=2)

print("BEFORE count=%d selected=%s active=%r"
      % (before["selected_count"], before["selected"], before["active"]))
print("AFTER  count=%d selected=%s types=%s active=%r hide_select=%s"
      % (after["selected_count"], after["selected"], after["selected_types"],
         after["active"], after["target_hide_select"]))
print("VERDICT=%s" % verdict)
print("REPORT=%s" % OUT)
