"""Render a side-by-side before/after comparison of the quad remesh.

Both meshes are shown with the SAME neutral grey material, because the remesh has no UVs and a
textured render of it would be sampling the packed images at meaningless coordinates. Grey keeps the
comparison about form and topology rather than about which one happens to have valid UVs.

Also renders the wireframe of the result, which is what actually shows the quad flow.

Usage: blender -b --factory-startup --python qr_compare.py -- <file.blend> <outdir>
"""
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, OUT_DIR = args[0], args[1]
os.makedirs(OUT_DIR, exist_ok=True)

bpy.ops.wm.open_mainfile(filepath=SRC)

remeshed = bpy.data.objects.get("Nurse")
original = bpy.data.objects.get("Nurse_source")
if remeshed is None or original is None:
    raise SystemExit("need both 'Nurse' and 'Nurse_source' in %s" % SRC)


def neutral_material(name, colour):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*colour, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.45
    if "Metallic" in bsdf.inputs:
        bsdf.inputs["Metallic"].default_value = 0.0
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.25
    return mat


grey = neutral_material("QR_Neutral", (0.72, 0.72, 0.74))
original.data.materials.clear()
original.data.materials.append(grey)
# Give the remeshed mesh the ORIGINAL material slots so its material name matches the source, then
# override the surface colour to grey for the render.
for slot in list(remeshed.data.materials):
    pass
remeshed.data.materials.clear()
remeshed.data.materials.append(grey)

# Bounds over both, so the two shots share one camera and are directly comparable.
pts = []
for o in (remeshed, original):
    pts.extend(o.matrix_world @ v.co for v in o.data.vertices)
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (lo + hi) * 0.5
radius = max(hi - lo) * 0.5

world = bpy.data.worlds.new("W")
bpy.context.scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.05, 0.05, 0.055, 1)

for name, offset, energy in (("key", (2.0, -2.6, 2.2), 1600.0),
                             ("fill", (-2.6, -1.6, 0.6), 600.0),
                             ("rim", (0.4, 2.8, 1.8), 1000.0)):
    ld = bpy.data.lights.new(name, type="AREA")
    ld.energy = energy
    ld.size = 2.5
    o = bpy.data.objects.new(name, ld)
    o.location = centre + Vector(offset)
    bpy.context.scene.collection.objects.link(o)

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 620
scene.render.resolution_y = 880

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = radius * 2.4
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

cam.location = centre + Vector((-0.62, -0.78, 0.15)).normalized() * (radius * 3.5)
look = (cam.location - centre).normalized()
cam.rotation_euler = look.to_track_quat("Z", "Y").to_euler()


def shoot(only, filename):
    """Render with every mesh hidden except the one under test.

    This file's other 17 meshes (weapons, a car) all sit AT THE ORIGIN, overlapping the nurse, so a
    render that only toggles the two nurse objects shows a pile of guns instead of the character.
    Everything that is not part of the comparison is hidden here.
    """
    for o in bpy.data.objects:
        if o.type == "MESH":
            o.hide_render = (o is not only)
    scene.render.filepath = os.path.join(OUT_DIR, filename)
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % scene.render.filepath, flush=True)


shoot(original, "compare-01-original.png")
shoot(remeshed, "compare-02-remeshed.png")

# Wireframe of the result: the clearest way to show quad flow, and worth a much higher resolution
# because thin lines alias badly at preview size.
scene.render.engine = "BLENDER_WORKBENCH"
shading = scene.display.shading
shading.show_xray = False
try:
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "SINGLE"
    scene.display.shading.single_color = (0.75, 0.75, 0.78)
except Exception:  # noqa: BLE001
    pass
scene.display.shading.show_object_outline = False
scene.render.resolution_x = 1000
scene.render.resolution_y = 1400
cam_data.ortho_scale = radius * 1.5
cam.location = centre + Vector((-0.5, -0.86, 0.08)).normalized() * (radius * 3.5)
look = (cam.location - centre).normalized()
cam.rotation_euler = look.to_track_quat("Z", "Y").to_euler()

# Workbench draws edges via the overlay; in a render we get them from the Freestyle-free path by
# making the mesh show wireframe through a wireframe modifier, which is deterministic and survives
# rendering in background mode.
wire = remeshed.modifiers.new("Wire", "WIREFRAME")
wire.thickness = 0.0016
wire.use_replace = False
wire.material_offset = 0

wire_mat = neutral_material("QR_Wire", (0.06, 0.06, 0.08))
remeshed.data.materials.append(wire_mat)
shoot(remeshed, "compare-03-wireframe.png")

# Head close-up: at a lower quad budget the face is where quality is lost first, so it deserves its
# own framing rather than being judged from a full-body shot.
head_z = lo.z + (hi.z - lo.z) * 0.86
head_centre = Vector((centre.x, centre.y, head_z))
cam_data.ortho_scale = radius * 0.55
cam.location = head_centre + Vector((-0.45, -0.88, 0.12)).normalized() * (radius * 2.0)
look = (cam.location - head_centre).normalized()
cam.rotation_euler = look.to_track_quat("Z", "Y").to_euler()
shoot(remeshed, "compare-04-wireframe-head.png")

print("DONE_COMPARE", flush=True)
