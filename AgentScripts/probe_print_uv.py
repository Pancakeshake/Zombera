"""Bounding box, in UV space, of the BRIGHT print on a garment's albedo.

The chest conform stretches texels wherever it moves vertices, and the SWAT lettering is the one part of the atlas
where that is visible. To move that patch rigidly its extent has to be known, and the print is the brightest thing
in the atlas, so the extent is measurable rather than guessed.

    blender -b <blend> --python AgentScripts\\probe_print_uv.py -- --object "Swat Armour_M" --threshold 0.72
"""

import sys

import bpy

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []
name, threshold = "", 0.72
i = 0
while i < len(tail):
    if tail[i] == "--object" and i + 1 < len(tail):
        name = tail[i + 1]
        i += 2
    elif tail[i] == "--threshold" and i + 1 < len(tail):
        threshold = float(tail[i + 1])
        i += 2
    else:
        i += 1

obj = bpy.data.objects.get(name)
image = None
for slot in obj.material_slots:
    mat = slot.material
    if mat is None or not mat.use_nodes:
        continue
    for node in mat.node_tree.nodes:
        if node.type == "TEX_IMAGE" and node.image is not None:
            image = node.image
            break
    if image is not None:
        break
if image is None:
    raise SystemExit("no image on %s" % name)

width, height = image.size
pixels = list(image.pixels)
u0, v0, u1, v1, hits = 1.0, 1.0, 0.0, 0.0, 0
for y in range(height):
    for x in range(width):
        index = (y * width + x) * 4
        r, g, b = pixels[index], pixels[index + 1], pixels[index + 2]
        if (r + g + b) / 3.0 < threshold:
            continue
        hits += 1
        u, v = x / float(width), y / float(height)
        u0, v0, u1, v1 = min(u0, u), min(v0, v), max(u1, u), max(v1, v)
print("PRINT_UV image=%s %dx%d bright=%d bbox u %.3f..%.3f v %.3f..%.3f"
      % (image.name, width, height, hits, u0, u1, v0, v1), flush=True)
