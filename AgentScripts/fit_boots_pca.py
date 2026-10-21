"""Fit boots to feet using ORIENTED dimensions, not axis-aligned bounding boxes.

WHY THIS REPLACES THE BBOX FIT. The boots lie along a space diagonal, so their axis-aligned
bounding box is about twice their true size in every axis:

    island 0   axis-aligned 0.881 x 0.989 x 0.949   oriented 0.472 x 0.386 x 0.200
    island 1   axis-aligned 0.877 x 0.991 x 0.948   oriented 0.470 x 0.388 x 0.200

Dividing the foot length by the axis-aligned Y extent therefore gives a scale ~2.6x too small,
which is why the toes came through the boot and why no amount of margin or sink fixed it.

So each boot's principal axes are measured, assigned to (length, up, width) by their relative
sizes, and rotated onto the world frame. The remaining ambiguity is each axis's SIGN, which
cannot be read off a covariance -- it is resolved by trying the valid right-handed options and
keeping the one whose sole is flattest on the ground, since that is what a boot standing up
actually looks like.

Usage:
  blender --background --factory-startup --python AgentScripts\fit_boots_pca.py \
      -- <file.blend> [--boots Boots] [--body UMA_Human_Male] [--margin 1.08] \
         [--sink 0.006] [--save] [--json report.json]
"""

import argparse
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="fit_boots_pca")
p.add_argument("file")
p.add_argument("--boots", default="Boots")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--left-groups", default="LeftFoot,LeftToeBase")
p.add_argument("--right-groups", default="RightFoot,RightToeBase")
p.add_argument("--margin", type=float, default=1.08)
p.add_argument("--sink", type=float, default=0.006)
p.add_argument("--save", action="store_true")
p.add_argument("--json", default=None)
opts = p.parse_args(raw)

bpy.ops.wm.open_mainfile(filepath=opts.file)
boots = bpy.data.objects.get(opts.boots)
body = bpy.data.objects.get(opts.body)
if boots is None or boots.type != "MESH":
    raise SystemExit("no boots %r" % opts.boots)
if body is None or body.type != "MESH":
    raise SystemExit("no body %r" % opts.body)
for o in (boots, body):
    if o.hide_viewport:
        o.hide_viewport = False
bpy.context.view_layer.update()

report = {}
index_to_name = {g.index: g.name for g in body.vertex_groups}


def foot_points(group_names):
    wanted = {n.strip() for n in group_names.split(",") if n.strip()}
    out = []
    for v in body.data.vertices:
        best, best_w = None, -1.0
        for g in v.groups:
            if g.weight > best_w:
                best, best_w = g.group, g.weight
        if index_to_name.get(best) in wanted:
            out.append(body.matrix_world @ v.co)
    return np.array([list(q) for q in out])


feet = {}
for side, groups in (("left", opts.left_groups), ("right", opts.right_groups)):
    pts = foot_points(groups)
    if len(pts) == 0:
        raise SystemExit("no vertices dominated by %s" % groups)
    lo, hi = pts.min(axis=0), pts.max(axis=0)
    feet[side] = {"pts": pts, "lo": lo, "hi": hi,
                  "centre": (lo + hi) / 2.0, "length": float(hi[1] - lo[1])}
report["feet"] = {k: {"verts": int(len(v["pts"])),
                      "centre": [round(float(c), 5) for c in v["centre"]],
                      "length_y": round(v["length"], 5)} for k, v in feet.items()}
ground_z = float(min(feet["left"]["pts"][:, 2].min(), feet["right"]["pts"][:, 2].min()))


def principal(pts):
    """Centroid, axes sorted longest-first (columns), and extent along each."""
    c = pts.mean(axis=0)
    centred = pts - c
    evals, evecs = np.linalg.eigh(np.cov(centred.T))
    order = np.argsort(evals)[::-1]
    axes = evecs[:, order]
    # `eigh` guarantees an ORTHONORMAL set but not a RIGHT-HANDED one, so the basis can come
    # back mirrored. That made every candidate rotation a reflection and the fit abort with
    # "no valid rotation found". Force det = +1 before building a rotation from it.
    if np.linalg.det(axes) < 0.0:
        axes[:, 2] = -axes[:, 2]
    ext = [float(np.ptp(centred @ axes[:, k])) for k in range(3)]
    return c, axes, ext


