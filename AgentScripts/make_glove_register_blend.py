"""STEP 5 -- LATERAL REGISTRATION OF EACH FINGER TUBE, THEN CONFORM.

For every digit except the thumb (which already sits right), take the glove vertices nearest that finger,
measure how far their tube's centre sits off the hand's finger axis, and slide that tube sideways onto the
axis, fading to zero at the knuckle. Then re-run the conform push-out.

    blender -b clothes-fit/build159/placer-preview/place/gloves-placed.blend \
        --python AgentScripts/make_glove_register_blend.py -- \
        --out clothes-fit/build159/placer-preview/register [--no-render]
"""
import json
import math
import os
import sys
import time

import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
DEFAULT_PLACE = os.path.join(ROOT, "clothes-fit", "build159", "placer-preview", "place", "gloves-placed.blend")
CHAINS = ("01", "02", "03", "04", "05")
THUMB = "05"


def parse(argv):
    opts = {"place": DEFAULT_PLACE, "out": "", "render": True, "res": 960, "samples": 64,
            "standoff": 0.006, "cap": 0.028, "knuckle": 0.15, "sample_from": 0.35, "gain": 1.0,
            "rig": "Hips", "body": "UMA_Human_Male", "female": False}
    i = 0
    while i < len(argv):
        key, i = argv[i], i + 1
        if key == "--place" and i < len(argv):
            opts["place"], i = argv[i], i + 1
        elif key == "--rig" and i < len(argv):
            opts["rig"], i = argv[i], i + 1
        elif key == "--body" and i < len(argv):
            opts["body"], i = argv[i], i + 1
        elif key == "--female":
            opts["female"] = True
            opts["rig"] = "Hips_Female"
            opts["body"] = "UMA_Human_Female"
        elif key == "--out" and i < len(argv):
            opts["out"], i = argv[i], i + 1
        elif key == "--standoff" and i < len(argv):
            opts["standoff"], i = float(argv[i]), i + 1
        elif key == "--cap" and i < len(argv):
            opts["cap"], i = float(argv[i]), i + 1
        elif key == "--gain" and i < len(argv):
            opts["gain"], i = float(argv[i]), i + 1
        elif key == "--knuckle" and i < len(argv):
            opts["knuckle"], i = float(argv[i]), i + 1
        elif key == "--sample-from" and i < len(argv):
            opts["sample_from"], i = float(argv[i]), i + 1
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


def smoothstep(t):
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def seg_point(p, a, b):
    ab = b - a
    denom = ab.length_squared
    t = 0.0 if denom < 1e-12 else max(0.0, min(1.0, (p - a).dot(ab) / denom))
    return (p - (a + ab * t)).length


