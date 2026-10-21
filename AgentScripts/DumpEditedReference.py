import json, bpy
from mathutils import Vector
A = bpy.data.objects["Shirt_A"]; B = bpy.data.objects["Shirt_B"]
def pts(o):
    dg = bpy.context.evaluated_depsgraph_get(); ev = o.evaluated_get(dg); me = ev.to_mesh()
    mw = o.matrix_world; out = [list(mw @ v.co) for v in me.vertices]; ev.to_mesh_clear(); return out
a = pts(A); b = pts(B)
off = Vector((sorted(q[0]-p[0] for q,p in zip(b,a))[len(a)//2],
              sorted(q[1]-p[1] for q,p in zip(b,a))[len(a)//2],
              sorted(q[2]-p[2] for q,p in zip(b,a))[len(a)//2]))
aligned = [[q[0]-off.x, q[1]-off.y, q[2]-off.z] for q in b]
with open(r"A:\Zombera\clothes-fit\edited-reference.json","w",encoding="utf-8") as fh:
    json.dump({"White_Shirt_M": aligned}, fh)
print("WROTE edited-reference.json offset", tuple(round(v,4) for v in off))
