import bpy
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=r"A:\Zombera\artifacts\export\Nurse_rigged.fbx")
arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
print("BONES %d: %s" % (len(arm.data.bones), sorted(b.name for b in arm.data.bones)))
m = max((o for o in bpy.data.objects if o.type=="MESH"), key=lambda o: len(o.data.vertices))
print("MESH %r verts=%d groups=%d" % (m.name, len(m.data.vertices), len(m.vertex_groups)))
print("BOUNDS %s" % ([round(v,3) for v in m.dimensions],))
