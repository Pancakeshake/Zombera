import bpy
obj = bpy.data.objects.get("Nurse_original")
if obj:
    name = obj.name
    bpy.data.objects.remove(obj, do_unlink=True)
    print("REMOVED=%s" % name)
else:
    print("NOT_PRESENT")
print("OBJECTS=%s" % sorted(o.name for o in bpy.data.objects))
print("IS_DIRTY=%s" % bpy.data.is_dirty)
