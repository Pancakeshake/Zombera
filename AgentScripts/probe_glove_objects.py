import bpy
print("OBJECTS")
for ob in bpy.data.objects:
    if ob.type == "MESH" and ("Glove" in ob.name or "glove" in ob.name):
        mw = ob.matrix_world
        pts = [mw @ v.co for v in ob.data.vertices]
        if not pts:
            continue
        c = [sum(p[k] for p in pts)/len(pts) for k in range(3)]
        print("  %-24s verts=%4d polys=%4d centroid %.4f %.4f %.4f  loc=%s  colls=%s"
              % (ob.name, len(pts), len(ob.data.polygons), c[0], c[1], c[2],
                 tuple(round(v,4) for v in ob.location), [c.name for c in ob.users_collection]))