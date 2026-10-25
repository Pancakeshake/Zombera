import bpy, bmesh
ob = bpy.data.objects.get("Swat_Gloves")
assert ob is not None, "no Swat_Gloves"
mw = ob.matrix_world
bm = bmesh.new(); bm.from_mesh(ob.data); bm.verts.ensure_lookup_table()
# Delete the pair authored on the FEMALE body: her rig is parked at x +1.78, so any vertex past x = 1.0 belongs
# to the second pair. The male body sits at x ~ -0.016 and his pair spans -0.80..+0.78.
doomed = [v for v in bm.verts if (mw @ v.co).x > 1.0]
print("DELETE %d of %d verts past x=1.0" % (len(doomed), len(bm.verts)))
bmesh.ops.delete(bm, geom=doomed, context="VERTS")
bm.to_mesh(ob.data); bm.free(); ob.data.update()
pts = [mw @ v.co for v in ob.data.vertices]
print("KEPT %d verts %d polys  x %.4f..%.4f  z %.4f..%.4f" % (len(pts), len(ob.data.polygons),
      min(p.x for p in pts), max(p.x for p in pts), min(p.z for p in pts), max(p.z for p in pts)))
bpy.ops.wm.save_mainfile()
print("SAVED %s" % bpy.data.filepath)