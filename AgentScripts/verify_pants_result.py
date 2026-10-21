# Verification for a baked/padded garment: geometry, UVs, material wiring, and the on-disk atlas
# statistics the pipeline uses to catch an unpadded shipping texture (p05 / black%).
# Usage: blender --background --factory-startup --python AgentScripts/verify_pants_result.py -- <blend> <object> [png ...]
import os
import sys

import bpy
import numpy as np

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
BLEND, NAME = argv[0], argv[1]
PNGS = argv[2:]

bpy.ops.wm.open_mainfile(filepath=BLEND)
o = bpy.data.objects.get(NAME)
if o is None:
    raise SystemExit("object %r not found; have %s" % (NAME, [x.name for x in bpy.data.objects if x.type == "MESH"]))

me = o.data
tris = sum(len(p.vertices) - 2 for p in me.polygons)
quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
ngons = sum(1 for p in me.polygons if len(p.vertices) > 4)
print("GEOM|verts=%d|polys=%d|tris=%d|quads=%d|ngons=%d|quad_pct=%.1f%%"
      % (len(me.vertices), len(me.polygons), tris, quads, ngons, 100.0 * quads / max(1, len(me.polygons))))
print("DIMS|%s" % (tuple(round(v, 4) for v in o.dimensions),))

for uv in me.uv_layers:
    d = uv.data
    if len(d) == 0:
        print("UV|%s|EMPTY" % uv.name)
        continue
    us = np.empty(len(d) * 2, dtype=np.float32)
    d.foreach_get("uv", us)
    us = us.reshape(-1, 2)
    inside = np.count_nonzero((us >= 0.0).all(axis=1) & (us <= 1.0).all(axis=1))
    print("UV|%s|loops=%d|u=[%.3f,%.3f]|v=[%.3f,%.3f]|inside01=%.1f%%"
          % (uv.name, len(d), us[:, 0].min(), us[:, 0].max(), us[:, 1].min(), us[:, 1].max(),
             100.0 * inside / len(d)))

for slot in o.material_slots:
    m = slot.material
    print("MAT|%s" % (m.name if m else None))
    if not m:
        continue
    print("  PBR|metallic=%.3f|roughness=%.3f" % (m.metallic, m.roughness))
    if getattr(m, "use_nodes", False):
        for n in m.node_tree.nodes:
            if n.type != "TEX_IMAGE":
                continue
            img = n.image
            print("  TEX|%s|img=%s|size=%s|packed=%s|file=%s"
                  % (n.name, img.name if img else None, tuple(img.size) if img else None,
                     bool(img and img.packed_file), (img.filepath if img else "")))

print("DISK_ATLASES")
for p in PNGS:
    if not os.path.exists(p):
        print("  MISSING %s" % p)
        continue
    img = bpy.data.images.load(p)
    w, h = img.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    buf = buf.reshape(-1, 4)[:, :3]
    lum = buf @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)
    black = 100.0 * np.count_nonzero(lum < 1e-6) / lum.size
    print("  %-34s %dx%d  lum p05=%.4f p50=%.4f p95=%.4f  black=%.2f%%  %.2f MB"
          % (os.path.basename(p), w, h, np.percentile(lum, 5), np.percentile(lum, 50),
             np.percentile(lum, 95), black, os.path.getsize(p) / 1024 / 1024))
    bpy.data.images.remove(img)
print("VERIFY_DONE")
