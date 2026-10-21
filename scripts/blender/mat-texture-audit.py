"""Report which images each material in a .blend actually samples, and whether they are packed.

Stage 4 logs `missing: ['Material_1_basecolor']` and still reports success, so the question this answers
is whether that image is used by the exported character at all - if no material references it, the
"missing" line is noise; if one does, the model ships with an unsampled slot.

Usage: blender --background --factory-startup --python mat-texture-audit.py -- <blend> [object]
"""
import sys

import bpy

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
blend = args[0]
obj_name = args[1] if len(args) > 1 else "Nurse"

bpy.ops.wm.open_mainfile(filepath=blend)

mesh = bpy.data.objects.get(obj_name)
print("MA blend=%s" % blend)
if mesh is None:
    print("MA OBJECT %r NOT FOUND" % obj_name)
    sys.exit(0)

slots = [s.material for s in mesh.material_slots]
print("MA object=%s  material slots=%d  ->  %s" % (obj_name, len(slots), [m.name if m else None for m in slots]))

for mat in slots:
    if mat is None:
        continue
    print("MA material %r  use_nodes=%s" % (mat.name, mat.use_nodes))
    if not mat.use_nodes:
        continue
    for node in mat.node_tree.nodes:
        if node.type != "TEX_IMAGE":
            continue
        img = node.image
        if img is None:
            print("MA     %-18s -> <no image>" % node.name)
            continue
        # Whole-image stats, NOT a sample. `img.pixels[0:4096]` reads only the first 1024 pixels - one
        # corner of the atlas - and reported p50=0.1608 black=0.339 for an image that measures
        # p50=0.2340 black=0.110 across the whole thing in diag-padded-swap.py. Two diagnostics giving
        # different numbers for the same image is a trap, so read it all. foreach_get into a flat list is
        # the fast path; iterating img.pixels directly on a 2048^2 image takes minutes.
        buf = [0.0] * (img.size[0] * img.size[1] * 4)
        img.pixels.foreach_get(buf)
        lum = buf[0::4]
        p50 = sorted(lum)[len(lum) // 2]
        black = sum(1 for v in lum if v < 0.02) / max(1, len(lum))
        print("MA     %-18s -> %-28s packed=%-5s filepath=%s"
              % (node.name, img.name, img.packed_file is not None, img.filepath))
        print("MA     %-18s    p50=%.4f black=%.3f  (%dx%d)"
              % ("", p50, black, img.size[0], img.size[1]))

# Every image in the file, so an orphan is identifiable as an orphan.
print("MA all images:")
for img in bpy.data.images:
    print("MA     %-30s users=%d packed=%s fp=%s"
          % (img.name, img.users, img.packed_file is not None, img.filepath))
print("DONE_MA")
