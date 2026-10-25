"""Is each finger COVERED? Measured as "is the hand's skin INSIDE the glove", per digit.

Vertex-to-vertex distance cannot answer this: with ~110 cloth vertices spread over a 100 mm digit the
nearest cloth VERTEX is 7-10 mm from any skin point even on a perfectly wrapped tube, so the previous
attempt reported every finger 100 % uncovered - including the thumb, which visibly is not. The question
is whether skin is inside or outside the cloth SURFACE, which is tessellation-independent:

  * signed distance from each hand-finger vertex to the glove's surface (BVH, so faces not corners);
  * negative = the skin is inside the glove = covered;
  * positive = the skin is outside the glove = showing through.

Cloth digits are also reported by their span along the hand's finger axis (u = fraction of the finger
length: 0 is the knuckle, 1 the fingertip), with palm vertices excluded so the span is the digit's own.

    blender --background <blend with body+rig> --python AgentScripts/probe_finger_coverage.py -- \
        <mesh.json | object:Name> [<more> ...] [--master <master.blend>]
"""
import json
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import glove_register

argv = sys.argv[sys.argv.index("--") + 1:]
MASTER = ""
BODY = "UMA_Human_Male"
RIG = "Hips"
inputs = []
for i, a in enumerate(argv):
    if a == "--master":
        MASTER = argv[i + 1]
    elif a == "--body":
        BODY = argv[i + 1]
    elif a == "--rig":
        RIG = argv[i + 1]
    elif not (a.startswith("--") or (i > 0 and argv[i - 1] in ("--master", "--body", "--rig"))):
        inputs.append(a)
CHAINS = ("01", "02", "03", "04", "05")


def seg_dist(p, a, b):
    ab = b - a
    den = ab.length_squared
    t = 0.0 if den < 1e-12 else max(0.0, min(1.0, (p - a).dot(ab) / den))
    return (p - (a + ab * t)).length


def body_skin_by_digit(body):
    names = [g.name for g in body.vertex_groups]
    matrix = body.matrix_world
    per = {(side, chain): [] for side in ("Left", "Right") for chain in CHAINS}
    for v in body.data.vertices:
        best, weight = None, -1.0
        for g in v.groups:
            if g.weight > weight:
                best, weight = names[g.group], g.weight
        if best is None:
            continue
        for side in ("Left", "Right"):
            for chain in CHAINS:
                if best.startswith("%sHandFinger%s" % (side, chain)):
                    per[(side, chain)].append(matrix @ v.co)
    for key in per:
        per[key] = [p for p in per[key] if p is not None]
    return per


def signed_to_cloth(point, tree, reach=0.12):
    loc, nor, _i, _d = tree.find_nearest(point, reach)
    if loc is None:
        return None
    off = point - loc
    side = 1.0 if nor.dot(off) >= 0.0 else -1.0
    return off.length * side


def digit_cloth_span(points, frames):
    """Per digit, the cloth vertices that belong to it: nearest bone segment, palm excluded."""
    spans = {}
    for side in ("Left", "Right"):
        digits = frames.get(side) or {}
        hand = None
        for chain, d in digits.items():
            hand = d if hand is None else hand
        for chain, d in digits.items():
            keep = []
            for p in points:
                best = min(seg_dist(p, a, b) for a, b in d["segs"])
                others = [seg_dist(p, a, b) for c, o in digits.items() if c != chain for a, b in o["segs"]]
                if others and best > min(others):
                    continue                       # another digit is closer
                if best > 0.030:
                    continue                       # not on a finger at all (palm, cuff)
                da = (p - d["base"]).dot(d["axis"])
                keep.append(da / max(1e-6, d["len"]))
            spans[(side, chain)] = (min(keep), max(keep)) if keep else (float("nan"), float("nan"))
    return spans


def is_visible(point, normal, tree, reach=0.06):
    """Is this skin VISIBLE - does a ray out of the skin along its normal miss all of the cloth?

    The signed-distance test this replaces answers a different question: it counts skin that lies outside
    the nearest cloth surface, which includes skin in the gap BETWEEN two cloth digits that is not visible
    from anywhere, and it credits skin that a neighbouring digit's cloth actually covers. A ray is what the
    eye does, so it separates "showing through" from "sitting in a fold".
    """
    origin = point + normal * 0.0005
    hit = tree.ray_cast(origin, normal, reach)
    return hit[0] is None


