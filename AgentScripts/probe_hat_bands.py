import bpy
from mathutils import Vector
dg = bpy.context.evaluated_depsgraph_get()
o = bpy.data.objects["Camo_Hat_M"]
ev = o.evaluated_get(dg); me = ev.to_mesh(); mw = o.matrix_world
pts = [mw @ v.co for v in me.vertices]
ev.to_mesh_clear()
zs = sorted(p.z for p in pts)
lo, hi = zs[0], zs[-1]
print("hat z %.4f .. %.4f" % (lo, hi))
bands = 10
for b in range(bands):
    a = lo + (hi-lo)*b/bands
    c = lo + (hi-lo)*(b+1)/bands
    seg = [p for p in pts if a <= p.z < c]
    if not seg: continue
    print("  z %.3f-%.3f  n %3d  x %.3f..%.3f (%.3f)  y %.3f..%.3f (%.3f)" %
          (a, c, len(seg), min(p.x for p in seg), max(p.x for p in seg),
           max(p.x for p in seg)-min(p.x for p in seg),
           min(p.y for p in seg), max(p.y for p in seg),
           max(p.y for p in seg)-min(p.y for p in seg)))
# skull for reference
body = bpy.data.objects["UMA_Human_Male"]
ev = body.evaluated_get(dg); bm = ev.to_mesh(); bw = body.matrix_world
bp = [bw @ v.co for v in bm.vertices]
ev.to_mesh_clear()
sk = [p for p in bp if p.z >= 1.7225]
print("skull z %.4f..%.4f  x %.3f..%.3f  y %.3f..%.3f" %
      (min(p.z for p in sk), max(p.z for p in sk),
       min(p.x for p in sk), max(p.x for p in sk),
       min(p.y for p in sk), max(p.y for p in sk)))
for b in range(6):
    a = 1.7225 + (max(p.z for p in sk)-1.7225)*b/6
    c = 1.7225 + (max(p.z for p in sk)-1.7225)*(b+1)/6
    seg = [p for p in sk if a <= p.z < c]
    if not seg: continue
    print("  skull z %.3f-%.3f n %3d  x %.3f..%.3f  y %.3f..%.3f" %
          (a, c, len(seg), min(p.x for p in seg), max(p.x for p in seg),
           min(p.y for p in seg), max(p.y for p in seg)))
print("PROBE_DONE")
