"""Close-up renders of one region of a body in a blend, for judging fit at a readable scale.

Read-only (opens, renders, never saves).

Run:
  blender --background <equipped.blend> --python AgentScripts/render_region.py -- \
      --body UMA_Human_Male --keep Backpack_M,Camo_Pants_M,White_Shirt_M,Camo_Hat_M,Camo_boots_M \
      --out A:\Zombera\clothes-fit\closeup --region feet --views front,side,three_quarter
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
p.add_argument("--out", required=True)
p.add_argument("--region", default="feet",
               choices=["toe", "feet", "head", "torso", "hands", "full"])
p.add_argument("--views", default="front,side,three_quarter")
p.add_argument("--pad", type=float, default=1.25)
p.add_argument("--res", type=int, default=760)
opts = p.parse_args(args)

REGIONS = {
    "toe": (0.00, 0.06),
    "feet": (0.00, 0.32),
    "head": (None, None),        # special-cased onto the skull
    "torso": (0.55, 0.90),
    "hands": (0.45, 0.75),
    "full": (None, None),
}
VIEWS = {
    "front": Vector((0.0, -1.0, 0.10)),
    "side": Vector((-1.0, 0.0, 0.10)),
    "three_quarter": Vector((-0.85, -0.85, 0.35)),
    "back": Vector((0.0, 1.0, 0.10)),
    "low": Vector((-0.5, -1.0, -0.25)),
}


def pts_of(obj):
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
hidden = []
for obj in bpy.data.objects:
    if obj.type == "MESH" and obj.name not in keep_names and not obj.hide_render:
        obj.hide_render = True
        hidden.append(obj)
print("kept=%s hidden=%d" % (sorted(keep_names), len(hidden)))

scene = bpy.context.scene
# CYCLES on CPU only. The GPU path aborts every render in this build with EXCEPTION_ACCESS_VIOLATION,
# including on files that rendered fine before, so the engine is not a free choice here.
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = 32
scene.cycles.use_denoising = True
world = bpy.data.worlds.get("cu") or bpy.data.worlds.new("cu")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
scene.world = world
for name, rot, energy in (("cu_key", (0.95, 0.15, 0.6), 4.0), ("cu_fill", (1.2, -0.9, -2.4), 1.6)):
    ld = bpy.data.lights.new(name, type="SUN")
    ld.energy = energy
    ob = bpy.data.objects.new(name, ld)
    ob.rotation_euler = rot
    scene.collection.objects.link(ob)
cam_data = bpy.data.cameras.new("cu_cam")
cam_data.lens = 70
cam = bpy.data.objects.new("cu_cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

allpts = pts_of(body)
for n in keep:
    allpts.extend(pts_of(bpy.data.objects[n]))
zmin = min(q.z for q in allpts)
zmax = max(q.z for q in allpts)
height = zmax - zmin

if opts.region == "head":
    sel = [q for q in allpts if q.z >= zmin + 0.80 * height]
elif opts.region == "full":
    sel = allpts
else:
    lo, hi = REGIONS[opts.region]
    sel = [q for q in allpts if zmin + lo * height <= q.z <= zmin + hi * height]

xs = [q.x for q in sel]
ys = [q.y for q in sel]
zs = [q.z for q in sel]
centre = Vector(((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, (min(zs) + max(zs)) / 2))
reach = max(max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))
print("region=%s centre=%s reach=%.4f" % (opts.region, tuple(round(v, 3) for v in centre), reach))

scene.render.resolution_x = opts.res
scene.render.resolution_y = opts.res
for view in opts.views.split(","):
    direction = VIEWS.get(view.strip(), VIEWS["front"])
    cam.location = centre + direction.normalized() * reach * 1.6 * opts.pad
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    path = "%s/%s-%s.png" % (opts.out.rstrip("/\\"), opts.region, view.strip())
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % path)
print("DONE_REGION")
