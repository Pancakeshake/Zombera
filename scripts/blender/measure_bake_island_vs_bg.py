"""Bake the albedo, then split the result into island texels and background and measure each.

The shipped atlas is visibly darker than the source texture, and the render proves it (same geometry,
same light: mean 45.8 against 69.4). The background texels are black by construction - `use_clear=True`
wipes them and the bake only writes where it has UV coverage - so a whole-image mean mixes the two
populations and cannot say whether the ISLAND texels are also too dark.

This separates them: bake once with the pipeline's own settings, then classify each texel as island or
background by whether it received a non-black value, and report both populations. If the island texels
match the source texture, the darkening is entirely background bleed and padding is the whole fix. If
they do not, the bake itself is storing dark values and the problem is upstream of padding.

Usage:
    blender -b --factory-startup --python scripts/blender/measure_bake_island_vs_bg.py -- ^
        --blend <Nurse_baked.blend> --target Nurse --source Nurse_source --out <png>
"""
import argparse
import sys

import bpy


def log(m):
    print("[split] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="measure_bake_island_vs_bg")
    p.add_argument("--blend", required=True)
    p.add_argument("--target", default="Nurse")
    p.add_argument("--source", default="Nurse_source")
    p.add_argument("--res", type=int, default=1024)
    p.add_argument("--out", default=None)
    p.add_argument("--constant", type=float, default=None,
                   help="instead of the source material, give the source object a constant Base Color "
                        "of this value, to separate 'the transfer halves colours' from 'this material "
                        "is dark'")
    p.add_argument("--bake-colorspace", default="sRGB",
                   help="colour space of the bake TARGET image (pipeline uses sRGB)")
    return p.parse_args(args)


def percentiles(vals):
    vals = sorted(vals)
    n = len(vals)
    if not n:
        return None
    return (vals[int(n * 0.05)], vals[n // 2], vals[int(n * 0.95)], sum(vals) / n)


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
    log("source texture '%s'" % src_img.name)

    if opts.constant is not None:
        # Replace the source's material with one whose Base Color is a known constant. The transfer
        # path, the meshes, the cage and the bake call are all unchanged, so if the result comes back
        # at half the constant, the transfer is halving colour and the material is innocent.
        probe_mat = bpy.data.materials.new("const_probe")
        probe_mat.use_nodes = True
        pbsdf = next(n for n in probe_mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
        pbsdf.inputs["Base Color"].default_value = (opts.constant, opts.constant, opts.constant, 1.0)
        pbsdf.inputs["Metallic"].default_value = 0.0
        pbsdf.inputs["Roughness"].default_value = 0.5
        source.data.materials.clear()
        source.data.materials.append(probe_mat)
        log("SOURCE MATERIAL REPLACED with constant Base Color = %.3f" % opts.constant)

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False

    res = opts.res
    bake_img = bpy.data.images.new("split_bake", width=res, height=res, alpha=False)
    bake_img.colorspace_settings.name = opts.bake_colorspace
    log("bake target colours '%s'" % opts.bake_colorspace)
    bmat = bpy.data.materials.new("split_bake_mat")
    bmat.use_nodes = True
    nt = bmat.node_tree
    tn = nt.nodes.new("ShaderNodeTexImage")
    tn.image = bake_img
    nt.nodes.active = tn

    target.data.materials.clear()
    target.data.materials.append(bmat)

    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    source.select_set(True)
    bpy.context.view_layer.objects.active = target

    # Exactly the pipeline's albedo call.
    bpy.ops.object.bake(type="DIFFUSE", use_selected_to_active=True,
                        cage_extrusion=max(target.dimensions) * 0.02, use_clear=True, margin=16,
                        pass_filter={"COLOR"})
    log("bake done at %dx%d" % (res, res))

    if opts.out:
        bake_img.filepath_raw = opts.out
        bake_img.file_format = "PNG"
        bake_img.save()
        bake_img = bpy.data.images.load(opts.out)
        log("wrote %s" % opts.out)

    px = list(bake_img.pixels)
    n = res * res
    island, background = [], []
    for i in range(n):
        v = (px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0
        (background if v < 0.01 else island).append(v)

    a = percentiles(island)
    b = percentiles(background)
    log("ISLAND texels     : %7d (%.1f%%)  p05=%.4f p50=%.4f p95=%.4f mean=%.4f"
        % (len(island), 100.0 * len(island) / n, a[0], a[1], a[2], a[3]) if a else "no island texels")
    if b:
        log("BACKGROUND texels : %7d (%.1f%%)  p05=%.4f p50=%.4f p95=%.4f mean=%.4f"
            % (len(background), 100.0 * len(background) / n, b[0], b[1], b[2], b[3]))
    log("")
    log("source texture for reference:")
    if opts.constant is not None:
        # The source material was replaced, so the reference is the constant itself.
        log("  (replaced by constant)  p05=%.4f p50=%.4f p95=%.4f mean=%.4f"
            % (opts.constant, opts.constant, opts.constant, opts.constant))
        s = (opts.constant, opts.constant, opts.constant, opts.constant)
    else:
        sp = list(src_img.pixels)
        sn = src_img.size[0] * src_img.size[1]
        stride = max(1, sn // 30000)
        sv = [(sp[i * 4] + sp[i * 4 + 1] + sp[i * 4 + 2]) / 3.0 for i in range(0, sn, stride)]
        s = percentiles(sv)
        log("                    p05=%.4f p50=%.4f p95=%.4f mean=%.4f" % (s[0], s[1], s[2], s[3]))
    log("")
    if a:
        log("island-vs-source ratio: p50=%.3f  mean=%.3f"
            % (a[1] / s[1] if s[1] else 0, a[3] / s[3] if s[3] else 0))
        log("READ: ~1.0 means the bake stores the island colour correctly and the darkness is")
        log("      background bleed alone; much less than 1.0 means the bake itself is dark.")
    log("DONE_SPLIT")


main()
