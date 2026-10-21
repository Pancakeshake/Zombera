import bpy
from mathutils import Vector
for name in ("Camo_Pants_M","Camo_Pants_F","Camo_Pants"):
    o = bpy.data.objects.get(name)
    if o is None:
        print("  %-14s MISSING" % name); continue
    dg = bpy.context.evaluated_depsgraph_get(); ev = o.evaluated_get(dg); me = ev.to_mesh()
    mw = o.matrix_world; zs = [(mw @ v.co).z for v in me.vertices]
    xs = [(mw @ v.co).x for v in me.vertices]
    print("  %-14s z %.3f .. %.3f  (span %.3f)   x %.3f .. %.3f" % (name, min(zs), max(zs), max(zs)-min(zs), min(xs), max(xs)))
    ev.to_mesh_clear()
print("PROBE_DONE")
