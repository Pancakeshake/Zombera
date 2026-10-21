import bpy, sys
p = sys.argv[sys.argv.index("--")+1]
out = sys.argv[sys.argv.index("--")+2]
for o in list(bpy.data.objects):
    bpy.data.objects.remove(o, do_unlink=True)
bpy.ops.import_scene.fbx(filepath=p)
bpy.ops.wm.save_as_mainfile(filepath=out, compress=True)
print("CONVERTED", out)
