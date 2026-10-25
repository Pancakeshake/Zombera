"""What do the user's moved markers sit on? Distance from each MARK_GLOVE_* to the glove and to the body.

  blender -b clothes-fit\gloves\finger-markers.blend --python AgentScripts\probe_marker_targets.py
"""
import bpy
from mathutils import Vector

bpy.context.view_layer.update()
dg = bpy.context.evaluated_depsgraph_get()


def world_pts(name):
    obj = bpy.data.objects[name]
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ev.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


gpts = world_pts("Swat Gloves_M")
bpts = world_pts("UMA_Human_Male")
print("TGT|glove verts=%d body verts=%d" % (len(gpts), len(bpts)))

for ob in sorted((o for o in bpy.data.objects if o.name.startswith("MARK_GLOVE")),
                 key=lambda o: o.name):
    p = ob.matrix_world.translation
    dg_near = min((p - q).length for q in gpts)
    db_near = min((p - q).length for q in bpts)
    print("TGT|%s|(%.3f,%.3f,%.3f)|nearest_glove=%.4f|nearest_body=%.4f" % (ob.name, p.x, p.y, p.z, dg_near, db_near))

for ob in sorted((o for o in bpy.data.objects if o.name.startswith("MARK_BODY")),
                 key=lambda o: o.name):
    p = ob.matrix_world.translation
    db_near = min((p - q).length for q in bpts)
    print("TGT|%s|(%.3f,%.3f,%.3f)|nearest_body=%.4f" % (ob.name, p.x, p.y, p.z, db_near))
print("TGT_END")
