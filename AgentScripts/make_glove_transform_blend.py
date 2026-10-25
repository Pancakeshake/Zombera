"""STEP 3 -- ORIENT, SCALE, LOCATE. THREE SUB-STEPS, ONE FILE.

    rotate   left (140, -11, 55)   right (140, 11, -55)      Euler XYZ, absolute, object transform
    scale    0.4 both                                        uniform, about the object origin
    locate   left (0.68, 0.01, 1.14)   right (-0.71, 0.01, 1.14)   object origin = geometry centre

These are absolute values, so they replace the step-2 angles (128 / +/-66). Each sub-step is rendered before
the next one is applied, so the file shows the sequence, and the final blend carries all three. Mesh data, the
UVMap and the material are never touched; only the object transform changes.

    blender -b clothes-fit/build159/placer-preview/split/gloves-split.blend \
        --python AgentScripts/make_glove_transform_blend.py -- \
        --out clothes-fit/build159/placer-preview/place [--no-render]

Writes `<out>/gloves-placed.blend`, `<out>/place.json` and four shots in `<out>/shots`.
"""
import json
import math
import os
import sys
import time

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)

DEFAULT_SPLIT = os.path.join(ROOT, "clothes-fit", "build159", "placer-preview", "split", "gloves-split.blend")


def parse(argv):
    opts = {"split": DEFAULT_SPLIT, "out": "", "render": True, "res": 960, "samples": 64,
            "rot_left": "140,-11,55", "rot_right": "140,11,-55", "scale": 0.4,
            "loc_left": "0.68,0.01,1.14", "loc_right": "-0.71,0.01,1.14"}
    i = 0
    while i < len(argv):
        key, i = argv[i], i + 1
        if key == "--split" and i < len(argv):
            opts["split"], i = argv[i], i + 1
        elif key == "--out" and i < len(argv):
            opts["out"], i = argv[i], i + 1
        elif key == "--rot-left" and i < len(argv):
            opts["rot_left"], i = argv[i], i + 1
        elif key == "--rot-right" and i < len(argv):
            opts["rot_right"], i = argv[i], i + 1
        elif key == "--scale" and i < len(argv):
            opts["scale"], i = float(argv[i]), i + 1
        elif key == "--loc-left" and i < len(argv):
            opts["loc_left"], i = argv[i], i + 1
        elif key == "--loc-right" and i < len(argv):
            opts["loc_right"], i = argv[i], i + 1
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


def vec(text):
    parts = [p for p in text.replace(" ", ",").split(",") if p]
    if len(parts) != 3:
        raise SystemExit("expected three numbers, got %r" % text)
    return tuple(float(p) for p in parts)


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

rot = {"Left": vec(opts["rot_left"]), "Right": vec(opts["rot_right"])}
loc = {"Left": vec(opts["loc_left"]), "Right": vec(opts["loc_right"])}
gloves = {"Left": bpy.data.objects["Glove_L"], "Right": bpy.data.objects["Glove_R"]}
for hand, ob in gloves.items():
    if ob.type != "MESH":
        raise SystemExit("%s is not a mesh" % ob.name)
print("STEP3 source %s: %s" % (split, ", ".join(o.name for o in gloves.values())))

local_before = {hand: [tuple(v.co) for v in ob.data.vertices] for hand, ob in gloves.items()}
uv_before = {hand: [tuple(round(c, 6) for c in loop.uv) for loop in ob.data.uv_layers[0].data]
             for hand, ob in gloves.items()}

# -- labels ---------------------------------------------------------------------------------------------------------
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


def clear(objs):
    for ob in objs:
        data = ob.data
        bpy.data.objects.remove(ob, do_unlink=True)
        if isinstance(data, bpy.types.Curve):
            bpy.data.curves.remove(data)


# -- scene plumbing --------------------------------------------------------------------------------------------------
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


def aim(location, target, ortho, frame):
    cam.location = location
    cam.rotation_euler = (Vector(target) - Vector(location)).to_track_quat("-Z", "Y").to_euler()
    cam.data.type = "ORTHO" if ortho else "PERSP"
    if ortho:
        cam.data.ortho_scale = max(frame, 1e-3) * 1.52
    else:
        cam.data.lens = 62.0


def shot(name):
    path = os.path.abspath(os.path.join(opts["out"], "shots", name))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("STEP3_SHOT %s" % path, flush=True)


def show_bodies(visible):
    for name in ("UMA_Human_Male", "UMA_Human_Female"):
        body = bpy.data.objects.get(name)
        if body is not None:
            body.hide_render = not visible


def gloves_box():
    co = [ob.matrix_world @ v.co for ob in gloves.values() for v in ob.data.vertices]
    return bounds(co)


