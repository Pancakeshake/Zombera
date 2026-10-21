"""Bake the source mesh onto a plane that samples the WHOLE source texture, and compare both ways.

The re-baked atlas measures p50 0.0458 against the source texture's 0.5098 - roughly a ninth, which is
far more than a transfer-function error, so the bake is not simply re-encoding. That leaves two
candidates and this separates them:

  * the PROJECTION - rays leaving the retopo's cage are landing somewhere other than the surface they
    should, so the bake is faithfully recording the wrong texels; or
  * the WRITEBACK - the value read at the hit is stored wrong.

A plane whose UVs span the entire 0..1 space gives a direct read: every point on it projects to some
point on the source, and the plane's own UV then indexes the source texture literally. So the same
coordinates can be read from both sides - the source image as authored, and whatever the bake stored
for the geometry that projects there.

Usage:
    blender -b --factory-startup --python scripts/blender/probe_fulluv_bake.py -- ^
        --blend <Nurse_baked.blend> --target Nurse --source Nurse_source [--out <png>]
"""
import argparse
import sys

import bpy


def log(m):
    print("[fulluv] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="probe_fulluv_bake")
    p.add_argument("--blend", required=True)
    p.add_argument("--target", default="Nurse")
    p.add_argument("--source", default="Nurse_source")
    p.add_argument("--res", type=int, default=256)
    p.add_argument("--out", default=None)
    return p.parse_args(args)


def lum(px, i):
    return (px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    target = bpy.data.objects.get(opts.target)
    source = bpy.data.objects.get(opts.source)
    if target is None or source is None:
        raise SystemExit("target %r or source %r not found" % (opts.target, opts.source))

    src_mat = next((m for m in source.data.materials if m and m.use_nodes), None)
    bsdf = next((n for n in src_mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    src_img = bsdf.inputs["Base Color"].links[0].from_node.image
    log("source texture '%s' %dx%d" % (src_img.name, src_img.size[0], src_img.size[1]))

    res = opts.res

    # A plane spanning the source's bounding box in X/Z, placed in FRONT of it, with UVs covering 0..1.
    lo = [min((source.matrix_world @ v.co)[i] for v in source.data.vertices) for i in range(3)]
    hi = [max((source.matrix_world @ v.co)[i] for v in source.data.vertices) for i in range(3)]
    span_x = hi[0] - lo[0]
    span_z = hi[2] - lo[2]
    log("source world bounds x[%.3f..%.3f] z[%.3f..%.3f]" % (lo[0], hi[0], lo[2], hi[2]))

    bpy.ops.mesh.primitive_plane_add(size=1.0,
                                     location=((lo[0] + hi[0]) / 2, 0.0, (lo[2] + hi[2]) / 2))
    plane = bpy.context.active_object
    plane.name = "fulluv_probe"
    plane.scale = (span_x, span_z, 1.0)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    # The default plane's UVs already span 0..1; the scale is applied to the mesh data.
    log("probe plane dims %s uv layers %s"
        % (tuple(round(v, 3) for v in plane.dimensions), [l.name for l in plane.data.uv_layers]))

    bake_img = bpy.data.images.new("fulluv_bake", width=res, height=res, alpha=False)
    bake_img.colorspace_settings.name = "sRGB"
    bmat = bpy.data.materials.new("fulluv_bake_mat")
    bmat.use_nodes = True
    nt = bmat.node_tree
    tn = nt.nodes.new("ShaderNodeTexImage")
    tn.image = bake_img
    nt.nodes.active = tn
    plane.data.materials.append(bmat)

    bpy.ops.object.select_all(action="DESELECT")
    plane.select_set(True)
    source.select_set(True)
    bpy.context.view_layer.objects.active = plane

    bpy.ops.object.bake(type="DIFFUSE", use_selected_to_active=True, cage_extrusion=0.4,
                        use_clear=True, margin=0, pass_filter={"COLOR"})
    log("bake done")

    if opts.out:
        bake_img.filepath_raw = opts.out
        bake_img.file_format = "PNG"
        bake_img.save()
        bake_img = bpy.data.images.load(opts.out)
        log("wrote %s" % opts.out)

    baked_px = list(bake_img.pixels)

    # The source texture was authored the same way, so read it literally too.
    src_cs = src_img.colorspace_settings.name
    src_img.colorspace_settings.name = "Non-Color"
    src_img.reload()
    src_px = list(src_img.pixels)
    src_img.colorspace_settings.name = src_cs
    src_img.reload()

    w = src_img.size[0]
    ratios = []
    pairs = []
    for gy in range(0, res, 4):
        for gx in range(0, res, 4):
            bi = (gy * res + gx)
            bl = lum(baked_px, bi)
            u = (gx + 0.5) / res
            v = (gy + 0.5) / res
            sx = min(w - 1, int(u * w))
            sy = min(src_img.size[1] - 1, int(v * src_img.size[1]))
            sl = lum(src_px, sy * w + sx)
            if sl < 0.03 or bl < 0.001:
                continue
            ratios.append(bl / sl)
            pairs.append((bl, sl))

    if not ratios:
        log("no comparable samples (background dominates)")
        log("DONE_FULLUV")
        return

    ratios.sort()
    n = len(ratios)
    log("comparable samples=%d" % n)
    log("baked luma mean=%.4f   source luma mean=%.4f"
        % (sum(b for b, _ in pairs) / n, sum(s for _, s in pairs) / n))
    log("ratio baked/source  p05=%.3f  p50=%.3f  p95=%.3f"
        % (ratios[int(n * 0.05)], ratios[n // 2], ratios[int(n * 0.95)]))
    log("READ: p50 ~1.0 means the bake reproduces the source at matching coordinates.")
    log("DONE_FULLUV")


main()
