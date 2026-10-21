import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
o = bpy.data.objects["BackPack_Retopo"]
me = o.data
adj = [[] for _ in me.vertices]
for e in me.edges:
    a,b = e.vertices; adj[a].append(b); adj[b].append(a)
seen = [False]*len(me.vertices); isl=[]
for s in range(len(me.vertices)):
    if seen[s]: continue
    st=[s]; seen[s]=True; c=[]
    while st:
        v=st.pop(); c.append(v)
        for n in adj[v]:
            if not seen[n]: seen[n]=True; st.append(n)
    isl.append(c)
isl.sort(key=len, reverse=True)
mw = o.matrix_world
rows=[]
for c in isl:
    pts=[mw @ me.vertices[i].co for i in c]
    lo=[min(q[k] for q in pts) for k in range(3)]; hi=[max(q[k] for q in pts) for k in range(3)]
    size=[round(hi[k]-lo[k],4) for k in range(3)]
    rows.append({"verts":len(c),"size":size,"min_dim":round(min(size),4)})
json.dump({"total":len(me.vertices),"islands":rows}, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("ISL_OK")
