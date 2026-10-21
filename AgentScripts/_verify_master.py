import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
o = bpy.data.objects.get("Shirt_Shell")
r = {"present": o is not None, "total_objects": len(bpy.data.objects),
     "armatures": sorted(x.name for x in bpy.data.objects if x.type=="ARMATURE")}
if o:
    r["verts"] = len(o.data.vertices)
    r["collections"] = [c.name for c in o.users_collection]
    r["materials"] = [m.name if m else None for m in o.data.materials]
    r["parent"] = o.parent.name if o.parent else None
    r["mods"] = [(m.type, m.object.name if getattr(m,"object",None) else None) for m in o.modifiers]
    r["uv_layers"] = [uv.name for uv in o.data.uv_layers]
    r["dupe_materials"] = [m.name for m in bpy.data.materials if m.name.startswith("Shirt_White")]
    # distance from shell to body
    from mathutils.bvhtree import BVHTree
    body = bpy.data.objects["UMA_Human_Male"]
    bp = [body.matrix_world @ v.co for v in body.data.vertices]
    bt = BVHTree.FromPolygons(bp, [tuple(f.vertices) for f in body.data.polygons], all_triangles=False)
    ds = sorted(bt.find_nearest(o.matrix_world @ v.co)[3] for v in o.data.vertices)
    r["dist_to_body_m"] = {"min": round(ds[0],5), "median": round(ds[len(ds)//2],5),
                           "p90": round(ds[int(len(ds)*0.9)],5), "max": round(ds[-1],5)}
json.dump(r, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("VERIFY_OK")
