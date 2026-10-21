import bpy
for label, path, obj in (
    ("RETOPO(no uv fix)", r"A:\Zombera\artifacts\pipeline\Nurse_1000.blend", "Nurse"),
    ("BAKED(uv fixed)",   r"A:\Zombera\artifacts\pipeline\Nurse_baked.blend", "Nurse"),
):
    bpy.ops.wm.open_mainfile(filepath=path)
    m = bpy.data.objects.get(obj)
    if m is None:
        print("%s : object %r missing" % (label, obj)); continue
    uv = m.data.uv_layers.active
    poly_count = len(m.data.polygons)
    quads = sum(1 for p in m.data.polygons if len(p.vertices) == 4)
    # UV area coverage: how much of 0..1 the UVs actually use, and island count by edge discontinuity.
    us = [l.uv[0] for l in uv.data]; vs = [l.uv[1] for l in uv.data]
    print("%-20s verts=%-5d polys=%-5d quads=%5.1f%%  uv=%r  U %.3f..%.3f  V %.3f..%.3f"
          % (label, len(m.data.vertices), poly_count, 100.0*quads/poly_count, uv.name,
             min(us), max(us), min(vs), max(vs)))
    print("%-20s materials=%s  images=%s" % ("", [x.name if x else None for x in m.data.materials],
          [i.name for i in bpy.data.images if i.users]))
