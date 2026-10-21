import bpy, math
bad = 0
for name in ("Camo_Pants_M","Camo_Pants_F"):
    o = bpy.data.objects.get(name)
    if o is None: continue
    nan = 0; huge = 0; mn = 1e9; mx = -1e9
    for v in o.data.vertices:
        for c in (v.co.x, v.co.y, v.co.z):
            if math.isnan(c) or math.isinf(c):
                nan += 1
            else:
                mn = min(mn, c); mx = max(mx, c)
                if abs(c) > 1e4:
                    huge += 1
    print("%-14s nan/inf coords %d   huge %d   range %.3f .. %.3f" % (name, nan, huge, mn, mx))
    bad += nan
print("total bad:", bad)
print("PROBE_DONE")