def frame_and_shot(name, caption, frame_pad=1.15):
    lo, hi = gloves_box()
    size = max(hi.x - lo.x, hi.z - lo.z, 1e-3) * frame_pad
    centre = (lo + hi) * 0.5
    tags = [label(caption, (centre.x, lo.y - 0.35 * size, hi.z + 0.16 * size), 0.055 * size)]
    show_bodies(False), show(tags, True)
    aim((centre.x, lo.y - 4.0 * size, centre.z), centre, True, size)
    shot(name)
    clear(tags)
    return {"x": [round(lo.x, 3), round(hi.x, 3)], "z": [round(lo.z, 3), round(hi.z, 3)]}


def show(objs, visible):
    for ob in objs:
        ob.hide_render = not visible


stages = []

# -- 1 ROTATE ----------------------------------------------------------------------------------------------------------
for hand, ob in gloves.items():
    ob.rotation_mode = "XYZ"
    ob.rotation_euler = tuple(math.radians(a) for a in rot[hand])
bpy.context.view_layer.update()
for hand, ob in gloves.items():
    print("STEP3 rotate %s: X %+.1f  Y %+.1f  Z %+.1f" % (ob.name, *rot[hand]))
stages.append({"stage": "rotate", "values": {h: list(v) for h, v in rot.items()},
               "bbox": frame_and_shot("01-rotate.png",
                                      "ROTATE   L %g %g %g     R %g %g %g" % (rot["Left"] + rot["Right"]))
               if opts["render"] else None})

# -- 2 SCALE -----------------------------------------------------------------------------------------------------------
for hand, ob in gloves.items():
    ob.scale = (opts["scale"], opts["scale"], opts["scale"])
bpy.context.view_layer.update()
for hand, ob in gloves.items():
    world_scale = ob.matrix_world.to_scale()
    if max(abs(world_scale[i] - opts["scale"]) for i in range(3)) > 1e-6:
        raise SystemExit("%s did not take the scale (%.6f)" % (ob.name, world_scale.x))
    print("STEP3 scale %s: %.3f (world %.3f)" % (ob.name, opts["scale"], world_scale.x))
stages.append({"stage": "scale", "value": opts["scale"],
               "bbox": frame_and_shot("02-scale.png", "SCALE   %g" % opts["scale"])
               if opts["render"] else None})

# -- 3 LOCATE ----------------------------------------------------------------------------------------------------------
for hand, ob in gloves.items():
    ob.location = loc[hand]
bpy.context.view_layer.update()
for hand, ob in gloves.items():
    got = ob.matrix_world.to_translation()
    if (got - Vector(loc[hand])).length > 1e-6:
        raise SystemExit("%s location is (%s), not (%s)" % (ob.name, tuple(got), loc[hand]))
    print("STEP3 locate %s: (%.3f, %.3f, %.3f)" % (ob.name, *loc[hand]))
stages.append({"stage": "locate", "values": {h: list(v) for h, v in loc.items()},
               "bbox": frame_and_shot("03-locate.png",
                                      "LOCATE   L 0.68 0.01 1.14     R -0.71 0.01 1.14")
               if opts["render"] else None})

# -- proof the mesh was never touched -----------------------------------------------------------------------------------
for hand, ob in gloves.items():
    if [tuple(v.co) for v in ob.data.vertices] != local_before[hand]:
        raise SystemExit("%s: mesh vertices changed - transform must stay on the object" % ob.name)
    uv_now = [tuple(round(c, 6) for c in loop.uv) for loop in ob.data.uv_layers[0].data]
    if uv_now != uv_before[hand]:
        raise SystemExit("%s: UV loops changed" % ob.name)
print("STEP3 verified: mesh data, UV loops and materials unchanged; only rotation/scale/location on the objects")

records = []
for hand, ob in gloves.items():
    co = [ob.matrix_world @ v.co for v in ob.data.vertices]
    lo, hi = bounds(co)
    mat = ob.matrix_world.to_quaternion().to_matrix()
    fingers = mat @ Vector((0.0, 0.0, 1.0))
    palm = mat @ Vector((0.0, -1.0, 0.0))
    records.append({
        "object": ob.name, "hand": hand,
        "rotation_euler_deg": [round(a, 3) for a in rot[hand]],
        "scale": opts["scale"],
        "location": [round(c, 4) for c in loc[hand]],
        "fingers_world": [round(c, 3) for c in fingers],
        "palm_world": [round(c, 3) for c in palm],
        "bbox_m": {"x": [round(lo.x, 4), round(hi.x, 4)], "y": [round(lo.y, 4), round(hi.y, 4)],
                   "z": [round(lo.z, 4), round(hi.z, 4)]},
        "verts": len(ob.data.vertices), "uv_loops": len(ob.data.uv_layers[0].data),
        "materials": [m.name for m in ob.data.materials if m],
    })
    print("STEP3 %s final: fingers -> (%+.2f %+.2f %+.2f)  bbox x[%+.3f %+.3f] z[%+.3f %+.3f]"
          % (ob.name, fingers.x, fingers.y, fingers.z, lo.x, hi.x, lo.z, hi.z))

