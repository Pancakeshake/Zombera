import bpy
from mathutils import Vector
bpy.ops.wm.open_mainfile(filepath=r"A:\Zombera\artifacts\anim\Nurse_run_core.blend")
mesh = bpy.data.objects["Nurse"]; scn = bpy.context.scene
def span(p): return Vector((max(q.x for q in p)-min(q.x for q in p), max(q.y for q in p)-min(q.y for q in p), max(q.z for q in p)-min(q.z for q in p)))
for f in (1, 6, 12, 18, 24):
    scn.frame_set(f); bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get(); ev = mesh.evaluated_get(deps)
    p = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
    s = span(p); zs = [q.z for q in p]
    print("FRAME %-3d span=(%5.2f,%5.2f,%5.2f) lowestZ=%6.3f %s" % (f, s.x, s.y, s.z, min(zs), "OK" if max(s) < 2.2 else "DISTORTED"))
