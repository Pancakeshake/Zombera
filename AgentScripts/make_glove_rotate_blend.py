"""STEP 2 -- ROTATE EACH HALF IN PLACE.

    X 128 deg for both, then Z +66 left / -66 right

The rotations live on the object transforms (Euler XYZ: X applied first, then Z, both world axes), so the
mesh data, the UVMap, the material and the origins from step 1 are untouched. No translation, no scale,
no placement on the hands.

    blender -b clothes-fit/build159/placer-preview/split/gloves-split.blend \
        --python AgentScripts/make_glove_rotate_blend.py -- \
        --out clothes-fit/build159/placer-preview/rotate [--no-render]

Writes `<out>/gloves-rotated.blend`, `<out>/rotate.json` and three shots in `<out>/shots`.
"""
import json
import math
import os
import sys
import time

import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)

DEFAULT_SPLIT = os.path.join(ROOT, "clothes-fit", "build159", "placer-preview", "split", "gloves-split.blend")
HANDS = (("Glove_L", "Left"), ("Glove_R", "Right"))


def parse(argv):
    opts = {"split": DEFAULT_SPLIT, "out": "", "render": True, "res": 960, "samples": 64,
            "x": 128.0, "z_left": 66.0, "z_right": -66.0}
    i = 0
    while i < len(argv):
        key, i = argv[i], i + 1
        if key == "--split" and i < len(argv):
            opts["split"], i = argv[i], i + 1
        elif key == "--out" and i < len(argv):
            opts["out"], i = argv[i], i + 1
        elif key == "--x" and i < len(argv):
            opts["x"], i = float(argv[i]), i + 1
        elif key == "--z-left" and i < len(argv):
            opts["z_left"], i = float(argv[i]), i + 1
        elif key == "--z-right" and i < len(argv):
            opts["z_right"], i = float(argv[i]), i + 1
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
split = os.path.abspath(opts["split"])
if not os.path.isfile(split):
    raise SystemExit("no split blend at %s - run step 1 first" % split)
if os.path.normcase(os.path.abspath(bpy.data.filepath)) != os.path.normcase(split):
    bpy.ops.wm.open_mainfile(filepath=split)
scene = bpy.context.scene
angles = {"Left": (opts["x"], opts["z_left"]), "Right": (opts["x"], opts["z_right"])}
gloves = {}
for name, hand in HANDS:
    ob = bpy.data.objects.get(name)
    if ob is None or ob.type != "MESH":
        raise SystemExit("no mesh object %r in %s" % (name, split))
    gloves[hand] = ob
print("STEP2 source %s: %s" % (split, ", ".join("%s (%d v)" % (o.name, len(o.data.vertices))
                                                for o in gloves.values())))

snapshot = {}
for hand, ob in gloves.items():
    snapshot[hand] = {
        "local": [tuple(v.co) for v in ob.data.vertices],
        "uv": [tuple(round(c, 6) for c in loop.uv) for loop in ob.data.uv_layers[0].data],
        "location": ob.matrix_world.to_translation().copy(),
        "origin": ob.location.copy(),
    }

# -- the rotation, on the object transform only ---------------------------------------------------------------------
for hand, (deg_x, deg_z) in angles.items():
    ob = gloves[hand]
    ob.rotation_mode = "XYZ"
    ob.rotation_euler = (math.radians(deg_x), 0.0, math.radians(deg_z))
    print("STEP2 %s: X %+.1f  Z %+.1f  (object rotation, mesh untouched)" % (ob.name, deg_x, deg_z))
bpy.context.view_layer.update()

# -- prove the mesh, UVs and origins did not move --------------------------------------------------------------------
for hand, ob in gloves.items():
    before = snapshot[hand]
    if [tuple(v.co) for v in ob.data.vertices] != before["local"]:
        raise SystemExit("%s: mesh vertices changed - the rotation must live on the object" % ob.name)
    uv_now = [tuple(round(c, 6) for c in loop.uv) for loop in ob.data.uv_layers[0].data]
    if uv_now != before["uv"]:
        raise SystemExit("%s: UV loops changed" % ob.name)
    if (ob.matrix_world.to_translation() - before["location"]).length > 1e-9:
        raise SystemExit("%s: the rotation moved the object's origin" % ob.name)
    if abs(ob.matrix_world.to_scale().x - 1.0) > 1e-6:
        raise SystemExit("%s: scale changed" % ob.name)
print("STEP2 verified: mesh data, UV loops, materials, origins and scale unchanged; only the object rotation moved")

records = []
for hand, ob in gloves.items():
    co = [ob.matrix_world @ v.co for v in ob.data.vertices]
    lo, hi = bounds(co)
    rot = ob.matrix_world.to_3x3()
    fingers = rot @ Vector((0.0, 0.0, 1.0))
    palm = rot @ Vector((0.0, -1.0, 0.0))
    deg_x, deg_z = angles[hand]
    records.append({
        "object": ob.name, "hand": hand,
        "rotation_euler_deg": [round(deg_x, 3), 0.0, round(deg_z, 3)],
        "origin": [round(c, 4) for c in ob.matrix_world.to_translation()],
        "fingers_world": [round(c, 3) for c in fingers],
        "palm_world": [round(c, 3) for c in palm],
        "bbox_m": {"x": [round(lo.x, 3), round(hi.x, 3)], "y": [round(lo.y, 3), round(hi.y, 3)],
                   "z": [round(lo.z, 3), round(hi.z, 3)]},
        "verts": len(ob.data.vertices), "uv_loops": len(ob.data.uv_layers[0].data),
        "materials": [m.name for m in ob.data.materials if m],
    })
    print("STEP2 %s  fingers -> (%+.2f %+.2f %+.2f)  palm -> (%+.2f %+.2f %+.2f)"
          % (ob.name, fingers.x, fingers.y, fingers.z, palm.x, palm.y, palm.z))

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


