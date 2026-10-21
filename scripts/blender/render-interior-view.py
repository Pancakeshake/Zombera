"""Render a vehicle's cabin from the inside, to answer "is there actually a dashboard?".

WHY THIS EXISTS. "Holes in the dash" has two completely different causes with the same symptom, and the
fix is opposite in each case:

    the dash is MODELLED BUT OPEN     a mesh defect. Fill it. `check-mesh-holes.py` finds these.
    the dash is NOT MODELLED AT ALL   nothing to fill. The car is an exterior-only shell, so looking
                                      through the windscreen shows the world behind the car, which reads
                                      as holes in a dashboard that was never there.

Measuring `check-mesh-holes.py` on the Sedan found 21 boundary loops and not one of them was in the cabin -
every single one was at the wheels, the nose, the tail or the side skin. That rules out the first cause
from the data, but "the loop list does not mention the cabin" is a weaker statement than seeing it, and the
two need different work. So this renders the view that settles it.

Two cameras, facing opposite ways, because a car's forward direction is a property of the asset and the
Sedan's length runs along X with no marker for which end is the front. Rendering one direction and guessing
would show the parcel shelf and call it a dashboard.

Usage:
    blender -b --factory-startup --python render-interior-view.py -- ^
        --blend <file.blend> --object Sedan --out <dir> [--eye-x 0.0] [--eye-y 0.05] [--eye-z 0.02]
"""
import argparse
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default=None):
    return args[args.index(name) + 1] if name in args else default


BLEND = opt("--blend")
OBJ = opt("--object")
OUT = opt("--out", "artifacts/interior")
EYE_X = float(opt("--eye-x", "0.0"))
EYE_Y = float(opt("--eye-y", "0.05"))
EYE_Z = float(opt("--eye-z", "0.02"))
RES = int(opt("--res", "720"))

if not BLEND or not OBJ:
    raise SystemExit("usage: ... -- --blend <f> --object <name> --out <dir>")

os.makedirs(OUT, exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=BLEND)

obj = bpy.data.objects.get(OBJ)
if obj is None:
    raise SystemExit("object %r not found" % OBJ)

pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
length = hi.x - lo.x
# Express the eye position as a fraction of the car's own length, so the same numbers work whatever the
# asset's scale - the Sedan ships at both 0.95 m and 4.2 m in this project.
eye = Vector((lo.x + EYE_X * length, EYE_Y * length, lo.z + EYE_Z * length))
print("INTERIOR bounds size=(%.3f, %.3f, %.3f)  eye=(%.3f, %.3f, %.3f)"
      % (length, hi.y - lo.y, hi.z - lo.z, *eye))

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE_NEXT" if "BLENDER_EEVEE_NEXT" in \
    [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items] else "BLENDER_EEVEE"
scene.render.resolution_x = RES
scene.render.resolution_y = RES
scene.render.film_transparent = False

# A world that is obviously not car-coloured: if the dash is missing, this is what shows through it.
world = bpy.data.worlds.new("interior_world")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.9, 0.15, 0.15, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 3.0
scene.world = world

cam_data = bpy.data.cameras.new("interior_cam")
cam_data.lens_unit = "FOV"
cam_data.angle = math.radians(75.0)
# Near clip has to be tiny: the eye sits a few centimetres from the glass, and the default 0.1 m would
# clip the very surfaces being inspected.
cam_data.clip_start = 0.001
cam = bpy.data.objects.new("interior_cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

sun_data = bpy.data.lights.new("interior_sun", type="SUN")
sun_data.energy = 4.0
sun = bpy.data.objects.new("interior_sun", sun_data)
sun.rotation_euler = (math.radians(50), 0.0, math.radians(35))
scene.collection.objects.link(sun)

# The object may itself be rotated; aim along its own local X both ways.
for label, sign in (("plusx", 1.0), ("minusx", -1.0)):
    cam.location = eye
    direction = Vector((sign, 0.0, -0.12)).normalized()
    cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    path = os.path.join(OUT, "interior_%s.png" % label)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("INTERIOR wrote %s" % path)

print("DONE_INTERIOR")
