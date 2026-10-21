import bpy, sys, json
import numpy as np
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
o = bpy.data.objects["Boots"]
if o.hide_viewport: o.hide_viewport = False
bpy.context.view_layer.update()
me = o.data; mw = o.matrix_world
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
isl.sort(key=len, reverse=True)
out=[]
for idx,comp in enumerate(isl):
    pts=np.array([list(mw @ me.vertices[i].co) for i in comp])
    ctr=pts.mean(axis=0); centred=pts-ctr
    ev,evec=np.linalg.eigh(np.cov(centred.T))
    # oriented extents: project onto each principal axis
    ext=sorted([float(np.ptp(centred @ evec[:,k])) for k in range(3)], reverse=True)
    axis_long=evec[:,2]/np.linalg.norm(evec[:,2])
    out.append({"island":idx,"verts":len(comp),
                "oriented_extents": [round(v,4) for v in ext],
                "ratio_long_to_mid": round(ext[0]/max(ext[1],1e-9),2),
                "ratio_mid_to_short": round(ext[1]/max(ext[2],1e-9),2),
                "long_axis": [round(float(v),3) for v in axis_long]})
json.dump(out, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("PCA_OK")
