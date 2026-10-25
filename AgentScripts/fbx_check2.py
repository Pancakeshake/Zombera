import bpy
for suffix in ("M", "F"):
    bpy.ops.wm.read_homefile(use_empty=True)
    path = r"A:\Zombera\clothes-fit\gloves\deliver\Swat Gloves_%s.fbx" % suffix
    bpy.ops.import_scene.fbx(filepath=path)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    others = [o for o in bpy.data.objects if o.type != "MESH"]
    for obj in meshes:
        layer = obj.data.uv_layers.active
        if layer is None:
            print("CHECK %s NO UV" % suffix, flush=True)
            continue
        u = [layer.data[i].uv[0] for i in range(len(layer.data))]
        v = [layer.data[i].uv[1] for i in range(len(layer.data))]
        lo = obj.matrix_world.translation
        print("CHECK %s objects=%d non-mesh=%d verts=%d faces=%d uv u[%.3f..%.3f] v[%.3f..%.3f] origin=(%.3f, %.3f, %.3f)"
              % (suffix, len(meshes), len(others), len(obj.data.vertices), len(obj.data.polygons),
                 min(u), max(u), min(v), max(v), lo.x, lo.y, lo.z), flush=True)
