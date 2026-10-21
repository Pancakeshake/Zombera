"""Render several objects TOGETHER from identical cameras, so a garment can be judged ON the body.

WHY THIS IS NOT render-retopo-compare.py. That script is built to compare one object against another and
deliberately hides everything except the subject (`hide_others`), so it can never show a body and its
clothes in the same frame. Judging a fit needs exactly that: a garment that looks correct alone can sit
half a metre off the shoulder, and the only way to see it is together.

Frames the union of the listed objects, so nothing is cropped, and lights to that same span. Clay hides
the albedo so the SILHOUETTE and the fit are what is being looked at, which is the point; textured shows
what it will look like in game.

Usage:
    blender --background --factory-startup --python render-combo.py -- <file.blend>
        --objects A,B,C --out <dir> [--views front,side,threequarter,back,top] [--res 700] [--textured]
"""
import argparse
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="render-combo")
p.add_argument("file")
p.add_argument("--objects", required=True)
p.add_argument("--out", required=True)
p.add_argument("--views", default="front,side,threequarter")
p.add_argument("--res", type=int, default=700)
p.add_argument("--textured", action="store_true", help="keep real materials instead of clay")
p.add_argument("--keep", default="", help="comma-separated extra objects to leave visible (e.g. a rig)")
p.add_argument("--frame", type=int, default=None,
               help="scene frame to evaluate before rendering, so a skinned garment is judged POSED")
p.add_argument("--frame-object", default=None,
               help="frame the camera on this object's REST bounds, so renders at different frames and of "
                    "different garments all share one camera and can be compared directly")
p.add_argument("--tag", default="", help="suffix for the output filenames")
opts = p.parse_args(args)

# Named by what they SHOW for a character facing -Y (this file's convention), because the naive names
# mislead: a camera at +X looks at the character's flank, not its face, so "front" renders a profile.
ANGLE = {"face": 270.0, "face3q": 315.0, "profile": 0.0, "profile_other": 180.0,
         "rear": 90.0, "rear3q": 45.0, "top": 0.0,
         # kept so older invocations still resolve
         "front": 0.0, "side": 90.0, "back": 180.0, "other_side": 270.0, "threequarter": 45.0,
         "threequarter_back": 135.0}

bpy.ops.wm.open_mainfile(filepath=opts.file)
os.makedirs(opts.out, exist_ok=True)

wanted = [n.strip() for n in opts.objects.split(",") if n.strip()]
keep = [n.strip() for n in opts.keep.split(",") if n.strip()]
subjects = []
for name in wanted + keep:
    o = bpy.data.objects.get(name)
    if o is None:
        print("COMBO MISSING %r" % name, flush=True)
        continue
    subjects.append(o)

if not subjects:
    raise SystemExit("no objects resolved from %r" % opts.objects)

# Only the subjects are visible; a hidden object is skipped by the renderer.
subject_ids = {o.name for o in subjects}
for o in bpy.data.objects:
    if o.type in ("MESH", "ARMATURE", "EMPTY"):
        vis = o.name in subject_ids
        o.hide_render = not vis
        o.hide_viewport = not vis

meshes = [o for o in subjects if o.type == "MESH"]

# Frame on the REST bounds of --frame-object when given. A skinned mesh's `data.vertices` is its rest
# shape, so the box does not move as the animation plays or as a garment is swapped in - which is what
# makes two renders at different frames, or of two different shirts, directly comparable.
frame_src = bpy.data.objects.get(opts.frame_object) if opts.frame_object else None
if opts.frame_object and frame_src is None:
    print("COMBO WARNING: --frame-object %r not found; framing on the visible set" % opts.frame_object)

lo_all = None
hi_all = None
for o in ([frame_src] if frame_src else meshes):
    for v in o.data.vertices:
        w = o.matrix_world @ v.co
        if lo_all is None:
            lo_all, hi_all = w.copy(), w.copy()
        else:
            lo_all = Vector((min(lo_all.x, w.x), min(lo_all.y, w.y), min(lo_all.z, w.z)))
            hi_all = Vector((max(hi_all.x, w.x), max(hi_all.y, w.y), max(hi_all.z, w.z)))
if lo_all is None:
    raise SystemExit("no mesh vertices to frame")
centre = (lo_all + hi_all) / 2.0
span = max((hi_all - lo_all).x, (hi_all - lo_all).y, (hi_all - lo_all).z)
print("COMBO centre=(%.4f, %.4f, %.4f) span=%.4f  objects=%s"
      % (centre.x, centre.y, centre.z, span, [o.name for o in subjects]), flush=True)

scene = bpy.context.scene
for engine in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES"):
    try:
        scene.render.engine = engine
        break
    except TypeError:
        continue
scene.render.resolution_x = opts.res
scene.render.resolution_y = opts.res
scene.render.film_transparent = False

world = bpy.data.worlds.new("w")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.05, 0.05, 0.06, 1.0)
scene.world = world

for name, loc, energy in (("key", (1.4, -1.6, 1.6), 4.0),
                          ("fill", (-1.8, -0.9, 0.5), 1.6),
                          ("rim", (0.2, 1.8, 1.4), 3.0)):
    ld = bpy.data.lights.new(name, type="AREA")
    ld.energy = energy * (span ** 2) * 60.0
    ld.size = span * 1.5
    light = bpy.data.objects.new(name, ld)
    light.location = Vector(loc) * span
    light.rotation_euler = (centre - light.location).to_track_quat("-Z", "Y").to_euler()
    bpy.context.collection.objects.link(light)

cam_data = bpy.data.cameras.new("cam")
cam_data.lens = 60
cam = bpy.data.objects.new("cam", cam_data)
bpy.context.collection.objects.link(cam)
scene.camera = cam

if not opts.textured:
    mat = bpy.data.materials.new("clay")
    mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = (0.62, 0.62, 0.64, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.55
    bsdf.inputs["Metallic"].default_value = 0.0
    for o in meshes:
        o.data.materials.clear()
        o.data.materials.append(mat)

tag = "textured" if opts.textured else "clay"
if opts.tag:
    tag = "%s_%s" % (tag, opts.tag)

if opts.frame is not None:
    bpy.context.scene.frame_set(opts.frame)
    bpy.context.view_layer.update()
    print("COMBO frame set to %d" % opts.frame, flush=True)

for view in [v.strip() for v in opts.views.split(",") if v.strip()]:
    angle = math.radians(ANGLE.get(view, 0.0))
    radius = span * 1.9
    if view == "top":
        cam.location = centre + Vector((0.0, 0.0, radius))
    else:
        elev = math.radians(12)
        cam.location = centre + Vector((math.cos(angle) * math.cos(elev),
                                        math.sin(angle) * math.cos(elev),
                                        math.sin(elev))) * radius
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    path = os.path.join(opts.out, "combo_%s_%s.png" % (view, tag))
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("COMBO rendered %-16s -> %s" % (view, os.path.basename(path)), flush=True)

print("DONE_COMBO")
