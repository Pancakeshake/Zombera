import bpy
rig = bpy.data.objects.get("UMA_Human_Male")
for f in (1, 41):
    bpy.context.scene.frame_set(f)
    bpy.context.view_layer.update()
    print("frame", f)
    for n in ("Spine1Adjust", "LowerBackAdjust", "Spine1", "LowerBack", "Hips"):
        pb = rig.pose.bones.get(n)
        if pb is None:
            print("   %-18s MISSING" % n); continue
        s = pb.matrix.to_scale()
        print("   %-18s scale (%.3f, %.3f, %.3f)  loc (%+.3f, %+.3f, %+.3f)"
              % (n, s.x, s.y, s.z, pb.matrix.translation.x, pb.matrix.translation.y, pb.matrix.translation.z))
print("PROBE_DONE")
