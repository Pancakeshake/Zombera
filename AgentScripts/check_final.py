import bpy
bpy.ops.wm.open_mainfile(filepath=r"A:\Zombera\artifacts\pipeline\Nurse_run.blend")
scn = bpy.context.scene
rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
act = rig.animation_data.action if rig.animation_data else None
print("RIG=%r ACTION=%r" % (rig.name, act.name if act else None))
print("SCENE_RANGE=%d..%d  CURRENT=%d  PLAYING=%s" % (scn.frame_start, scn.frame_end, scn.frame_current, bpy.context.screen.is_animation_playing if bpy.context.screen else "n/a"))
m = bpy.data.objects.get("Nurse")
print("MESH=%r verts=%d uv=%s mats=%s" % (m.name, len(m.data.vertices), [u.name for u in m.data.uv_layers], [x.name if x else None for x in m.data.materials]))
