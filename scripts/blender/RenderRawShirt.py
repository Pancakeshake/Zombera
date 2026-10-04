"""Render the raw shirt mesh (no rig, no UMA) from front and side.

The worn render shows the sleeves pointing UP like wings while the arms hang down. Before blaming the
pipeline, establish the ground truth: does the SOURCE MESH have sleeves pointing up? If it does, this is a
modelling question and no amount of binding work will change it.

Renders with Workbench so it is fast and needs no materials. Orthographic, so the pictures are measurable.
"""

import os

import bpy
from mathutils import Vector

WORK = r"A:\Zombera\artifacts\uma-export\uma_work.blend"
OUT = r"A:\Zombera\artifacts\uma-export"
MESH_NAME = "Shirt_Fix"

bpy.ops.wm.open_mainfile(filepath=WORK)
shirt = bpy.data.objects[MESH_NAME]

# Reduce to the shirt alone, so nothing else can be mistaken for a sleeve.
for obj in list(bpy.data.objects):
    if obj.name != MESH_NAME:
        bpy.data.objects.remove(obj, do_unlink=True)

# Bake the world transform so mesh-local == world, matching what the export produces.
shirt.parent = None
from mathutils import Matrix  # noqa: E402

shirt.data.transform(shirt.matrix_world)
shirt.matrix_world = Matrix.Identity(4)

co = [v.co for v in shirt.data.vertices]
lo = Vector((min(c.x for c in co), min(c.y for c in co), min(c.z for c in co)))
hi = Vector((max(c.x for c in co), max(c.y for c in co), max(c.z for c in co)))
centre = (lo + hi) * 0.5
size = hi - lo
print("mesh-local bounds x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
      % (lo.x, hi.x, lo.y, hi.y, lo.z, hi.z))

# Where is the TOP of the mesh, and how WIDE is it up there? A t-shirt's widest points are the sleeve tips
# and they are BELOW the shoulder line; sleeves that point up make the top of the mesh the widest part.
shoulder_z = lo.z + size.z * 0.75
wide = [c for c in co if c.z > shoulder_z]
if wide:
    print("above %.0f%% height: %d verts, |x| max %.3f, z max %.3f"
          % (75, len(wide), max(abs(c.x) for c in wide), max(c.z for c in wide)))
print("overall |x| max %.3f at z=%.3f" % (max(abs(c.x) for c in co),
                                          max(co, key=lambda c: abs(c.x)).z))

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.render.resolution_x = 640
scene.render.resolution_y = 640
scene.render.film_transparent = False

cam_data = bpy.data.cameras.new("Cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = max(size.x, size.z) * 1.25
cam = bpy.data.objects.new("Cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

views = {
    # Blender is Z-up: "front" looks along +Y from -Y.
    "front": (Vector((centre.x, centre.y - 4.0, centre.z)), (1.5708, 0.0, 0.0)),
    "side": (Vector((centre.x + 4.0, centre.y, centre.z)), (1.5708, 0.0, 1.5708)),
    "top": (Vector((centre.x, centre.y, centre.z + 4.0)), (0.0, 0.0, 0.0)),
}

for name, (location, rotation) in views.items():
    cam.location = location
    cam.rotation_euler = rotation
    scene.render.filepath = os.path.join(OUT, "raw-shirt-%s.png" % name)
    bpy.ops.render.render(write_still=True)
    print("wrote %s" % scene.render.filepath)

print("DONE")
