import json, sys, bpy
args = sys.argv[sys.argv.index("--")+1:]
o = bpy.data.objects["Camo_Hat_M"]
dg = bpy.context.evaluated_depsgraph_get()
ev = o.evaluated_get(dg); me = ev.to_mesh(); mw = o.matrix_world
pts = [[(mw @ v.co).x, (mw @ v.co).y, (mw @ v.co).z] for v in me.vertices]
ev.to_mesh_clear()
json.dump(pts, open(args[0], "w"))
print("WROTE", args[0], len(pts))
