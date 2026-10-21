import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
out = {}
for n in ("UMA_Human_Male","Camo_pants_Retopo","Camo_Hat_Retopo","BackPack_Retopo"):
    o = bpy.data.objects.get(n)
    if not o: continue
    loc, rot, sc = o.matrix_world.decompose()
    ploc, prot, psc = o.matrix_parent_inverse.decompose()
    bloc, brot, bsc = o.matrix_basis.decompose()
    out[n] = {
        "parent": o.parent.name if o.parent else None,
        "world_scale": [round(c,5) for c in sc],
        "world_loc": [round(c,4) for c in loc],
        "parentInverse_scale": [round(c,3) for c in psc],
        "basis_scale": [round(c,5) for c in bsc],
    }
json.dump(out, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("XFORM_OK")
