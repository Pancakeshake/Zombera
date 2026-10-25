"""STEP 4 -- DEFORM THE GLOVE ONTO THE HAND.  Two passes, measured at each stage.

    1 FINGER SLIDE   each digit's cloth slides ALONG that digit so its tip reaches the hand's tip;
                     the effect fades to zero at the knuckle, so palm, cuff and the back of the hand stay put.
    2 CONFORM        wherever the cloth is still inside the hand, push it out along the hand's surface normal
                     to a stand-off (6 mm), capped, so skin cannot show through.

Only vertex positions change: UVMap, materials and the object transforms are untouched.

    blender -b clothes-fit/build159/placer-preview/place/gloves-placed.blend \
        --python AgentScripts/make_glove_skin_blend.py -- \
        --out clothes-fit/build159/placer-preview/skin [--no-render]
"""
import json
import math
import os
import sys
import time

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
DEFAULT_PLACE = os.path.join(ROOT, "clothes-fit", "build159", "placer-preview", "place", "gloves-placed.blend")
STANDOFF = 0.006
CAP = 0.028
CHAINS = ("01", "02", "03", "04", "05")


def parse(argv):
    opts = {"place": DEFAULT_PLACE, "out": "", "render": True, "res": 960, "samples": 64,
            "standoff": STANDOFF, "cap": CAP, "no_slide": False, "no_conform": False}
    i = 0
    while i < len(argv):
        key, i = argv[i], i + 1
        if key == "--place" and i < len(argv):
            opts["place"], i = argv[i], i + 1
        elif key == "--out" and i < len(argv):
            opts["out"], i = argv[i], i + 1
        elif key == "--standoff" and i < len(argv):
            opts["standoff"], i = float(argv[i]), i + 1
        elif key == "--cap" and i < len(argv):
            opts["cap"], i = float(argv[i]), i + 1
        elif key == "--no-slide":
            opts["no_slide"] = True
        elif key == "--no-conform":
            opts["no_conform"] = True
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
    return (p - (a + ab * t)).length, t


