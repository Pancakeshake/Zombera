"""Measure a published atlas against the source texture INSIDE the mesh's own UV islands.

WHY. The published albedo matched the original on whole-image statistics (patient: mean 139.5, p50 145.3
both). But whole-image statistics are dominated by the padded background this pipeline ADDS - and padding
is a flood fill that writes colours outward from island edges. If that fill bleeds inward, or if the bake
left dark values inside the islands, the numbers would still agree while the mesh samples darker pixels.

So the comparison is restricted to the pixels the mesh actually samples: the source texture is read at the
retopo's own UV coordinates, and the atlas is read at the same coordinates, and the two are compared.

Usage:
    blender -b --factory-startup --python scripts/blender/compare_atlas_in_uvs.py -- ^
        --mesh <retopo.blend> [--object char1] --atlas <published basecolor> --source <original texture>
"""
import argparse
import os
import sys

import bpy


def log(m):
    print("[atlasuv] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="compare_atlas_in_uvs")
    p.add_argument("--mesh", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--atlas", required=True)
    p.add_argument("--source", required=True)
    return p.parse_args(args)


def sample(img, u, v):
    w, h = img.size
    x = min(w - 1, max(0, int(u * w)))
    y = min(h - 1, max(0, int(v * h)))
    i = (y * w + x) * 4
    px = img.pixels
    return (px[i] + px[i + 1] + px[i + 2]) / 3.0


def main():
    opts = parse_opts()

    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    if os.path.splitext(opts.mesh)[1].lower() == ".blend":
        bpy.ops.wm.open_mainfile(filepath=opts.mesh)
    else:
        bpy.ops.import_scene.fbx(filepath=opts.mesh)

    obj = bpy.data.objects.get(opts.object) if opts.object else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH" and o.data.uv_layers), None)
    if obj is None:
        raise SystemExit("no mesh with UVs")

    atlas = bpy.data.images.load(opts.atlas)
    source = bpy.data.images.load(opts.source)
    log("mesh '%s' verts=%d uv=%s" % (obj.name, len(obj.data.vertices), obj.data.uv_layers.active.name))
    log("atlas  '%s' %dx%d" % (atlas.name, atlas.size[0], atlas.size[1]))
    log("source '%s' %dx%d" % (source.name, source.size[0], source.size[1]))

    # Sample at the CENTROID of each triangle, which is what the rasteriser mostly covers, and skip any
    # triangle whose UVs fall outside 0..1 so a wrapping coordinate cannot produce a phantom sample.
    uv = obj.data.uv_layers.active
    obj.data.calc_loop_triangles()
    ratios = []
    a_vals, s_vals = [], []
    for t in obj.data.loop_triangles:
        pts = [uv.data[l].uv for l in t.loops]
        cu = sum(p[0] for p in pts) / 3.0
        cv = sum(p[1] for p in pts) / 3.0
        if not (0.0 <= cu <= 1.0 and 0.0 <= cv <= 1.0):
            continue
        a = sample(atlas, cu, cv)
        s = sample(source, cu, cv)
        if s < 0.02:      # source is black here, so no ratio is meaningful
            continue
        ratios.append(a / s)
        a_vals.append(a)
        s_vals.append(s)

    if not ratios:
        raise SystemExit("no comparable samples")

    ratios.sort()
    n = len(ratios)
    log("")
    log("triangles sampled: %d" % n)
    log("atlas  mean=%.4f   source mean=%.4f" % (sum(a_vals) / n, sum(s_vals) / n))
    log("ratio atlas/source: p05=%.3f  p25=%.3f  p50=%.3f  p75=%.3f  p95=%.3f  mean=%.3f"
        % (ratios[int(n * 0.05)], ratios[int(n * 0.25)], ratios[n // 2],
           ratios[int(n * 0.75)], ratios[int(n * 0.95)], sum(ratios) / n))
    log("")
    log("READING: p50 ~1.0 means the mesh samples the texture faithfully. A p50 well below 1.0 means the")
    log("         atlas is DARKER where the mesh reads it - which is a pipeline product, not a material one,")
    log("         and no material setting can correct it.")
    log("DONE_ATLASUV")


main()
