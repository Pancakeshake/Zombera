"""Hand the hat over for manual sizing and positioning, and record the baseline so the change can be copied.

Two things make this reversible:

  * the object's ORIGINAL world matrix is stored in a custom property, so whatever the user does to it can be read
    back as an exact delta (translate / rotate / scale) rather than inferred;
  * the origin is moved to the geometry centre with `origin_set`, which leaves the mesh exactly where it is but
    makes grab-scale behave the way a person expects.

Run:
  blender --background <build.blend> --python AgentScripts/PrepHatEdit.py -- <out.blend>
"""

import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
out_path = args[0] if args else r"A:\Zombera\clothes-fit\hat-edit.blend"

HAT = "Camo_Hat_M"
BODY = "UMA_Human_Male"

hat = bpy.data.objects.get(HAT)
body = bpy.data.objects.get(BODY)
if hat is None or body is None:
    raise SystemExit("missing %s or %s" % (HAT, BODY))

if hat.mode != "OBJECT":
    bpy.context.view_layer.objects.active = hat
    bpy.ops.object.mode_set(mode="OBJECT")

# keep the world position, move the origin to the geometry centre so scaling feels natural
bpy.ops.object.select_all(action="DESELECT")
hat.select_set(True)
bpy.context.view_layer.objects.active = hat
bpy.ops.object.origin_set(type="ORIGIN_GEOMETRY", center="BOUNDS")
bpy.context.view_layer.update()

mw = hat.matrix_world.copy()
hat["ref_matrix"] = [v for row in mw for v in row]
hat["ref_note"] = "original world matrix - the delta from this is what gets copied into the pipeline"
print("baseline matrix stored, origin at (%.4f, %.4f, %.4f)"
      % (mw.translation.x, mw.translation.y, mw.translation.z))
print("baseline scale (%.4f, %.4f, %.4f)" % (mw.to_scale().x, mw.to_scale().y, mw.to_scale().z))

# leave just the body and the hat visible
for ob in bpy.data.objects:
    if ob.type in {"MESH", "CURVE", "FONT"}:
        ob.hide_render = ob.name not in (BODY, HAT)
        ob.hide_viewport = ob.name not in (BODY, HAT)

for ob in bpy.data.objects:
    if ob.type in {"ARMATURE", "EMPTY"}:
        ob.hide_viewport = True

bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out_path))
print("SAVED %s" % out_path)
print("PROBE_DONE")
