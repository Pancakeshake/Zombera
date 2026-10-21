import bpy
def probe(label, path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    m = max((o for o in bpy.data.objects if o.type=="MESH"), key=lambda o: len(o.data.vertices))
    xs=[v.co.x for v in m.data.vertices]; ys=[v.co.y for v in m.data.vertices]; zs=[v.co.z for v in m.data.vertices]
    le=(max(xs)-min(xs), max(ys)-min(ys), max(zs)-min(zs))
    import math
    print("PROBE %-24s LOCAL extents=(%7.3f,%7.3f,%7.3f) localHeight=%s objRotX=%6.1f worldDims=%s" % (
        label, le[0], le[1], le[2], "XYZ"[le.index(max(le))],
        math.degrees(m.rotation_euler.x), tuple(round(v,3) for v in m.dimensions)))
probe("ORIGINAL", r"A:\Zombera\Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx")
probe("MY-EXPORT(old)", r"A:\Zombera\artifacts\export\Nurse_rigged.fbx")
