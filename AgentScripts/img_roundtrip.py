import bpy
import numpy as np
import os

names = ["Swat Gloves_basecolor_1024.png", "Swat Gloves_roughness_1024.png", "Swat Gloves_metallic_1024.png"]
for name in names:
    img = bpy.data.images.get(name)
    if img is None:
        print("missing", name, flush=True)
        continue
    w, h = img.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    rgba = buf.reshape(h, w, 4)
    print("READ %-40s at(0.5,0.5)=%s mean=%.4f" % (name, np.round(rgba[512, 512], 3), rgba[:, :, :3].mean()), flush=True)

outdir = os.path.abspath("clothes-fit/gloves/tex/probe")
os.makedirs(outdir, exist_ok=True)
for i, level in enumerate((0.1, 0.5, 0.9)):
    arr = np.full((64, 64, 4), level, dtype=np.float32)
    arr[..., 3] = 1.0
    img = bpy.data.images.new("probe_%d" % i, 64, 64, alpha=False)
    img.colorspace_settings.name = "Non-Color"
    img.pixels.foreach_set(arr.ravel())
    img.filepath_raw = os.path.join(outdir, "probe_%d.png" % i)
    img.file_format = "PNG"
    img.save()
    print("WROTE probe_%d level=%.2f size=%d" % (i, level, os.path.getsize(img.filepath_raw)), flush=True)
