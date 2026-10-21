import bpy
print("NAMES file:", bpy.data.filepath)
for o in sorted(bpy.data.objects, key=lambda x: x.name):
    if o.type == "MESH":
        quads = sum(1 for f in o.data.polygons if len(f.vertices) == 4)
        print("NAMES %-26s %5d v %5d f (%d quads) uv %d mats %s"
              % (o.name, len(o.data.vertices), len(o.data.polygons), quads, len(o.data.uv_layers),
                 [s.material.name for s in o.material_slots if s.material]))