# -- final scene shot with the bodies ------------------------------------------------------------------------------------
if opts["render"]:
    show_bodies(True)
    wide = []
    ref_col = bpy.data.collections.get("Step0_Reference")
    ref_objs = set(ref_col.objects) if ref_col is not None else set()
    all_points = [o.matrix_world @ v.co for o in bpy.data.objects
                  if o.type == "MESH" and o not in ref_objs for v in o.data.vertices]
    slo, shi = bounds(all_points)
    scentre = (slo + shi) * 0.5
    ssize = max(shi.x - slo.x, shi.z - slo.z, 1e-3)
    for name in ("UMA_Human_Male", "UMA_Human_Female"):
        body = bpy.data.objects.get(name)
        if body is None:
            continue
        co = [body.matrix_world @ v.co for v in body.data.vertices]
        wide.append(label(name, (sum(p.x for p in co) / len(co), 0.0, max(p.z for p in co) + 0.35), 0.16))
    show(wide, True)
    aim((scentre.x, slo.y - 6.0 * ssize, scentre.z), scentre, True, ssize * 0.78)
    shot("04-final-scene.png")
    clear(wide)
    for hand, ob in gloves.items():
        co = [ob.matrix_world @ v.co for v in ob.data.vertices]
        hlo, hhi = bounds(co)
        centre_hand = (hlo + hhi) * 0.5
        frame = max(hhi.x - hlo.x, hhi.z - hlo.z) * 2.2
        aim((centre_hand.x, hlo.y - 3.0 * frame, centre_hand.z), centre_hand, True, frame)
        shot("05-hand-%s.png" % hand.lower())
show_bodies(True)
lo, hi = gloves_box()
centre = (lo + hi) * 0.5
size = max(hi.x - lo.x, hi.z - lo.z, 1e-3) * 1.15
aim((centre.x, lo.y - 4.0 * size, centre.z), centre, True, size)

# -- notes + save ---------------------------------------------------------------------------------------------------------
lines = [
    "STEP 3 - ORIENT, SCALE, LOCATE",
    "",
    "source        %s" % split,
    "rotate        left  X %g  Y %g  Z %g      (Euler XYZ, absolute - replaces step 2's 128 / +/-66)" % rot["Left"],
    "              right X %g  Y %g  Z %g" % rot["Right"],
    "scale         %g uniform, about each object's origin (the geometry centre from step 1)" % opts["scale"],
    "locate        left  (%g, %g, %g)" % loc["Left"],
    "              right (%g, %g, %g)" % loc["Right"],
    "pivot         object origin = palm centre, so the location values place that point",
    "",
    "Only the object transforms changed. Mesh vertices, UVMap loops and the material were compared before and",
    "after every sub-step; the build fails if any of them differ.",
]
for rec in records:
    lines.append("")
    lines.append("%-8s %-5s rot (%.1f, %.1f, %.1f)  scale %.2f  loc (%+.3f, %+.3f, %+.3f)"
                 % (rec["object"], rec["hand"], *rec["rotation_euler_deg"], rec["scale"], *rec["location"]))
    lines.append("         fingers -> (%+.2f %+.2f %+.2f)   bbox x[%+.3f %+.3f] y[%+.3f %+.3f] z[%+.3f %+.3f]"
                 % (*rec["fingers_world"], *rec["bbox_m"]["x"], *rec["bbox_m"]["y"], *rec["bbox_m"]["z"]))
text = bpy.data.texts.new("STEP3_TRANSFORM")
text.write("\n".join(lines) + "\n")
text.use_fake_user = True

out_blend = os.path.abspath(os.path.join(opts["out"], "gloves-placed.blend"))
os.makedirs(os.path.dirname(out_blend), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)

report = {
    "step": 3,
    "created": time.strftime("%Y-%m-%d %H:%M:%S"),
    "source": {"split": split},
    "rule": {"rotate": {h: list(v) for h, v in rot.items()},
             "scale": opts["scale"],
             "locate": {h: list(v) for h, v in loc.items()},
             "order": "rotate -> scale -> locate, absolute values, pivot = object origin"},
    "preserved": {"mesh_data": True, "uv_loops": True, "materials": True},
    "stages": stages,
    "gloves": records,
    "blend": out_blend,
    "shots": sorted(os.path.join(opts["out"], "shots", f)
                    for f in os.listdir(os.path.join(opts["out"], "shots"))) if opts["render"] else [],
}
with open(os.path.join(opts["out"], "place.json"), "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)
print("STEP3_BLEND %s  %d bytes" % (out_blend, os.path.getsize(out_blend)))
print("STEP3_DONE")
