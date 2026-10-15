"""Verify an ARP rig deforms correctly, by posing individual bones and rendering.

A bone count proves a rig exists; it does not prove the skinning is right. The earlier attempt on the
original FBX produced a valid-looking rig (344 bones, 68 groups, every vertex weighted) that rendered
as a mangled torso - so this renders the REST pose first and then one bone at a time, which separates
"the bind is broken" from "the pose is just revealing something".

Usage: blender -b --factory-startup --python arp_verify_deform.py -- <file.blend> <object> <outdir>
"""
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 3:
    raise SystemExit("usage: ... -- <file.blend> <object> <outdir>")
SRC, OBJ_NAME, OUT_DIR = args[0], args[1], args[2]
os.makedirs(OUT_DIR, exist_ok=True)

bpy.ops.wm.open_mainfile(filepath=SRC)
body = bpy.data.objects.get(OBJ_NAME)
rig = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
if body is None or rig is None:
    raise SystemExit("need a mesh %r and an armature" % OBJ_NAME)

print("BODY %r verts=%d uv=%s mats=%s" % (body.name, len(body.data.vertices),
                                          [uv.name for uv in body.data.uv_layers],
                                          [m.name if m else None for m in body.data.materials]))
print("RIG %r bones=%d deform=%d" % (rig.name, len(rig.data.bones),
                                     len([b for b in rig.data.bones if b.use_deform])))
print("MODIFIERS %s" % [(m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
                        for m in body.modifiers])

# Compare rest vs evaluated spans: a bind that collapses or explodes shows up here immediately.
rest = [body.matrix_world @ v.co for v in body.data.vertices]
deps = bpy.context.evaluated_depsgraph_get()
ev = body.evaluated_get(deps)
me = ev.to_mesh()
deformed = [ev.matrix_world @ v.co for v in me.vertices]


def span(pts):
    return Vector((max(p.x for p in pts) - min(p.x for p in pts),
                   max(p.y for p in pts) - min(p.y for p in pts),
                   max(p.z for p in pts) - min(p.z for p in pts)))


if len(deformed) == len(rest):
    rs, ds = span(rest), span(deformed)
    worst = max((d - r).length for r, d in zip(rest, deformed))
    print("REST_SPAN     %s" % (tuple(round(v, 4) for v in rs),))
    print("DEFORMED_SPAN %s" % (tuple(round(v, 4) for v in ds),))
    print("RATIO         %s" % (tuple(round(ds[i] / rs[i], 4) if rs[i] else None for i in range(3)),))
    print("MAX_REST_DEVIATION %.5f  (an unposed bind must be ~0)" % worst)

pts = rest
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (lo + hi) * 0.5
size = hi - lo

for o in bpy.data.objects:
    if o.type == "MESH":
        o.hide_render = (o is not body)
body.hide_viewport = False

world = bpy.data.worlds.new("W")
bpy.context.scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.08, 0.08, 0.09, 1)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.6
for name, offset, energy in (("key", (1.8, -2.4, 2.0), 900.0),
                             ("fill", (-2.4, -1.4, 0.6), 350.0),
                             ("rim", (0.4, 2.6, 1.6), 600.0)):
    ld = bpy.data.lights.new(name, type="AREA")
    ld.energy = energy
    ld.size = 2.5
    o = bpy.data.objects.new(name, ld)
    o.location = centre + Vector(offset)
    bpy.context.scene.collection.objects.link(o)

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 640
scene.render.resolution_y = 880

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = max(size) * 1.3
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
cam.location = centre + Vector((-0.6, -0.78, 0.12)).normalized() * (max(size) * 2.2)
look = (cam.location - centre).normalized()
cam.rotation_euler = look.to_track_quat("Z", "Y").to_euler()


def shoot(name):
    scene.render.filepath = os.path.join(OUT_DIR, name)
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % scene.render.filepath, flush=True)


def reset_pose():
    for pb in rig.pose.bones:
        pb.rotation_mode = "XYZ"
        pb.rotation_euler = (0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()


reset_pose()
shoot("deform-00-rest.png")

tests = [
    ("arm", ("arm.l", "upper_arm.l"), 55.0),
    ("leg", ("thigh.l", "upper_leg.l", "upleg.l"), 40.0),
    ("spine", ("spine_02.x", "spine_01.x", "spine.x"), 20.0),
]
for label, names, deg in tests:
    reset_pose()
    used = None
    for n in names:
        pb = rig.pose.bones.get(n)
        if pb is not None:
            pb.rotation_mode = "XYZ"
            pb.rotation_euler[2] += math.radians(deg)
            used = n
            break
    print("POSE %s bone=%r %.0fdeg" % (label, used, deg))
    if used is None:
        continue
    bpy.context.view_layer.update()
    shoot("deform-%s.png" % label)

# Which bones carry weight, so a bind that missed the limbs is visible.
mass = {}
for v in body.data.vertices:
    for g in v.groups:
        if g.weight > 1e-6:
            n = body.vertex_groups[g.group].name
            mass[n] = mass.get(n, 0.0) + g.weight
top = sorted(mass.items(), key=lambda kv: kv[1], reverse=True)[:15]
print("TOP_WEIGHT_MASS %s" % [(n, round(w, 1)) for n, w in top])
print("DONE_DEFORM")
