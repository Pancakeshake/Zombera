"""Render where a front-declared helmet leaves skull exposed, from the fit's own coverage dump.

The fit writes `<item>-<race>.json` when run with `ZOMBERA_HELMET_COVER_DUMP=<dir>` (`_dump_helmet_cover`): the
head-fixed zone (skull above the brow), and for each candidate (`x1.00`, `chosen`) its vertices and the zone points the
outward ray test finds uncovered. This draws each candidate on the body: helmet translucent grey, uncovered points as
RED spheres, covered points as small GREEN ones, the ray origin as a BLUE sphere.

blender -b fitted.blend --python render_helmet_cover.py -- --dump x.json --body UMA_Human_Male --out <dir>
Reads only; never saves.
"""
import sys
import json
import os
import argparse
import bpy
import bmesh
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
p = argparse.ArgumentParser()
p.add_argument("--dump", required=True)
p.add_argument("--body", required=True)
p.add_argument("--out", required=True)
p.add_argument("--views", default="front,left,back,top")
p.add_argument("--res", type=int, default=600)
opts = p.parse_args(argv)

DIRS = {"front": Vector((0, -1, 0)), "back": Vector((0, 1, 0)), "left": Vector((-1, 0, 0)),
        "right": Vector((1, 0, 0)), "top": Vector((0, 0, 1))}

data = json.load(open(opts.dump, encoding="utf-8"))
body = bpy.data.objects[opts.body]
for o in bpy.data.objects:
    if o.type in {"MESH", "CURVE", "FONT"}:
        o.hide_render = o is not body


def material(name, rgb, alpha=1.0):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*rgb, alpha)
    return mat


RED = material("probe_red", (1.0, 0.05, 0.05))
GREEN = material("probe_green", (0.1, 0.8, 0.1))
BLUE = material("probe_blue", (0.1, 0.3, 1.0))
SHELL = material("probe_shell", (0.75, 0.75, 0.75))
body.data.materials.clear()
body.data.materials.append(material("probe_skin", (0.95, 0.75, 0.65)))


def spheres(name, points, radius, mat):
    bm = bmesh.new()
    for q in points:
        geom = bmesh.ops.create_icosphere(bm, subdivisions=1, radius=radius)
        bmesh.ops.translate(bm, verts=geom["verts"], vec=Vector(q))
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    mesh.materials.append(mat)
    ob = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(ob)
    return ob


scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "MATERIAL"
scene.display.shading.show_xray = True
scene.display.shading.xray_alpha = 0.55
scene.render.resolution_x = scene.render.resolution_y = opts.res
cam_data = bpy.data.cameras.new("probe_cam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("probe_cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

origin = Vector(data["origin"])
zone = [tuple(q) for q in data["zone"]]
os.makedirs(opts.out, exist_ok=True)
for label, state in data["states"].items():
    mesh = bpy.data.meshes.new("helmet_" + label)
    mesh.from_pydata([tuple(v) for v in state["verts"]], [], [tuple(t) for t in data["tris"]])
    mesh.materials.append(SHELL)
    helmet = bpy.data.objects.new("helmet_" + label, mesh)
    scene.collection.objects.link(helmet)
    bad = {tuple(round(c, 6) for c in q) for q in state["uncovered"]}
    red = [q for q in zone if tuple(round(c, 6) for c in q) in bad]
    green = [q for q in zone if tuple(round(c, 6) for c in q) not in bad]
    marks = [spheres("bad_" + label, red, 0.006, RED), spheres("ok_" + label, green, 0.003, GREEN),
             spheres("origin_" + label, [tuple(origin)], 0.008, BLUE)]
    verts = [Vector(v) for v in state["verts"]]
    lo = Vector((min(v.x for v in verts), min(v.y for v in verts), min(v.z for v in verts)))
    hi = Vector((max(v.x for v in verts), max(v.y for v in verts), max(v.z for v in verts)))
    centre, size = (lo + hi) / 2.0, max(hi - lo)
    cam_data.ortho_scale = size * 1.45
    print("STATE %s: %d of %d zone points uncovered; helmet %.3f m across" % (label, len(red), len(zone), size))
    for q in red:
        rel = Vector(q) - origin
        print("  UNCOVERED %s at (%+.3f, %+.3f, %+.3f), %+.0f mm above the ray origin, %+.0f mm forward"
              % (label, q[0], q[1], q[2], rel.z * 1000.0, -rel.y * 1000.0))
    for view in opts.views.split(","):
        d = DIRS[view]
        cam.location = centre + d * size * 4.0
        cam.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(opts.out, "%s-%s.png" % (label, view))
        bpy.ops.render.render(write_still=True)
    for ob in [helmet] + marks:
        ob.hide_render = True
print("DONE_COVER")
