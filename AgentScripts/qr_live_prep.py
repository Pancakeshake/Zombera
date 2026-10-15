"""Step 1 of 2 - make the quad-remesh safe and reversible.

The file reports is_dirty=True, so instead of relying on an undo step (a remesh can be slow and the
engine is downloaded on first use) this:
  * saves the file, so nothing currently in memory is lost
  * duplicates the Nurse to "Nurse_original", placed in the same collection, and EXCLUDES it from the
    viewport render but leaves it visible and selectable

The original is the UV source for step 2, and the fallback if the remesh goes wrong.

Changes the file. Writes artifacts/arp-rig/qr-prep.json.
"""
import json
import os

import bpy

OUT = r"A:\Zombera\artifacts\arp-rig\qr-prep.json"
SRC = "Nurse"
KEEP = "Nurse_original"

report = {}


def say(text):
    print(text, flush=True)


obj = bpy.data.objects.get(SRC)
if obj is None:
    say("TARGET_NOT_FOUND %r" % SRC)
    raise SystemExit(1)

# 1. Save first, so a crash cannot cost unsaved work.
try:
    bpy.ops.wm.save_mainfile()
    report["saved"] = True
    say("SAVED %s" % bpy.data.filepath)
except Exception as exc:  # noqa: BLE001
    report["saved"] = False
    report["save_error"] = "%s: %s" % (type(exc).__name__, exc)
    say("SAVE_FAILED %s" % report["save_error"])

report["is_dirty_after_save"] = bpy.data.is_dirty

# 2. Duplicate the original so the UV source survives the remesh.
existing = bpy.data.objects.get(KEEP)
if existing:
    bpy.data.objects.remove(existing, do_unlink=True)
    say("removed previous %r" % KEEP)

dup = obj.copy()
dup.data = obj.data.copy()
dup.name = KEEP
dup.data.name = KEEP

for coll in obj.users_collection:
    coll.objects.link(dup)

# Keep it out of renders so it cannot shadow the result, but leave it visible/selectable.
dup.hide_render = True
dup.hide_select = False
dup.hide_viewport = False

report["created"] = dup.name
report["collections"] = [c.name for c in dup.users_collection]
report["original_uv_layers"] = [uv.name for uv in dup.data.uv_layers]
report["original_verts"] = len(dup.data.vertices)
report["original_polys"] = len(dup.data.polygons)

# Make sure the ORIGINAL Nurse is the sole selection, ready for the remesher.
if obj.hide_select:
    obj.hide_select = False
for o in bpy.context.view_layer.objects:
    o.select_set(False)
obj.select_set(True)
bpy.context.view_layer.objects.active = obj

report["selected"] = [o.name for o in bpy.context.selected_objects]
report["active"] = bpy.context.active_object.name if bpy.context.active_object else None

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)

say("KEEP=%r verts=%d uv=%s" % (dup.name, len(dup.data.vertices), report["original_uv_layers"]))
say("SELECTED=%s ACTIVE=%r" % (report["selected"], report["active"]))
say("DONE_PREP")

for key, value in report.items():
    print("PREP_%s=%s" % (key.upper(), value))
