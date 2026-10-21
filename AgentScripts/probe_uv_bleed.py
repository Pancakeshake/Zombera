"""How much of the texture is shared between body parts that are far apart?

The layering map showed every texel covered ~4 times over. Two harmless explanations exist (a face and
its neighbour landing in the same cell, or intentional left/right mirroring) and one harmful one (the
face and the hand sharing the same texels). This measures the harmful case directly: rasterise the UV
layout, keep which triangle covers each cell, and for every doubly-covered cell report how far apart
in 3D its triangles' centroids are. It also checks for duplicated faces, which would inflate every
layering number on their own.

Run:
  blender --background --factory-startup --python AgentScripts/probe_uv_bleed.py -- --file <fbx> --out <json>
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
    return parser.parse_args(args)


def collect(mesh, layer):
    tris = []
    for poly in mesh.polygons:
        loops = list(poly.loop_indices)
        uvs = [tuple(layer.data[i].uv) for i in loops]
        co = [mesh.vertices[mesh.loops[i].vertex_index].co for i in loops]
        cx = sum(c[0] for c in co) / len(co)
        cy = sum(c[1] for c in co) / len(co)
        cz = sum(c[2] for c in co) / len(co)
        tris.append({"uv": uvs, "xyz": (cx, cy, cz), "verts": tuple(sorted(poly.vertices))})
    return tris


def duplicate_faces(tris):
    seen = {}
    dupes = 0
    for tri in tris:
        key = tri["verts"]
        if key in seen:
            dupes += 1
        else:
            seen[key] = True
    return dupes


def rasterise_owners(tris, res):
    """For each cell, the set of triangle indices covering it (strictly inside)."""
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


def main():
    opts = parse_opts()
    bpy.ops.wm.read_homefile(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.file)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    body = max(meshes, key=lambda o: len(o.data.vertices))
    tris = collect(body.data, body.data.uv_layers.active)
    print("[bleed] %d triangles, layer %r" % (len(tris), body.data.uv_layers.active.name))

    dupes = duplicate_faces(tris)
    print("[bleed] duplicated faces (identical vertex set): %d (%.1f%%)"
          % (dupes, 100.0 * dupes / len(tris)))

    res = opts.res
    owners = rasterise_owners(tris, res)
    covered = shared = 0
    spans = []
    for row in owners:
        for cell in row:
            if cell is None:
                continue
            covered += 1
            if len(cell) < 2:
                continue
            shared += 1
            pts = [tris[i]["xyz"] for i in cell]
            worst = 0.0
            for i in range(len(pts)):
                for j in range(i + 1, len(pts)):
                    d = sum((pts[i][k] - pts[j][k]) ** 2 for k in range(3)) ** 0.5
                    worst = max(worst, d)
            spans.append(worst)

    spans_arr = np.array(spans) if spans else np.array([0.0])
    bands = {
        "under_5cm": int((spans_arr < 0.05).sum()),
        "5_to_30cm": int(((spans_arr >= 0.05) & (spans_arr < 0.30)).sum()),
        "over_30cm": int((spans_arr >= 0.30).sum()),
    }
    total_cells = res * res
    report = {
        "file": opts.file,
        "resolution": res,
        "triangles": len(tris),
        "duplicate_faces": dupes,
        "duplicate_face_percent": round(100.0 * dupes / len(tris), 2),
        "covered_cells": covered,
        "covered_percent": round(100.0 * covered / total_cells, 2),
        "cells_with_2plus_faces": shared,
        "cells_with_2plus_percent": round(100.0 * shared / max(1, covered), 2),
        "stacked_span_bands": bands,
        "stacked_span_bands_percent_of_covered": {
            key: round(100.0 * value / max(1, covered), 2) for key, value in bands.items()
        },
        "stacked_span_median_m": round(float(np.median(spans_arr)), 4),
        "stacked_span_p90_m": round(float(np.percentile(spans_arr, 90)), 4),
        "stacked_span_max_m": round(float(spans_arr.max()), 4),
    }
    os.makedirs(os.path.dirname(opts.out), exist_ok=True)
    with open(opts.out, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)

    print("[bleed] coverage %.2f%% of the square; %.2f%% of covered texels stacked 2+ deep"
          % (report["covered_percent"], report["cells_with_2plus_percent"]))
    print("[bleed] stacked texels by 3D span of their faces:")
    for key, value in report["stacked_span_bands_percent_of_covered"].items():
        print("[bleed]   %-12s %6.2f%% of covered texels" % (key, value))
    print("[bleed] span median %.3f m  p90 %.3f m  max %.3f m"
          % (report["stacked_span_median_m"], report["stacked_span_p90_m"],
             report["stacked_span_max_m"]))
    print("[bleed] wrote %s" % opts.out)


main()
