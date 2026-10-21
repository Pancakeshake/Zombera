import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
out = {}
for n in ("BackPack_Retopo","UMA_Human_Male"):
    o = bpy.data.objects.get(n)
    if not o: continue
    if o.hide_viewport: o.hide_viewport = False; bpy.context.view_layer.update()
    loc, rot, sc = o.matrix_world.decompose()
    e = o.matrix_world.to_euler()
    out[n] = {"scale": [round(c,5) for c in sc],
              "loc": [round(c,4) for c in loc],
              "euler_deg": [round(c*57.29577951308232,2) for c in e],
              "bbox_min": [round(min((o.matrix_world @ v.co)[i] for v in o.data.vertices),4) for i in range(3)],
              "bbox_max": [round(max((o.matrix_world @ v.co)[i] for v in o.data.vertices),4) for i in range(3)]}
json.dump(out, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("X_OK")
