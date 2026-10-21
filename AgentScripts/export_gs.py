import bpy, os
from mathutils import Matrix
OUT = r"A:\Zombera\artifacts\export\gs"
os.makedirs(OUT, exist_ok=True)
# rotate to Y-up convention via data, as established, then export at two global scales
for name, gs in (("gs1", 1.0), ("gs001", 0.01)):
    bpy.ops.wm.open_mainfile(filepath=r"A:\Zombera\artifacts\pipeline\Nurse_rigged.blend")
    t = bpy.data.objects["Nurse"]; a = next(o for o in bpy.data.objects if o.type=="ARMATURE")
    mods = [m for m in t.modifiers if m.type=="ARMATURE"]
    for m in mods: m.show_viewport = False
    rot = Matrix.Rotation(-1.5707963267948966, 4, "X")
    for o in (t, a): o.matrix_world = rot @ o.matrix_world
    bpy.context.view_layer.update()
    for o in bpy.context.view_layer.objects: o.select_set(False)
    t.select_set(True); bpy.context.view_layer.objects.active = t
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    t.parent = a; t.matrix_parent_inverse = Matrix.Identity(4)
    for m in mods: m.show_viewport = True
    bpy.context.view_layer.update()
    p = os.path.join(OUT, name + ".fbx")
    bpy.ops.export_scene.fbx(filepath=p, use_selection=True, object_types={"MESH","ARMATURE"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL", global_scale=gs,
        use_mesh_modifiers=True, mesh_smooth_type="FACE", use_tspace=True,
        add_leaf_bones=False, bake_anim=False, path_mode="AUTO", embed_textures=False)
    print("EXPORTED %s global_scale=%s (%.2f MB)" % (p, gs, os.path.getsize(p)/1024/1024), flush=True)
print("DONE_GS")
