import bpy
from mathutils import Vector
bpy.ops.wm.open_mainfile(filepath=r"A:\Zombera\artifacts\anim\Nurse_run_fixed.blend")
mesh = bpy.data.objects["Nurse"]; rig = bpy.data.objects["rig"]
scn = bpy.context.scene
mod = next(m for m in mesh.modifiers if m.type == "ARMATURE")
mod.show_viewport = False; bpy.context.view_layer.update()
deps = bpy.context.evaluated_depsgraph_get(); ev = mesh.evaluated_get(deps)
pts = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
def span(p):
    return Vector((max(q.x for q in p)-min(q.x for q in p), max(q.y for q in p)-min(q.y for q in p), max(q.z for q in p)-min(q.z for q in p)))
print("REST_SPAN  %s" % (tuple(round(v,3) for v in span(pts)),))
mod.show_viewport = True
for f in (1, 6, 12, 18, 24):
    scn.frame_set(f); bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get(); ev = mesh.evaluated_get(deps)
    p = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
    s = span(p)
    print("FRAME %-3d span=(%6.3f,%6.3f,%6.3f)  maxDim=%.3f  %s" % (f, s.x, s.y, s.z, max(s), "OK" if max(s) > 1.2 else "COLLAPSED"))
