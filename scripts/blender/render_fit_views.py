"""Render one garment's _M and _F objects worn on their bodies, from a fitted.blend.

Read-only: the file is opened, mutated in memory only, and never saved.

This is `AgentScripts/render_object_sheet.py` (the renderer the fit pipeline already
launches) with three changes: it renders BOTH bodies in one launch, it frames the
GARMENT (so a glove is not a speck in a full-body frame) while keeping the body
visible, and it can read/write a shared frame JSON so two builds are photographed
with the same camera.

    blender --background <fitted.blend> --python scripts/blender/render_fit_views.py -- \
        --item Brown_Leather_Gloves --out <dir> --side A --build 242 \
        --frame-json <dir>/frame.json --views front,three_quarter,back

Camera framing is computed once (side A writes the JSON) from the garment's world
bounds with a generous pad; side B reads it, so the two rows line up exactly.

The framing trap this follows: a garment is parented to the rig and carries the
armature modifier. Nothing here unparents it - if it ever did, it must store
`matrix_world`, re-apply it and call `view_layer.update()` before measuring.
"""
import argparse
import json
import math
import os
import re
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="render_fit_views")
p.add_argument("--item", required=True)
p.add_argument("--out", required=True)
p.add_argument("--side", default="A")
p.add_argument("--build", default="?")
p.add_argument("--frame-json", default="")
p.add_argument("--measure-only", action="store_true",
               help="write the frame JSON and exit without rendering")
p.add_argument("--views", default="front,three_quarter,back")
p.add_argument("--res", type=int, default=420)
p.add_argument("--samples", type=int, default=20)
p.add_argument("--pad", type=float, default=1.25)
opts = p.parse_args(args)

BODY = {"M": "UMA_Human_Male", "F": "UMA_Human_Female"}
VIEWS = {
    "front": Vector((0.0, -1.0, 0.0)),
    "back": Vector((0.0, 1.0, 0.0)),
    "three_quarter": Vector((-0.75, -0.75, 0.18)),
}


def norm(name):
    return re.sub(r"[^a-z0-9]", "", name.lower())


def find_object(item, tag):
    exact = bpy.data.objects.get("%s_%s" % (item, tag))
    if exact is not None and exact.type == "MESH":
        return exact
    want = norm(item) + tag.lower()
    hits = [o for o in bpy.data.objects if o.type == "MESH" and norm(o.name) == want]
    hits.sort(key=lambda o: (not o.name.endswith("_%s" % tag), len(o.name)))
    return hits[0] if hits else None


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


def show_only(names):
    """Hide every other mesh, and un-hide the kept ones (a build may ship them hidden)."""
    keep = set(names)
    for obj in bpy.data.objects:
        if obj.type != "MESH":
            continue
        obj.hide_render = obj.name not in keep
        if obj.name in keep:
            obj.hide_render = False


def frame_for(pts, view, pad):
    xs = [q.x for q in pts]
    ys = [q.y for q in pts]
    zs = [q.z for q in pts]
    centre = Vector(((min(xs) + max(xs)) / 2.0,
                     (min(ys) + max(ys)) / 2.0,
                     (min(zs) + max(zs)) / 2.0))
    d = VIEWS[view].normalized()
    right = d.cross(Vector((0.0, 0.0, 1.0)))
    if right.length < 1e-6:
        right = Vector((1.0, 0.0, 0.0))
    right.normalize()
    up = right.cross(d).normalized()
    corners = [Vector((x, y, z)) for x in (min(xs), max(xs))
               for y in (min(ys), max(ys)) for z in (min(zs), max(zs))]
    half_w = max(abs((c - centre).dot(right)) for c in corners)
    half_h = max(abs((c - centre).dot(up)) for c in corners)
    return {"centre": [round(v, 6) for v in centre],
            "ortho_scale": round(2.0 * max(half_w, half_h) * pad, 6)}


views = [v.strip() for v in opts.views.split(",") if v.strip() in VIEWS]

frames = {}
if opts.frame_json and os.path.isfile(opts.frame_json) and not opts.measure_only:
    frames = json.load(open(opts.frame_json, encoding="utf-8"))
    print("FRAME_READ %s" % opts.frame_json)
else:
    for tag in ("M", "F"):
        body = bpy.data.objects.get(BODY[tag])
        garment = find_object(opts.item, tag)
        if body is None and garment is None:
            continue
        show_only([o.name for o in (body, garment) if o is not None])
        bpy.context.view_layer.update()
        pts = world_points(garment) if garment is not None else world_points(body)
        if not pts and body is not None:
            pts = world_points(body)
        frames.setdefault("bodies", {})[tag] = {
            v: frame_for(pts, v, opts.pad) for v in views}
    frames["item"] = opts.item
    frames["views"] = views
    if opts.frame_json:
        with open(opts.frame_json, "w", encoding="utf-8") as handle:
            json.dump(frames, handle, indent=1, sort_keys=True)
        print("FRAME_WRITTEN %s" % opts.frame_json)
    if opts.measure_only:
        print("DONE_MEASURE item=%s build=%s" % (opts.item, opts.build))
        sys.exit(0)

scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = opts.samples
scene.cycles.use_denoising = True
scene.render.resolution_x = opts.res
scene.render.resolution_y = opts.res
scene.render.resolution_percentage = 100
scene.render.film_transparent = False
scene.view_settings.view_transform = "Standard"

world = bpy.data.worlds.get("record_world") or bpy.data.worlds.new("record_world")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.34, 0.35, 0.37, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.9
scene.world = world
for name, rot, energy in (("record_key", (0.85, 0.12, -0.55), 3.2),
                          ("record_fill", (1.30, -0.85, 2.30), 1.5),
                          ("record_rim", (1.35, 0.20, 3.30), 1.2)):
    if bpy.data.objects.get(name) is None:
        ld = bpy.data.lights.new(name, type="SUN")
        ld.energy = energy
        ld.angle = 0.25
        ob = bpy.data.objects.new(name, ld)
        ob.rotation_euler = rot
        scene.collection.objects.link(ob)

cam_data = bpy.data.cameras.new("record_cam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("record_cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

os.makedirs(opts.out, exist_ok=True)
for tag in ("M", "F"):
    body = bpy.data.objects.get(BODY[tag])
    garment = find_object(opts.item, tag)
    if body is None and garment is None:
        print("MISSING body+garment for %s_%s" % (opts.item, tag))
        continue
    show_only([o.name for o in (body, garment) if o is not None])
    bpy.context.view_layer.update()
    body_frames = frames.get("bodies", {}).get(tag, {})
    for view in views:
        fr = body_frames.get(view)
        if fr is None:
            continue
        centre = Vector(fr["centre"])
        cam_data.ortho_scale = fr["ortho_scale"]
        d = VIEWS[view].normalized()
        cam.location = centre + d * 6.0
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        path = os.path.join(opts.out, "%s_%s_%s.png" % (opts.side, tag, view))
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        print("RENDERED %s" % path, flush=True)
print("DONE_FIT_VIEWS item=%s side=%s build=%s" % (opts.item, opts.side, opts.build))
