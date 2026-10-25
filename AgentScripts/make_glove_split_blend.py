"""STEP 1 -- SPLIT THE PAIR INTO TWO MESHES AT X = 0. NOTHING ELSE.

The rule, in full:

    island whose vertices are on +X  ->  Glove_L  (the left hand)
    island whose vertices are on -X  ->  Glove_R  (the right hand)

No frames, no thumb test, no mirror, no scaling, no seating, no armature work, no vertex moved. Each half
keeps its coordinates, its UVMap loops and its material. The UMA bodies stay exactly where they are in the
step-0 file.

    blender -b clothes-fit/build159/placer-preview/step0/gloves-step0.blend \
        --python AgentScripts/make_glove_split_blend.py -- \
        --out clothes-fit/build159/placer-preview/split [--no-render]

Writes `<out>/gloves-split.blend`, `<out>/split.json` and three shots in `<out>/shots`.
"""
import json
import math
import os
import sys
import time

import bmesh
import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, os.path.join(ROOT, "scripts", "blender"))
import glove_place_v2 as gp                                     # noqa: E402

DEFAULT_STEP0 = os.path.join(ROOT, "clothes-fit", "build159", "placer-preview", "step0", "gloves-step0.blend")
DEFAULT_OBJECT = "Fire_Mans_Gloves"


def parse(argv):
    opts = {"step0": DEFAULT_STEP0, "object": DEFAULT_OBJECT, "out": "", "render": True,
            "res": 960, "samples": 64}
    i = 0
    while i < len(argv):
        key, i = argv[i], i + 1
        if key == "--step0" and i < len(argv):
            opts["step0"], i = argv[i], i + 1
        elif key == "--object" and i < len(argv):
            opts["object"], i = argv[i], i + 1
        elif key == "--out" and i < len(argv):
            opts["out"], i = argv[i], i + 1
        elif key == "--res" and i < len(argv):
            opts["res"], i = int(argv[i]), i + 1
        elif key == "--samples" and i < len(argv):
            opts["samples"], i = int(argv[i]), i + 1
        elif key == "--no-render":
            opts["render"] = False
    if not opts["out"]:
        raise SystemExit("--out <dir> is required")
    opts["out"] = opts["out"] if os.path.isabs(opts["out"]) else os.path.join(ROOT, opts["out"])
    return opts


def bounds(points):
    return (Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points))),
            Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points))))


# -- load ---------------------------------------------------------------------------------------------------------
opts = parse(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
step0 = os.path.abspath(opts["step0"])
if not os.path.isfile(step0):
    raise SystemExit("no step-0 blend at %s - build it first" % step0)
if os.path.normcase(os.path.abspath(bpy.data.filepath)) != os.path.normcase(step0):
    bpy.ops.wm.open_mainfile(filepath=step0)
scene = bpy.context.scene
obj = bpy.data.objects.get(opts["object"])
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh object %r in %s" % (opts["object"], step0))
if any(abs(obj.matrix_world[i][j] - (1.0 if i == j else 0.0)) > 1e-6 for i in range(4) for j in range(4)):
    print("STEP1 NOTE %s is not at an identity transform; its world coordinates are used" % obj.name)
source_name = obj.name
mw = obj.matrix_world.copy()
verts = list(obj.data.vertices)
points = [mw @ v.co for v in verts]
tris = [tuple(p.vertices) for p in obj.data.polygons]
shells, _ = gp._islands(tris, len(points))
if len(shells) != 2:
    raise SystemExit("%s: expected 2 islands, found %d - this file is not the step-0 pair" % (obj.name, len(shells)))
uv_name = obj.data.uv_layers[0].name if obj.data.uv_layers else None
uv_before = sorted(tuple(round(c, 6) for c in loop.uv) for loop in obj.data.uv_layers[0].data)
co_before = sorted(tuple(round(c, 6) for c in p) for p in points)
co_before_raw = sorted(tuple(p) for p in points)
faces_before = len(obj.data.polygons)
print("STEP1 source %s: %d v, %d tris, 2 islands, uv %r (%d loops)"
      % (obj.name, len(verts), len(tris), uv_name, len(uv_before)))

# -- the whole rule: which side of X = 0 is each island on? ---------------------------------------------------------
split = []
for shell in shells:
    xs = [points[v].x for v in shell]
    mean_x = sum(xs) / len(xs)
    if not (min(xs) > 0.0 or max(xs) < 0.0):
        raise SystemExit("island spans X=0 (x %.4f..%.4f) - it cannot be split by side of origin"
                         % (min(xs), max(xs)))
    hand = "Left" if mean_x > 0.0 else "Right"
    split.append({"hand": hand, "verts": shell, "mean_x": mean_x, "min_x": min(xs), "max_x": max(xs)})
    print("STEP1 island: %3d v  mean x %+.3f  x[%+.3f %+.3f]  -> %s" % (len(shell), mean_x, min(xs), max(xs), hand))
if sorted(s["hand"] for s in split) != ["Left", "Right"]:
    raise SystemExit("both islands landed on the same side of X=0 - the pair is not two halves around the origin")

# -- two copies of the mesh, one island each ------------------------------------------------------------------------
glove_col = bpy.data.collections.get("Gloves") or scene.collection
made = []
for entry in split:
    dup = obj.copy()
    dup.data = obj.data.copy()
    dup.name = "Glove_L" if entry["hand"] == "Left" else "Glove_R"
    dup.data.name = dup.name
    glove_col.objects.link(dup)
    keep = set(entry["verts"])
    bm = bmesh.new()
    bm.from_mesh(dup.data)
    bm.verts.ensure_lookup_table()
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if v.index not in keep], context="VERTS")
    bm.to_mesh(dup.data)
    bm.free()
    dup.data.update()
    dup["split_hand"] = entry["hand"]
    dup["split_rule"] = "+X -> left, -X -> right"
    made.append((dup, entry))

