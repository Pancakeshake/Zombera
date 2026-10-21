import bpy, bmesh
for n in ("Camo_Pants_M","Camo_Pants_F","Camo_Pants"):
    o = bpy.data.objects.get(n)
    if o is None:
        print(n, "MISSING"); continue
    if o.mode == "EDIT":
        bpy.context.view_layer.objects.active = o
        bpy.ops.object.mode_set(mode="OBJECT")
    bm = bmesh.new(); bm.from_mesh(o.data)
    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    bm.free()
    print("%-14s verts %4d faces %4d boundary %3d uv %d mats %d" %
          (n, len(o.data.vertices), len(o.data.polygons), len(boundary),
           len(o.data.uv_layers), len(o.data.materials)))
print("PROBE_DONE")
