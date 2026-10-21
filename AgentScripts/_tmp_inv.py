import bpy
names = ["White_Shirt", "Camo_Pants", "Camo_Hat", "Camo_boots", "Backpack",
         "Swat Armour", "Swat Pants", "Swat Boots", "Swat Helmet", "Swat Gloves"]
for n in names:
    o = bpy.data.objects.get(n)
    if o is None:
        print("BND %-14s MISSING" % n); continue
    pts = [o.matrix_world @ v.co for v in o.data.vertices]
    xs=[p.x for p in pts]; ys=[p.y for p in pts]; zs=[p.z for p in pts]
    print("BND %-14s %4dv %4df  x %+.3f..%+.3f (%.3f)  y %+.3f..%+.3f (%.3f)  z %+.3f..%+.3f (%.3f)  uv %d  vg %d  mats %s"
          % (n, len(pts), len(o.data.polygons),
             min(xs), max(xs), max(xs)-min(xs), min(ys), max(ys), max(ys)-min(ys),
             min(zs), max(zs), max(zs)-min(zs), len(o.data.uv_layers), len(o.vertex_groups),
             [s.material.name for s in o.material_slots if s.material]))
