import bpy, os, sys
p = sys.argv[sys.argv.index("--")+1]
out = sys.argv[sys.argv.index("--")+2]
bpy.ops.wm.open_mainfile(filepath=p)
os.makedirs(out, exist_ok=True)
for img in bpy.data.images:
    if img.size[0] and "Camo" in img.name:
        f = os.path.join(out, img.name.replace(".","_"))
        if not f.lower().endswith(".png"): f += ".png"
        img.filepath_raw = f; img.file_format = "PNG"
        try:
            img.save(); print("SAVED", f, img.size[:])
        except Exception as e:
            print("FAIL", img.name, e)
