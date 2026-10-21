"""Classify every stacked UV texel: mirrored pair (benign) or unrelated body parts (harmful)?

The previous probe could not tell these apart, because a MIRROR PAIR also has a large 3D span - the two
hands are 1.5 m apart yet deliberately share texels. But the largest span measured was 1.881 m, which
exceeds the widest possible mirror pair (2 x 0.796 = 1.59 m), so at least some texels are shared by
genuinely unrelated parts.

So this walks each stacked texel and labels it by what its faces actually are:

  mirrored   - face and counterpart at (-x, y, z). Intentional symmetry.
  local      - faces within 5 cm. Neighbours meeting at an island edge; harmless.
  UNRELATED  - anything else. A texture painted here appears on two different body parts.

A texel is counted harmful if ANY of its face pairs is unrelated.

Run:
  blender --background --factory-startup --python AgentScripts/probe_uv_classify.py -- --file <fbx> --out <json>
"""

import argparse
import json
import os
import sys

import bpy
import numpy as np


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--file", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--res", type=int, default=512)
    parser.add_argument("--tol", type=float, default=0.012, help="metres: mirror / local tolerance")
    return parser.parse_args(args)


def collect(mesh, layer):
    tris = []
    for poly in mesh.polygons:
        loops = list(poly.loop_indices)
        co = [mesh.vertices[mesh.loops[i].vertex_index].co for i in loops]
        tris.append({
            "uv": [tuple(layer.data[i].uv) for i in loops],
            "xyz": (sum(c[0] for c in co) / len(co),
                    sum(c[1] for c in co) / len(co),
                    sum(c[2] for c in co) / len(co)),
        })
    return tris


def rasterise_owners(tris, res):
    owners = [[None] * res for _ in range(res)]
    for index, tri in enumerate(tris):
        pts = np.array(tri["uv"], dtype=np.float64) * res
        xs, ys = pts[:, 0], pts[:, 1]
        x0, x1 = max(int(np.floor(xs.min())), 0), min(int(np.ceil(xs.max())), res - 1)
        y0, y1 = max(int(np.floor(ys.min())), 0), min(int(np.ceil(ys.max())), res - 1)
        if x1 < x0 or y1 < y0:
            continue
        gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        ax, ay = pts[0]
        bx, by = pts[1]
        cx, cy = pts[2]
        d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
        if abs(d) < 1e-12:
            continue
        w0 = ((by - cy) * (gx - cx) + (cx - bx) * (gy - cy)) / d
        w1 = ((cy - ay) * (gx - cx) + (ax - cx) * (gy - cy)) / d
        w2 = 1.0 - w0 - w1
        inside = (w0 > 0.0) & (w1 > 0.0) & (w2 > 0.0)
        for yy, xx in zip(*np.nonzero(inside)):
            row = owners[y0 + int(yy)]
            cell = row[x0 + int(xx)]
            if cell is None:
                row[x0 + int(xx)] = [index]
            else:
                cell.append(index)
    return owners


def classify(points, tol):
    """Label a stacked texel from the worst pair among the faces that own it."""
    unrelated = 0
    mirrored = 0
    local = 0
    for i in range(len(points)):
        for j in range(i + 1, len(points)):
            a, b = points[i], points[j]
            dx, dy, dz = a[0] - b[0], a[1] - b[1], a[2] - b[2]
            dist = (dx * dx + dy * dy + dz * dz) ** 0.5
            if abs(a[0] + b[0]) < tol and abs(dy) < tol and abs(dz) < tol:
                mirrored += 1
            elif dist < 0.05:
                local += 1
            else:
                unrelated += 1
    if unrelated:
        return "unrelated", unrelated, mirrored, local
    if mirrored:
        return "mirrored", unrelated, mirrored, local
    return "local", unrelated, mirrored, local


def main():
    opts = parse_opts()
    bpy.ops.wm.read_homefile(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.file)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    body = max(meshes, key=lambda o: len(o.data.vertices))
    tris = collect(body.data, body.data.uv_layers.active)

    res = opts.res
    owners = rasterise_owners(tris, res)
    counts = {"local": 0, "mirrored": 0, "unrelated": 0}
    covered = stacked = 0
    pair_totals = {"local": 0, "mirrored": 0, "unrelated": 0}
    examples = []

    for row in owners:
        for cell in row:
            if cell is None:
                continue
            covered += 1
            if len(cell) < 2:
                continue
            stacked += 1
            points = [tris[i]["xyz"] for i in cell]
            label, unrelated, mirrored, local = classify(points, opts.tol)
            counts[label] += 1
            pair_totals["unrelated"] += unrelated
            pair_totals["mirrored"] += mirrored
            pair_totals["local"] += local
            if label == "unrelated" and len(examples) < 8:
                far = 0.0
                for i in range(len(points)):
                    for j in range(i + 1, len(points)):
                        d = sum((points[i][k] - points[j][k]) ** 2 for k in range(3)) ** 0.5
                        far = max(far, d)
                examples.append({"span_m": round(far, 3),
                                 "points": [[round(c, 3) for c in p] for p in points[:3]]})

    total_cells = res * res
    total_pairs = sum(pair_totals.values())
    report = {
        "file": opts.file,
        "resolution": res,
        "tolerance_m": opts.tol,
        "triangles": len(tris),
        "covered_cells": covered,
        "coverage_percent": round(100.0 * covered / total_cells, 2),
        "stacked_cells": stacked,
        "stacked_percent_of_covered": round(100.0 * stacked / max(1, covered), 2),
        "stacked_by_class": counts,
        "stacked_by_class_percent_of_covered": {
            key: round(100.0 * value / max(1, covered), 2) for key, value in counts.items()},
        "stacked_by_class_percent_of_stacked": {
            key: round(100.0 * value / max(1, stacked), 2) for key, value in counts.items()},
        "face_pairs": pair_totals,
        "face_pair_percent": {
            key: round(100.0 * value / max(1, total_pairs), 2) for key, value in pair_totals.items()},
        "examples_of_unrelated_stacking": examples,
    }
    os.makedirs(os.path.dirname(opts.out), exist_ok=True)
    with open(opts.out, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)

    print("[classify] coverage %.2f%%   stacked 2+ deep: %.2f%% of covered texels"
          % (report["coverage_percent"], report["stacked_percent_of_covered"]))
    print("[classify] among STACKED texels:")
    for key in ("mirrored", "local", "unrelated"):
        print("[classify]   %-10s %7.2f%% of stacked  (%d texels)"
              % (key, report["stacked_by_class_percent_of_stacked"][key], counts[key]))
    print("[classify] among stacked texels, share of the WHOLE texture square:")
    for key in ("mirrored", "local", "unrelated"):
        print("[classify]   %-10s %7.2f%% of the square"
              % (key, report["stacked_by_class_percent_of_covered"][key]))
    print("[classify] face pairs: %s  ->  %s" % (pair_totals, report["face_pair_percent"]))
    for example in examples[:4]:
        print("[classify]   unrelated span %.3f m between %s" % (example["span_m"], example["points"]))
    print("[classify] wrote %s" % opts.out)


main()
