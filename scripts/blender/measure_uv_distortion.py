"""Measure per-triangle UV distortion, to test whether decimation stretched the texture across the retopo.

WHY THIS. Four material properties have been ruled out against the original by measurement - albedo
(identical numbers), normal map (A/B showed no change), emission (maps are black), smoothness (matched).
The retopo still renders darker with mottled dark regions while its light regions match. The remaining
candidate is the UV layout: decimation keeps the DENSE mesh's UVs and collapses the geometry, so each
surviving triangle covers a much larger UV area and the texture is stretched across it - which spreads dark
blood regions and leaves flat light ones recognisable.

The measurement: for each triangle, the ratio of its UV area to its 3D area. A faithful layout keeps that
ratio near the mesh's median; a stretched one has a long tail and a much larger spread.

Usage:
    blender -b --factory-startup --python scripts/blender/measure_uv_distortion.py -- ^
        --a <dense.fbx> [--a-object char1] --b <retopo.blend|fbx> [--b-object char1]
"""
import argparse
import os
import sys

import bpy


def log(m):
    print("[uvdist] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="measure_uv_distortion")
    p.add_argument("--a", required=True)
    p.add_argument("--a-object", default=None)
    p.add_argument("--b", required=True)
    p.add_argument("--b-object", default=None)
    return p.parse_args(args)


def load(path, want):
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    if os.path.splitext(path)[1].lower() == ".blend":
        bpy.ops.wm.open_mainfile(filepath=path)
    else:
        bpy.ops.import_scene.fbx(filepath=path)
    obj = bpy.data.objects.get(want) if want else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH" and o.data.uv_layers), None)
    return obj


def ratios(obj):
    """UV area divided by 3D area, per triangle - the stretch factor of the texture on that face."""
    me = obj.data
    uv = me.uv_layers.active
    if uv is None:
        return None
    # `calc_loop_triangles()` fills a collection and returns None; the triangles are read from
    # `loop_triangles` afterwards.
    me.calc_loop_triangles()
    out = []
    for t in me.loop_triangles:
        i0, i1, i2 = t.vertices
        u0 = uv.data[t.loops[0]].uv
        u1 = uv.data[t.loops[1]].uv
        u2 = uv.data[t.loops[2]].uv
        uvd = abs((u1.x - u0.x) * (u2.y - u0.y) - (u2.x - u0.x) * (u1.y - u0.y)) * 0.5
        a = me.vertices[i0].co
        b = me.vertices[i1].co
        c = me.vertices[i2].co
        d3 = ((b - a).cross(c - a)).length * 0.5
        if d3 < 1e-12 or uvd < 1e-12:
            continue
        out.append(uvd / d3)
    return out


def report(label, obj):
    if obj is None:
        log("%s: no mesh with UVs" % label)
        return None
    r = ratios(obj)
    if not r:
        log("%s: no valid triangles" % label)
        return None
    r.sort()
    n = len(r)
    med = r[n // 2]
    # Normalised spread: how far the worst decile sits from the median. A faithful layout stays close
    # to 1; a stretched one has a long tail.
    p10, p90, p99 = r[int(n * 0.10)], r[int(n * 0.90)], r[int(n * 0.99)]
    log("%s '%s'  verts=%d tris=%d" % (label, obj.name, len(obj.data.vertices), n))
    log("    UV/3D area ratio: p10=%.4f  p50=%.4f  p90=%.4f  p99=%.4f"
        % (p10, med, p90, p99))
    log("    spread p90/p10 = %.1fx    tail p99/p50 = %.1fx"
        % (p90 / p10 if p10 else 0, p99 / med if med else 0))
    return med


def main():
    opts = parse_opts()
    log("=== dense source ===")
    a = load(opts.a, opts.a_object)
    med_a = report("dense ", a)

    log("")
    log("=== retopo ===")
    b = load(opts.b, opts.b_object)
    med_b = report("retopo", b)

    if med_a and med_b:
        log("")
        log("median ratio retopo/dense = %.2fx" % (med_b / med_a))
        log("READING: a ratio far from 1 with a long p99 tail means the texture is stretched across the")
        log("         retopo's faces - the UV layout belongs to the dense mesh and the geometry no longer")
        log("         matches it. That spreads dark regions and is a PIPELINE product, not a material one.")
    log("DONE_UVDIST")


main()
