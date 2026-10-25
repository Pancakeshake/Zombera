import bpy
ob = bpy.data.objects.get("Swat_Gloves_M.002")
mw = ob.matrix_world
pts = [mw @ v.co for v in ob.data.vertices]
import json
json.dump({"name": ob.name, "points": [[round(c,6) for c in p] for p in pts],
           "tris": [list(p.vertices) for p in ob.data.polygons], "uvs": None},
          open(r"A:\Zombera\clothes-fit\glove-src\moved-right.json", "w"))
print("DUMPED %d verts" % len(pts))