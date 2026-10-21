import bpy, os
PADDED = r"A:\Zombera\artifacts\pipeline\padded_textures"
bpy.ops.wm.open_mainfile(filepath=r"A:\Zombera\artifacts\pipeline\Nurse_padded.blend")
# Repoint every baked channel at its PADDED file and pack it, so the .blend is self-contained and the
# export carries the padded textures rather than the originals. pack_all cannot be used: the bake left
# some images pointing at D:\Downloads\textures\packed\... which no longer exists, so it aborts.
fixed = 0
for img in bpy.data.images:
    if not img.users or not img.name.startswith(("Nurse_", "Material_")):
        continue
    stem = img.name if img.name.lower().endswith(".png") else img.name + ".png"
    p = os.path.join(PADDED, stem)
    if not os.path.exists(p):
        print("MISSING padded file for %r" % img.name); continue
    img.filepath = p
    img.filepath_raw = p
    try:
        img.reload()
    except Exception as e:
        print("reload failed %r: %s" % (img.name, e))
    try:
        img.pack()
        print("PACKED %-34s <- %s" % (img.name, p))
        fixed += 1
    except Exception as e:
        print("pack failed %r: %s" % (img.name, e))
print("packed %d images" % fixed)
out = r"A:\Zombera\artifacts\pipeline\Nurse_padded_packed.blend"
bpy.ops.wm.save_as_mainfile(filepath=out)
print("SAVED %s" % out)
print("DONE_PACK")
