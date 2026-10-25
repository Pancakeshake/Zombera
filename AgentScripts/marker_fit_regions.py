"""FIT the shirt from the markers, PER REGION: one similarity for the torso, one per sleeve, blended.

WHY REGIONS. One similarity over all 19 pairs leaves the cuffs 0.35 m out (`marker-fit.txt`), because the shirt's
shoulder->cuff chain is longer than the arm and the two sleeves need opposite rotations. The markers split
naturally into three sets, and each set has its own best similarity:

    torso    neck_front, neck_back, upper_back, lower_back, pelvis, chest x2, armpit x2
    sleeve L shoulder, upper_arm, elbow, forearm, wrist   (left)
    sleeve R the same, right

The transforms are applied to the VERTICES with a weight that is 1 on the sleeve and 0 at the armhole (distance to
the garment-space sleeve axis), so the torso keeps its own fit and each sleeve lands on its own arm.

    blender -b clothes-fit/build75.blend --python AgentScripts/marker_fit_regions.py
"""
import json
import os

import bpy
import numpy as np
from mathutils import Matrix, Vector

OUT = r"A:\Zombera\clothes-fit\markers\marker-fit-regions.blend"
REPORT = r"A:\Zombera\clothes-fit\markers\marker-fit-regions.txt"
GARMENT_JSON = r"A:\Zombera\clothes-fit\markers\retopo-landmarks.json"
BODY_JSON = r"A:\Zombera\clothes-fit\markers\body-landmarks.json"
RETOPO_BLEND = r"A:\Zombera\clothes-fit\swat-retopo\padded-armour\Swat Armour_padded.blend"

TORSO = ("neck_front", "neck_back", "upper_back", "lower_back", "pelvis", "chest_L", "chest_R",
         "armpit_L", "armpit_R")
SLEEVE = ("shoulder", "upper_arm", "elbow", "forearm", "wrist")
SLEEVE_RADIUS = 0.105      # m from the sleeve axis where the sleeve transform is in full control
SLEEVE_FADE = 0.075        # m over which it blends back to the torso transform

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


def umeyama(points, targets):
    p = np.array(points, dtype=float)
    q = np.array(targets, dtype=float)
    count = len(p)
    mu_p, mu_q = p.mean(axis=0), q.mean(axis=0)
    pc, qc = p - mu_p, q - mu_q
    h = pc.T @ qc / count
    u, s, vt = np.linalg.svd(h)
    flip = np.sign(np.linalg.det(vt.T @ u.T))
    d = np.diag([1.0, 1.0, flip])
    r = vt.T @ d @ u.T
    scale = np.trace(np.diag(s) @ d) / ((pc ** 2).sum() / count)
    t = mu_q - scale * (r @ mu_p)
    return r, float(scale), t


def apply(point, r, scale, t):
    return Vector(scale * (r @ np.array([point.x, point.y, point.z])) + t)


def segment_distance(p, a, b):
    ab = b - a
    length = ab.length_squared
    k = 0.0 if length < 1e-12 else max(0.0, min(1.0, (p - a).dot(ab) / length))
    return (p - (a + ab * k)).length


garment = {k: Vector(v) for k, v in json.load(open(GARMENT_JSON, encoding="utf-8")).items()}
body = {k: Vector(v) for k, v in json.load(open(BODY_JSON, encoding="utf-8")).items()}

say("=" * 92)
say("REGION FIT  -  torso + one similarity per sleeve")
say("=" * 92)

def fit(names):
    pairs = [(n, garment[n], body["B_" + n]) for n in names if n in garment and ("B_" + n) in body]
    r, s, t = umeyama([p for _n, p, _q in pairs], [q for _n, _p, q in pairs])
    return pairs, r, s, t


torso_pairs, torso_r, torso_s, torso_t = fit(TORSO)
left_pairs, left_r, left_s, left_t = fit([n + "_L" for n in SLEEVE])
right_pairs, right_r, right_s, right_t = fit([n + "_R" for n in SLEEVE])

for label, pairs, s in (("torso", torso_pairs, torso_s), ("sleeve L", left_pairs, left_s),
                        ("sleeve R", right_pairs, right_s)):
    residuals = [((apply(p, *({"torso": (torso_r, torso_s, torso_t),
                               "sleeve L": (left_r, left_s, left_t),
                               "sleeve R": (right_r, right_s, right_t)}[label])) - q).length, n)
                 for n, p, q in pairs]
    say("%-9s %d pairs, scale %.4f, worst %.4f m, mean %.4f m"
        % (label, len(pairs), s, max(d for d, _ in residuals), sum(d for d, _ in residuals) / len(residuals)))
    for distance, name in sorted(residuals, reverse=True)[:3]:
        say("            %-12s %.4f m" % (name, distance))

# ---- apply to a copy of the retopo
with bpy.data.libraries.load(RETOPO_BLEND, link=False) as (source, target):
    target.objects = [name for name in source.objects if name == "Swat Armour"]
retopo = target.objects[0]
retopo.name = "Swat Armour_REGIONFIT"
bpy.context.scene.collection.objects.link(retopo)

matrix = retopo.matrix_world.copy()
world = [matrix @ v.co for v in retopo.data.vertices]
axis_l = (garment["shoulder_L"], garment["wrist_L"])
axis_r = (garment["shoulder_R"], garment["wrist_R"])

moved = []
sleeve_verts = 0
for point in world:
    torso_point = apply(point, torso_r, torso_s, torso_t)
    out = torso_point
    for (a, b), (r, s, t) in ((axis_l, (left_r, left_s, left_t)), (axis_r, (right_r, right_s, right_t))):
        distance = segment_distance(point, a, b)
        w = min(1.0, max(0.0, (SLEEVE_RADIUS + SLEEVE_FADE - distance) / SLEEVE_FADE))
        w = w * w * (3.0 - 2.0 * w)
        if w <= 0.0:
            continue
        sleeve_verts += 1
        out = out + (apply(point, r, s, t) - out) * w
    moved.append(out)

inverse = matrix.inverted()
for index, point in enumerate(moved):
    retopo.data.vertices[index].co = inverse @ point
retopo.data.update()

say("")
say("applied: %d of %d vertices carry a sleeve transform" % (sleeve_verts, len(moved)))

# ---- marker residuals AFTER the blend, computed with the same weighting
say("")
say("residual after the blended fit:")
worst = 0.0
for name, point in sorted(garment.items()):
    twin = body.get("B_" + name)
    if twin is None:
        continue
    torso_point = apply(point, torso_r, torso_s, torso_t)
    out = torso_point
    for (a, b), (r, s, t) in ((axis_l, (left_r, left_s, left_t)), (axis_r, (right_r, right_s, right_t))):
        distance = segment_distance(point, a, b)
        w = min(1.0, max(0.0, (SLEEVE_RADIUS + SLEEVE_FADE - distance) / SLEEVE_FADE))
        w = w * w * (3.0 - 2.0 * w)
        if w > 0.0:
            out = out + (apply(point, r, s, t) - out) * w
    distance = (out - twin).length
    worst = max(worst, distance)
    say("  %-12s %7.4f m" % (name, distance))
say("  worst %.4f m" % worst)

bpy.ops.wm.save_as_mainfile(filepath=OUT)
say("SAVED %s" % OUT)
open(REPORT, "w", encoding="utf-8").write("\n".join(lines) + "\n")
print("DONE", flush=True)
