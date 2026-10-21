import bpy, os
def upaxis(path):
    d = open(path,"rb").read()
    i = d.find(b"UpAxis")
    return d[i+13] if i > 0 else None
def export(name, **kw):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.mesh.primitive_cube_add(size=1)
    m = bpy.context.active_object; m.scale=(0.2,0.2,1.8); m.location=(0,0,0.9)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    p = r"A:\Zombera\artifacts\export\_axistest\%s.fbx" % name
    os.makedirs(os.path.dirname(p), exist_ok=True)
    bpy.ops.export_scene.fbx(filepath=p, use_selection=True, object_types={"MESH"},
                             apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
                             bake_anim=False, add_leaf_bones=False, **kw)
    print("EXPORT %-28s -> UpAxis byte = %s" % (name, upaxis(p)))
export("default")
export("upY_fwd-Z", axis_up='Y', axis_forward='-Z')
export("upZ_fwd-Y", axis_up='Z', axis_forward='Y')
export("upY_fwdX",  axis_up='Y', axis_forward='X')
