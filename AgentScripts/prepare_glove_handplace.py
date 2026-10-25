"""Make the AUTHORED glove source visible and active in a copy of a build, for a hand placement in the GUI.

The source set lives in `Clothes Source`, which the deliverable view hides, so the authored `Swat Gloves` object
is not reachable in a shipped build. This opens it up, hides the two FITTED gloves so the source is the only
glove in view, and leaves the body and the rest of the outfit for context.

  blender -b clothes-fit\build75.blend --python AgentScripts\prepare_glove_handplace.py -- \
      --out clothes-fit\build75-gloves.blend
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
out = args[args.index("--out") + 1] if "--out" in args else ""
SOURCE_OBJECT = "Swat Gloves"
FITTED = ("Swat Gloves_M", "Swat Gloves_F")

if not out:
    raise SystemExit("--out is required")

col = bpy.data.collections.get("Clothes Source")
if col is None:
    raise SystemExit("no 'Clothes Source' collection in %s" % bpy.data.filepath)
col.hide_viewport = False

# THE VIEW LAYER HAS ITS OWN TWO SWITCHES, and the data-level `hide_viewport` above is neither of them. A
# collection the deliverable view hid is still un-selectable while its LAYER collection is excluded or hidden,
# and the first attempt reported `selected=0` for exactly that reason.
def layer_collection_for(name):
    def walk(lc):
        if lc.collection.name == name:
            return lc
        for child in lc.children:
            found = walk(child)
            if found is not None:
                return found
        return None
    return walk(bpy.context.view_layer.layer_collection)


lc = layer_collection_for("Clothes Source")
if lc is not None:
    lc.exclude = False
    lc.hide_viewport = False
    lc.collection.hide_viewport = False

ob = bpy.data.objects.get(SOURCE_OBJECT)
if ob is None:
    raise SystemExit("no %r object in %s" % (SOURCE_OBJECT, bpy.data.filepath))

# The source was linked into `Clothes Source`, and that collection is where it must stay - only the visibility
# changes, or the next fit would not find it by name where `gather_source_objects` expects it.
for holder in ob.users_collection:
    holder.hide_viewport = False
ob.hide_viewport = False
ob.hide_set(False)
ob.hide_render = False

for name in FITTED:
    other = bpy.data.objects.get(name)
    if other is not None:
        other.hide_set(True)          # the fitted copies would sit in the same place as the thing being moved

for other in bpy.context.view_layer.objects:
    other.select_set(False)
ob.select_set(True)
bpy.context.view_layer.objects.active = ob

print("HANDPLACE source=%s verts=%d loc=%s"
      % (ob.name, len(ob.data.vertices), tuple(round(v, 4) for v in ob.matrix_world.translation)))
print("HANDPLACE hidden fitted gloves: %s" % ", ".join(n for n in FITTED if bpy.data.objects.get(n)))
print("HANDPLACE active=%s selected=%d" % (bpy.context.view_layer.objects.active.name,
                                           len(bpy.context.selected_objects)))

bpy.ops.wm.save_as_mainfile(filepath=out)
print("HANDPLACE saved %s" % out)