# -- prove nothing was invented --------------------------------------------------------------------------------------
after_co, after_uv = [], []
for dup, _ in made:
    after_co.extend(tuple(round(c, 6) for c in (dup.matrix_world @ v.co)) for v in dup.data.vertices)
    after_uv.extend(tuple(round(c, 6) for c in loop.uv) for loop in dup.data.uv_layers[0].data)
after_co.sort()
after_uv.sort()
if len(after_co) != len(co_before) or after_co != co_before:
    raise SystemExit("the split changed vertex positions (%d before, %d after)" % (len(co_before), len(after_co)))
if after_uv != uv_before:
    raise SystemExit("the split changed UV loops (%d before, %d after)" % (len(uv_before), len(after_uv)))
if sum(len(dup.data.polygons) for dup, _ in made) != faces_before:
    raise SystemExit("the split changed the face count")
for dup, entry in made:
    if [m.name for m in dup.data.materials] != [m.name for m in obj.data.materials]:
        raise SystemExit("%s lost its material" % dup.name)
    if len(dup.data.uv_layers) != 1:
        raise SystemExit("%s has %d UV layers" % (dup.name, len(dup.data.uv_layers)))
print("STEP1 verified: every vertex coordinate, UV loop and face preserved; materials kept")

# -- origin to geometry: the pivot moves, the geometry does not ------------------------------------------------------
# Same convention as Blender's Object > Set Origin > Origin to Geometry (median point): the object's origin goes
# to the average of its own vertices, and the mesh data is offset so nothing moves in world space.
for dup, entry in made:
    world = [dup.matrix_world @ v.co for v in dup.data.vertices]
    centre = sum(world, Vector((0.0, 0.0, 0.0))) / len(world)
    rot = dup.matrix_world.to_3x3()
    for v, w in zip(dup.data.vertices, world):
        v.co = rot.inverted() @ (w - centre)
    dup.matrix_world = Matrix.Translation(centre)
    dup.data.update()
    entry["origin"] = centre
    print("STEP1 origin %s -> (%+.4f, %+.4f, %+.4f)  geometry unmoved" % (dup.name, centre.x, centre.y, centre.z))
after_origin = sorted(tuple(dup.matrix_world @ v.co) for dup, _ in made for v in dup.data.vertices)
dev = max(abs(a - b) for pa, pb in zip(after_origin, co_before_raw) for a, b in zip(pa, pb))
if len(after_origin) != len(co_before_raw) or dev > 1e-6:
    raise SystemExit("setting the origin moved the geometry (max vertex delta %.2e m)" % dev)
print("STEP1 verified: origin on geometry, world geometry unchanged (max vertex delta %.2e m)" % dev)

# -- replace the joined pair with the two halves ---------------------------------------------------------------------
for dup, _ in made:
    for old in list(dup.users_collection):
        if old is not glove_col:
            old.objects.unlink(dup)
    if dup.name not in glove_col.objects:
        glove_col.objects.link(dup)
bpy.data.objects.remove(obj, do_unlink=True)
bpy.data.orphans_purge(do_local_ids=True, do_linked_ids=True, do_recursive=True)
scene["step1_split"] = ",".join(dup.name for dup, _ in made)

