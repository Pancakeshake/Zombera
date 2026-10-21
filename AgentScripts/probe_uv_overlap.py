"""Is the body's UV layout MIRRORED (fine) or genuinely OVERLAPPING (a texturing problem)?

The presence check passes either way, so it cannot tell the two apart. Measured on the export: every
UV sits inside 0-1, yet the summed triangle area is 3.43 - i.e. the islands must lie on top of each
other about three and a half times over. There are two very different explanations:

  * a symmetric layout, where the left half of the body reuses the right half's UVs. Intentional and
    normal for a humanoid - the texture is simply shared across both sides.
  * arbitrary overlap, where unrelated parts of the body share the same texels. That is the exact
    input Meshy lists as producing "texture seams and distortion".

So this rasterises the UV layout and reports coverage AND mirror symmetry, which separates them.

Run:
  blender --background --factory-startup --python AgentScripts/probe_uv_overlap.py -- --file <fbx> --res 1024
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
    parser.add_argument("--res", type=int, default=1024)
    return parser.parse_args(args)


def triangle_uvs(mesh, layer):
    """Every polygon as a fan of (uv_a, uv_b, uv_c) triples."""
    tris = []
    for poly in mesh.polygons:
        uvs = [tuple(layer.data[i].uv) for i in poly.loop_indices]
        for i in range(1, len(uvs) - 1):
            tris.append((uvs[0], uvs[i], uvs[i + 1]))
    return tris


def rasterise(tris, res):
    """Count how many UV triangles cover each cell of a res x res grid."""
    counts = np.zeros((res, res), dtype=np.int32)
    a = np.array([t[0] for t in tris], dtype=np.float64)
    b = np.array([t[1] for t in tris], dtype=np.float64)
    c = np.array([t[2] for t in tris], dtype=np.float64)

    for i in range(len(tris)):
        xs = np.array([a[i, 0], b[i, 0], c[i, 0]]) * res
        ys = np.array([a[i, 1], b[i, 1], c[i, 1]]) * res
        x0, x1 = int(np.floor(xs.min())), int(np.ceil(xs.max()))
        y0, y1 = int(np.floor(ys.min())), int(np.ceil(ys.max()))
        x0, y0 = max(x0, 0), max(y0, 0)
        x1, y1 = min(x1, res - 1), min(y1, res - 1)
        if x1 < x0 or y1 < y0:
            continue  # degenerate in UV space

        gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        ax, ay = a[i, 0] * res, a[i, 1] * res
        bx, by = b[i, 0] * res, b[i, 1] * res
        cx, cy = c[i, 0] * res, c[i, 1] * res

        d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
        if abs(d) < 1e-12:
            continue
        w0 = ((by - cy) * (gx - cx) + (cx - bx) * (gy - cy)) / d
        w1 = ((cy - ay) * (gx - cx) + (ax - cx) * (gy - cy)) / d
        w2 = 1.0 - w0 - w1
        inside = (w0 >= -1e-9) & (w1 >= -1e-9) & (w2 >= -1e-9)
        counts[y0:y1 + 1, x0:x1 + 1] += inside.astype(np.int32)
    return counts


def mirror_fraction(counts):
    """Of the covered cells, how many have their mirror image (about the layout centre) also covered?

    A left/right mirrored body layout scores near 1.0. Arbitrary overlap scores well below it.
    """
    covered = counts > 0
    total = int(covered.sum())
    if total == 0:
        return None, None, None
    cols = np.where(covered.any(axis=0))[0]
    rows = np.where(covered.any(axis=1))[0]
    centre_x = (cols.min() + cols.max()) / 2.0
    flipped = covered[:, ::-1]
    # Align the flip about the layout's own centre rather than the grid centre.
    shift = int(round(2 * centre_x - (counts.shape[1] - 1)))
    if shift >= 0:
        ref = np.zeros_like(covered)
        ref[:, shift:] = flipped[:, :counts.shape[1] - shift]
    else:
        ref = np.zeros_like(covered)
        ref[:, :counts.shape[1] + shift] = flipped[:, -shift:]
    both = int((covered & ref).sum())
    return both / total, both, total


def main():
    opts = parse_opts()
    bpy.ops.wm.read_homefile(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.file)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    body = max(meshes, key=lambda o: len(o.data.vertices))
    layer = body.data.uv_layers.active
    tris = triangle_uvs(body.data, layer)
    print("[uvprobe] %d triangles, layer %r" % (len(tris), layer.name))

    res = opts.res
    counts = rasterise(tris, res)
    covered = counts > 0
    union = int(covered.sum())
    total_cells = res * res
    sum_faces = int(counts.sum())

    hist = {
        "0": total_cells - union,
        "1": int((counts == 1).sum()),
        "2": int((counts == 2).sum()),
        "3": int((counts == 3).sum()),
        "4+": int((counts >= 4).sum()),
    }
    mirror_frac, mirror_cells, _ = mirror_fraction(counts)

    report = {
        "file": opts.file,
        "resolution": res,
        "triangles": len(tris),
        "uv_union_coverage_percent": round(100.0 * union / total_cells, 2),
        "uv_summed_area_percent": round(100.0 * sum_faces / total_cells, 2),
        "layering": round(sum_faces / max(1, union), 3),
        "max_layering": int(counts.max()),
        "cells_covered_once_percent_of_covered": round(100.0 * hist["1"] / max(1, union), 2),
        "cells_covered_2plus_percent_of_covered":
            round(100.0 * (union - hist["1"]) / max(1, union), 2),
        "histogram_cells": hist,
        "mirror_match_fraction_of_covered": round(mirror_frac, 4) if mirror_frac else None,
        "mirror_cells": mirror_cells,
        "union_cells": union,
    }

    os.makedirs(os.path.dirname(opts.out), exist_ok=True)
    with open(opts.out, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)

    print("[uvprobe] union coverage        %.2f%% of the 0-1 square" % report["uv_union_coverage_percent"])
    print("[uvprobe] summed face area      %.2f%%  (layering x%.2f, max %d)"
          % (report["uv_summed_area_percent"], report["layering"], report["max_layering"]))
    print("[uvprobe] covered by 1 face     %.2f%% of covered cells"
          % report["cells_covered_once_percent_of_covered"])
    print("[uvprobe] covered by 2+ faces   %.2f%% of covered cells"
          % report["cells_covered_2plus_percent_of_covered"])
    print("[uvprobe] mirror match          %s of covered cells"
          % (report["mirror_match_fraction_of_covered"]))
    print("[uvprobe] wrote %s" % opts.out)


main()
