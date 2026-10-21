import bpy
for n in ("pants_01","pants_02","pants_03","pants_09"):
    o = bpy.data.objects.get(n)
    if o is None: continue
    me = o.data
    uvs = len(me.uv_layers)
    vals = []
    if uvs:
        d = me.uv_layers[0].data
        vals = [(round(d[i].uv.x,3), round(d[i].uv.y,3)) for i in range(0, min(len(d), 6))]
    mats = [m.name if m else None for m in me.materials]
    print("%-9s verts %4d loops %4d uvlayers %d mats %s sample %s" % (n, len(me.vertices), len(me.loops), uvs, mats, vals))
print("PROBE_DONE")
