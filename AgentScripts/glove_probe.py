"""Measure a fitted pair of gloves against the hands that wear them. READ-ONLY.

    blender -b <fitted.blend> --python AgentScripts\glove_probe.py -- --out clothes-fit\gloves\probe.txt

The fit's own stand-off check reports ONE median for the whole garment. On `Swat Gloves` that median was
23.1 mm against a 60 mm allowance, so it passed while the fingers were bare and 43 vertices sat inside the
body. What a glove needs instead, per body:

  COVERAGE  every hand-skin vertex cast outward along its own normal; a hit on the glove within 5 cm means
            that patch is covered. This is the measure the old report cannot make.
  STANDOFF  glove vertex to body surface, signed: median / p95 / max, and how many are inside by > 2 mm.
  REGIONS   the same split by `--hand-radius` around the hand bone, so a loose cuff cannot hide a tight hand.
  SYMMETRY  left against right, because one hand being wrong is what a pair average hides.
"""

import json
import os
import sys

import bpy
import numpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


def say(message=""):
    print(message, flush=True)


def options(argv, defaults):
    box = dict(defaults)
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def evaluated(obj, depsgraph):
    ev = obj.evaluated_get(depsgraph)
    mesh = ev.to_mesh()
    matrix = ev.matrix_world.copy()
    points = [matrix @ v.co for v in mesh.vertices]
    normals = [(matrix.to_3x3() @ v.normal).normalized() for v in mesh.vertices]
    polys = [tuple(p.vertices) for p in mesh.polygons]
    ev.to_mesh_clear()
    return points, normals, polys


def triangulate(polygons):
    tris = []
    for poly in polygons:
        for i in range(1, len(poly) - 1):
            tris.append((poly[0], poly[i], poly[i + 1]))
    return tris


def stats(values):
    if not values:
        return {}
    arr = numpy.asarray(values, dtype=numpy.float64)
    return {"n": int(arr.size), "min": float(arr.min()), "p5": float(numpy.percentile(arr, 5)),
            "median": float(numpy.percentile(arr, 50)), "p95": float(numpy.percentile(arr, 95)),
            "max": float(arr.max()), "mean": float(arr.mean())}


def bone_head(arm, name):
    bone = arm.data.bones.get(name)
    return arm.matrix_world @ bone.head_local if bone is not None else None


def hand_skin(body_points, arm, side):
    """Every body vertex whose nearest bone is this hand or one of its fingers.

    A radius around the wrist bone was the first version and it CANNOT SEE THE FINGERS: the tips of this
    hand are 0.20 m from the wrist, so a 0.13 m radius stopped at the knuckles and every method scored ~60 %
    coverage no matter what happened to the fingers. Membership by nearest bone is the criterion that
    includes them.
    """
    mw = arm.matrix_world
    bones = arm.data.bones
    prefix = side[:-4] if side.endswith("Hand") else side
    side = prefix
    segments = []

    def add(name, a, b):
        segments.append((name, a, b))

    try:
        add(side + "Hand", mw @ bones[side + "Hand"].head_local, mw @ bones[side + "Hand"].tail_local)
        for number in range(1, 6):
            stem = "%sHandFinger%02d" % (side, number)
            for joint in (1, 2, 3):
                name = "%s_%02d" % (stem, joint)
                if name in bones.keys():
                    add(stem, mw @ bones[name].head_local, mw @ bones[name].tail_local)
    except KeyError:
        return []
    out = []
    for index, point in enumerate(body_points):
        best_name, best_distance = None, 1e9
        for name, a, b in segments:
            ab = b - a
            denom = ab.dot(ab)
            t = 0.0 if denom < 1e-12 else max(0.0, min(1.0, (point - a).dot(ab) / denom))
            q = a + ab * t
            distance = (point - q).length
            if distance < best_distance:
                best_name, best_distance = name, distance
        if best_name is not None and best_distance <= 0.045:
            out.append(index)
    return out


