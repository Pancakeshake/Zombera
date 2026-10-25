"""Print the object transform vs. the evaluated world bbox, to separate a stale matrix_world from a real
scale change. Read-only.

  blender -b clothes-fit\build75.blend --python AgentScripts\probe_xform_check.py
"""
import bpy

bpy.context.view_layer.update()
dg = bpy.context.evaluated_depsgraph_get()

for ob in sorted(bpy.data.objects, key=lambda o: o.name):
    if ob.type != "MESH" or "glove" not in ob.name.lower():
        continue
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ev.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    lo = (min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts))
    hi = (max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts))
    ev.to_mesh_clear()
    print("XF|%s|scale=(%.4f,%.4f,%.4f)|loc=(%.4f,%.4f,%.4f)|parent=%s|world_scale=(%.4f,%.4f,%.4f)"
          % (ob.name, ob.scale.x, ob.scale.y, ob.scale.z, ob.location.x, ob.location.y, ob.location.z,
             ob.parent.name if ob.parent else "-",
             ob.matrix_world.to_scale().x, ob.matrix_world.to_scale().y, ob.matrix_world.to_scale().z))
    print("XF|%s|evaluated_world_min=(%.3f,%.3f,%.3f)|max=(%.3f,%.3f,%.3f)|size=(%.3f,%.3f,%.3f)"
          % (ob.name, lo[0], lo[1], lo[2], hi[0], hi[1], hi[2],
             hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2]))
    print("XF|%s|visible_get=%s|hide_viewport=%s|hide_render=%s"
          % (ob.name, ob.visible_get(), ob.hide_viewport, ob.hide_render))
print("XF_END")
