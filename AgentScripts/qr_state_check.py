import bpy
print("FILE=%s" % bpy.data.filepath)
print("IS_DIRTY=%s" % bpy.data.is_dirty)
sel = list(bpy.context.selected_objects)
act = bpy.context.active_object
print("SELECTED=%s" % [o.name for o in sel])
print("ACTIVE=%r" % (act.name if act else None))
t = bpy.data.objects.get("Nurse")
if t:
    print("NURSE verts=%d polys=%d uv=%s mats=%s hide_render=%s"
          % (len(t.data.vertices), len(t.data.polygons),
             [uv.name for uv in t.data.uv_layers],
             [m.name if m else None for m in t.data.materials], t.hide_render))
s = bpy.data.objects.get("Nurse_source")
if s:
    print("SOURCE verts=%d hide_render=%s" % (len(s.data.vertices), s.hide_render))
print("OBJECT_COUNT=%d" % len(bpy.data.objects))
