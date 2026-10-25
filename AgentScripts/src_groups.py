import bpy
for obj in bpy.data.objects:
    if obj.type != "MESH":
        continue
    groups = len(obj.vertex_groups)
    weighted = sum(1 for v in obj.data.vertices if v.groups)
    uvs = [l.name for l in obj.data.uv_layers]
    if groups or "Glove" in obj.name:
        print("MESH %-22s verts=%d groups=%d weighted=%d uv=%s" % (obj.name, len(obj.data.vertices), groups, weighted, uvs), flush=True)
