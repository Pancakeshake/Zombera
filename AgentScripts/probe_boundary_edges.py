import bpy, collections, sys
obj = bpy.data.objects.get("Swat Pants_M")
me = obj.data
use = collections.Counter()
for p in me.polygons:
    vs = list(p.vertices)
    for i in range(len(vs)):
        a, b = vs[i], vs[(i+1) % len(vs)]
        use[(a,b) if a<b else (b,a)] += 1
border = [e for e,c in use.items() if c == 1]
print("BOUNDARY %d edge(s)" % len(border))
mw = obj.matrix_world
z0, z1 = 0.90, 1.10
x0, x1, y0, y1 = -0.13, 0.13, 0.02, 0.16
for a, b in border:
    pa, pb = mw @ me.vertices[a].co, mw @ me.vertices[b].co
    mid = (pa + pb) * 0.5
    if x0 <= mid.x <= x1 and y0 <= mid.y <= y1 and z0 <= mid.z <= z1:
        print("  in box: %.4f %.4f %.4f  len %.4f" % (mid.x, mid.y, mid.z, (pa-pb).length))