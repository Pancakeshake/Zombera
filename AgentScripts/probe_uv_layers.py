"""Visualise the body's UV layout as a layering map, and test mirroring on BOTH axes.

The earlier probe measured union coverage 87%, summed area 343% (layering x3.94, max 6) and a 97.5%
horizontal mirror match. A left/right mirror alone would account for only 2x of that, so either the
layout is symmetric on both axes, or something else is stacked. This settles it by:

  * testing the vertical mirror too, and
  * writing a PNG where the colour of each texel is how many UV faces cover it.

Run:
  blender --background --factory-startup --python AgentScripts/probe_uv_layers.py -- --file <fbx> --out <dir>
"""

import argparse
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
    tris = []
    for poly in mesh.polygons:
        uvs = [tuple(layer.data[i].uv) for i in poly.loop_indices]
        for i in range(1, len(uvs) - 1):
            tris.append((uvs[0], uvs[i], uvs[i + 1]))
    return tris


def rasterise(tris, res):
    counts = np.zeros((res, res), dtype=np.int32)
    a = np.array([t[0] for t in tris], dtype=np.float64)
    b = np.array([t[1] for t in tris], dtype=np.float64)
    c = np.array([t[2] for t in tris], dtype=np.float64)

    for i in range(len(tris)):
        xs = np.array([a[i, 0], b[i, 0], c[i, 0]]) * res
        ys = np.array([a[i, 1], b[i, 1], c[i, 1]]) * res
        x0, x1 = max(int(np.floor(xs.min())), 0), min(int(np.ceil(xs.max())), res - 1)
        y0, y1 = max(int(np.floor(ys.min())), 0), min(int(np.ceil(ys.max())), res - 1)
        if x1 < x0 or y1 < y0:
            continue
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
        # Strictly-inside test: a cell on a shared edge is left to exactly one triangle, which stops
        # adjacent faces from double-counting their common boundary (the inclusive test inflates the sum).
        inside = (w0 > 0.0) & (w1 > 0.0) & (w2 > 0.0)
        counts[y0:y1 + 1, x0:x1 + 1] += inside.astype(np.int32)
    return counts


def mirror_match(covered, axis):
    """Fraction of covered cells whose mirror image about the layout's own centre is also covered."""
    other = 0 if axis == "u" else 1
    idx = np.where(covered.any(axis=1 - other))[0]
    if len(idx) == 0:
        return None
    low, high = idx.min(), idx.max()
    center = (low + high) / 2.0
    shift = int(round(2 * center - (covered.shape[other] - 1)))
    flipped = np.flip(covered, axis=other)
    ref = np.zeros_like(covered)
    n = covered.shape[other]
    if shift >= 0:
        sl_src = [slice(None)] * 2
        sl_dst = [slice(None)] * 2
        sl_src[other] = slice(0, n - shift)
        sl_dst[other] = slice(shift, n)
        ref[tuple(sl_dst)] = flipped[tuple(sl_src)]
    else:
        sl_src = [slice(None)] * 2
        sl_dst = [slice(None)] * 2
        sl_src[other] = slice(-shift, n)
        sl_dst[other] = slice(0, n + shift)
        ref[tuple(sl_dst)] = flipped[tuple(sl_src)]
    return float((covered & ref).sum()) / float(covered.sum())


def colourise(counts, res):
    """Light grey = unused, white = 1 face, then a heat ramp for stacked faces."""
    flat = counts.reshape(-1)
    rgb = np.zeros((flat.size, 4), dtype=np.float32)
    rgb[:, 3] = 1.0
    palette = {
        0: (0.93, 0.93, 0.93),
        1: (1.00, 1.00, 1.00),
        2: (0.65, 0.90, 1.00),
        3: (0.40, 0.70, 1.00),
        4: (1.00, 0.75, 0.20),
        5: (0.95, 0.35, 0.10),
    }
    for value, colour in ((5, None),):
        pass
    for i in range(flat.size):
        v = int(flat[i])
        if v >= 6:
            colour = (0.80, 0.10, 0.70)
        else:
            colour = palette[v]
        rgb[i, 0], rgb[i, 1], rgb[i, 2] = colour
    return rgb.reshape(res, res, 4)


def main():
    opts = parse_opts()
    bpy.ops.wm.read_homefile(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.file)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    body = max(meshes, key=lambda o: len(o.data.vertices))
    tris = triangle_uvs(body.data, body.data.uv_layers.active)

    res = opts.res
    counts = rasterise(tris, res)
    covered = counts > 0
    union = int(covered.sum())
    sum_faces = int(counts.sum())

    print("[uvlayer] triangles=%d" % len(tris))
    print("[uvlayer] union=%.2f%%  summed=%.2f%%  layering=x%.3f  max=%d"
          % (100.0 * union / (res * res), 100.0 * sum_faces / (res * res),
             sum_faces / max(1, union), counts.max()))
    print("[uvlayer] mirror match  u-axis=%.4f  v-axis=%.4f"
          % (mirror_match(covered, "u"), mirror_match(covered, "v")))

    hist = {str(k): int((counts == k).sum()) for k in range(0, min(7, counts.max() + 1))}
    print("[uvlayer] cells by layer count: %s" % hist)

    image = bpy.data.images.new("uv_layers", width=res, height=res, alpha=True)
    # Blender image rows run bottom-up, and UV v=0 is the bottom, so no flip is needed here.
    image.pixels = colourise(counts, res).reshape(-1).tolist()
    image.filepath_raw = os.path.join(opts.out, "uv-layering.png")
    image.file_format = "PNG"
    image.save()
    print("[uvlayer] wrote %s" % image.filepath_raw)

    # A plain coverage mask reads faster than the heat ramp when the question is "how much is used".
    mask = np.where(covered, 1.0, 0.0).astype(np.float32)
    rgba = np.zeros((res, res, 4), dtype=np.float32)
    rgba[:, :, 0] = mask
    rgba[:, :, 1] = mask
    rgba[:, :, 2] = mask
    rgba[:, :, 3] = 1.0
    mask_image = bpy.data.images.new("uv_mask", width=res, height=res, alpha=True)
    mask_image.pixels = rgba.reshape(-1).tolist()
    mask_image.filepath_raw = os.path.join(opts.out, "uv-coverage.png")
    mask_image.file_format = "PNG"
    mask_image.save()
    print("[uvlayer] wrote %s" % mask_image.filepath_raw)


main()
