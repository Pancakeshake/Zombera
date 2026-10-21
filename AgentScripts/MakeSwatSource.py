"""Make a clean PIPELINE INPUT file: the build's bodies, rigs and sources, minus the fitted garments.

`EquipClothesOnUmaBody.py` reads garment SOURCES by object name and writes fitted copies into a per-body
collection, clearing whatever it finds there. Running it on a finished build therefore regenerates every garment
in that collection - which would discard hand-authored work. This strips the fitted copies first, so the result
is the master plus whatever new source objects the build had picked up, and the pipeline can be pointed at a
subset of garments without touching the rest.

Read-only on its input; writes `--out`.

  blender --background <build.blend> --python AgentScripts/MakeSwatSource.py -- --out <clean.blend>
"""

import argparse
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--out", required=True)
p.add_argument("--keep-prefix", default="Swat ",
               help="semicolon list of object-name prefixes that mark a garment SOURCE to keep in the file")
opts = p.parse_args(args)

BODY_SUFFIXES = ("_M", "_F")
# Anything the pipeline generates for a body, plus any hand-authored duplicate of a source.
SOURCES = ["White_Shirt", "Camo_Pants", "Camo_Hat", "Camo_boots", "Backpack"]

removed = []
for obj in list(bpy.data.objects):
    if obj.type != "MESH":
        continue
    if any(obj.name == s + suf for s in SOURCES for suf in BODY_SUFFIXES):
        removed.append(obj.name)
        bpy.data.objects.remove(obj, do_unlink=True)
        continue
    if obj.name.endswith(".001") and obj.name.split(".")[0] in SOURCES:
        removed.append(obj.name)
        bpy.data.objects.remove(obj, do_unlink=True)

# the per-body collections the pipeline builds into
for coll_name in ("Outfit 1 M", "Outfit 1 F", "Weighted_Optimised_Clothes_Male",
                  "Weighted_Optimised_Clothes_Female"):
    coll = bpy.data.collections.get(coll_name)
    if coll is None:
        continue
    for obj in list(coll.objects):
        if obj.type == "MESH":
            removed.append(obj.name)
            bpy.data.objects.remove(obj, do_unlink=True)

kept = sorted(o.name for o in bpy.data.objects
              if o.type == "MESH" and o.name.startswith(tuple(opts.keep_prefix.split(";"))))
print("CLEAN removed %d generated object(s): %s" % (len(removed), ", ".join(sorted(removed))))
print("CLEAN kept SWAT sources: %s" % ", ".join(kept))
print("CLEAN sources still present: %s"
      % ", ".join(sorted(s for s in SOURCES if bpy.data.objects.get(s))))
bpy.ops.wm.save_as_mainfile(filepath=opts.out)
print("CLEAN saved %s" % opts.out)
