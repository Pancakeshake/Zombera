import bpy
obj = bpy.data.objects["Swat Armour_M"]
rig = bpy.data.objects["Hips"]
dg = bpy.context.evaluated_depsgraph_get()
ev = obj.evaluated_get(dg)
me = ev.to_mesh()
pts = [v.co.copy() for v in me.vertices]
def bbox(label, matrix):
    p = [matrix @ v for v in pts]
    print("%-28s x %.3f..%.3f  z %.3f..%.3f" % (label, min(q.x for q in p), max(q.x for q in p),
                                                 min(q.z for q in p), max(q.z for q in p)))
bbox("eval.matrix_world", ev.matrix_world)
bbox("rig.matrix_world", rig.matrix_world)
bbox("obj.matrix_world", obj.matrix_world)
print("rig matrix scale", [round(v,4) for v in rig.matrix_world.to_scale()])
print("obj parent inverse scale", [round(v,4) for v in obj.matrix_parent_inverse.to_scale()])
ev.to_mesh_clear()
