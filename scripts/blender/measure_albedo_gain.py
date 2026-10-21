"""Measure how much darker a bake came out than the source texture, and report the gain to undo it.

WHY THIS EXISTS. Every explanation for the albedo coming out dark has been tested and eliminated:
the projection is not missing (a 400x cage sweep moved p50 by 0.02), the bake harness preserves a
constant colour (0.8 in -> sRGB(0.8) stored), the target's sRGB colour space is the correct one
(Non-Color is 4x worse), and the source material is one texture with nothing multiplying it. What
remains is simply that a textured bake lands at about half the source's brightness, reproducibly.

A number that reproduces is a number that can be corrected. This compares the two populations that must
match - the bake's island texels against the source texture's own texels - and prints the gain that
brings them together, so the correction is calibrated on each asset instead of hard-coded.

It deliberately compares against the source texture the material actually samples (found by walking the
node graph), not a filename guessed from the FBX, because this project's datablock names do not match
their files (Image_0.018 is the bright albedo, Image_3.017 is black).

Usage:
    blender -b --factory-startup --python scripts/blender/measure_albedo_gain.py -- ^
        --blend <baked.blend> --target Nurse --source Nurse_source --atlas <baked basecolor png>
"""
import argparse
import json
import sys

import bpy


def log(m):
    print("[gain] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="measure_albedo_gain")
    p.add_argument("--blend", required=True)
    p.add_argument("--target", default="Nurse")
    p.add_argument("--source", default="Nurse_source")
    p.add_argument("--atlas", required=True, help="the baked basecolour PNG to measure")
    p.add_argument("--report", default=None)
    return p.parse_args(args)


def percentiles(vals):
    vals = sorted(vals)
    n = len(vals)
    return (vals[int(n * 0.05)], vals[n // 2], vals[int(n * 0.95)], sum(vals) / n)


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    source = bpy.data.objects.get(opts.source)
    if source is None:
        raise SystemExit("source object %r not found" % opts.source)
    src_mat = next((m for m in source.data.materials if m and m.use_nodes), None)
    bsdf = next((n for n in src_mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is None or not bsdf.inputs["Base Color"].is_linked:
        raise SystemExit("source Base Color is not linked to an image")
    src_img = bsdf.inputs["Base Color"].links[0].from_node.image
    log("source material '%s' samples '%s'" % (src_mat.name, src_img.name))

    # The two images must be compared over the SAME population. The baked atlas is more than half
    # empty black background by construction, so a whole-image mean says more about coverage than
    # about colour - measured, that gave a gain of 4.56 against a true ratio of about 1.95. The mask is
    # therefore the bake's own island texels, and the source image is sampled over its whole area
    # because that is what the bake draws from.
    #
    # Both are read LITERALLY (Non-Color). Comparing one image through its colour space and the other
    # literally is what made the earlier numbers disagree with each other.
    def literal_pixels(img):
        """Raw stored values, whatever the image's colour space says.

        A PACKED image cannot be reloaded from disk - `reload()` needs a file - and changing its colour
        space leaves its pixel buffer EMPTY until something pulls on it. Both were measured here: the
        first attempt came back with a zero-length list and the percentile call then threw
        IndexError, which reads like a broken measurement rather than an unloaded image.

        So the buffer is populated FIRST (reading `.pixels` at the image's own colour space forces the
        load), and only then is the colour space swapped.
        """
        cs = img.colorspace_settings.name
        try:
            _ = img.pixels[0]          # force the buffer to exist
        except Exception as exc:  # noqa: BLE001
            log("  note: '%s' has no readable pixels (%s)" % (img.name, type(exc).__name__))
            return []
        img.colorspace_settings.name = "Non-Color"
        try:
            img.reload()
        except Exception:  # noqa: BLE001
            pass
        _ = img.pixels[0]              # force it again under the new colour space
        px = list(img.pixels)
        img.colorspace_settings.name = cs
        try:
            img.reload()
        except Exception:  # noqa: BLE001
            pass
        return px

    atlas = bpy.data.images.load(opts.atlas)
    a_px = literal_pixels(atlas)
    a_n = atlas.size[0] * atlas.size[1]

    island = []
    for i in range(a_n):
        v = (a_px[i * 4] + a_px[i * 4 + 1] + a_px[i * 4 + 2]) / 3.0
        if v >= 0.01:
            island.append(v)

    s_px = literal_pixels(src_img)
    s_n = src_img.size[0] * src_img.size[1]
    stride = max(1, s_n // 40000)
    source_vals = [(s_px[i * 4] + s_px[i * 4 + 1] + s_px[i * 4 + 2]) / 3.0
                   for i in range(0, s_n, stride)]

    if not island:
        raise SystemExit("baked atlas has no non-black texels; nothing to measure")

    a = percentiles(island)
    s = percentiles(source_vals)
    log("baked atlas   '%s'" % opts.atlas)
    log("    island texels %d / %d (%.1f%%)  p05=%.4f p50=%.4f p95=%.4f mean=%.4f"
        % (len(island), a_n, 100.0 * len(island) / a_n, a[0], a[1], a[2], a[3]))
    log("source image  '%s'  p05=%.4f p50=%.4f p95=%.4f mean=%.4f"
        % (src_img.name, s[0], s[1], s[2], s[3]))

    if s[1] <= 0 or s[3] <= 0:
        raise SystemExit("source image is black; cannot derive a gain")
    gain = s[3] / a[3]
    log("")
    log("brightness ratio atlas/source: p50=%.3f  mean=%.3f"
        % (a[1] / s[1], a[3] / s[3]))
    log("gain to apply to the atlas    : %.4f" % gain)
    if opts.report:
        with open(opts.report, "w", encoding="utf-8") as fh:
            json.dump({"atlas": opts.atlas, "source_image": src_img.name,
                       "atlas_p50": a[1], "atlas_mean": a[3],
                       "source_p50": s[1], "source_mean": s[3],
                       "gain": round(gain, 5)}, fh, indent=2)
        log("report: %s" % opts.report)
    log("DONE_GAIN")


main()
