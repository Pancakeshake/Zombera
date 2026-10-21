"""Hide everything that is not the fitting gallery, in the VIEWPORT as well as the render, and save.

`BuildFittingGallery.py` only set `hide_render`, so the master's own bodies, clothes, vehicles and props stayed
visible while orbiting the gallery - the gallery bodies stood inside the originals. This hides both ways and
covers every collection, so the only thing left on screen is the grid.

Run:
  blender --background <gallery.blend> --python AgentScripts/HideNonGallery.py -- [--dry-run]
"""

import sys

import bpy

argv = sys.argv
dry = "--dry-run" in argv

coll = bpy.data.collections.get("FittingGallery")
if coll is None:
    raise SystemExit("no FittingGallery collection in this file")

keep = set(coll.objects)
hidden = 0
for obj in bpy.data.objects:
    if obj in keep:
        obj.hide_render = False
        obj.hide_viewport = False
        continue
    obj.hide_render = True
    obj.hide_viewport = True
    hidden += 1

# the originals by name, in case a body is linked into the gallery collection by accident
for name in ("UMA_Human_Male", "UMA_Human_Female"):
    obj = bpy.data.objects.get(name)
    if obj is not None:
        obj.hide_render = True
        obj.hide_viewport = True
        print("  forced hidden: %s" % name)

print("gallery keeps %d objects, hid %d others (viewport + render)" % (len(keep), hidden))

if not dry:
    bpy.ops.wm.save_mainfile()
    print("SAVED %s" % bpy.data.filepath)
print("PROBE_DONE")