records = []
for dup, entry in made:
    co = [dup.matrix_world @ v.co for v in dup.data.vertices]
    lo, hi = bounds(co)
    records.append({"object": dup.name, "hand": entry["hand"], "verts": len(dup.data.vertices),
                    "faces": len(dup.data.polygons), "uv_loops": len(dup.data.uv_layers[0].data),
                    "mean_x": round(entry["mean_x"], 4),
                    "origin": [round(c, 4) for c in entry["origin"]],
                    "bbox_m": {"x": [round(lo.x, 4), round(hi.x, 4)], "y": [round(lo.y, 4), round(hi.y, 4)],
                               "z": [round(lo.z, 4), round(hi.z, 4)]},
                    "materials": [m.name for m in dup.data.materials if m]})
    print("STEP1 %s %3d v  bbox x[%+.3f %+.3f]  mean x %+.3f  origin (%+.3f, %+.3f, %+.3f)"
          % (dup.name, len(dup.data.vertices), lo.x, hi.x, entry["mean_x"],
             entry["origin"].x, entry["origin"].y, entry["origin"].z))

# -- labels ----------------------------------------------------------------------------------------------------------
for text in list(bpy.data.objects):
    if text.type == "FONT":
        bpy.data.objects.remove(text, do_unlink=True)
label_mat = bpy.data.materials.get("ref_label")


def label(body, at, size_world, up=False):
    curve = bpy.data.curves.new("label", type="FONT")
    curve.body = body
    curve.size = size_world
    curve.align_x = "CENTER"
    curve.align_y = "CENTER"
    ob = bpy.data.objects.new("Label_%s" % body.split()[0].strip("+-()"), curve)
    ob.location = at
    ob.rotation_euler = (0.0, 0.0, 0.0) if up else (math.radians(90.0), 0.0, 0.0)
    if label_mat is not None:
        curve.materials.append(label_mat)
    scene.collection.objects.link(ob)
    return ob


glove_lo, glove_hi = bounds([dup.matrix_world @ v.co for dup, _ in made for v in dup.data.vertices])
glove_size = max(glove_hi.x - glove_lo.x, glove_hi.z - glove_lo.z, 1e-3)
glove_cx = (glove_lo.x + glove_hi.x) * 0.5
hand_cx = {rec["hand"]: (rec["bbox_m"]["x"][0] + rec["bbox_m"]["x"][1]) * 0.5 for rec in records}
labels = [
    label("-X  GLOVE_R\nright hand", (hand_cx["Right"], glove_lo.y - 0.3 * glove_size,
                                      glove_hi.z + 0.085 * glove_size), 0.040 * glove_size),
    label("+X  GLOVE_L\nleft hand", (hand_cx["Left"], glove_lo.y - 0.3 * glove_size,
                                     glove_hi.z + 0.085 * glove_size), 0.040 * glove_size),
    label("ONE MESH  ->  TWO MESHES, SPLIT AT X = 0", (glove_cx, glove_lo.y - 0.3 * glove_size,
                                                       glove_hi.z + 0.21 * glove_size), 0.045 * glove_size),
]
wide = []
for name in ("UMA_Human_Male", "UMA_Human_Female"):
    body = bpy.data.objects.get(name)
    if body is None:
        continue
    co = [body.matrix_world @ v.co for v in body.data.vertices]
    wide.append(label(name, (sum(p.x for p in co) / len(co), 0.0, max(p.z for p in co) + 0.35), 0.16))
ref_col = bpy.data.collections.get("Step0_Reference")
ref_objs = set(ref_col.objects) if ref_col is not None else set()
scene_points = [o.matrix_world @ v.co for o in bpy.data.objects
                if o.type == "MESH" and o not in ref_objs for v in o.data.vertices]
slo, shi = bounds(scene_points)
scentre = (slo + shi) * 0.5
ssize = max(shi.x - slo.x, shi.z - slo.z, 1e-3)


def show(objs, visible):
    for ob in objs:
        ob.hide_render = not visible


def show_bodies(visible):
    for name in ("UMA_Human_Male", "UMA_Human_Female"):
        body = bpy.data.objects.get(name)
        if body is not None:
            body.hide_render = not visible


# -- render ----------------------------------------------------------------------------------------------------------
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = opts["samples"]
scene.cycles.use_denoising = True
scene.render.resolution_x = opts["res"]
scene.render.resolution_y = opts["res"]
scene.render.resolution_percentage = 100
cam = bpy.data.objects.get("step0_cam")
if cam is None:
    raise SystemExit("the step-0 blend has no camera named step0_cam")
scene.camera = cam


