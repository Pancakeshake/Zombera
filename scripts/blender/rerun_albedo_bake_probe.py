"""Re-run the albedo bake on the REAL meshes with instrumented readback, to find where the value changes.

Every synthetic check has come back clean - the harness bakes a known colour faithfully, both target
colour spaces round-trip, the source material's Base Color is one bright texture with nothing
multiplying it - yet the shipped atlas measures roughly half the source's brightness. That combination
means the discrepancy lives in the real bake, so this reproduces it on the real objects and reads the
result back twice: once through the image's own colour space (what a renderer sees) and once literally
(what the bytes say).

Usage:
    blender -b --factory-startup --python scripts/blender/rerun_albedo_bake_probe.py -- ^
        --blend <Nurse_baked.blend> --target Nurse --source Nurse_source [--out <png>]
"""
import argparse
import os
import sys

import bpy


def log(m):
    print("[probe] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="rerun_albedo_bake_probe")
    p.add_argument("--blend", required=True)
    p.add_argument("--target", default="Nurse")
    p.add_argument("--source", default="Nurse_source")
    p.add_argument("--res", type=int, default=1024)
    p.add_argument("--out", default=None)
    p.add_argument("--cage", type=float, default=None,
                   help="cage extrusion as a fraction of the target's largest dimension "
                        "(default: replicate the pipeline's 0.02)")
    p.add_argument("--sweep", action="store_true",
                   help="sweep several cage distances and report the baked coverage of each")
    return p.parse_args(args)


def report_image(img, label):
    """Mean luma two ways: as the renderer reads it, and as the raw stored bytes."""
    own_cs = img.colorspace_settings.name
    px = list(img.pixels)
    n = len(px) // 4
    stride = max(1, n // 30000)

    as_read = sorted((px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0 for i in range(0, n, stride))

    img.colorspace_settings.name = "Non-Color"
    img.reload()
    raw_px = list(img.pixels)
    raw = sorted((raw_px[i * 4] + raw_px[i * 4 + 1] + raw_px[i * 4 + 2]) / 3.0
                 for i in range(0, n, stride))
    img.colorspace_settings.name = own_cs
    img.reload()

    k = len(as_read)
    log("%-34s colorspace=%-9s" % (label, own_cs))
    log("    read through its own space : p05=%.4f p50=%.4f p95=%.4f mean=%.4f"
        % (as_read[int(k * 0.05)], as_read[k // 2], as_read[int(k * 0.95)], sum(as_read) / k))
    log("    read literally (Non-Color) : p05=%.4f p50=%.4f p95=%.4f mean=%.4f"
        % (raw[int(k * 0.05)], raw[k // 2], raw[int(k * 0.95)], sum(raw) / k))
    return sum(raw) / k


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    target = bpy.data.objects.get(opts.target)
    source = bpy.data.objects.get(opts.source)
    if target is None or source is None:
        raise SystemExit("target %r or source %r not found" % (opts.target, opts.source))

    log("target '%s' materials=%s" % (target.name, [m.name for m in target.data.materials if m]))
    log("source '%s' materials=%s" % (source.name, [m.name for m in source.data.materials if m]))

    src_mat = next((m for m in source.data.materials if m and m.use_nodes), None)
    if src_mat is None:
        raise SystemExit("source has no node material")
    bsdf = next((n for n in src_mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    base = bsdf.inputs.get("Base Color") if bsdf else None
    if base is not None and base.is_linked:
        feeder = base.links[0].from_node
        img = getattr(feeder, "image", None)
        log("source Base Color <- %s (type=%s) image=%s"
            % (feeder.name, feeder.type, img.name if img else None))
        if img is not None:
            src_mean = report_image(img, "SOURCE base colour texture")

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False

    bake_img = bpy.data.images.new("probe_basecolor", width=opts.res, height=opts.res, alpha=False)
    bake_img.colorspace_settings.name = "sRGB"
    bake_mat = bpy.data.materials.new("probe_bake_mat")
    bake_mat.use_nodes = True
    nt = bake_mat.node_tree
    tn = nt.nodes.new("ShaderNodeTexImage")
    tn.image = bake_img
    nt.nodes.active = tn

    target.data.materials.clear()
    target.data.materials.append(bake_mat)

    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    source.select_set(True)
    bpy.context.view_layer.objects.active = target

    size_t = max(target.dimensions)
    log("baking target '%s' from source '%s' (vert counts %d / %d, dims %s)"
        % (target.name, source.name, len(target.data.vertices), len(source.data.vertices),
           tuple(round(v, 3) for v in target.dimensions)))

    def bake_once(cage_fraction, report_label):
        bake_img = bpy.data.images.new("probe_%s" % report_label, width=opts.res, height=opts.res,
                                       alpha=False)
        bake_img.colorspace_settings.name = "sRGB"
        tn.image = bake_img
        bpy.ops.object.select_all(action="DESELECT")
        target.select_set(True)
        source.select_set(True)
        bpy.context.view_layer.objects.active = target
        bpy.ops.object.bake(type="DIFFUSE", use_selected_to_active=True,
                            cage_extrusion=size_t * cage_fraction, use_clear=True, margin=16,
                            pass_filter={"COLOR"})
        px = list(bake_img.pixels)
        n = opts.res * opts.res
        stride = max(1, n // 30000)
        vals = sorted((px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0
                      for i in range(0, n, stride))
        k = len(vals)
        dark = sum(1 for v in vals if v < 0.02) / float(k)
        log("  cage=%.3f*maxdim (%.4f m)  p05=%.4f p50=%.4f p95=%.4f mean=%.4f  frac_black<0.02=%.1f%%"
            % (cage_fraction, size_t * cage_fraction, vals[int(k * 0.05)], vals[k // 2],
               vals[int(k * 0.95)], sum(vals) / k, 100 * dark))
        return bake_img, sum(vals) / k, dark

    if opts.sweep:
        log("cage sweep - a cage that starts INSIDE the source makes rays miss it and bake black:")
        for frac in (0.001, 0.005, 0.02, 0.05, 0.1, 0.2, 0.4):
            bake_once(frac, "sweep%03d" % int(frac * 1000))
        log("DONE_PROBE")
        return

    cage_fraction = opts.cage if opts.cage is not None else 0.02
    bake_img, _, _ = bake_once(cage_fraction, "basecolor")
    log("bake done (cage %.3f * maxdim)" % cage_fraction)

    if opts.out:
        bake_img.filepath_raw = opts.out
        bake_img.file_format = "PNG"
        bake_img.save()
        log("wrote %s" % opts.out)
        reloaded = bpy.data.images.load(opts.out)
        report_image(reloaded, "RE-BAKED atlas (from disk)")
    else:
        report_image(bake_img, "RE-BAKED atlas (in memory)")

    log("VERDICT: if the re-baked atlas reads about the same as the source texture through its own")
    log("         colour space, the current pipeline is faithful and the shipped atlas is stale.")
    log("DONE_PROBE")


main()
