"""Re-read the live selection after the fix, and confirm nothing else moved.

Read-only verification: counts selected objects, confirms the target is the only one, and lists any
object whose hide_select is still set (there should be none now).
"""
import bpy

sel = list(bpy.context.selected_objects)
active = bpy.context.active_object

print("VERIFY_SELECTED_COUNT=%d" % len(sel))
print("VERIFY_SELECTED=%s" % [o.name for o in sel])
print("VERIFY_TYPES=%s" % [o.type for o in sel])
print("VERIFY_ACTIVE=%r" % (active.name if active else None))
print("VERIFY_MODE=%s" % bpy.context.mode)

still_hidden = [o.name for o in bpy.data.objects if o.hide_select]
print("VERIFY_STILL_HIDE_SELECT=%s" % still_hidden)

# The Quad Remesher condition, evaluated the same way the addon does it.
ok = (len(sel) == 1 and sel[0].type == "MESH")
print("VERIFY_QR_CONDITION=%s" % ("PASS" if ok else "FAIL"))

nurse = bpy.data.objects.get("Nurse")
if nurse:
    print("VERIFY_NURSE verts=%d polys=%d hide_select=%s selected=%s"
          % (len(nurse.data.vertices), len(nurse.data.polygons),
             nurse.hide_select, nurse.select_get()))
