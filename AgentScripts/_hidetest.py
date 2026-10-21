import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
out = {}
o = bpy.data.objects["Camo_pants_Retopo"]
def snap(tag):
    return {"tag": tag, "hide_viewport": o.hide_viewport,
            "world_scale": [round(c,5) for c in o.matrix_world.decompose()[2]],
            "world_size_z": round((max((o.matrix_world @ v.co).z for v in o.data.vertices)
                                   - min((o.matrix_world @ v.co).z for v in o.data.vertices)), 4)}
out["as_found"] = snap("as found")
o.hide_viewport = False
bpy.context.view_layer.update()
out["after_unhide"] = snap("after unhide")
o.hide_viewport = True
bpy.context.view_layer.update()
out["rehidden"] = snap("rehidden")
h = bpy.data.objects["Camo_Hat_Retopo"]
out["hat_reference"] = {"hide_viewport": h.hide_viewport,
                        "world_scale": [round(c,5) for c in h.matrix_world.decompose()[2]]}
json.dump(out, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("HIDE_TEST_OK")
