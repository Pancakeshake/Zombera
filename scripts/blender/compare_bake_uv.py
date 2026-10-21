"""Sample the source material's albedo and the baked atlas at the same UVs, and compare.

This is the direct test of whether the bake is numerically right. It bypasses Cycles, the view
transform and Blender's colour management in one move: for a set of UV coordinates, read the source
base-colour texture and read the baked atlas, then report the ratio. If the bake is faithful the ratio
is ~1.0; a ratio near 0.45 is the signature of an sRGB transfer applied once too often somewhere in
the bake.

Usage:
    blender -b --factory-startup --python scripts/blender/compare_bake_uv.py -- ^
        --source-mesh <blend with the source> --source-obj Nurse_source ^
        --source-tex <source albedo image> --baked <baked atlas png> [--target-obj Nurse]
"""
import argparse
import sys

import bpy


def log(m):
    print("[uvcmp] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="compare_bake_uv")
    p.add_argument("--source-mesh", required=True)
    p.add_argument("--source-obj", default="Nurse_source")
    p.add_argument("--source-tex", required=True)
    p.add_argument("--baked", required=True)
    p.add_argument("--target-obj", default=None)
    p.add_argument("--step", type=float, default=0.01)
    return p.parse_args(args)


def sample(img, u, v):
    """Bilinear sample, in the LINEAR space Blender keeps pixels in."""
    w, h = img.size
    x = u * w - 0.5
    y = v * h - 0.5
    x0, y0 = int(x // 1), int(y // 1)
    fx, fy = x - x0, y - y0
    px = img.pixels

    def at(ix, iy):
        ix = min(max(ix, 0), w - 1)
        iy = min(max(iy, 0), h - 1)
        i = (iy * w + ix) * 4
        return px[i], px[i + 1], px[i + 2]

    c = [0.0, 0.0, 0.0]
    for (ix, iy, wt) in ((x0, y0, (1 - fx) * (1 - fy)), (x0 + 1, y0, fx * (1 - fy)),
                         (x0, y0 + 1, (1 - fx) * fy), (x0 + 1, y0 + 1, fx * fy)):
        s = at(ix, iy)
        c[0] += s[0] * wt
        c[1] += s[1] * wt
        c[2] += s[2] * wt
    return c


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.source_mesh)

    target = bpy.data.objects.get(opts.target_obj) if opts.target_obj else None
    if target is None:
        target = next((o for o in bpy.data.objects
                       if o.type == "MESH" and o.data.uv_layers.active is not None
                       and len(o.data.polygons) < 3000), None)
    if target is None:
        raise SystemExit("no target mesh with UVs found")

    src_tex = bpy.data.images.load(opts.source_tex)
    baked = bpy.data.images.load(opts.baked)
    log("source tex '%s' %dx%d colorspace=%s"
        % (src_tex.name, src_tex.size[0], src_tex.size[1], src_tex.colorspace_settings.name))
    log("baked      '%s' %dx%d colorspace=%s"
        % (baked.name, baked.size[0], baked.size[1], baked.colorspace_settings.name))
    log("target '%s' polys=%d uvs=%d" % (target.name, len(target.data.polygons),
                                         len(target.data.uv_layers.active.data)))

    uv = target.data.uv_layers.active.data
    ratios = []
    src_vals = []
    bak_vals = []
    step = max(1, int(opts.step * len(uv)))
    for i in range(0, len(uv), step):
        u, v = uv[i].uv
        if not (0.0 <= u <= 1.0 and 0.0 <= v <= 1.0):
            continue
        s = sample(src_tex, u, v)
        b = sample(baked, u, v)
        sl = (s[0] + s[1] + s[2]) / 3.0
        bl = (b[0] + b[1] + b[2]) / 3.0
        if sl < 0.02:            # source is black here: no ratio is meaningful
            continue
        ratios.append(bl / sl)
        src_vals.append(sl)
        bak_vals.append(bl)

    if not ratios:
        raise SystemExit("no comparable samples")

    ratios.sort()
    n = len(ratios)
    log("samples=%d" % n)
    log("source linear mean=%.4f   baked linear mean=%.4f"
        % (sum(src_vals) / n, sum(bak_vals) / n))
    log("ratio baked/source  p05=%.3f  p50=%.3f  p95=%.3f  mean=%.3f"
        % (ratios[int(n * 0.05)], ratios[n // 2], ratios[int(n * 0.95)], sum(ratios) / n))
    log("READ: ~1.00 faithful; ~0.45 one extra sRGB decode; ~0.20 two")
    log("DONE_UVCMP")


main()