opts = parse(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
place = os.path.abspath(opts["place"])
if not os.path.isfile(place):
    raise SystemExit("no placed blend at %s - run step 3 first" % place)
if os.path.normcase(os.path.abspath(bpy.data.filepath)) != os.path.normcase(place):
    bpy.ops.wm.open_mainfile(filepath=place)
scene = bpy.context.scene
body = bpy.data.objects["UMA_Human_Male"]
rig = bpy.data.objects["Hips"]
dg = bpy.context.evaluated_depsgraph_get()
body_eval = body.evaluated_get(dg)
bme = body_eval.to_mesh()
bmw = body_eval.matrix_world
groups = {g.index: g.name for g in body.vertex_groups}


def hand_points(side):
    idx = [v.index for v in body.data.vertices
           if sum(g.weight for g in v.groups if groups.get(g.group, "").startswith(side + "Hand")) > 0.5]
    return idx, [bmw @ bme.vertices[i].co for i in idx]


def signed_against_glove(glove, pts):
    ginv = glove.matrix_world.inverted()
    gnorm = glove.matrix_world.to_3x3().inverted().transposed()
    out = []
    for p in pts:
        ok, loc, nor, _ = glove.closest_point_on_mesh(ginv @ p)
        if ok:
            out.append((p - (glove.matrix_world @ loc)).dot((gnorm @ nor).normalized()))
    out.sort()
    return out


def report(label, glove, pts):
    d = signed_against_glove(glove, pts)
    if not d:
        return None
    outside = sum(1 for x in d if x > 0.0)
    print("SEAT4 %-22s outside %3d/%3d (%5.1f%%)  median %+6.1f mm  max %+6.1f mm"
          % (label, outside, len(d), 100.0 * outside / len(d), d[len(d) // 2] * 1000, d[-1] * 1000))
    return {"outside": outside, "verts": len(d), "median_mm": round(d[len(d) // 2] * 1000, 2),
            "max_mm": round(d[-1] * 1000, 2)}


# -- per-digit bone data ------------------------------------------------------------------------------------------
digit_bones = {}
for side in ("Left", "Right"):
    per = {}
    for chain in CHAINS:
        names = ["%sHandFinger%s_%02d" % (side, chain, k) for k in (1, 2, 3)]
        segs = []
        for n in names:
            pb = rig.pose.bones.get(n)
            if pb is None:
                continue
            segs.append((rig.matrix_world @ pb.head, rig.matrix_world @ pb.tail))
        base_pb = rig.pose.bones.get(names[0])
        tip_pb = rig.pose.bones.get(names[2])
        if len(segs) < 2 or base_pb is None or tip_pb is None:
            continue
        base = rig.matrix_world @ base_pb.head
        tip = rig.matrix_world @ tip_pb.tail
        per[chain] = {"segs": segs, "base": base, "tip": tip,
                      "axis": (tip - base).normalized(), "len": (tip - base).length}
    digit_bones[side] = per

stages = []
for side, glove_name in (("Left", "Glove_L"), ("Right", "Glove_R")):
    glove = bpy.data.objects[glove_name]
    hand_idx, hand_pts = hand_points(side)
    before = report("%s before" % side, glove, hand_pts)

    mw = glove.matrix_world.copy()
    mw_inv = mw.inverted()
    world = [mw @ v.co for v in glove.data.vertices]
    moved = [0.0] * len(world)

    # -- 1 FINGER SLIDE -------------------------------------------------------------------------------------------
    if not opts["no_slide"]:
        assign = []           # (chain, u, d) per vertex
        for p in world:
            best = None
            for chain, data in digit_bones[side].items():
                for a, b in data["segs"]:
                    d, _ = seg_point(p, a, b)
                    if best is None or d < best[0]:
                        best = (d, chain)
            if best is None:
                assign.append(None)
                continue
            data = digit_bones[side][best[1]]
            d_axis = (p - data["base"]).dot(data["axis"])
            assign.append((best[1], max(0.0, d_axis), data["len"]))

        for chain, data in digit_bones[side].items():
            idx = [i for i, a in enumerate(assign) if a and a[0] == chain]
            if len(idx) < 8:
                continue
            cloth_len = max((world[i] - data["base"]).dot(data["axis"]) for i in idx)
            if cloth_len < 1e-4:
                continue
            ratio = data["len"] / cloth_len
            for i in idx:
                _, d_axis, _ = assign[i]
                u = d_axis / max(1e-6, data["len"])
                f = smoothstep((u - 0.20) / 0.80)
                new_d = d_axis * (1.0 + f * (ratio - 1.0))
                shift = new_d - d_axis
                if shift:
                    world[i] = world[i] + data["axis"] * shift
                    moved[i] += abs(shift)
            print("SEAT4 %s finger %s: cloth %.3f m vs hand %.3f m -> ratio %.2f on %d verts"
                  % (side, chain, cloth_len, data["len"], ratio, len(idx)))

    # -- 2 CONFORM -------------------------------------------------------------------------------------------------
    if not opts["no_conform"]:
        polys = [tuple(p.vertices) for p in bme.polygons]
        bvh = BVHTree.FromPolygons([tuple(bmw @ v.co) for v in bme.vertices], polys)
        pushed = 0
        for i, p in enumerate(world):
            hit = bvh.find_nearest(p)
            if hit is None or hit[0] is None:
                continue
            loc, nor, _, dist = hit
            d = (p - loc).dot(nor)
            if d >= opts["standoff"]:
                continue
            target = loc + nor * opts["standoff"]
            step = target - p
            if step.length > opts["cap"]:
                step = step.normalized() * opts["cap"]
            world[i] = p + step
            moved[i] += step.length
            pushed += 1
        print("SEAT4 %s conform: pushed %d of %d verts (stand-off %.1f mm, cap %.0f mm)"
              % (side, pushed, len(world), opts["standoff"] * 1000, opts["cap"] * 1000))

    for i, v in enumerate(glove.data.vertices):
        v.co = mw_inv @ world[i]
    glove.data.update()

    after = report("%s after" % side, glove, hand_pts)
    stages.append({"hand": side, "before": before, "after": after,
                   "max_vertex_move_mm": round(max(moved) * 1000, 2),
                   "moved_verts": sum(1 for m in moved if m > 1e-5)})

# -- renders ---------------------------------------------------------------------------------------------------------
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
    print("SEAT4_SHOT %s" % path, flush=True)


def show_bodies(visible):
    for name in ("UMA_Human_Male", "UMA_Human_Female"):
        ob = bpy.data.objects.get(name)
        if ob is not None:
            ob.hide_render = not visible


if opts["render"]:
    shots_dir = os.path.join(opts["out"], "shots")
    if os.path.isdir(shots_dir):
        for stale in os.listdir(shots_dir):
            if stale.lower().endswith(".png"):
                os.remove(os.path.join(shots_dir, stale))
    show_bodies(True)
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
    frame = max(hi.x - lo.x, hi.z - lo.z) * 1.3
    aim((c.x, lo.y - 4.0 * frame, c.z), c, frame)
    shot("02-pair-front.png")
    ref = bpy.data.collections.get("Step0_Reference")
    ref_objs = set(ref.objects) if ref is not None else set()
    pts = [o.matrix_world @ v.co for o in bpy.data.objects
           if o.type == "MESH" and o not in ref_objs for v in o.data.vertices]
    slo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    shi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    sc = (slo + shi) * 0.5
    ssize = max(shi.x - slo.x, shi.z - slo.z) * 0.78
    aim((sc.x, slo.y - 6.0 * ssize, sc.z), sc, ssize)
    shot("03-scene-front.png")
show_bodies(True)

glove = bpy.data.objects["Glove_L"]
co = [glove.matrix_world @ v.co for v in glove.data.vertices]
lo = Vector((min(p.x for p in co), min(p.y for p in co), min(p.z for p in co)))
hi = Vector((max(p.x for p in co), max(p.y for p in co), max(p.z for p in co)))
c = (lo + hi) * 0.5
aim((c.x, lo.y - 3.0 * max(hi.x - lo.x, hi.z - lo.z) * 2.2, c.z), c,
    max(hi.x - lo.x, hi.z - lo.z) * 2.2)

# -- notes + save --------------------------------------------------------------------------------------------------------
lines = [
    "STEP 4 - DEFORM THE GLOVE ONTO THE HAND",
    "",
    "source        %s" % place,
    "pass 1        finger slide: each digit's cloth slid along that digit so its tip reaches the hand's tip,",
    "              faded to zero at the knuckle (palm, cuff and back of the hand untouched).",
    "pass 2        conform: any cloth vertex closer than the stand-off to the hand surface (or inside it) is",
    "              pushed out along the hand normal, capped. stand-off %.1f mm, cap %.0f mm."
    % (opts["standoff"] * 1000, opts["cap"] * 1000),
    "",
    "Only vertex positions changed. UVMap loops, materials and object transforms are untouched.",
]
for st in stages:
    lines.append("")
    lines.append("%-5s outside: %d/%d before -> %d/%d after   median %+.1f -> %+.1f mm   max %+.1f -> %+.1f mm"
                 % (st["hand"], st["before"]["outside"], st["before"]["verts"],
                    st["after"]["outside"], st["after"]["verts"],
                    st["before"]["median_mm"], st["after"]["median_mm"],
                    st["before"]["max_mm"], st["after"]["max_mm"]))
text = bpy.data.texts.new("STEP4_DEFORM")
text.write("\n".join(lines) + "\n")
text.use_fake_user = True

out_blend = os.path.abspath(os.path.join(opts["out"], "gloves-skinned.blend"))
os.makedirs(os.path.dirname(out_blend), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)

report_data = {
    "step": 4,
    "created": time.strftime("%Y-%m-%d %H:%M:%S"),
    "source": {"place": place},
    "passes": {"finger_slide": not opts["no_slide"], "conform": not opts["no_conform"],
               "standoff_mm": opts["standoff"] * 1000, "cap_mm": opts["cap"] * 1000},
    "stages": stages,
    "blend": out_blend,
    "shots": sorted(os.path.join(opts["out"], "shots", f)
                    for f in os.listdir(os.path.join(opts["out"], "shots"))) if opts["render"] else [],
}
with open(os.path.join(opts["out"], "skin.json"), "w", encoding="utf-8") as handle:
    json.dump(report_data, handle, indent=2)
print("SEAT4_BLEND %s  %d bytes" % (out_blend, os.path.getsize(out_blend)))
print("SEAT4_DONE")
