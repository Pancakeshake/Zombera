"""Render the quad-remeshed result so the topology is visible.

WHY A SOLID-GREY RENDER AND NOT THE TEXTURED ONE. The remesh has no UVs (Quad Remesher has no UV
option), so the textured result would sample the packed 2048x2048 images at whatever the default UVs
happen to be - noise, not information. A neutral material with crisp lighting shows the thing we
actually want to judge: the quad flow.

Renders three views of the remeshed mesh and one of the original for comparison.

Usage: blender -b --factory-startup --python qr_render_result.py -- <file.blend> <outdir>
"""
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <file.blend> <outdir>")
SRC, OUT_DIR = args[0], args[1]
os.makedirs(OUT_DIR, exist_ok=True)

bpy.ops.wm.open_mainfile(filepath=SRC)


def bounds(obj):
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def make_grey_material():
    mat = bpy.data.materials.new("QR_Grey")
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.62, 0.62, 0.64, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.45
    if "Metallic" in bsdf.inputs:
        bsdf.inputs["Metallic"].default_value = 0.0
    return mat


def setup_scene(obj_for_framing):
    scene = bpy.context.scene
    world = bpy.data.worlds.new("W")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.045, 0.045, 0.05, 1)

    lo, hi = bounds(obj_for_framing)
    centre = (lo + hi) * 0.5
    radius = max(hi - lo) * 0.5

    for name, loc, energy in (("key", (2.2, -3.2, 2.6), 1400.0),
                              ("fill", (-2.8, -1.8, 1.0), 500.0),
                              ("rim", (0.6, 3.2, 2.2), 900.0)):
        ld = bpy.data.lights.new(name, type="AREA")
        ld.energy = energy
        ld.size = 3.0
        lo_ = bpy.data.objects.new(name, ld)
        lo_.location = Vector(loc) + centre
        scene.collection.objects.link(lo_)

    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 700
    scene.render.resolution_y = 900
    scene.render.film_transparent = False

    cam_data = bpy.data.cameras.new("cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = radius * 2.5
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    return cam, centre, radius


def shoot(cam, centre, radius, obj, path, view):
    """Frame using the object's OWN axes - the ARP-style rigged meshes are rotated 90 deg on X."""
    m = obj.matrix_world.to_3x3()
    forward = (m @ Vector((0.0, 0.0, -1.0))).normalized()
    up = (m @ Vector((0.0, 1.0, 0.0))).normalized()
    if view == "front":
        cam.location = centre + forward * (radius * 4.0)
    elif view == "side":
        cam.location = centre + forward.cross(up).normalized() * (radius * 4.0)
    else:  # three-quarter
        cam.location = centre + (forward + forward.cross(up).normalized() * 0.7
                                 + up * 0.25).normalized() * (radius * 4.0)
    direction = (cam.location - centre).normalized()
    cam.rotation_euler = direction.to_track_quat("Z", "Y").to_euler()
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % path, flush=True)


target = bpy.data.objects.get("Nurse")
source = bpy.data.objects.get("Nurse_source")
print("MESHES: %s" % [o.name for o in bpy.data.objects if o.type == "MESH"], flush=True)

# Remeshed: neutral grey so quads read clearly.
grey = make_grey_material()
for slot in list(target.data.materials):
    pass
target.data.materials.clear()
target.data.materials.append(grey)

# Original: keep its textures so the comparison is meaningful.
if source:
    source.hide_render = False

cam, centre, radius = setup_scene(target)
shoot(cam, centre, radius, target, os.path.join(OUT_DIR, "retopo-front.png"), "front")
shoot(cam, centre, radius, target, os.path.join(OUT_DIR, "retopo-side.png"), "side")
shoot(cam, centre, radius, target, os.path.join(OUT_DIR, "retopo-3q.png"), "threequarter")

if source:
    target.hide_render = True
    source.hide_render = False
    lo, hi = bounds(source)
    c2 = (lo + hi) * 0.5
    r2 = max(hi - lo) * 0.5
    cam.data.ortho_scale = r2 * 2.5
    shoot(cam, c2, r2, source, os.path.join(OUT_DIR, "original-front.png"), "front")

print("DONE_RENDER", flush=True)
