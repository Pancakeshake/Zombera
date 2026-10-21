import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
out = {}
for n in ("UMA_Human_Male","Pants_Shell","Camo_pants_Retopo","Shirt_Shell","Camo_Hat_Retopo"):
    o = bpy.data.objects.get(n)
    if not o: continue
    lp = [v.co for v in o.data.vertices]
    wp = [o.matrix_world @ v.co for v in o.data.vertices]
    def bb(pts):
        return [round(min(q[i] for q in pts),3) for i in range(3)], [round(max(q[i] for q in pts),3) for i in range(3)]
    lb = bb(lp); wb = bb(wp)
    out[n] = {
      "parent": o.parent.name if o.parent else None,
      "mwi": [round(c,4) for row in o.matrix_parent_inverse for c in row][:4],
      "local_bbox": lb, "world_bbox": wb,
      "local_size": [round(lb[1][i]-lb[0][i],3) for i in range(3)],
      "world_size": [round(wb[1][i]-wb[0][i],3) for i in range(3)],
    }
json.dump(out, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("SPACE_OK")
