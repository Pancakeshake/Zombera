"""Reconstruct the missing chest-regression input from the suite's own previous fitted build.

`clothes-fit\swat-padded-src.blend` is absent. The old `lab/swat-armour/base/build.blend` still holds
the unchanged 1104v/1016f `Swat Armour` source beside both UMA bodies and rigs, plus the two fitted
copies. Remove the fitted copies (and their Weighted collections) and save a new file under
artifacts/fire-gloves2 - the original build is only read.
"""
import json
import os
import sys

import bpy

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
SRC = args[args.index("--src") + 1] if "--src" in args else r"A:\Zombera\clothes-fit\chest-regress\lab\swat-armour\base\build.blend"
OUT = args[args.index("--out") + 1] if "--out" in args else r"A:\Zombera\artifacts\fire-gloves2\swat-padded-src-rebuilt.blend"
if os.path.exists(OUT):
    raise SystemExit("refusing to overwrite %s" % OUT)

bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.open_mainfile(filepath=SRC)
removed = []
for name in ("Swat Armour_M", "Swat Armour_F"):
    obj = bpy.data.objects.get(name)
    if obj is not None:
        removed.append(name)
        bpy.data.objects.remove(obj, do_unlink=True)
# KEEP the `Weighted_Optimised_Clothes_*` collections: they also hold the rigs (`Hips`,
# `Hips_Female`) that the fit's "follows its rig" check turns, so deleting them drops the rigs out
# of the scene (measured: 14/22 instead of 16/22, four rig/sleeve checks refused).
source = bpy.data.objects.get("Swat Armour")
if source is None:
    raise SystemExit("build has no Swat Armour source object")
bpy.ops.wm.save_as_mainfile(filepath=OUT)
print("REBUILT|" + json.dumps({
    "out": OUT, "removed": removed, "source_verts": len(source.data.vertices),
    "source_polys": len(source.data.polygons),
    "collections": [c.name for c in source.users_collection],
    "bodies": [n for n in ("UMA_Human_Male", "UMA_Human_Female") if bpy.data.objects.get(n)],
    "rigs": [n for n in ("Hips", "Hips_Female") if bpy.data.objects.get(n)],
}, sort_keys=True))
