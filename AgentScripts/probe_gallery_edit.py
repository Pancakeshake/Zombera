import bpy
print("file:", bpy.data.filepath)
for n in sorted(bpy.data.objects):
    o = bpy.data.objects[n]
    if o.type == "MESH" and ("pants" in n.lower() or "body" in n.lower()):
        print("  %-14s verts %4d faces %4d" % (n, len(o.data.vertices), len(o.data.polygons)))
print("PROBE_DONE")
