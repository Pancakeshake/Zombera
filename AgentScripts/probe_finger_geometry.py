"""What is wrong with each FINGER, measured per digit and per stage.

The thumb now reads correctly and the fingers do not, so the question is which property of a cloth digit
is wrong: is it too short, too long, sideways, drooping (aimed off the hand's axis), too thin, or flat
(a degenerate cross-section that no placement can make look like a tube)? Each is a separate number here,
against the hand's own bone chain, at every stage the fit dumped - plus the master's stored pair.

    blender --background <build fitted.blend> --python AgentScripts/probe_finger_geometry.py -- \
        <dump dir> <master.blend>
"""
import glob
import json
import os
import sys

import bpy
import numpy as np
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import glove_register

argv = sys.argv[sys.argv.index("--") + 1:]
DUMP_DIR, MASTER = argv[0], argv[1]
BODY = "UMA_Human_Male"
CHAINS = ("01", "02", "03", "04", "05")
THUMB = "05"


def world_points(obj):
    matrix = obj.matrix_world
    return [matrix @ v.co for v in obj.data.vertices]


def seg_dist(p, a, b):
    ab = b - a
    den = ab.length_squared
    t = 0.0 if den < 1e-12 else max(0.0, min(1.0, (p - a).dot(ab) / den))
    return (p - (a + ab * t)).length


def capture_frames(rig):
    frames = {}
    for side in ("Left", "Right"):
        frames[side] = glove_register._fingers(rig, side)
    return frames


def hand_radius(body_points, digit, lo=0.35, hi=1.0):
    tip = digit["base"] + digit["axis"] * digit["len"]
    vals = []
    for p in body_points:
        if seg_dist(p, digit["base"], tip) > 0.06:
            continue
        da = (p - digit["base"]).dot(digit["axis"])
        u = da / max(1e-6, digit["len"])
        if u < lo or u > hi:
            continue
        vals.append((p - digit["base"] - digit["axis"] * da).length)
    if len(vals) < 6:
        return None
    vals.sort()
    return vals[int(0.75 * (len(vals) - 1))]


def digit_report(points, frames, body_points, wrist_sign):
    """Per digit: vertical span along the hand's axis, lateral offset, aim, radius and cross-section shape."""
    rows = []
    for side in ("Left", "Right"):
        digits = frames.get(side) or {}
        if not digits:
            continue
        for chain in CHAINS:
            d = digits.get(chain)
            if d is None:
                continue
            tip = d["base"] + d["axis"] * d["len"]
            idx = [i for i, p in enumerate(points) if seg_dist(p, d["base"], tip) < 0.032]
            if len(idx) < 12:
                continue
            us, radial, perp = [], [], []
            for i in idx:
                p = points[i]
                da = (p - d["base"]).dot(d["axis"])
                us.append(da / max(1e-6, d["len"]))
                offset = p - d["base"] - d["axis"] * da
                radial.append(offset.length)
                perp.append(np.array([offset.x, offset.y, offset.z]))
            perp = np.array(perp)
            # cross-section shape: the two minor extents perpendicular to the hand's axis
            if len(perp) > 8:
                cov = np.cov((perp - perp.mean(0)).T)
                ev = np.sort(np.linalg.eigvalsh(cov))[::-1]
                aspect = float(np.sqrt(max(ev[-1], 1e-12) / max(ev[0], 1e-12)))
            else:
                aspect = float("nan")
            # the cloth tube's own direction, against the hand's finger
            pts = np.array([[points[i].x, points[i].y, points[i].z] for i in idx])
            pts = pts - pts.mean(0)
            _u, _s, vt = np.linalg.svd(pts, full_matrices=False)
            own = vt[0] / (np.linalg.norm(vt[0]) or 1.0)
            hand = np.array([d["axis"].x, d["axis"].y, d["axis"].z])
            angle = float(np.degrees(np.arccos(min(1.0, abs(float(np.dot(own, hand)))))))
            hand_pts = us
            rows.append({
                "side": side, "finger": chain, "verts": len(idx),
                "u_min": float(min(us)), "u_max": float(max(us)), "u_med": float(np.median(hand_pts)),
                "offset_mm": float(np.linalg.norm(np.array([np.mean(perp[:, k]) for k in range(3)]))) * 1e3,
                "radius_mm": float(np.median(radial)) * 1e3,
                "hand_radius_mm": (hand_radius(body_points, d) or 0.0) * 1e3,
                "aspect": aspect,
                "aim_deg": angle,
            })
    return rows


def print_stage(label, rows):
    print("\n  %s" % label)
    print("     %-5s %-3s %4s %6s %6s %6s %7s %7s %6s %6s"
          % ("hand", "fin", "n", "u_min", "u_med", "u_max", "off_mm", "rad_mm", "aspect", "aim"))
    for r in rows:
        print("     %-5s %-3s %4d %6.2f %6.2f %6.2f %7.1f %7.1f %6.2f %6.1f"
              % (r["side"], r["finger"], r["verts"], r["u_min"], r["u_med"], r["u_max"],
                 r["offset_mm"], r["radius_mm"], r["aspect"], r["aim_deg"]))


rig = bpy.data.objects["Hips"]
body = world_points(bpy.data.objects[BODY])
frames = capture_frames(rig)
print("hand digit frames captured: %s" % {s: sorted(v) for s, v in frames.items()})
for side in ("Left", "Right"):
    for chain in CHAINS:
        d = frames[side].get(chain)
        if d:
            print("  %-5s finger %s  length %6.2f mm  hand radius %5.2f mm"
                  % (side, chain, d["len"] * 1e3, (hand_radius(body, d) or 0.0) * 1e3))

for path in sorted(glob.glob(os.path.join(DUMP_DIR, "*.json"))):
    with open(path, "r", encoding="utf-8") as handle:
        payload = json.load(handle)
    points = [Vector(tuple(p)) for p in payload["points"]]
    print_stage(os.path.basename(path)[:-5], digit_report(points, frames, body, 1.0))

bpy.ops.wm.open_mainfile(filepath=MASTER)
master_obj = bpy.data.objects.get("Swat_Gloves_M")
if master_obj is not None:
    print_stage("master / Swat_Gloves_M (stored)", digit_report(world_points(master_obj), frames, body, 1.0))
