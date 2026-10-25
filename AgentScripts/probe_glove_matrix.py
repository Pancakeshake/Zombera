import bpy
for name in ("Swat_Gloves_M", "Swat_Gloves_M.002"):
    ob = bpy.data.objects.get(name)
    if ob is None:
        continue
    loc, rot, scale = ob.matrix_world.decompose()
    axis = rot.to_axis_angle()
    print("%s" % name)
    print("   loc   %.4f %.4f %.4f" % (loc.x, loc.y, loc.z))
    print("   rot   %.3f deg about (%.3f, %.3f, %.3f)" % (axis[1] * 57.2958, axis[0].x, axis[0].y, axis[0].z))
    print("   scale %.4f %.4f %.4f" % (scale.x, scale.y, scale.z))
    print("   parent %s  origin_local %s" % (ob.parent.name if ob.parent else None, tuple(round(v,4) for v in ob.matrix_local.translation)))