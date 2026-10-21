import json, sys, bpy
args = sys.argv[sys.argv.index("--")+1:]
out = args[0]
o = bpy.data.objects["Camo_Pants_M"]
dg = bpy.context.evaluated_depsgraph_get()
ev = o.evaluated_get(dg); me = ev.to_mesh(); mw = o.matrix_world
pts = [[(mw @ v.co).x, (mw @ v.co).y, (mw @ v.co).z] for v in me.vertices]
ev.to_mesh_clear()
json.dump(pts, open(out, "w"))
print("WROTE", out, len(pts))