def aim(location, target, ortho, frame=None, lens=62.0):
    cam.location = location
    cam.rotation_euler = (Vector(target) - Vector(location)).to_track_quat("-Z", "Y").to_euler()
    cam.data.type = "ORTHO" if ortho else "PERSP"
    if ortho:
        cam.data.ortho_scale = max(frame or glove_size, 1e-3) * 1.52
    else:
        cam.data.lens = lens


def shot(name):
    path = os.path.abspath(os.path.join(opts["out"], "shots", name))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("STEP1_SHOT %s" % path, flush=True)


if opts["render"]:
    shots_dir = os.path.join(opts["out"], "shots")
    if os.path.isdir(shots_dir):
        for stale in os.listdir(shots_dir):
            if stale.lower().endswith(".png"):
                os.remove(os.path.join(shots_dir, stale))
    show_bodies(False), show(labels, True), show(wide, False)
    aim((glove_cx, glove_lo.y - 4.0 * glove_size, glove_hi.z * 0.5 + 0.06 * glove_size),
        (glove_cx, 0.0, glove_hi.z * 0.5), True)
    shot("01-split-front.png")
    show(labels, False)
    aim((glove_cx - 1.5 * glove_size, glove_lo.y - 2.0 * glove_size, glove_hi.z * 0.5 + 1.3 * glove_size),
        (glove_cx, 0.0, glove_hi.z * 0.5), False)
    shot("02-split-three-quarter.png")
    show_bodies(True), show(labels, True), show(wide, True)
    aim((scentre.x, slo.y - 6.0 * ssize, scentre.z), scentre, True, frame=ssize * 0.78)
    shot("03-scene-front.png")
show_bodies(True), show(labels, True), show(wide, True)
aim((glove_cx, glove_lo.y - 4.0 * glove_size, glove_hi.z * 0.5 + 0.06 * glove_size),
    (glove_cx, 0.0, glove_hi.z * 0.5), True)

# -- notes + save ------------------------------------------------------------------------------------------------------
lines = [
    "STEP 1 - SPLIT THE JOINED PAIR INTO TWO MESHES AT X = 0",
    "",
    "source        %s :: %s (one object, %d v, %d tris, uv %r, %d loops)"
    % (step0, source_name, len(verts), faces_before, uv_name, len(uv_before)),
    "rule          island on +X -> Glove_L (left hand); island on -X -> Glove_R (right hand).",
    "              That is the only test. No frame, no thumb, no mirror, no scale, no seat.",
    "",
    "preserved     every vertex coordinate, every UV loop, every face, the material",
    "              (compared before and after the split; the build fails if any differs)",
    "origin        each object's origin set to its OWN geometry (median point), i.e. Blender's",
    "              Object > Set Origin > Origin to Geometry; the mesh is offset so nothing moves in world space.",
]
for rec in records:
    lines.append("")
    lines.append("%-8s %-5s %3d v  mean x %+.3f  x[%+.3f %+.3f]  z[%+.3f %+.3f]  origin (%+.3f, %+.3f, %+.3f)"
                 % (rec["object"], rec["hand"], rec["verts"], rec["mean_x"],
                    rec["bbox_m"]["x"][0], rec["bbox_m"]["x"][1],
                    rec["bbox_m"]["z"][0], rec["bbox_m"]["z"][1],
                    rec["origin"][0], rec["origin"][1], rec["origin"][2]))
lines += ["", "The UMA bodies are untouched, at the positions step 0 established."]
text = bpy.data.texts.new("STEP1_SPLIT")
text.write("\n".join(lines) + "\n")
text.use_fake_user = True

out_blend = os.path.abspath(os.path.join(opts["out"], "gloves-split.blend"))
os.makedirs(os.path.dirname(out_blend), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)

report = {
    "step": 1,
    "created": time.strftime("%Y-%m-%d %H:%M:%S"),
    "source": {"step0": step0, "object": source_name},
    "rule": {"+X": "Glove_L (left hand)", "-X": "Glove_R (right hand)",
             "test": "island mean x; every vertex strictly on one side",
             "origin": "each object's origin at its own geometry (median point); world geometry unmoved"},
    "source_mesh": {"verts": len(verts), "tris": faces_before, "uv_layer": uv_name,
                    "uv_loops": len(uv_before)},
    "preserved": {"vertices": True, "uv_loops": True, "faces": True, "materials": True,
                  "world_geometry": True},
    "gloves": records,
    "blend": out_blend,
    "shots": sorted(os.path.join(opts["out"], "shots", f)
                    for f in os.listdir(os.path.join(opts["out"], "shots"))) if opts["render"] else [],
}
with open(os.path.join(opts["out"], "split.json"), "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)
print("STEP1_BLEND %s  %d bytes" % (out_blend, os.path.getsize(out_blend)))
print("STEP1_DONE")