def sole_area(pts):
    """XY footprint of the lowest 6% slab: large means the sole is flat on the ground."""
    lo = pts[:, 2].min()
    slab = pts[pts[:, 2] <= lo + 0.06 * max(1e-9, pts[:, 2].max() - lo)]
    if len(slab) < 8:
        return 0.0
    return float((slab[:, 0].max() - slab[:, 0].min()) * (slab[:, 1].max() - slab[:, 1].min()))


mw = boots.matrix_world
mwi = mw.inverted()
me = boots.data

adj = [[] for _ in me.vertices]
for e in me.edges:
    a, b = e.vertices
    adj[a].append(b)
    adj[b].append(a)
seen = [False] * len(me.vertices)
islands = []
for s in range(len(me.vertices)):
    if seen[s]:
        continue
    stack = [s]
    seen[s] = True
    comp = []
    while stack:
        v = stack.pop()
        comp.append(v)
        for n in adj[v]:
            if not seen[n]:
                seen[n] = True
                stack.append(n)
    islands.append(comp)

world_pts = np.array([list(mw @ v.co) for v in me.vertices])
fitted = []

for comp in sorted(islands, key=len, reverse=True):
    idx = np.array(comp)
    pts = world_pts[idx]
    c, axes, ext = principal(pts)
    side = "left" if c[0] >= 0 else "right"
    foot = feet[side]

    # Longest -> boot LENGTH (world Y), middle -> UP (world Z), shortest -> WIDTH (world X).
    best = None
    for s_long in (1.0, -1.0):
        for s_short in (1.0, -1.0):
            y_dir = np.array([0.0, s_long, 0.0])
            x_dir = np.array([s_short, 0.0, 0.0])
            z_dir = np.cross(x_dir, y_dir)
            if np.linalg.norm(z_dir) < 1e-9:
                continue
            m_target = np.column_stack([x_dir, y_dir, z_dir])
            m_boot = np.column_stack([axes[:, 2], axes[:, 0], axes[:, 1]])
            R = m_target @ m_boot.T
            if np.linalg.det(R) < 0:
                continue  # a reflection, not a rotation
            rotated = (pts - c) @ R.T
            score = sole_area(rotated)
            if best is None or score > best["score"]:
                best = {"R": R, "score": score, "s_long": s_long, "s_short": s_short,
                        "rotated": rotated}
    if best is None:
        raise SystemExit("no valid rotation found for an island")

    rotated = best["rotated"]
    rot_lo = rotated.min(axis=0)
    rot_hi = rotated.max(axis=0)
    boot_length = float(rot_hi[1] - rot_lo[1])
    scale = (foot["length"] * opts.margin) / boot_length if boot_length > 1e-9 else 1.0

    rotated_c = rotated * scale
    delta = np.array([foot["centre"][0] - c[0],
                      foot["centre"][1] - c[1],
                      ground_z - rotated_c[:, 2].min() - opts.sink])
    moved = rotated_c + np.array([c[0], c[1], 0.0]) + delta

    for k, vi in enumerate(idx):
        me.vertices[vi].co = mwi @ Vector(moved[k])

    fitted.append({"side": side, "island_verts": len(comp),
                   "oriented_extents": [round(v, 4) for v in ext],
                   "boot_length_y": round(boot_length, 5),
                   "scale": round(scale, 6),
                   "sole_score": round(best["score"], 5),
                   "sign_long": best["s_long"], "sign_short": best["s_short"]})

report["fitted"] = fitted
me.update()
bpy.context.view_layer.update()
allp = np.array([list(mw @ v.co) for v in me.vertices])
report["boots_bbox_after"] = [[round(float(v), 5) for v in allp.min(axis=0)],
                              [round(float(v), 5) for v in allp.max(axis=0)]]
report["boots_size_after"] = [round(float(v), 5) for v in (allp.max(axis=0) - allp.min(axis=0))]
report["failures"] = []

print("BOOTPCA_JSON_BEGIN")
print(json.dumps(report, indent=1))
print("BOOTPCA_JSON_END")
if opts.json:
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
if opts.save:
    bpy.ops.wm.save_as_mainfile(filepath=opts.file, compress=True)
    print("BOOTPCA saved %s" % opts.file)
