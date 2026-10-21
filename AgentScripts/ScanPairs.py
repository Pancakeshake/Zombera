import bpy
from mathutils import Vector
def pts(o):
    dg = bpy.context.evaluated_depsgraph_get(); ev = o.evaluated_get(dg); me = ev.to_mesh()
    mw = o.matrix_world; out=[mw @ v.co for v in me.vertices]; ev.to_mesh_clear(); return out
def med(vals):
    s=sorted(vals); return s[len(s)//2]
print("file:", bpy.data.filepath)
names = [o.name for o in bpy.data.objects if o.type == "MESH"]
pairs = [(a,b) for a in names for b in names if a.endswith("_A") and b == a[:-2] + "_B"]
for a,b in pairs:
    A, B = pts(bpy.data.objects[a]), pts(bpy.data.objects[b])
    if len(A)!=len(B):
        print("  %-10s vs %-10s  topology differs %d/%d" % (a,b,len(A),len(B))); continue
    raw=[B[i]-A[i] for i in range(len(A))]
    off=Vector((med([d.x for d in raw]), med([d.y for d in raw]), med([d.z for d in raw])))
    res=[(raw[i]-off).length for i in range(len(A))]
    moved=[r for r in res if r>0.001]
    print("  %-10s vs %-10s  offset (%+.3f,%+.3f,%+.3f)  moved>1mm %d  max %.4f m"
          % (a,b,off.x,off.y,off.z,len(moved),max(res) if res else 0.0))
print("PROBE_DONE")
