import bpy, math
from mathutils import Matrix, Vector
o = bpy.data.objects["Camo_Hat_M"]
if o.mode != "OBJECT":
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.mode_set(mode="OBJECT")
cur = o.matrix_world.copy()
ref_vals = list(o.get("ref_matrix", []))
print("ref_matrix present:", len(ref_vals) == 16)
if len(ref_vals) != 16:
    print("PROBE_DONE"); raise SystemExit
ref = Matrix([[ref_vals[r*4+c] for c in range(4)] for r in range(4)])
print("current loc  (%.5f, %.5f, %.5f) scale (%.5f, %.5f, %.5f)" %
      (cur.translation.x, cur.translation.y, cur.translation.z,
       cur.to_scale().x, cur.to_scale().y, cur.to_scale().z))
print("baseline loc (%.5f, %.5f, %.5f) scale (%.5f, %.5f, %.5f)" %
      (ref.translation.x, ref.translation.y, ref.translation.z,
       ref.to_scale().x, ref.to_scale().y, ref.to_scale().z))
d = cur.translation - ref.translation
print("translation delta (%.5f, %.5f, %.5f)" % (d.x, d.y, d.z))
sc = cur.to_scale(); rs = ref.to_scale()
print("scale multiplier  (%.5f, %.5f, %.5f)" % (sc.x/rs.x, sc.y/rs.y, sc.z/rs.z))
rel = ref.inverted() @ cur
e = rel.to_euler()
print("relative rotation (deg) (%.3f, %.3f, %.3f)" % (math.degrees(e.x), math.degrees(e.y), math.degrees(e.z)))
# did the mesh itself change?
mw = cur
pts = [mw @ v.co for v in o.data.vertices]
print("world bbox x %.4f..%.4f y %.4f..%.4f z %.4f..%.4f" %
      (min(p.x for p in pts), max(p.x for p in pts),
       min(p.y for p in pts), max(p.y for p in pts),
       min(p.z for p in pts), max(p.z for p in pts)))
print("local bbox  x %.4f..%.4f y %.4f..%.4f z %.4f..%.4f" %
      (min(v.co.x for v in o.data.vertices), max(v.co.x for v in o.data.vertices),
       min(v.co.y for v in o.data.vertices), max(v.co.y for v in o.data.vertices),
       min(v.co.z for v in o.data.vertices), max(v.co.z for v in o.data.vertices)))
print("PROBE_DONE")
