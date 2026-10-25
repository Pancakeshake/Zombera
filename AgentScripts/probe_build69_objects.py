"""List every Swat* object in a fitted blend with the flags that decide whether it can render.

Run:  blender -b <blend> --python AgentScripts\probe_build69_objects.py
"""
import bpy

print("PROBE blend=%s" % bpy.data.filepath)
for ob in sorted(bpy.data.objects, key=lambda o: o.name):
    if not (ob.name.startswith("Swat") or ob.name.startswith("UMA_Human")):
        continue
    cols = ",".join(c.name for c in ob.users_collection) or "-"
    dims = tuple(round(v, 3) for v in ob.dimensions)
    loc = tuple(round(v, 3) for v in ob.matrix_world.translation)
    verts = len(ob.data.vertices) if ob.type == "MESH" else 0
    mods = ",".join("%s:%s" % (m.type, getattr(m, "object", None) and m.object.name) for m in ob.modifiers) or "-"
    print("OBJ %-22s type=%-8s verts=%-5d hide_render=%s hide_viewport=%s hide_get=%s in_view_layer=%s"
          % (ob.name, ob.type, verts, ob.hide_render, ob.hide_viewport, ob.hide_get(),
             ob.name in bpy.context.view_layer.objects))
    print("    coll=%s  loc=%s  dims=%s  mods=%s" % (cols, loc, dims, mods))
print("PROBE_END")
