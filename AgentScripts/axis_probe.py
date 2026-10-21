import bpy
def probe(label, path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    m = max((o for o in bpy.data.objects if o.type == "MESH"), key=lambda o: len(o.data.vertices), default=None)
    a = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    print("=== %s ===" % label)
    if m:
        import math
        e = [round(math.degrees(v),2) for v in m.rotation_euler]
        print("  MESH %r rotEulerDeg=%s loc=%s scale=%s parent=%r" % (m.name, e,
              tuple(round(v,4) for v in m.location), tuple(round(v,4) for v in m.scale),
              m.parent.name if m.parent else None))
        # local (unrotated) extents vs world extents
        print("     local dims=%s   world dims=%s" % (
            tuple(round(v,3) for v in m.data.vertices[0].co.__class__(
                (max(v.co.x for v in m.data.vertices)-min(v.co.x for v in m.data.vertices),
                 max(v.co.y for v in m.data.vertices)-min(v.co.y for v in m.data.vertices),
                 max(v.co.z for v in m.data.vertices)-min(v.co.z for v in m.data.vertices)))),
            tuple(round(v,3) for v in m.dimensions)))
    if a:
        b = a.data.bones[0]
        print("  ARM  %r loc=%s scale=%s bone0=%r head_local=%s" % (a.name,
              tuple(round(v,4) for v in a.location), tuple(round(v,4) for v in a.scale),
              b.name, tuple(round(v,3) for v in b.head_local)))
probe("ORIGINAL FBX", r"A:\Zombera\Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx")
probe("MY EXPORT",    r"A:\Zombera\artifacts\export\Nurse_rigged.fbx")