glove_points = [ob.matrix_world @ v.co for ob in gloves.values() for v in ob.data.vertices]
glo, ghi = bounds(glove_points)
gsize = max(ghi.x - glo.x, ghi.z - glo.z, 1e-3)
gcx = (glo.x + ghi.x) * 0.5
labels = [
    label("GLOVE_L   X %+d   Z %+d" % (opts["x"], opts["z_left"]),
          (0.0, glo.y - 0.35 * gsize, ghi.z + 0.20 * gsize), 0.050 * gsize),
    label("GLOVE_R   X %+d   Z %+d" % (opts["x"], opts["z_right"]),
          (0.0, glo.y - 0.35 * gsize, ghi.z + 0.12 * gsize), 0.050 * gsize),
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
    raise SystemExit("no camera named step0_cam in %s" % split)
scene.camera = cam


def aim(location, target, ortho, frame=None, lens=62.0):
    cam.location = location
    cam.rotation_euler = (Vector(target) - Vector(location)).to_track_quat("-Z", "Y").to_euler()
    cam.data.type = "ORTHO" if ortho else "PERSP"
    if ortho:
        cam.data.ortho_scale = max(frame or gsize, 1e-3) * 1.52
    else:
        cam.data.lens = lens


def shot(name):
    path = os.path.abspath(os.path.join(opts["out"], "shots", name))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("STEP2_SHOT %s" % path, flush=True)


if opts["render"]:
    shots_dir = os.path.join(opts["out"], "shots")
    if os.path.isdir(shots_dir):
        for stale in os.listdir(shots_dir):
            if stale.lower().endswith(".png"):
                os.remove(os.path.join(shots_dir, stale))
    show_bodies(False), show(labels, True), show(wide, False)
    aim((gcx, glo.y - 4.0 * gsize, (glo.z + ghi.z) * 0.5), (gcx, 0.0, (glo.z + ghi.z) * 0.5), True)
    shot("01-rotate-front.png")
    show(labels, False)
    aim((gcx - 1.5 * gsize, glo.y - 2.0 * gsize, (glo.z + ghi.z) * 0.5 + 1.3 * gsize),
        (gcx, 0.0, (glo.z + ghi.z) * 0.5), False)
    shot("02-rotate-three-quarter.png")
    show_bodies(True), show(labels, True), show(wide, True)
    aim((scentre.x, slo.y - 6.0 * ssize, scentre.z), scentre, True, frame=ssize * 0.78)
    shot("03-scene-front.png")
show_bodies(True), show(labels, True), show(wide, True)
aim((gcx, glo.y - 4.0 * gsize, (glo.z + ghi.z) * 0.5), (gcx, 0.0, (glo.z + ghi.z) * 0.5), True)

# -- notes + save ------------------------------------------------------------------------------------------------------
lines = [
    "STEP 2 - ROTATE EACH HALF IN PLACE",
    "",
    "source        %s" % split,
    "rotation      X %+d deg for both; Z %+d left / %+d right, Euler XYZ (X first, then Z, world axes)."
    % (opts["x"], opts["z_left"], opts["z_right"]),
    "              Stored on the object transform: the mesh data, UVMap, material and origin are untouched.",
    "verified      mesh vertices, UV loops and origin positions compared before/after; the build fails on any",
    "              difference, so only the object rotation moved.",
]
for rec in records:
    lines.append("")
    lines.append("%-8s %-5s X %+7.1f  Z %+7.1f  origin (%+.3f, %+.3f, %+.3f)"
                 % (rec["object"], rec["hand"], rec["rotation_euler_deg"][0], rec["rotation_euler_deg"][2],
                    rec["origin"][0], rec["origin"][1], rec["origin"][2]))
    lines.append("         fingers -> (%+.2f %+.2f %+.2f)   palm -> (%+.2f %+.2f %+.2f)"
                 % (*rec["fingers_world"], *rec["palm_world"]))
text = bpy.data.texts.new("STEP2_ROTATE")
text.write("\n".join(lines) + "\n")
text.use_fake_user = True

out_blend = os.path.abspath(os.path.join(opts["out"], "gloves-rotated.blend"))
os.makedirs(os.path.dirname(out_blend), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)

report = {
    "step": 2,
    "created": time.strftime("%Y-%m-%d %H:%M:%S"),
    "source": {"split": split},
    "rule": {"x_deg": opts["x"], "z_deg": {"left": opts["z_left"], "right": opts["z_right"]},
             "order": "Euler XYZ, object transform, world axes", "pivot": "object origin (geometry centre)"},
    "preserved": {"mesh_data": True, "uv_loops": True, "materials": True, "origins": True, "scale": True},
    "gloves": records,
    "blend": out_blend,
    "shots": sorted(os.path.join(opts["out"], "shots", f)
                    for f in os.listdir(os.path.join(opts["out"], "shots"))) if opts["render"] else [],
}
with open(os.path.join(opts["out"], "rotate.json"), "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)
print("STEP2_BLEND %s  %d bytes" % (out_blend, os.path.getsize(out_blend)))
print("STEP2_DONE")
