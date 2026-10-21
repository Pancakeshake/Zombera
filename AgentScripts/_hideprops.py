import bpy, sys
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
for n in ("Shirt_Fix","Shirt_Real"):
    o = bpy.data.objects.get(n)
    if o is None:
        print("MISSING", n)
        continue
    o.hide_set(True)
    o.hide_viewport = True
    o.hide_render = True
    print("HID %-12s hide_set=%s hide_viewport=%s" % (n, o.hide_set, o.hide_viewport))
vl = bpy.context.view_layer
print("VISIBLE IN VIEWPORT:",
      [o.name for o in bpy.data.objects if not o.hide_viewport and not o.hide_get()])
bpy.ops.wm.save_as_mainfile(filepath=p, compress=True)
print("SAVED")
