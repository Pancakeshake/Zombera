import bpy
for o in sorted(bpy.data.objects, key=lambda x: x.name):
    if o.type == "MESH" and o.name.startswith(("pant", "body")):
        print(o.name, len(o.data.vertices), len(o.data.polygons))
print("PROBE_DONE")
