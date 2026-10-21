import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
out={}
h = bpy.data.objects.get("Camo_Hat_Retopo")
b = bpy.data.objects.get("UMA_Human_Male")
for o in (h,b):
    if o and o.hide_viewport: o.hide_viewport=False
bpy.context.view_layer.update()
if h:
    ps=[h.matrix_world @ v.co for v in h.data.vertices]
    out["hat"]={"verts":len(h.data.vertices),"parent":h.parent.name if h.parent else None,
        "mods":[(m.type, m.object.name if getattr(m,"object",None) else None) for m in h.modifiers],
        "bbox":[[round(min(q[k] for q in ps),4) for k in range(3)],[round(max(q[k] for q in ps),4) for k in range(3)]]}
if b:
    idx={g.index:g.name for g in b.vertex_groups}
    head=[]
    for v in b.data.vertices:
        best,bw=None,-1.0
        for g in v.groups:
            if g.weight>bw: best,bw=g.group,g.weight
        if idx.get(best) in ("HeadAdjust","NeckAdjust"):
            head.append(b.matrix_world @ v.co)
    if head:
        out["body_head"]={"n":len(head),
          "bbox":[[round(min(q[k] for q in head),4) for k in range(3)],[round(max(q[k] for q in head),4) for k in range(3)]]}
json.dump(out, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("H_OK")