def report(label, points, tris, frames, skin, normals):
    tree = BVHTree.FromPolygons([tuple(p) for p in points], [tuple(t) for t in tris], all_triangles=False)
    spans = digit_cloth_span(points, frames)
    print("\n===== %s" % label)
    print("  %-5s %-4s %5s %6s %8s %8s %8s %9s %9s"
          % ("hand", "fin", "skin", "seen%", "skin_r", "cloth_r", "ratio", "skin_flat", "cloth_flat"))
    for side in ("Left", "Right"):
        for chain in CHAINS:
            hand = skin.get((side, chain)) or []
            digit = (frames.get(side) or {}).get(chain)
            if len(hand) < 8 or digit is None:
                continue
            dists, seen, total = [], 0, 0
            for p in hand:
                _da = (p - digit["base"]).dot(digit["axis"])
                _u = _da / max(1e-6, digit["len"])
                if _u < 0.35 or _u > 1.12:
                    continue
                total += 1
                normal = normals.get(p.to_tuple(6))
                if normal is not None:
                    if is_visible(p, normal, tree):
                        seen += 1
                d = signed_to_cloth(p, tree)
                if d is not None:
                    dists.append(d)
            if not total:
                continue
            dists = np.array(dists)
            base, axis, length = digit["base"], digit["axis"], digit["len"]
            helper = Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.9 else Vector((1.0, 0.0, 0.0))
            u_hat = axis.cross(helper).normalized()
            v_hat = axis.cross(u_hat).normalized()

            def radius_of(pts, lo=0.45, hi=0.95):
                vals = []
                for p in pts:
                    da = (p - base).dot(axis)
                    u = da / max(1e-6, length)
                    if u < lo or u > hi:
                        continue
                    r = (p - base - axis * da).length
                    if r < 0.045:              # ignore anything that is not this digit's own cloth
                        vals.append(r)
                return float(np.median(vals)) * 1e3 if len(vals) > 5 else float("nan")

            def flatness_of(pts, lo=0.45, hi=0.95):
                """width against thickness in the plane across the finger: a tube is ~1, a ribbon ~0."""
                across, thick = [], []
                for p in pts:
                    off = p - base
                    da = off.dot(axis)
                    u = da / max(1e-6, length)
                    if u < lo or u > hi or (off - axis * da).length > 0.045:
                        continue
                    across.append(off.dot(u_hat))
                    thick.append(off.dot(v_hat))
                if len(across) < 8:
                    return float("nan")
                across.sort()
                thick.sort()
                w = across[int(0.95 * (len(across) - 1))] - across[int(0.05 * (len(across) - 1))]
                t = thick[int(0.95 * (len(thick) - 1))] - thick[int(0.05 * (len(thick) - 1))]
                return float(t / w) if w > 1e-6 else float("nan")

            skin_r = radius_of(hand)
            cloth_pts = [points[i] for i in range(len(points))
                         if any(seg_dist(points[i], a, b) <= min(
                             [seg_dist(points[i], a2, b2) for c, o in (frames.get(side) or {}).items()
                              for a2, b2 in o["segs"]] + [9.9]) for a, b in digit["segs"])]
            cloth_r = radius_of(cloth_pts)
            ratio = cloth_r / skin_r if skin_r and skin_r == skin_r and cloth_r == cloth_r else float("nan")
            print("  %-5s %-4s %5d %6.1f %8.1f %8.1f %8.2f %9.2f %10.2f"
                  % (side, chain, total, 100.0 * seen / total,
                     skin_r, cloth_r, ratio, flatness_of(hand), flatness_of(cloth_pts)))


rig = bpy.data.objects[RIG]
body = bpy.data.objects[BODY]
frames = {side: glove_register._fingers(rig, side) for side in ("Left", "Right")}
skin = body_skin_by_digit(body)
NORMALS = {}
_body_matrix = body.matrix_world
_body_rot = _body_matrix.to_3x3()
for _v in body.data.vertices:
    NORMALS[tuple(round(c, 6) for c in (_body_matrix @ _v.co))] = (_body_rot @ _v.normal).normalized()
print("skin verts per digit: %s" % {k: len(v) for k, v in skin.items() if v})

for path in inputs:
    if path.startswith("object:"):
        obj = bpy.data.objects[path.split(":", 1)[1]]
        matrix = obj.matrix_world
        report(obj.name, [matrix @ v.co for v in obj.data.vertices],
               [tuple(p.vertices) for p in obj.data.polygons], frames, skin, NORMALS)
        continue
    with open(path, "r", encoding="utf-8") as handle:
        payload = json.load(handle)
    report(path.replace("\\", "/").split("/")[-1][:-5],
           [Vector(tuple(p)) for p in payload["points"]], payload["tris"], frames, skin, NORMALS)

if MASTER:
    bpy.ops.wm.open_mainfile(filepath=MASTER)
    obj = bpy.data.objects["Swat_Gloves_M"]
    matrix = obj.matrix_world
    report("master / Swat_Gloves_M", [matrix @ v.co for v in obj.data.vertices],
           [tuple(p.vertices) for p in obj.data.polygons], frames, skin, NORMALS)
