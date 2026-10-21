import bpy, bmesh
obj = bpy.data.objects["Camo_Pants_WORK"]
me = obj.data
bm = bmesh.new(); bm.from_mesh(me)
seam = [e for e in bm.edges if e.seam]
print("seam edges in bmesh:", len(seam))
# group seams by direction so we can say what they are
import mathutils
zs = [ (e.verts[0].co.z + e.verts[1].co.z)/2 for e in seam ]
print("seam z range %.3f .. %.3f" % (min(zs), max(zs)))
bm.free()
print("PROBE_DONE")
