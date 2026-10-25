"""Which objects are parents, and did any of them have its scale applied?

  blender -b <file.blend> --python AgentScripts\probe_parents.py

An `Ctrl+A -> Scale` on a parent sets its scale to 1 and leaves every child's `matrix_parent_inverse`
holding the old compensation, so children jump by that factor without the parent looking any different.
"""
import bpy

bpy.context.view_layer.update()

print("PP|file|%s" % bpy.data.filepath)
for ob in sorted(bpy.data.objects, key=lambda o: o.name):
    kids = len(ob.children)
    if kids == 0:
        continue
    ws = ob.matrix_world.to_scale()
    print("PP|%s|type=%s|scale=(%.4f,%.4f,%.4f)|world_scale=(%.3f,%.3f,%.3f)|children=%d|colls=%s"
          % (ob.name, ob.type, ob.scale.x, ob.scale.y, ob.scale.z, ws.x, ws.y, ws.z, kids,
             ",".join(c.name for c in ob.users_collection)))

for name in ("Hips", "Hips_Female"):
    ob = bpy.data.objects.get(name)
    if ob is None:
        print("PP|%s|MISSING" % name)
        continue
    print("PP|detail|%s|type=%s|parent=%s|loc=(%.4f,%.4f,%.4f)|scale=(%.4f,%.4f,%.4f)|children=%s"
          % (name, ob.type, ob.parent.name if ob.parent else "-",
             ob.location.x, ob.location.y, ob.location.z,
             ob.scale.x, ob.scale.y, ob.scale.z,
             ",".join(c.name for c in ob.children)))
print("PP_END")
