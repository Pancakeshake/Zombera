"""Parent chain detail for the glove objects: type, bone, parent-inverse scale.

  blender -b <file.blend> --python AgentScripts\probe_parent_chain.py
"""
import bpy

bpy.context.view_layer.update()

for name in ("Swat Gloves", "Swat Gloves.001", "Swat Gloves_M", "Swat Gloves_F"):
    ob = bpy.data.objects.get(name)
    if ob is None:
        print("PC|%s|MISSING" % name)
        continue
    pi = ob.matrix_parent_inverse
    print("PC|%s|parent=%s|parent_type=%s|parent_bone=%r|basis_scale=(%.4f,%.4f,%.4f)|inverse_scale=(%.4f,%.4f,%.4f)|world_scale=(%.4f,%.4f,%.4f)"
          % (name, ob.parent.name if ob.parent else "-", ob.parent_type, ob.parent_bone,
             ob.scale.x, ob.scale.y, ob.scale.z,
             pi.to_scale().x, pi.to_scale().y, pi.to_scale().z,
             ob.matrix_world.to_scale().x, ob.matrix_world.to_scale().y, ob.matrix_world.to_scale().z))
print("PC_END")
