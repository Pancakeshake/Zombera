import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
o = bpy.data.objects.get("BackPack_Retopo.001")
s = bpy.data.objects.get("BackPack_Retopo")
print("CHILD parent=%s type=%s  PARENT=%s" % (o.parent.name if o.parent else None, o.parent_type, s.name))
print("PARENT_OF_STRAPS=%s" % (s.parent.name if s.parent else None))
