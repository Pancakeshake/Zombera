"""Close-up render of a boot's heel, framed on the worst body-foot bulge, with and without the body.

At 900 px full-body framing the pink patch is a handful of pixels, so "did the fix work" was being
judged on an image that cannot resolve the thing being fixed. This finds the worst offending face
sample, puts a camera 0.30 m from it, and renders the same pixels with the body shown and hidden -
so skin-through-boot and boot-geometry are separated instead of guessed at.

  blender --background <fitted.blend> --python AgentScripts/probe_boot_closeup.py -- \
      --body UMA_Human_Male --boots "Swat Boots_M" --tag M --out <dir>

Writes <dir>/heel-body.png and <dir>/heel-boot.png. Read-only on the blend.
"""

import argparse
import math
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as eq  # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--boots", default="Swat Boots_M")
p.add_argument("--tag", default="M")
p.add_argument("--out", required=True)
p.add_argument("--dist", type=float, default=0.30)
p.add_argument("--res", type=int, default=700)
opts = p.parse_args(args)


def world(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(ply.vertices) for ply in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


body = bpy.data.objects[opts.body]
rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None
L = eq.measure_body(body, rig)
boots = bpy.data.objects[opts.boots]
boot_pts, _polys = world(boots)
groups = eq.islands(boots.data)
anchors = [eq.centroid([boot_pts[i] for i in grp]) for grp in groups]
_bvh = eq.body_bvh(body)
surface = eq.garment_fit.BodySurface(_bvh["verts"], _bvh["polys"], _bvh["bvh"])

worst = (0.0, None, None)   # distance, sample, foot tag
for tag in ("L", "R"):
    foot = L["foot"].get(tag)
    if foot is None:
        continue
    ankle = L["left_foot"] if tag == "L" else L["right_foot"]
    gi = min(range(len(groups)), key=lambda k: (anchors[k] - ankle).length)
    members = groups[gi]
    remap = {g: k for k, g in enumerate(members)}
    sub = [tuple(remap[k] for k in ply.vertices)
           for ply in boots.data.polygons if all(k in remap for k in ply.vertices)]
    bvh = BVHTree.FromPolygons([boot_pts[i] for i in members], sub, all_triangles=False)
    samples = eq.foot_face_samples(surface, foot["points"], L["centre_x"], 1.0 if tag == "L" else -1.0)
    for q in samples:
        loc, nor, _idx, _dist = bvh.find_nearest(q, 0.30)
        if loc is None:
            continue
        d = (q - loc).dot(nor)
        if d > worst[0]:
            worst = (d, q.copy(), tag)
print("CLOSEUP worst bulge %+.4f m at (%.3f, %.3f, %.3f) side %s"
      % (worst[0], worst[1].x, worst[1].y, worst[1].z, worst[2]))

target = worst[1]
outward = 1.0 if worst[2] == "L" else -1.0
# three-quarter from outside, slightly above and behind, so the heel's outer wall and its underside
# are both in view - that is where the sample was measured.
cam_dir = Vector((1.0 * outward, 0.55, 0.42)).normalized()
cam_pos = target + cam_dir * opts.dist

scene = bpy.context.scene
cam_data = bpy.data.cameras.new("~heelcam")
cam = bpy.data.objects.new("~heelcam", cam_data)
scene.collection.objects.link(cam)
cam.location = cam_pos
cam.rotation_mode = "QUATERNION"
cam.rotation_quaternion = (target - cam_pos).to_track_quat("-Z", "Y")
cam_data.lens = 55.0
cam_data.clip_start = 0.01
cam_data.clip_end = 5.0
scene.camera = cam

for name in ("render",):
    pass
scene.render.engine = "BLENDER_EEVEE_NEXT" if hasattr(bpy.types, "RenderEngineEeveeNext") else "BLENDER_EEVEE"
scene.render.resolution_x = opts.res
scene.render.resolution_y = opts.res
scene.render.film_transparent = False

# a key light so the heel's underside is not black
light_data = bpy.data.lights.new("~heellight", type="AREA")
light_data.energy = 60.0
light_data.size = 0.5
light = bpy.data.objects.new("~heellight", light_data)
scene.collection.objects.link(light)
light.location = target + (cam_dir + Vector((0.0, 0.0, 0.6))).normalized() * 0.6
light.rotation_mode = "QUATERNION"
light.rotation_quaternion = (target - light.location).to_track_quat("-Z", "Y")

os.makedirs(opts.out, exist_ok=True)
body_shown = not body.hide_render
for label, hide_body in (("heel-body", False), ("heel-boot", True)):
    body.hide_render = hide_body
    scene.render.filepath = os.path.join(opts.out, label + ".png")
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % scene.render.filepath)
body.hide_render = not body_shown
print("DONE_CLOSEUP")
