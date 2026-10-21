# Does the object's UV layer actually hold data in this file?
# The first probe read 0 UV coords from Master_with_UMA.blend for Camo_Pants while the extracted copy
# reported 1587 populated loops. This reads the same file three ways to find out which reading is true.
# Usage: blender --background --factory-startup <file.blend> --python AgentScripts/probe_uv_truth.py -- Camo_Pants
import sys

import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
name = argv[0] if argv else "Camo_Pants"

o = bpy.data.objects.get(name)
if o is None:
    raise SystemExit("no object %r" % name)

bpy.context.view_layer.update()
me = o.data
print("OBJECT %s mesh=%s users=%d verts=%d loops=%d" % (o.name, me.name, me.users, len(me.vertices), len(me.loops)))
print("UV_LAYERS %s" % [(l.name, l.active_render) for l in me.uv_layers])

for l in me.uv_layers:
    print("LAYER %s len(data)=%d" % (l.name, len(l.data)))

print("ATTRIBUTES %s" % [(a.name, a.domain, a.data_type, len(a.data)) for a in me.attributes])

dg = bpy.context.evaluated_depsgraph_get()
ev = o.evaluated_get(dg)
evme = ev.to_mesh()
print("EVALUATED uv_layers=%s" % [(l.name, len(l.data)) for l in evme.uv_layers])
if evme.uv_layers:
    d = evme.uv_layers[0].data
    if len(d):
        xs = [p.uv[0] for p in d]
        ys = [p.uv[1] for p in d]
        print("EVALUATED uv_range u=[%.3f,%.3f] v=[%.3f,%.3f]" % (min(xs), max(xs), min(ys), max(ys)))
ev.to_mesh_clear()
print("PROBE_DONE")
