import bpy
import numpy as np

def stats(label, image):
    w, h = image.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    image.pixels.foreach_get(buf)
    rgba = buf.reshape(-1, 4)
    print("%-46s size=%s cs=%s rgb mean=%.4f p50=%.4f p95=%.4f max=%.4f" % (
        label, tuple(image.size), image.colorspace_settings.name,
        rgba[:, :3].mean(), np.percentile(rgba[:, 0], 50), np.percentile(rgba[:, 0], 95), rgba[:, :3].max()), flush=True)

for img in bpy.data.images:
    if img.name.startswith("Swat_Gloves") or img.name.startswith("Swat Gloves"):
        stats(img.name, img)
