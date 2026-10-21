import bpy, os, math
from mathutils import Matrix
OUT = r"A:\Zombera\artifacts\export\_axistest"
os.makedirs(OUT, exist_ok=True)

def build(name, mesh_rot_x, arm_scale, arm_rot_x=0.0):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    # a 0.2 wide, 1.8 tall box standing on the origin, in METRES, height on local Z
    bpy.ops.mesh.primitive_cube_add(size=1)
    m = bpy.context.active_object
    m.name = "T"
    m.scale = (0.2, 0.2, 1.8); m.location = (0,0,0.9)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    bpy.ops.object.armature_add(enter_editmode=False)
    a = bpy.context.active_object; a.name = "A"
    a.scale = (arm_scale,)*3
    a.rotation_euler = (math.radians(arm_rot_x), 0, 0)
    bpy.ops.object.empty_add(); e = bpy.context.active_object; e.name = "Ctrl"
    m.rotation_euler = (math.radians(mesh_rot_x), 0, 0)
    m.parent = a
    for o in bpy.context.view_layer.objects: o.select_set(False)
    m.select_set(True); a.select_set(True)
    bpy.context.view_layer.objects.active = m
    p = os.path.join(OUT, name + ".fbx")
    bpy.ops.export_scene.fbx(filepath=p, use_selection=True, object_types={"MESH","ARMATURE"},
                             apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
                             bake_anim=False)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=p)
    mm = max((o for o in bpy.data.objects if o.type=="MESH"), key=lambda o: len(o.data.vertices))
    aa = next((o for o in bpy.data.objects if o.type=="ARMATURE"), None)
    print("RESULT %-22s meshRotX=%-6g armScale=%-6g armRotX=%-5g -> world dims=%s armScale=%s" % (
        name, mesh_rot_x, arm_scale, arm_rot_x,
        tuple(round(v,3) for v in mm.dimensions),
        tuple(round(v,4) for v in aa.scale) if aa else None))

build("plain",         0.0, 1.0, 0.0)
build("meshrot90",    90.0, 1.0, 0.0)
build("meshrot-90",  -90.0, 1.0, 0.0)
build("armrot90",      0.0, 1.0, 90.0)
build("armscale01",    0.0, 0.01, 0.0)
