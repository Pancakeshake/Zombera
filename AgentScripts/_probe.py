import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
rows = []
for o in bpy.data.objects:
    if o.type in ("MESH","ARMATURE") and (o.type=="ARMATURE" or len(o.vertex_groups) > 20):
        rows.append({"name": o.name, "type": o.type,
                     "verts": len(o.data.vertices) if o.type=="MESH" else None,
                     "vgroups": len(o.vertex_groups) if o.type=="MESH" else None,
                     "scale": [round(c,4) for c in o.matrix_world.to_scale()]})
open(r"A:\Zombera\artifacts\uma-quad-body\_probe.json","w").write(json.dumps(rows, indent=1))
print("PROBE_OK")
