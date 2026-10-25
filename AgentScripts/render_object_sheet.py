"""Orthographic sheet renders framed on ONE object's bounds (a pair of boots, a hat, ...).

Framing is on the named object's own world bounds, not on a fraction of the body's height, so a boot is
neither cropped nor lost in a full-body frame. Orthographic, because a perspective camera at this distance
distorts a foot badly and makes two views impossible to compare.

Read-only.

  blender --background <file.blend> --python AgentScripts/render_object_sheet.py -- \
      --body UMA_Human_Male --keep Camo_Pants_M,Camo_boots_M --frame Camo_boots_M \
      --out A:\Zombera\clothes-fit\sheet --views front,three_quarter,side,back --pad 1.18
"""

import argparse
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--keep", default="")
p.add_argument("--frame", default="", help="object whose bounds the camera frames (default: the keep set)")
p.add_argument("--out", required=True)
p.add_argument("--views", default="front,three_quarter,side,back")
p.add_argument("--pad", type=float, default=1.18)
p.add_argument("--res", type=int, default=900)
p.add_argument("--margin-z", type=float, default=0.02)
p.add_argument("--align-to", default="",
               help="PREVIEW ONLY: give every kept garment the named body's matrix. A fitted garment is built "
                    "with the body's matrix, but a stale or mis-built object can carry an identity matrix and "
                    "land 100x away; this shows the geometry the fit actually measured. Never use it to judge "
                    "the saved transform - report that separately.")
opts = p.parse_args(args)

VIEWS = {
    "front": Vector((0.0, -1.0, 0.0)),
    "back": Vector((0.0, 1.0, 0.0)),
    "side": Vector((-1.0, 0.0, 0.0)),
    "side_r": Vector((1.0, 0.0, 0.0)),
    "three_quarter": Vector((-0.75, -0.75, 0.18)),
    "three_quarter_r": Vector((0.75, -0.75, 0.18)),
    "low": Vector((-0.35, -1.0, -0.18)),
    "top": Vector((0.0, -0.15, 1.0)),
    "bottom": Vector((0.0, 0.0, -1.0)),
}


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    out = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return out


body = bpy.data.objects[opts.body]
keep = [n for n in opts.keep.split(",") if n and bpy.data.objects.get(n)]
keep_names = {body.name} | set(keep)
hidden = 0
for obj in bpy.data.objects:
    if obj.type == "MESH" and obj.name not in keep_names and not obj.hide_render:
        obj.hide_render = True
        hidden += 1
# A KEPT OBJECT MUST RENDER, whatever flag the file arrived with. build218.blend was published with the female body at
# hide_render=True, so a sheet that only HID the others rendered her clothes floating around nothing while it printed
# her name in `kept=`. The sheet is in memory only; the file is never saved.
shown = 0
for name in sorted(keep_names):
    obj = bpy.data.objects[name]
    if obj.hide_render:
        obj.hide_render = False
        shown += 1
print("kept=%s hidden=%d unhid=%d" % (sorted(keep_names), hidden, shown))

if opts.align_to:
    target = bpy.data.objects.get(opts.align_to)
    if target is None:
        raise SystemExit("--align-to %r is not an object in this blend" % opts.align_to)
    for name in sorted(keep_names - {target.name}):
        ob = bpy.data.objects[name]
        delta = (ob.matrix_world.to_scale() - target.matrix_world.to_scale()).length
        if delta > 0.001:
            print("ALIGN_PREVIEW %-20s matrix scale %s -> %s (the saved object is NOT changed)"
                  % (name, tuple(round(v, 4) for v in ob.matrix_world.to_scale()),
                     tuple(round(v, 4) for v in target.matrix_world.to_scale())))
            ob.parent = target.parent
            ob.matrix_parent_inverse = target.matrix_parent_inverse.copy()
            ob.matrix_world = target.matrix_world.copy()
        else:
            print("ALIGN_PREVIEW %-20s already shares the body's matrix" % name)

frame_obj = bpy.data.objects.get(opts.frame) if opts.frame else None
pts = []
if frame_obj is not None:
    pts = [q for q in world_points(frame_obj)]
else:
    for n in keep:
        pts.extend(world_points(bpy.data.objects[n]))
if not pts:
    raise SystemExit("nothing to frame")
xs = [q.x for q in pts]
ys = [q.y for q in pts]
zs = [q.z for q in pts]
centre = Vector(((min(xs) + max(xs)) / 2.0, (min(ys) + max(ys)) / 2.0, (min(zs) + max(zs)) / 2.0))
size = Vector((max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)))
print("frame centre=%s size=%s" % (tuple(round(v, 4) for v in centre),
                                   tuple(round(v, 4) for v in size)))

scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = 48
scene.cycles.use_denoising = True
scene.render.resolution_x = opts.res
scene.render.resolution_y = opts.res
scene.render.film_transparent = False

world = bpy.data.worlds.get("sheet_world") or bpy.data.worlds.new("sheet_world")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.34, 0.35, 0.37, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.9
scene.world = world
for name, rot, energy in (("sheet_key", (0.85, 0.12, -0.55), 3.2),
                          ("sheet_fill", (1.30, -0.85, 2.30), 1.5),
                          ("sheet_rim", (1.35, 0.20, 3.30), 1.2)):
    if bpy.data.objects.get(name) is None:
        ld = bpy.data.lights.new(name, type="SUN")
        ld.energy = energy
        ld.angle = 0.25
        ob = bpy.data.objects.new(name, ld)
        ob.rotation_euler = rot
        scene.collection.objects.link(ob)

cam_data = bpy.data.cameras.new("sheet_cam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("sheet_cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

for view in [v.strip() for v in opts.views.split(",") if v.strip()]:
    d = VIEWS.get(view, VIEWS["front"]).normalized()
    right = d.cross(Vector((0.0, 0.0, 1.0)))
    if right.length < 1e-6:
        right = Vector((1.0, 0.0, 0.0))
    right.normalize()
    up = right.cross(d).normalized()
    # the projected extents of the BOUNDS along the camera's own axes, so nothing is cropped
    corners = [Vector((x, y, z)) for x in (min(xs), max(xs))
               for y in (min(ys), max(ys)) for z in (min(zs), max(zs))]
    half_w = max(abs((c - centre).dot(right)) for c in corners)
    half_h = max(abs((c - centre).dot(up)) for c in corners)
    cam_data.ortho_scale = 2.0 * max(half_w, half_h) * opts.pad
    cam.location = centre + d * 6.0
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    path = "%s/%s.png" % (opts.out.rstrip("/\\"), view)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % path)
print("DONE_SHEET")