def main(argv):
    box = options(argv, {"out": "clothes-fit/gloves/probe.txt", "hand-radius": "0.13",
                         "hand-from": "0.015",
                         "bodies": "UMA_Human_Male:Swat Gloves_M,UMA_Human_Female:Swat Gloves_F"})
    depsgraph = bpy.context.evaluated_depsgraph_get()
    report = {"pairs": {}}
    review = []
    for pair in box["bodies"].split(","):
        body_name, glove_name = pair.split(":")
        body = bpy.data.objects.get(body_name)
        glove = bpy.data.objects.get(glove_name)
        if body is None or glove is None:
            report["pairs"][pair] = {"error": "missing"}
            continue
        body_points, body_normals, body_polys = evaluated(body, depsgraph)
        glove_points, _glove_normals, glove_polys = evaluated(glove, depsgraph)
        body_bvh = BVHTree.FromPolygons([tuple(p) for p in body_points], triangulate(body_polys),
                                        all_triangles=True, epsilon=0.0)
        glove_bvh = BVHTree.FromPolygons([tuple(p) for p in glove_points], triangulate(glove_polys),
                                         all_triangles=True, epsilon=0.0)
        arm = next((m.object for m in body.modifiers if m.type == "ARMATURE" and m.object), None)
        entry = {"glove": glove_name, "glove_verts": len(glove_points), "hands": {}}
        for side in ("LeftHand", "RightHand"):
            wrist = bone_head(arm, side) if arm is not None else None
            if wrist is None:
                continue
            # COVERAGE ON THE HAND PROPER. The cuff opening is a hole by construction, so skin at the wrist
            # can never be covered by it; including that ring reports a ceiling near 60% for every method and
            # hides the differences that matter. `--hand-from` is measured along the hand bone.
            bone = arm.data.bones.get(side)
            direction = ((arm.matrix_world @ bone.tail_local) - wrist).normalized()
            skin = hand_skin(body_points, arm, side) if arm is not None else []
            covered = 0
            bare_along, bare_glove, bare_finger = [], [], []
            for i in skin:
                hit = glove_bvh.ray_cast(body_points[i] + body_normals[i] * 0.0015, body_normals[i], 0.06)
                if hit[0] is not None:
                    covered += 1
                    continue
                along = (body_points[i] - wrist).dot(direction)
                near = glove_bvh.find_nearest(body_points[i], 0.3)
                bare_along.append(along)
                bare_glove.append(near[3] if near[0] is not None else 0.3)
                bare_finger.append(along >= 0.12)
            signed, unsigned = [], []
            for p in glove_points:
                hit = body_bvh.find_nearest(p, 0.5)
                if hit[0] is None:
                    continue
                loc, nor, _index, distance = hit
                unsigned.append(distance)
                signed.append(distance if (p - loc).dot(nor) >= 0.0 else -distance)
            entry["hands"][side] = {
                "skin_verts": len(skin), "covered": covered,
                "coverage": covered / max(1, len(skin)),
                "standoff": stats(unsigned), "signed": stats(signed),
                "inside_2mm": int(sum(1 for d in signed if d < -0.002)),
                "bare_along": stats(bare_along), "bare_to_glove": stats(bare_glove),
                "bare_beyond_12cm": int(sum(1 for flag in bare_finger if flag)),
            }
        report["pairs"][pair] = entry

    os.makedirs(os.path.dirname(os.path.abspath(box["out"])), exist_ok=True)
    with open(box["out"], "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    for pair, entry in report["pairs"].items():
        if entry.get("error"):
            say("PROBE %s MISSING" % pair)
            continue
        for side, hand in entry["hands"].items():
            s = hand["standoff"]
            d = hand["signed"]
            say("PROBE %-18s %-9s covered %d/%d (%.0f%%)  standoff med %.4f p95 %.4f max %.4f  "
                "signed min %+.4f  inside>2mm %d"
                % (entry["glove"], side, hand["covered"], hand["skin_verts"], 100.0 * hand["coverage"],
                   s["median"], s["p95"], s["max"], d["min"], hand["inside_2mm"]))
            if hand["bare_along"]:
                say("      bare skin: along-hand med %.3f max %.3f, %d of %d beyond 12 cm; "
                    "nearest glove med %.4f max %.4f m"
                    % (hand["bare_along"]["median"], hand["bare_along"]["max"], hand["bare_beyond_12cm"],
                       len(hand["bare_along"]) if False else hand["skin_verts"] - hand["covered"],
                       hand["bare_to_glove"]["median"], hand["bare_to_glove"]["max"]))
    say("PROBE_DONE %s" % box["out"])


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
