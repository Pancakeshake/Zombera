"""Close-up proof renders of one region, framed in metres rather than on an object.

WHY NOT `render_object_sheet.py`. That one frames on an object's whole bounds, which is right for a proof sheet and
useless for a two-centimetre seam: at full-body framing an armpit is 40 pixels. And why not `neck_closeup.py`: it
renders with whatever engine the FILE carries, which in background mode can produce no image at all and report
`images=0` while looking like it ran.

So this keeps the one combination that is known to work headless - Cycles on CPU, the same three suns and the same
world grey as the proof sheet, so a close-up can be put beside a proof sheet and still mean the same thing.

    blender -b <blend> --python AgentScripts\\render_closeup.py -- \
        --centre 0.235,-0.015,1.465 --size 0.36 --views low,side_r,front \
        --out clothes-fit/armpit/after --hide "Camo_Pants_M,Backpack_M"
"""

import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []

centre_text, size, views, out = "", 0.40, "front,low,side_r", ""
keep_text, hide_text, res = "", "", 900
clay_mode = False
i = 0
while i < len(tail):
    key = tail[i]
    if key == "--centre" and i + 1 < len(tail):
        centre_text = tail[i + 1]
        i += 2
    elif key == "--size" and i + 1 < len(tail):
        size = float(tail[i + 1])
        i += 2
    elif key == "--views" and i + 1 < len(tail):
        views = tail[i + 1]
        i += 2
    elif key == "--out" and i + 1 < len(tail):
        out = tail[i + 1]
        i += 2
    elif key == "--keep" and i + 1 < len(tail):
        keep_text = tail[i + 1]
        i += 2
    elif key == "--hide" and i + 1 < len(tail):
        hide_text = tail[i + 1]
        i += 2
    elif key == "--res" and i + 1 < len(tail):
        res = int(tail[i + 1])
        i += 2
    elif key == "--clay":
        clay_mode = True
        i += 1
    else:
        i += 1

if not centre_text or not out:
    raise SystemExit("--centre x,y,z and --out <stem> are required")

centre = Vector([float(part) for part in centre_text.split(",")])
views = [v.strip() for v in views.split(",") if v.strip()]
keep = [n.strip() for n in keep_text.split(",") if n.strip() and bpy.data.objects.get(n.strip())]
hide = [n.strip() for n in hide_text.split(",") if n.strip()]

# Hide everything that is not named, so a close-up is of the piece and the body only. Lights and cameras are not
# meshes and are left alone.
for obj in bpy.data.objects:
    if obj.type == "MESH" and obj.name not in keep and not obj.hide_render:
        obj.hide_render = True
for name in hide:
    obj = bpy.data.objects.get(name)
    if obj is not None:
        obj.hide_render = True

# CLAY OPTION. The armour's camo is dark and its FORM disappears at close range, so a before/after pair differs
# but neither image shows shape. Clay replaces the garment's material and leaves the body's own (pink) material as
# the contrast, so a pit that moved reads as a shadow line instead of as a texture shift.
if clay_mode:
    clay = bpy.data.materials.new("closeup_clay")
    clay.use_nodes = True
    _bsdf = clay.node_tree.nodes.get("Principled BSDF")
    if _bsdf is not None:
        _bsdf.inputs["Base Color"].default_value = (0.60, 0.61, 0.63, 1.0)
        _bsdf.inputs["Roughness"].default_value = 0.55
    for _obj in list(bpy.data.objects):
        if _obj.type != "MESH" or _obj.hide_render or _obj.name.startswith("UMA"):
            continue
        for _slot in _obj.material_slots:
            _slot.material = clay

scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = 48
scene.cycles.use_denoising = True
scene.render.resolution_x = res
scene.render.resolution_y = res
scene.render.film_transparent = False

world = bpy.data.worlds.get("closeup_world") or bpy.data.worlds.new("closeup_world")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.34, 0.35, 0.37, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.9
scene.world = world
for name, rot, energy in (("closeup_key", (0.85, 0.12, -0.55), 3.2),
                          ("closeup_fill", (1.30, -0.85, 2.30), 1.5),
                          ("closeup_rim", (1.35, 0.20, 3.30), 1.2)):
    if bpy.data.objects.get(name) is None:
        data = bpy.data.lights.new(name, type="SUN")
        data.energy = energy
        data.angle = 0.25
        obj = bpy.data.objects.new(name, data)
        obj.rotation_euler = rot
        scene.collection.objects.link(obj)

camera_data = bpy.data.cameras.new("closeup_cam")
camera_data.type = "ORTHO"
camera_data.ortho_scale = size
camera = bpy.data.objects.new("closeup_cam", camera_data)
scene.collection.objects.link(camera)
scene.camera = camera

# Directions in the same convention as the proof sheet: -y is the body's front, +x its left in Blender terms.
DIRECTIONS = {
    "front": Vector((0.0, -1.0, 0.0)),
    "back": Vector((0.0, 1.0, 0.0)),
    "side": Vector((-1.0, 0.0, 0.0)),
    "side_r": Vector((1.0, 0.0, 0.0)),
    "three_quarter": Vector((-0.75, -0.75, 0.18)),
    "three_quarter_r": Vector((0.75, -0.75, 0.18)),
    "low": Vector((-0.35, -1.0, -0.55)),
    "low_r": Vector((0.35, -1.0, -0.55)),
    "under": Vector((0.0, -0.55, -1.0)),
    "top": Vector((0.0, -0.15, 1.0)),
}

os.makedirs(os.path.dirname(out) or ".", exist_ok=True)
made = []
for view in views:
    direction = DIRECTIONS.get(view)
    if direction is None:
        print("CLOSEUP_SKIP unknown view %r" % view, flush=True)
        continue
    d = direction.normalized()
    camera.location = centre + d * (size * 4.0 + 0.8)
    camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()
    # the up vector must not be parallel to the view for the track quaternion above to be stable
    if abs(d.dot(Vector((0.0, 0.0, 1.0)))) > 0.98:
        camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()
    path = "%s-%s.png" % (out, view)
    scene.render.filepath = os.path.abspath(path)
    bpy.ops.render.render(write_still=True)
    if os.path.exists(path):
        made.append(path)
        print("CLOSEUP %s" % path, flush=True)

del math
print("CLOSEUP_DONE images=%d centre=(%.3f, %.3f, %.3f) size=%.3f"
      % (len(made), centre.x, centre.y, centre.z, size), flush=True)
