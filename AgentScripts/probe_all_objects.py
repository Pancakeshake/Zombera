import bpy
print("=== collections ===")
for c in bpy.data.collections:
    print("  %-40s %d objects" % (c.name, len(c.objects)))
print("=== mesh objects (all) ===")
for o in sorted(bpy.data.objects, key=lambda x: x.name):
    if o.type == "MESH":
        colls = ",".join(c.name for c in o.users_collection)
        print("  %-28s %5d verts  [%s]" % (o.name, len(o.data.vertices), colls))
print("PROBE_DONE")
