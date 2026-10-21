import bpy, bmesh
for n in sorted(o.name for o in bpy.data.objects if o.name.startswith("pants_")):
    o = bpy.data.objects[n]
    bm = bmesh.new(); bm.from_mesh(o.data)
    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    print("%-9s verts %4d faces %4d  boundary edges %3d  uvlayers %d" % (n, len(bm.verts), len(bm.faces), len(boundary), len(o.data.uv_layers)))
    bm.free()
print("PROBE_DONE")
