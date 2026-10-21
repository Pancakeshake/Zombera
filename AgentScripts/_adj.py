import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
o = bpy.data.objects.get("BackPack_Retopo")
out = {"present": o is not None}
if o:
    if o.hide_viewport:
        o.hide_viewport = False
    bpy.context.view_layer.update()
    mw = o.matrix_world
    pts = [mw @ v.co for v in o.data.vertices]
    out["verts"] = len(o.data.vertices)
    out["polys"] = len(o.data.polygons)
    out["groups"] = len(o.vertex_groups)
    out["materials"] = [m.name if m else None for m in o.data.materials]
    out["mods"] = [(m.type, m.object.name if getattr(m,"object",None) else None) for m in o.modifiers]
    out["bbox_min"] = [round(min(q[i] for q in pts),4) for i in range(3)]
    out["bbox_max"] = [round(max(q[i] for q in pts),4) for i in range(3)]
    out["world_scale"] = [round(c,5) for c in mw.decompose()[2]]
    # islands by shape, to find the straps after any editing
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
    rows=[]
    for c in isl:
        ps=[mw @ me.vertices[i].co for i in c]
        size=[max(q[k] for q in ps)-min(q[k] for q in ps) for k in range(3)]
        rows.append({"verts":len(c),"size":[round(s,4) for s in size],
                     "long":round(max(size),4),"thin":round(min(size),4)})
    rows.sort(key=lambda r:-r["verts"])
    out["islands"]=rows
json.dump(out, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("ADJ_OK")
