import bpy
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.mesh.primitive_cube_add()
o = bpy.context.object
m = o.modifiers.new("C", "COLLISION")
print("COLL attrs:", [a for a in dir(m) if not a.startswith("_") and a not in dir(bpy.types.Modifier)])
print("COLL rna props:", [p.identifier for p in m.bl_rna.properties if not p.is_readonly])
cl = o.modifiers.new("K", "CLOTH")
print("CLOTH settings props:", [p.identifier for p in cl.settings.bl_rna.properties][:60])
print("CLOTH coll props:", [p.identifier for p in cl.collision_settings.bl_rna.properties][:60])