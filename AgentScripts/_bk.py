import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
out = {"boots": [], "feet": {}}
for o in bpy.data.objects:
    if o.type != "MESH": continue
    if not any(k in o.name.lower() for k in ("boot","shoe")): continue
    if o.hide_viewport: o.hide_viewport = False
    bpy.context.view_layer.update()
    pts = [o.matrix_world @ v.co for v in o.data.vertices]
    me = o.data
    adj=[[] for _ in me.vertices]
    for e in me.edges:
        a,b=e.vertices; adj[a].append(b); adj[b].append(a)
    seen=[False]*len(me.vertices); isl=[]
    for s in range(len(me.vertices)):
        if seen[s]: continue
        st=[s]; seen[s]=True; c=[]
        while st:
            v=st.pop(); c.append(v)
            for n in adj[v]:
                if not seen[n]: seen[n]=True; st.append(n)
        isl.append(c)
    irec=[]
    for comp in sorted(isl,key=len,reverse=True)[:4]:
        ps=[o.matrix_world @ me.vertices[i].co for i in comp]
        irec.append({"verts":len(comp),
                     "bbox":[[round(min(q[k] for q in ps),4) for k in range(3)],
                             [round(max(q[k] for q in ps),4) for k in range(3)]]})
    out["boots"].append({"name": o.name, "verts": len(me.vertices), "islands": len(isl),
                         "parent": o.parent.name if o.parent else None,
                         "groups": len(o.vertex_groups),
                         "mats": [s.material.name if s.material else None for s in o.material_slots],
                         "bbox": [[round(min(q[k] for q in pts),4) for k in range(3)],
                                  [round(max(q[k] for q in pts),4) for k in range(3)]],
                         "island_detail": irec})
b = bpy.data.objects.get("UMA_Human_Male")
if b:
    if b.hide_viewport: b.hide_viewport=False
    bpy.context.view_layer.update()
    idx = {g.index: g.name for g in b.vertex_groups}
    for side in ("Left","Right"):
        want = {side+"Foot", side+"ToeBase"}
        ps=[]
        for v in b.data.vertices:
            best,bw=None,-1.0
            for g in v.groups:
                if g.weight>bw: best,bw=g.group,g.weight
            if idx.get(best) in want: ps.append(b.matrix_world @ v.co)
        if ps:
            out["feet"][side] = {"n": len(ps),
                "bbox": [[round(min(q[k] for q in ps),4) for k in range(3)],
                         [round(max(q[k] for q in ps),4) for k in range(3)]]}
json.dump(out, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("BK_OK")
