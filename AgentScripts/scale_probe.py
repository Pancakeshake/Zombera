import bpy
def probe(label, path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    m = max((o for o in bpy.data.objects if o.type == "MESH"), key=lambda o: len(o.data.vertices), default=None)
    a = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if m is None:
        print("%-14s NO MESH" % label); return
    # dimensions = world-space size, which is what a consumer sees
    print("%-14s mesh=%r dims=%s objScale=%s" % (label, m.name,
          tuple(round(v,3) for v in m.dimensions), tuple(round(v,4) for v in m.scale)))
    if a:
        print("%-14s   armature=%r bones=%d armScale=%s" % ("", a.name, len(a.data.bones),
              tuple(round(v,4) for v in a.scale)))
probe("MY EXPORT", r"A:\Zombera\artifacts\export\Nurse_rigged.fbx")
probe("ORIGINAL",  r"A:\Zombera\Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx")
probe("INBOX GLOCK", r"A:\Zombera\Assets\00_Inbox\Models\Glock.fbx")