opts = parse(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
place = os.path.abspath(opts["place"])
if not os.path.isfile(place):
    raise SystemExit("no placed blend at %s" % place)
if os.path.normcase(os.path.abspath(bpy.data.filepath)) != os.path.normcase(place):
    bpy.ops.wm.open_mainfile(filepath=place)
scene = bpy.context.scene
body = bpy.data.objects[opts["body"]]
rig = bpy.data.objects[opts["rig"]]
dg = bpy.context.evaluated_depsgraph_get()
body_eval = body.evaluated_get(dg)
bme = body_eval.to_mesh()
bmw = body_eval.matrix_world
groups = {g.index: g.name for g in body.vertex_groups}


def hand_points(side):
    idx = [v.index for v in body.data.vertices
           if sum(g.weight for g in v.groups if groups.get(g.group, "").startswith(side + "Hand")) > 0.5]
    return [bmw @ bme.vertices[i].co for i in idx]


def report(label, glove, pts):
    ginv = glove.matrix_world.inverted()
    gnorm = glove.matrix_world.to_3x3().inverted().transposed()
    d = []
    for p in pts:
        ok, loc, nor, _ = glove.closest_point_on_mesh(ginv @ p)
        if ok:
            d.append((p - (glove.matrix_world @ loc)).dot((gnorm @ nor).normalized()))
    d.sort()
    outside = sum(1 for x in d if x > 0.0)
    print("REG %-20s outside %3d/%3d (%5.1f%%)  median %+6.1f mm  max %+6.1f mm"
          % (label, outside, len(d), 100.0 * outside / len(d), d[len(d) // 2] * 1000, d[-1] * 1000))
    return {"outside": outside, "verts": len(d), "median_mm": round(d[len(d) // 2] * 1000, 2),
            "max_mm": round(d[-1] * 1000, 2)}


digit = {}
for side in ("Left", "Right"):
    per = {}
    for chain in CHAINS:
        pb = [rig.pose.bones.get("%sHandFinger%s_%02d" % (side, chain, k)) for k in (1, 2, 3)]
        if any(p is None for p in pb):
            continue
        base = rig.matrix_world @ pb[0].head
        tip = rig.matrix_world @ pb[2].tail
        per[chain] = {"segs": [(rig.matrix_world @ p.head, rig.matrix_world @ p.tail) for p in pb],
                      "base": base, "tip": tip, "axis": (tip - base).normalized(),
                      "len": (tip - base).length}
    digit[side] = per


def hand_frame(rig_obj, side):
    """[fingers, across, palm] plus wrist and length, right-handed for both hands."""
    hb = rig_obj.pose.bones.get(side + "Hand")
    mid = rig_obj.pose.bones.get(side + "HandFinger03_03")
    if hb is None or mid is None:
        return None
    wrist = rig_obj.matrix_world @ hb.head
    tip = rig_obj.matrix_world @ mid.tail
    f = (tip - wrist).normalized()
    bases = [rig_obj.matrix_world @ rig_obj.pose.bones["%sHandFinger%02d_01" % (side, k)].head
             for k in (1, 2, 3, 4)]
    thumb = rig_obj.matrix_world @ rig_obj.pose.bones["%sHandFinger05_01" % side].head
    t = thumb - (sum(bases, Vector()) / len(bases))
    t = (t - f * t.dot(f)).normalized()
    palm = f.cross(t) if side == "Left" else t.cross(f)
    across = palm.cross(f)
    return {"wrist": wrist, "f": f, "a": across, "p": palm, "len": (tip - wrist).length}


def frame3(frame):
    m = Matrix.Identity(3)
    for r in range(3):
        m[r][0], m[r][1], m[r][2] = frame["f"][r], frame["a"][r], frame["p"][r]
    return m


# female mode: carry each glove from HIS hand frame onto HERS (same relationship to the hand), then deform
if opts["female"]:
    male_rig = bpy.data.objects["Hips"]
    for side, glove_name in (("Left", "Glove_L"), ("Right", "Glove_R")):
        mh = hand_frame(male_rig, side)
        fh = hand_frame(rig, side)
        if mh is None or fh is None:
            raise SystemExit("cannot build %s hand frame" % side)
        s = fh["len"] / mh["len"]
        R = frame3(fh) @ frame3(mh).transposed()
        T = (Matrix.Translation(fh["wrist"]) @ R.to_4x4() @ Matrix.Diagonal((s, s, s, 1.0))
             @ Matrix.Translation(-mh["wrist"]))
        glove = bpy.data.objects[glove_name]
        glove.matrix_world = T @ glove.matrix_world
        print("REG %s carried onto the female hand: scale x%.3f, finger angle %.1f deg"
              % (glove_name, s, math.degrees(mh["f"].angle(fh["f"]))))
    bpy.context.view_layer.update()

stages = []
for side, glove_name in (("Left", "Glove_L"), ("Right", "Glove_R")):
    glove = bpy.data.objects[glove_name]
    hand_pts = hand_points(side)
    before = report("%s before" % side, glove, hand_pts)

    mw = glove.matrix_world.copy()
    mw_inv = mw.inverted()
    world = [mw @ v.co for v in glove.data.vertices]
    moved = [0.0] * len(world)

    # assign every vertex to the nearest digit (or None when the palm bone is nearer)
    assign = []
    hand_segs = [(rig.matrix_world @ rig.pose.bones[side + "Hand"].head,
                  rig.matrix_world @ rig.pose.bones[side + "Hand"].tail)]
    for p in world:
        best = (1e9, None)
        for chain, data in digit[side].items():
            for a, b in data["segs"]:
                d = seg_point(p, a, b)
                if d < best[0]:
                    best = (d, chain)
        palm_d = min(seg_point(p, a, b) for a, b in hand_segs)
        assign.append(None if palm_d <= best[0] else best[1])

    shifts = {}
    for chain, data in digit[side].items():
        if chain == THUMB:
            shifts[chain] = (Vector((0, 0, 0)), 0)
            continue
        idx = [i for i, c in enumerate(assign) if c == chain]
        if len(idx) < 10:
            shifts[chain] = (Vector((0, 0, 0)), 0)
            continue
        offs = []
        for i in idx:
            p = world[i]
            d_axis = (p - data["base"]).dot(data["axis"])
            u = d_axis / max(1e-6, data["len"])
            if u < opts["sample_from"]:
                continue
            radial = (p - data["base"]) - data["axis"] * d_axis
            offs.append(radial)
        if not offs:
            shifts[chain] = (Vector((0, 0, 0)), 0)
            continue
        offset = (sum(offs, Vector()) / len(offs)) * opts["gain"]
        shifts[chain] = (offset, len(offs))
        print("REG %s finger %s: tube centre off the axis by (%+.1f, %+.1f, %+.1f) mm over %d verts"
              % (side, chain, offset.x * 1000, offset.y * 1000, offset.z * 1000, len(offs)))

        for i in idx:
            p = world[i]
            d_axis = (p - data["base"]).dot(data["axis"])
            u = d_axis / max(1e-6, data["len"])
            f = smoothstep((u - opts["knuckle"]) / (1.0 - opts["knuckle"]))
            if f <= 0.0:
                continue
            step = -offset * f
            world[i] = p + step
            moved[i] += step.length

    if True:                                     # conform always runs after the registration
        polys = [tuple(p.vertices) for p in bme.polygons]
        bvh = BVHTree.FromPolygons([tuple(bmw @ v.co) for v in bme.vertices], polys)
        pushed = 0
        for i, p in enumerate(world):
            hit = bvh.find_nearest(p)
            if hit is None or hit[0] is None:
                continue
            loc, nor, _, _ = hit
            d = (p - loc).dot(nor)
            if d >= opts["standoff"]:
                continue
            step = (loc + nor * opts["standoff"]) - p
            if step.length > opts["cap"]:
                step = step.normalized() * opts["cap"]
            world[i] = p + step
            moved[i] += step.length
            pushed += 1
        print("REG %s conform: pushed %d of %d verts" % (side, pushed, len(world)))

    for i, v in enumerate(glove.data.vertices):
        v.co = mw_inv @ world[i]
    glove.data.update()

    after = report("%s after" % side, glove, hand_pts)
    stages.append({"hand": side, "before": before, "after": after,
                   "shifts_mm": {c: [round(x * 1000, 2) for x in s[0]] for c, s in shifts.items()},
                   "moved_verts": sum(1 for m in moved if m > 1e-5),
                   "max_vertex_move_mm": round(max(moved) * 1000, 2)})

# -- renders -----------------------------------------------------------------------------------------------------------
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = opts["samples"]
scene.cycles.use_denoising = True
scene.render.resolution_x = opts["res"]
scene.render.resolution_y = opts["res"]
cam = bpy.data.objects.get("step0_cam")
if cam is None:
    raise SystemExit("no camera named step0_cam in %s" % place)
scene.camera = cam


def aim(location, target, frame):
    cam.location = location
    cam.rotation_euler = (Vector(target) - Vector(location)).to_track_quat("-Z", "Y").to_euler()
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = max(frame, 1e-3) * 1.52


def shot(name):
    path = os.path.abspath(os.path.join(opts["out"], "shots", name))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("REG_SHOT %s" % path, flush=True)


if opts["render"]:
    shots_dir = os.path.join(opts["out"], "shots")
    if os.path.isdir(shots_dir):
        for stale in os.listdir(shots_dir):
            if stale.lower().endswith(".png"):
                os.remove(os.path.join(shots_dir, stale))
    for side, glove_name in (("Left", "Glove_L"), ("Right", "Glove_R")):
        glove = bpy.data.objects[glove_name]
        co = [glove.matrix_world @ v.co for v in glove.data.vertices]
        lo = Vector((min(p.x for p in co), min(p.y for p in co), min(p.z for p in co)))
        hi = Vector((max(p.x for p in co), max(p.y for p in co), max(p.z for p in co)))
        c = (lo + hi) * 0.5
        frame = max(hi.x - lo.x, hi.z - lo.z) * 2.2
        aim((c.x, lo.y - 3.0 * frame, c.z), c, frame)
        shot("01-hand-%s.png" % side.lower())
    allp = [o.matrix_world @ v.co for o in (bpy.data.objects["Glove_L"], bpy.data.objects["Glove_R"])
            for v in o.data.vertices]
    lo = Vector((min(p.x for p in allp), min(p.y for p in allp), min(p.z for p in allp)))
    hi = Vector((max(p.x for p in allp), max(p.y for p in allp), max(p.z for p in allp)))
    c = (lo + hi) * 0.5
    frame = max(hi.x - lo.x, hi.z - lo.z) * 1.15
    aim((c.x, lo.y - 4.0 * frame, c.z), c, frame)
    shot("02-hands-front.png")

glove = bpy.data.objects["Glove_L"]
co = [glove.matrix_world @ v.co for v in glove.data.vertices]
lo = Vector((min(p.x for p in co), min(p.y for p in co), min(p.z for p in co)))
hi = Vector((max(p.x for p in co), max(p.y for p in co), max(p.z for p in co)))
c = (lo + hi) * 0.5
aim((c.x, lo.y - 3.0 * max(hi.x - lo.x, hi.z - lo.z) * 2.2, c.z), c,
    max(hi.x - lo.x, hi.z - lo.z) * 2.2)

lines = [
    "STEP 5 - PER-FINGER LATERAL REGISTRATION + CONFORM",
    "",
    "source        %s" % place,
    "method        each digit's glove tube slid sideways onto the hand's finger axis by its measured",
    "              perpendicular offset, faded to zero at the knuckle; thumb left alone (already correct);",
    "              then the conform push-out (stand-off %.1f mm, cap %.0f mm) re-applied."
    % (opts["standoff"] * 1000, opts["cap"] * 1000),
]
for st in stages:
    lines.append("")
    lines.append("%-5s outside %d/%d -> %d/%d   median %+.1f -> %+.1f mm   max %+.1f -> %+.1f mm"
                 % (st["hand"], st["before"]["outside"], st["before"]["verts"],
                    st["after"]["outside"], st["after"]["verts"],
                    st["before"]["median_mm"], st["after"]["median_mm"],
                    st["before"]["max_mm"], st["after"]["max_mm"]))
    for c_name, sh in st["shifts_mm"].items():
        lines.append("      finger %s shift (%+.1f, %+.1f, %+.1f) mm" % (c_name, *sh))
text = bpy.data.texts.new("STEP5_REGISTER")
text.write("\n".join(lines) + "\n")
text.use_fake_user = True

out_blend = os.path.abspath(os.path.join(opts["out"], "gloves-registered.blend"))
os.makedirs(os.path.dirname(out_blend), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)
with open(os.path.join(opts["out"], "register.json"), "w", encoding="utf-8") as handle:
    json.dump({"step": 5, "created": time.strftime("%Y-%m-%d %H:%M:%S"),
               "source": {"place": place},
               "rule": {"lateral": "tube centre -> hand finger axis, fade from knuckle",
                        "thumb": "skipped", "conform": True,
                        "standoff_mm": opts["standoff"] * 1000, "cap_mm": opts["cap"] * 1000},
               "stages": stages, "blend": out_blend,
               "shots": sorted(os.path.join(opts["out"], "shots", f)
                               for f in os.listdir(os.path.join(opts["out"], "shots"))) if opts["render"] else []},
              handle, indent=2)
print("REG_BLEND %s  %d bytes" % (out_blend, os.path.getsize(out_blend)))
print("REG_DONE")
