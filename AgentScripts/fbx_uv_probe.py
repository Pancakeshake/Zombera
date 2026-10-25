import bpy
bpy.ops.wm.read_homefile(use_empty=True)
bpy.ops.import_scene.fbx(filepath=r"A:\Zombera\clothes-fit\gloves\perfect-glove-unwrapped.fbx")
for obj in bpy.data.objects:
    if obj.type != "MESH":
        continue
    uvs = [l.name for l in obj.data.uv_layers]
    if not uvs:
        print("FBX %-22s verts=%d NO UV" % (obj.name, len(obj.data.vertices)), flush=True)
        continue
    layer = obj.data.uv_layers.active
    u = [layer.data[i].uv[0] for i in range(len(layer.data))]
    v = [layer.data[i].uv[1] for i in range(len(layer.data))]
    print("FBX %-22s verts=%d faces=%d uvs=%s range u[%.3f..%.3f] v[%.3f..%.3f]"
          % (obj.name, len(obj.data.vertices), len(obj.data.polygons), uvs,
             min(u), max(u), min(v), max(v)), flush=True)
