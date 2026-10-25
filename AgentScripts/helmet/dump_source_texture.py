"""Save the source object's packed basecolour (and the other channels) to PNGs for inspection.

    blender -b clothes-fit/build28/steps/02-cut/cut-helmet.blend \
        --python AgentScripts/helmet/dump_source_texture.py -- --object "Swat Helmet_decision" \
        --out clothes-fit/helmet/source-texture

The bake chain's real input is this image. If the mottled patches exist here, they are authored art and no
amount of re-unwrapping or re-baking will remove them - which is the question a "the helmet has dark
patches, is it UV?" investigation has to answer before changing anything.
"""

import argparse
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", required=True)
p.add_argument("--out", required=True)
opts = p.parse_args(args)

obj = bpy.data.objects.get(opts.object)
if obj is None:
    raise SystemExit("%r not found" % opts.object)
os.makedirs(opts.out, exist_ok=True)

seen = set()
for slot in obj.material_slots:
    mat = slot.material
    if mat is None:
        print("MATERIAL none")
        continue
    print("MATERIAL %r" % mat.name)
    if not mat.use_nodes:
        continue
    for node in mat.node_tree.nodes:
        if node.type != "TEX_IMAGE" or node.image is None:
            continue
        img = node.image
        if img.name in seen:
            continue
        seen.add(img.name)
        stem = img.name if img.name.lower().endswith(".png") else "%s.png" % img.name
        path = os.path.join(opts.out, stem.replace(" ", "_"))
        # The images are PACKED in the .blend; `save()` on a packed image writes the packed buffer, which is
        # what we want, but `filepath_raw` must be set first or it writes next to the original path.
        img.filepath_raw = path
        img.file_format = "PNG"
        img.save()
        print("SAVED %-42s %s -> %s" % (img.name, tuple(img.size), path))
print("DONE_DUMP")
