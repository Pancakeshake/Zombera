import bpy
for ob in bpy.data.objects:
    if ob.type == "MESH" and "Pants" in ob.name:
        me = ob.data
        use = sum(1 for e in me.edges if e.use_seam)
        attrs = [a.name for a in getattr(me, "attributes", [])]
        print("  %-22s verts=%d  use_seam=%d  attributes=%s" % (ob.name, len(me.vertices), use, attrs[:8]))
print("PROBE_DONE")
