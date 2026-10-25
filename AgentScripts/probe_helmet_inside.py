"""WHERE a headwear shell sits inside the body, by island, with a render of the offending faces.

The fit's own check (`no body through the cloth`) reports one number - "N of M face centres inside the
body" - and that number cannot say WHICH part is buried. On a helmet that mattered: the shell, the crest
and the front shield measured clean, while a front band across the forehead was 15-42 mm inside the skull,
and the fix for a band is not the fix for a shell.

This is READ-ONLY and is the evidence step before any geometry change. It reports:

  * every face centre whose signed distance to the body is below -2 mm (the fit's own threshold),
  * the CONNECTED ISLAND each one belongs to, with face/vertex counts, deepest point and bounds,
  * a JSON dump and four Workbench views: body + helmet in x-ray, the buried faces as depth-banded
    spheres (yellow 2-10 mm, orange 10-20 mm, red over 20 mm), and a close-up framed on the buried band.

    blender -b <fitted.blend> --python AgentScripts/probe_helmet_inside.py -- \
        --garment Fire_Man_Helmet_M --body UMA_Human_Male --out <dir>

The file is never saved; `hide_render` flags and materials are changed in memory only.
"""
import argparse
import json
import os
import sys

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--garment", required=True)
p.add_argument("--body", required=True)
p.add_argument("--out", required=True)
p.add_argument("--views", default="front,left,top")
p.add_argument("--res", type=int, default=600)
p.add_argument("--inside-mm", type=float, default=2.0,
               help="the fit's own threshold: a face centre deeper than this many mm counts as inside")
opts = p.parse_args(tail)

# The fit uses `signed < -0.002`; 2 mm is the same number, exposed here so a probe can ask "inside by > 5 mm".
INSIDE = opts.inside_mm / 1000.0

DIRS = {"front": Vector((0.0, -1.0, 0.0)), "back": Vector((0.0, 1.0, 0.0)),
        "left": Vector((-1.0, 0.0, 0.0)), "right": Vector((1.0, 0.0, 0.0)),
        "top": Vector((0.0, -0.15, 1.0)), "bottom": Vector((0.0, -0.15, -1.0)),
        "three_quarter": Vector((-0.75, -0.75, 0.18))}


def say(message=""):
    print(message, flush=True)


def evaluated_world(obj):
    """ARMATURE-evaluated world positions and the face list, as the fit's own verify() measures them."""
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    polys = [tuple(ply.vertices) for ply in me.polygons]
    ev.to_mesh_clear()
    return verts, polys


garment = bpy.data.objects.get(opts.garment)
body = bpy.data.objects.get(opts.body)
if garment is None or body is None:
    raise SystemExit("need garment %r and body %r in %s" % (opts.garment, opts.body, bpy.data.filepath))

body_verts, body_polys = evaluated_world(body)
body_bvh = BVHTree.FromPolygons(body_verts, body_polys, all_triangles=False, epsilon=0.0)
g_verts, g_polys = evaluated_world(garment)

# ---- every face, signed against the body -------------------------------------------------------------
faces = []
for index, poly in enumerate(g_polys):
    centre = sum((g_verts[i] for i in poly), Vector()) / max(1, len(poly))
    loc, nor, _hit, _dist = body_bvh.find_nearest(centre, 1.0)
    if loc is None:
        continue
    signed = (centre - loc).dot(nor)
    if signed < -INSIDE:
        faces.append((index, centre, -signed))

# ---- connected islands, by shared vertex (the same grouping the fit report's "N island(s)" uses) -----
parent = list(range(len(g_verts)))


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


def union(a, b):
    ra, rb = find(a), find(b)
    if ra != rb:
        parent[rb] = ra


for poly in g_polys:
    for other in poly[1:]:
        union(poly[0], other)

by_island = {}
for index, poly in enumerate(g_polys):
    by_island.setdefault(find(poly[0]), []).append(index)

inside_by_island = {}
for index, centre, depth in faces:
    inside_by_island.setdefault(find(g_polys[index][0]), []).append((index, centre, depth))

islands = []
for root, face_indices in by_island.items():
    verts = set()
    for fi in face_indices:
        verts.update(g_polys[fi])
    points = [g_verts[i] for i in verts]
    lo = Vector((min(q.x for q in points), min(q.y for q in points), min(q.z for q in points)))
    hi = Vector((max(q.x for q in points), max(q.y for q in points), max(q.z for q in points)))
    inside = inside_by_island.get(root, [])
    row = {
        "faces": len(face_indices), "verts": len(points),
        "inside": len(inside),
        "deepest": max((d for _i, _c, d in inside), default=0.0),
        "bbox_min": list(lo), "bbox_max": list(hi),
        "inside_faces": [[fi, list(c), d] for fi, c, d in inside],
    }
    if inside:
        zs = [c.z for _i, c, _d in inside]
        xs = [c.x for _i, c, _d in inside]
        ys = [c.y for _i, c, _d in inside]
        row["inside_bounds"] = {"z": [min(zs), max(zs)], "x": [min(xs), max(xs)], "y": [min(ys), max(ys)]}
    islands.append(row)

