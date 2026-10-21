import bpy
print("objects:", len(bpy.data.objects), "meshes:", len(bpy.data.meshes))
names = [o.name for o in bpy.data.objects]
print("first 20:", names[:20])
print("PROBE_DONE")
