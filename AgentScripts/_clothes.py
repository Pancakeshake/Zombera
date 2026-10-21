import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
out = {"collections": {}, "objects": []}
for c in bpy.data.collections:
    out["collections"][c.name] = sorted(o.name for o in c.objects)
# anything that looks like a boot, or anything in Clothes
names = set()
for c in bpy.data.collections:
    if c.name == "Clothes":
        names |= {o.name for o in c.objects}
for o in bpy.data.objects:
    if o.type == "MESH" and any(k in o.name.lower() for k in ("boot","shoe")):
        names.add(o.name)
for n in sorted(names):
    o = bpy.data.objects.get(n)
    if o is None or o.type != "MESH":
        out["objects"].append({"name": n, "type": o.type if o else "MISSING"})
        continue
    if o.hide_viewport:
        o.hide_viewport = False
    bpy.context.view_layer.update()
    pts = [o.matrix_world @ v.co for v in o.data.vertices]
    # islands
    me = o.data
    adj=[[] for _ in me.vertices]
    for e in me.edges:
        a,b=e.vertices; adj[a].append(b); adj[b].append(a)
    seen=[False]*len(me.vertices); isl=[]
    for s in range(len(me.vertices)):
        if seen[s]: continue
        st=[s]; seen[s]=True; comp=[]
        while st:
            v=st.pop(); comp.append(v)
            for q in adj[v]:
                if not seen[q]: seen[q]=True; st.append(q)
        isl.append(comp)
    isl.sort(key=len, reverse=True)
    irec=[]
    for comp in isl[:6]:
        ps=[o.matrix_world @ me.vertices[i].co for i in comp]
        irec.append({"verts":len(comp),
                     "bbox":[[round(min(q[k] for q in ps),4) for k in range(3)],
                             [round(max(q[k] for q in ps),4) for k in range(3)]]})
    out["objects"].append({
        "name": o.name, "verts": len(o.data.vertices), "polys": len(o.data.polygons),
        "parent": o.parent.name if o.parent else None,
        "parent_type": o.parent_type,
        "groups": len(o.vertex_groups),
        "mats": [s.material.name if s.material else None for s in o.material_slots],
        "mods": [(m.type, m.object.name if getattr(m,"object",None) else None) for m in o.modifiers],
        "world_scale": [round(c,6) for c in o.matrix_world.decompose()[2]],
        "loc": [round(c,4) for c in o.matrix_world.translation],
        "bbox": [[round(min(q[k] for q in pts),4) for k in range(3)],
                 [round(max(q[k] for q in pts),4) for k in range(3)]],
        "islands": irec,
        "collections": [c.name for c in o.users_collection]})
# body feet reference
b = bpy.data.objects.get("UMA_Human_Male")
if b:
    if b.hide_viewport: b.hide_viewport = False
    bpy.context.view_layer.update()
    bp = [b.matrix_world @ v.co for v in b.data.vertices]
    low = [q for q in bp if q.z < 0.16]
    out["body_feet_bbox"] = [[round(min(q[k] for q in low),4) for k in range(3)],
                             [round(max(q[k] for q in low),4) for k in range(3)]]
    out["body_bbox"] = [[round(min(q[k] for q in bp),4) for k in range(3)],
                        [round(max(q[k] for q in bp),4) for k in range(3)]]
json.dump(out, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("CLOTH_OK")
