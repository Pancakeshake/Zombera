import bpy, sys
print("FILE %s" % bpy.data.filepath)
for ob in bpy.data.objects:
    if ob.type == "MESH":
        print("  OBJ %-28s verts=%d polys=%d" % (ob.name, len(ob.data.vertices), len(ob.data.polygons)))