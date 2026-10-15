"""Render a strip of animation frames from a rigged character, to judge motion.

Rendering the REST pose of an animated rig proves nothing - the failure this catches is a rig that
bakes an action but does not move, or one that moves in the wrong axis. Four evenly-spaced frames from
one cycle are enough to see limb swing, and they are laid out as separate files so a single bad frame
cannot hide behind a good one.

Usage: blender -b --factory-startup --python anim_render_frames.py -- <blend> <object> <outdir> [count]
"""
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 3:
    raise SystemExit("usage: ... -- <blend> <object> <outdir> [count]")
SRC, OBJ_NAME, OUT_DIR = args[0], args[1], args[2]
COUNT = int(args[3]) if len(args) > 3 else 4

os.makedirs(OUT_DIR, exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=SRC)

body = bpy.data.objects.get(OBJ_NAME)
rig = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
if body is None or rig is None:
    raise SystemExit("need mesh %r and an armature" % OBJ_NAME)

scene = bpy.context.scene
act = rig.animation_data.action if rig.animation_data else None
print("ACTION %r" % (act.name if act else None))
print("FRAME_RANGE %d..%d  scene %d..%d"
      % (int(act.frame_range[0]), int(act.frame_range[1]), scene.frame_start, scene.frame_end))

f0, f1 = int(act.frame_range[0]), int(act.frame_range[1])
# Measure how much the mesh actually moves across the clip: a baked-but-static result shows ~0.
samples = []
for i in range(COUNT):
    f = f0 + int((f1 - f0) * i / max(1, COUNT))
    scene.frame_set(f)
    deps = bpy.context.evaluated_depsgraph_get()
    ev = body.evaluated_get(deps)
    me = ev.to_mesh()
    pts = [ev.matrix_world @ v.co for v in me.vertices]
    c = Vector((sum(p.x for p in pts) / len(pts),
                sum(p.y for p in pts) / len(pts),
                sum(p.z for p in pts) / len(pts)))
    samples.append((f, c))
    print("FRAME %-4d centroid=(%7.4f,%7.4f,%7.4f)" % (f, c.x, c.y, c.z))

if len(samples) > 1:
    xs = [c.x for _f, c in samples]
    ys = [c.y for _f, c in samples]
    zs = [c.z for _f, c in samples]
    print("MOTION_RANGE x=%.4f y=%.4f z=%.4f"
          % (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)))

# Frame the whole motion volume so no pose clips out of shot.
scene.frame_set(f0)
deps = bpy.context.evaluated_depsgraph_get()
ev = body.evaluated_get(deps)
me = ev.to_mesh()
allpts = [ev.matrix_world @ v.co for v in me.vertices]
lo = Vector((min(p.x for p in allpts), min(p.y for p in allpts), min(p.z for p in allpts)))
hi = Vector((max(p.x for p in allpts), max(p.y for p in allpts), max(p.z for p in allpts)))
centre = (lo + hi) * 0.5
size = hi - lo

for o in bpy.data.objects:
    if o.type == "MESH":
        o.hide_render = (o is not body)
body.hide_viewport = False

world = bpy.data.worlds.new("W")
scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.07, 0.07, 0.08, 1)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.7
for name, off, energy in (("key", (1.8, -2.4, 1.8), 900.0),
                          ("fill", (-2.4, -1.4, 0.5), 350.0),
                          ("rim", (0.4, 2.6, 1.5), 650.0)):
    ld = bpy.data.lights.new(name, type="AREA")
    ld.energy = energy
    ld.size = 2.5
    o = bpy.data.objects.new(name, ld)
    o.location = centre + Vector(off)
    scene.collection.objects.link(o)

scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 620
scene.render.resolution_y = 880

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = max(size) * 2.6
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
# Three-quarter view: limb swing reads far better than a dead-on front.
cam.location = centre + Vector((-0.62, -0.78, 0.10)).normalized() * (max(size) * 3.2)
look = (cam.location - centre).normalized()
cam.rotation_euler = look.to_track_quat("Z", "Y").to_euler()

for i in range(COUNT):
    f = f0 + int((f1 - f0) * i / max(1, COUNT))
    scene.frame_set(f)
    scene.render.filepath = os.path.join(OUT_DIR, "run-%02d_f%03d.png" % (i, f))
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % scene.render.filepath, flush=True)

print("DONE_FRAMES")