islands.sort(key=lambda r: -r["inside"])
total_inside = len(faces)
deepest = max((d for _i, _c, d in faces), default=0.0)

say("INSIDE_SUMMARY garment=%s body=%s faces=%d inside=%d pct=%.2f deepest=%.4f"
    % (opts.garment, opts.body, len(g_polys), total_inside,
       100.0 * total_inside / max(1, len(g_polys)), deepest))
for row in islands:
    if not row["inside"]:
        continue
    b = row.get("inside_bounds", {})
    say("ISLAND faces=%d verts=%d inside=%d deepest=%.4f inside_z=%.3f..%.3f inside_y=%.3f..%.3f inside_x=%.3f..%.3f"
        % (row["faces"], row["verts"], row["inside"], row["deepest"],
           b.get("z", [0, 0])[0], b.get("z", [0, 0])[1],
           b.get("y", [0, 0])[0], b.get("y", [0, 0])[1],
           b.get("x", [0, 0])[0], b.get("x", [0, 0])[1]))

os.makedirs(opts.out, exist_ok=True)
stem = opts.garment
json_path = os.path.join(opts.out, "%s-inside.json" % stem)
with open(json_path, "w", encoding="utf-8") as handle:
    json.dump({"garment": opts.garment, "body": opts.body, "faces": len(g_polys),
               "inside": total_inside, "deepest": deepest, "threshold_mm": opts.inside_mm,
               "islands": islands}, handle, indent=1)
say("WROTE %s" % json_path)

# ---- render ------------------------------------------------------------------------------------------
scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.render.resolution_x = scene.render.resolution_y = opts.res
scene.render.resolution_percentage = 100
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "MATERIAL"
scene.display.shading.show_shadows = False
scene.display.shading.show_cavity = False
scene.display.shading.show_xray = True
scene.display.shading.xray_alpha = 0.38


def material(name, rgb):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*rgb, 1.0)
    return mat


BODY = material("probe_body", (0.95, 0.62, 0.62))
SHELL = material("probe_shell", (0.78, 0.78, 0.78))
BANDS = {
    "shallow": (material("probe_shallow", (1.0, 0.85, 0.10)), (0.002, 0.010)),
    "mid": (material("probe_mid", (1.0, 0.45, 0.05)), (0.010, 0.020)),
    "deep": (material("probe_deep", (1.0, 0.02, 0.02)), (0.020, 9.99)),
}

body.data.materials.clear()
body.data.materials.append(BODY)
garment.data.materials.clear()
garment.data.materials.append(SHELL)

# Hide everything that is not the subject; a fitted blend carries ten garments per race and the body itself can
# arrive hide_render=True (build218 was published that way), so the subject is explicitly turned ON.
for obj in bpy.data.objects:
    if obj.type in {"MESH", "CURVE", "FONT"} and obj not in {body, garment}:
        obj.hide_render = True
body.hide_render = False
garment.hide_render = False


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
    scene.collection.objects.link(ob)
    return ob


marks = []
for label, (mat, (lo, hi)) in BANDS.items():
    points = [tuple(c) for _i, c, d in faces if lo <= d < hi]
    if points:
        marks.append(spheres("inside_" + label, points, 0.0024, mat))
        say("BAND %-7s %d face(s) (%+0.0f..%+0.0f mm)" % (label, len(points), lo * 1000, hi * 1000))

cam_data = bpy.data.cameras.new("probe_cam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("probe_cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

# Frame on the subject, not the body: a full-body ortho of a helmet is a grey smudge at the top of the frame.
lo = Vector((min(q.x for q in g_verts), min(q.y for q in g_verts), min(q.z for q in g_verts)))
hi = Vector((max(q.x for q in g_verts), max(q.y for q in g_verts), max(q.z for q in g_verts)))
centre = (lo + hi) / 2.0
size = max(hi - lo)


def shoot(view_name, direction, at_centre, at_size, suffix=""):
    cam.location = at_centre + direction * at_size * 4.0
    cam.rotation_euler = (-direction).to_track_quat("-Z", "Y").to_euler()
    cam_data.ortho_scale = at_size
    path = os.path.join(opts.out, "%s%s.png" % (view_name, suffix))
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    say("RENDER %s" % path)


for view in opts.views.split(","):
    view = view.strip()
    if view and view in DIRS:
        shoot(view, DIRS[view], centre, size * 1.22)

# The close-up is framed on the BURIED BAND, not the helmet: the question is whether that band is visible
# under the brim, and a full-helmet frame answers it with twenty pixels.
if faces:
    low = Vector((min(c.x for _i, c, _d in faces), min(c.y for _i, c, _d in faces),
                  min(c.z for _i, c, _d in faces)))
    high = Vector((max(c.x for _i, c, _d in faces), max(c.y for _i, c, _d in faces),
                   max(c.z for _i, c, _d in faces)))
    band_centre = (low + high) / 2.0
    band_size = max((high - low).length, 0.10)
    shoot("front-close", DIRS["front"], band_centre, band_size * 1.35)
    shoot("left-close", DIRS["left"], band_centre, band_size * 1.35)

say("DONE_HELMET_INSIDE")
