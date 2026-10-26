"""Pad (dilate) the baked textures so the empty atlas background cannot bleed into the model.

THE PROBLEM, measured. The baked UV atlas is only 27.7% covered - 72.3% is background, which the bake
leaves black:

    atlas coverage: 72671 / 262144 texels = 27.7%
    baked basecolor  lum p05=0.000  p50=0.000  p95=0.424
    source basecolor lum p05=0.184  p50=0.510  p95=0.843

A coarse retopo mesh has few, small UV islands, so most of the atlas is empty. Bilinear filtering and
mipmapping then average that black background into the islands, darkening and mottling the model - worst
at island borders, and worse the further the camera is. That is the "weird dark patches".

THE REACH IS THE THING THAT MATTERS, and it used to be a guess. This script's fill was capped at
`passes * 8` texels with nothing checking that against the atlas, and the pipeline ran `--passes 24`
= 192 texels while this atlas's empty texels sit up to **405** texels from the nearest island
(p50 = 82, p90 = 230, p100 = 405). So ~10% of the basecolour shipped pure black:

    --passes 16  reach 128  ->  19.4% of the atlas left black
    --passes 24  reach 192  ->   9.8%   <- what shipped, and what made the model render ~2x dark
    --passes 64  reach 512  ->   0.0%

The fill reported success the whole time, because "the padding ran" was never the same claim as "nothing
is left black". The reach is now **measured** (`required_reach`) and the run refuses a value that is too
small rather than quietly under-filling.

THE FIX is padding: extend each island's edge colours outward into the surrounding empty texels, so the
filter has plausible colour to sample instead of black. Padding must cover at least half the filter
footprint; a few texels is enough for mip 0-1, more for coarser mips - but on a sparse atlas, "a few" is
hundreds, which is why guessing the budget fails.

Implementation is a jump-flood style flood fill: each empty texel copies the colour of the nearest
filled texel, found by a multi-source BFS over the whole image. (Repeated averaging was tried first and
decays in brightness with distance - see the note in `dilate_image`.)

Usage: blender -b --factory-startup --python pad_baked_textures.py -- ^
    --mesh <baked.blend> --output <padded.blend> [--object Nurse] [--reach 512] [--repack]
"""
import argparse
import os
import sys

import bpy
import numpy as np

STATE = {"report": {}}


def log(m):
    print("[pad] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="pad_baked_textures")
    p.add_argument("--mesh", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--object", default="Nurse")
    p.add_argument("--source-object", dest="source_object", default=None,
                   help="the pre-bake source object whose textures must NOT be padded (default: "
                        "'<object>_source', which is what stage 1's --keep-source writes)")
    p.add_argument("--reach", type=int, default=512,
                   help="how far padding may travel, in texels (default 512). The reach the atlas "
                        "actually needs is measured and this value is refused if it is too small")
    p.add_argument("--allow-partial-pad", dest="allow_partial_pad", action="store_true",
                   help="accept a reach smaller than the atlas needs, leaving some background black")
    p.add_argument("--gain", type=float, default=1.0,
                   help="multiply island texels by this before padding (from measure_albedo_gain.py); "
                        "1.0 leaves the colours untouched")
    p.add_argument("--gain-image", dest="gain_image", default=None,
                   help="apply the gain to this image only, by name substring (default: all except "
                        "normal maps, whose values are vectors and must not be scaled)")
    p.add_argument("--repack", action="store_true",
                   help="also re-unwrap with a tighter island margin to raise coverage")
    p.add_argument("--margin", type=float, default=0.002)
    p.add_argument("--padded-dir", dest="padded_dir", default=None,
                   help="where to write the padded PNGs (default: <output dir>/padded_textures)")
    return p.parse_args(args)


def coverage_grid(obj, w, h):
    """Which texels this object's UV islands cover, at w x h.

    ONE rasteriser for both the logged coverage percentage and the background mask (see
    make_filled_mask): the same measurement at two resolutions was two formulas that could disagree,
    and the mask's resolution is the one that actually decides what gets padded.
    """
    uv = obj.data.uv_layers.active
    if uv is None:
        return None
    grid = bytearray(w * h)
    for poly in obj.data.polygons:
        loop = [uv.data[li].uv for li in poly.loop_indices]
        xs = [p[0] * w for p in loop]
        ys = [p[1] * h for p in loop]
        x0, x1 = max(0, int(min(xs))), min(w - 1, int(max(xs)) + 1)
        y0, y1 = max(0, int(min(ys))), min(h - 1, int(max(ys)) + 1)
        for gy in range(y0, y1 + 1):
            py = gy + 0.5
            for gx in range(x0, x1 + 1):
                px = gx + 0.5
                if point_in_poly(px / w, py / h, loop):
                    grid[gy * w + gx] = 1
    return grid


def coverage(obj, res=256):
    """Fraction of the UV atlas the mesh's islands occupy (diagnostic only - nothing gates on it)."""
    grid = coverage_grid(obj, res, res)
    if grid is None:
        return 0.0
    return sum(grid) / float(res * res)


def point_in_poly(x, y, poly):
    inside = False
    n = len(poly)
    for i in range(n):
        x0, y0 = poly[i]
        x1, y1 = poly[(i + 1) % n]
        if (y0 > y) != (y1 > y):
            xin = (x1 - x0) * (y - y0) / ((y1 - y0) or 1e-12) + x0
            if x < xin:
                inside = not inside
    return inside


def make_filled_mask(img, covered=None):
    """Which texels carry useful colour, and which are empty and need padding.

    `covered` is the UV coverage mask at this image's own resolution (see coverage_grid). Where it is
    given, a texel INSIDE an island counts as filled whatever its colour: the bake's black background
    and an authored black texel are the same three floats, so the luminance test below used to repaint
    every black strap, patch and eye from a neighbour (`px[j*channels] = px[i*channels]`) and to skip it
    in `apply_gain_to_islands`, which brightened everything around it. A texel no island covers is
    background whether it is transparent, black, or the flat normal, so the rules are unchanged there.
    """
    w, h = img.size
    px = list(img.pixels)
    channels = 4
    n = w * h

    # "Empty" means the texel carries no useful colour. The bake leaves unused texels as either fully
    # transparent, pure black (basecolor/roughness/emission), or FLAT NORMAL (0.5, 0.5, 1.0) for a normal
    # map. Missing the flat-normal case is why the first run padded the other three channels by ~360k
    # texels each and the normal map by exactly zero.
    filled = bytearray(n)
    for i in range(n):
        r = px[i * channels]
        g = px[i * channels + 1]
        b = px[i * channels + 2]
        a = px[i * channels + 3]
        if covered is not None:
            # Only the ALPHA test survives inside an island: a texel the bake left transparent is still
            # padding geometry, not a black BFS source.
            filled[i] = 1 if (covered[i] and a > 0.004) else 0
            continue
        if a <= 0.004:
            filled[i] = 0
            continue
        is_black = (r + g + b) <= 0.004
        is_flat_normal = abs(r - 0.5) < 0.02 and abs(g - 0.5) < 0.02 and abs(b - 1.0) < 0.02
        filled[i] = 0 if (is_black or is_flat_normal) else 1
    return filled


def required_reach(filled, w, h):
    """How far the fill must travel to reach the LAST empty texel.

    MEASURED, and the reason this function exists: the fill used to be capped at `passes * 8` texels
    with no measurement of whether that was far enough. At the pipeline's `--passes 24` the reach was
    192 texels, but this atlas's empty texels sit up to 405 texels from the nearest island (p90 = 230),
    so ~10% of the basecolour stayed pure black and every mip level kept averaging it into the islands.
    The padding reported success and the model still rendered ~2x dark.

    A cap that is not checked against the data is not a budget, it is a silent failure.
    """
    from collections import deque

    n = w * h
    dist = [-1] * n
    queue = deque()
    for i in range(n):
        if filled[i]:
            dist[i] = 0
            queue.append(i)

    while queue:
        i = queue.popleft()
        d = dist[i]
        y, x = divmod(i, w)
        for dx, dy in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            nx, ny = x + dx, y + dy
            if not (0 <= nx < w and 0 <= ny < h):
                continue
            j = ny * w + nx
            if dist[j] == -1:
                dist[j] = d + 1
                queue.append(j)

    unreached = [i for i in range(n) if not filled[i] and dist[i] == -1]
    if unreached:
        return None
    return max((dist[i] for i in range(n) if not filled[i]), default=0)


def apply_gain_to_islands(img, gain, filled):
    """Multiply the island texels by `gain`, in place, before anything is padded outward.

    Order matters: the flood fill copies the nearest island texel's colour, so brightening first means
    the padded background inherits the corrected brightness too. Doing it afterwards would leave the
    padding at the old value and put a dark halo around every island.

    The gain is measured by `measure_albedo_gain.py`, not guessed: this pipeline's textured bakes land at
    about half the source texture's brightness, reproducibly, and no colour-space setting accounts for
    it (see that script's header for what has been ruled out).
    """
    if abs(gain - 1.0) < 1e-4:
        return 0
    w, h = img.size
    px = list(img.pixels)
    channels = 4
    changed = 0
    for i in range(w * h):
        if not filled[i]:
            continue
        for c in range(3):
            px[i * channels + c] = min(1.0, px[i * channels + c] * gain)
        changed += 1
    img.pixels = px
    img.update()
    return changed


def dilate_image(img, max_dist, gain=1.0, covered=None):
    """Pad an image outward, copying each empty texel the colour of the NEAREST island texel."""
    w, h = img.size
    if w == 0 or h == 0:
        return 0
    px = list(img.pixels)
    channels = 4
    n = w * h

    filled = make_filled_mask(img, covered)
    start_filled = sum(filled)

    if abs(gain - 1.0) >= 1e-4:
        apply_gain_to_islands(img, gain, filled)
        px = list(img.pixels)

    # Nearest-colour flood fill (a BFS from every filled texel at once), NOT repeated averaging.
    #
    # MEASURED: averaging is what produced a padding that was still too dark. Each ring took the mean of
    # already-averaged neighbours, so brightness decayed with distance - after 24 passes the padded
    # basecolor still measured lum p05=0.000. A coarse mesh's islands sit far apart, so most padded texels
    # are many rings out and the decay is worst exactly where it matters.
    #
    # A multi-source BFS copies each empty texel the colour of the NEAREST filled texel, so the padding
    # keeps the island's own brightness at any distance and costs one pass rather than `passes`.
    #
    # `max_dist` is measured by the caller (see required_reach) rather than derived from a pass count:
    # a cap the caller cannot check against the data is what let ~10% of this atlas stay black.
    from collections import deque

    queue = deque()
    dist = [-1] * n
    for i in range(n):
        if filled[i]:
            dist[i] = 0
            queue.append(i)

    filled_count = start_filled
    while queue:
        i = queue.popleft()
        d = dist[i]
        if d >= max_dist:
            continue
        y, x = divmod(i, w)
        for dx, dy in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            nx, ny = x + dx, y + dy
            if not (0 <= nx < w and 0 <= ny < h):
                continue
            j = ny * w + nx
            if dist[j] != -1:
                continue
            # take the source texel's colour
            px[j * channels] = px[i * channels]
            px[j * channels + 1] = px[i * channels + 1]
            px[j * channels + 2] = px[i * channels + 2]
            px[j * channels + 3] = 1.0
            dist[j] = d + 1
            filled_count += 1
            queue.append(j)

    img.pixels = px
    img.update()
    return filled_count - start_filled


def lum_percentiles(img):
    """p05/p50/p95 of a strided luminance sample of `img`, so a reloaded file can be compared by number."""
    n = img.size[0] * img.size[1]
    stride = max(1, n // 20000)
    buf = np.empty(n * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    lum = sorted(buf.reshape(-1, 4)[::stride, :3].sum(axis=1) / 3.0)
    return (float(lum[int(len(lum) * 0.05)]), float(lum[int(len(lum) * 0.50)]), float(lum[int(len(lum) * 0.95)]))


def run(opts):
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.mesh)
    obj = bpy.data.objects.get(opts.object)
    if obj is None:
        raise SystemExit("object %r not found" % opts.object)

    cov_before = coverage(obj)
    log("coverage before: %.1f%%  (uncovered %.1f%%)"
        % (100 * cov_before, 100 * (1 - cov_before)))
    rep["coverage_before"] = round(cov_before, 4)

    if opts.repack:
        # A tighter island margin packs the same islands into less space. A coarse mesh cannot reach high
        # coverage, but every point gained is background that can no longer bleed in.
        for o in bpy.context.view_layer.objects:
            o.select_set(False)
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        try:
            bpy.ops.uv.smart_project(angle_limit=1.15, island_margin=opts.margin)
            cov_after = coverage(obj)
            log("re-packed with island_margin=%.4f -> coverage %.1f%%"
                % (opts.margin, 100 * cov_after))
            rep["coverage_after_repack"] = round(cov_after, 4)
        except Exception as exc:  # noqa: BLE001
            log("re-pack failed (%s) - keeping the existing layout" % exc)

    # Which images are the baked channels?
    #
    # This used to match on the names this pipeline writes ("Nurse_", "Material_"), which is a guess that
    # fails silently on a different character: measured on the SWAT, the only images in the file whose
    # names matched were the ORIGINAL packed source textures, so the step padded a packed 2048 atlas by
    # 1,842 texels and reported success while the real bake was never touched.
    #
    # The rule is now: **what the target's material samples, minus what the source's material samples.**
    # That is the definition of a bake result, and unlike the packed-state test it does not depend on how
    # a downstream stage happens to have stored the image.
    #
    # WHY THE PACKED-STATE TEST WAS WRONG. It read "not img.packed_file" as "is a bake", on the reasoning
    # that a packed image is an input from the source asset. But stage 2 PACKS ITS OWN OUTPUTS - measured,
    # `2-bake.log` reports `PACKED 'Nurse_basecolor_2048.png'` and three siblings - so every bake is packed
    # by the time this stage opens the file. The Nurse only got through because the name-matching fallback
    # happened to find them first; the Fire_Axe failed outright with "no baked images found to pad", and on
    # a fresh object the pipeline's `Test-Path padded_textures` guard would NOT have caught it either,
    # because stale PNGs from the previous character stay in that directory.
    obj = bpy.data.objects.get(opts.object)
    if obj is None:
        raise SystemExit("object %r not found" % opts.object)

    material_images = []
    for mat in obj.data.materials:
        if mat is None or not mat.use_nodes:
            continue
        for node in mat.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image is not None:
                material_images.append(node.image)

    # Textures belonging to the pre-bake source are INPUTS, never bake results.
    source_name = opts.source_object or ("%s_source" % opts.object)
    source_images = set()
    source_obj = bpy.data.objects.get(source_name)
    if source_obj is not None:
        for mat in source_obj.data.materials:
            if mat is None or not mat.use_nodes:
                continue
            for node in mat.node_tree.nodes:
                if node.type == "TEX_IMAGE" and node.image is not None:
                    source_images.add(node.image.name)
        log("source object %r contributes %d texture(s) to exclude"
            % (source_name, len(source_images)))
    else:
        log("no source object %r in this file - cannot exclude source textures by ownership"
            % source_name)

    targets = [img for img in material_images
               if img.size[0] > 0 and img.name not in source_images]
    # De-duplicate while keeping order.
    seen = set()
    unique = []
    for img in targets:
        if img.name in seen:
            continue
        seen.add(img.name)
        unique.append(img)
    targets = unique

    if not targets:
        # Fall back to the old name rule, but say so rather than padding an input by accident.
        log("no usable images on '%s' material - falling back to name matching" % obj.name)
        targets = [img for img in bpy.data.images
                   if img.users and img.size[0] > 0 and img.name not in source_images
                   and img.name.startswith(("Nurse_", "Material_", opts.object))]
    if not targets:
        raise SystemExit("no baked images found to pad")
    log("padding targets: %s" % [(i.name, "packed" if i.packed_file else "on disk") for i in targets])

    # Padded pixels only exist in memory until they are WRITTEN. The first run modified img.pixels, then
    # pack_all failed (the bake's source paths - C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\textures\packed\... - no longer exist), so
    # nothing was persisted: re-measuring read the original black-atlas files back and reported identical
    # statistics. Every padded image is therefore saved to its own file here, and the image is repointed
    # at that file, so the padded version is the one the .blend references.
    out_dir = opts.padded_dir or os.path.join(os.path.dirname(os.path.abspath(opts.output)),
                                              "padded_textures")
    os.makedirs(out_dir, exist_ok=True)

    # Measure the reach this atlas actually needs before filling, and refuse to silently under-fill.
    #
    # The budget is driven by the BASECOLOUR atlas, because that is the one whose black background is
    # visible: it sets the diffuse albedo, and bilinear/mip filtering blends that black straight into the
    # islands. The other channels share the same island layout, so the same reach covers them.
    #
    # Deliberately NOT the max across channels: the emission map is black over 99% of the atlas by
    # design (this character barely glows), so its "empty" region is the whole sheet and it demanded a
    # 614-texel reach - 50% more work to make an already-black texture blacker, on a map whose
    # _EMISSION keyword is off in the material. Padding it to the basecolour's reach is enough.
    reach_by_image = {}
    paddable = []
    # The UV coverage mask is what separates an authored black texel from the bake's black background
    # (see make_filled_mask). It is rasterised ONCE per image size and shared by every channel, because
    # the channels share the island layout and rasterising a 2048² atlas is the expensive half of the mask.
    covered_by_size = {}
    for img in targets:
        size = (img.size[0], img.size[1])
        if size not in covered_by_size:
            covered_by_size[size] = coverage_grid(obj, size[0], size[1])
        mask = make_filled_mask(img, covered_by_size[size])
        filled = sum(mask)
        # A CHANNEL WITH NO ISLANDS HAS NOTHING TO PAD, AND THAT IS NOT AN ERROR.
        #
        # A fully black emission map is the normal state of a non-emissive asset - the Frying_Pan does not
        # glow - and `required_reach` correctly reports that it cannot reach an empty region that has no
        # island to grow from. Treating that as fatal aborted the whole stage for one channel, on an asset
        # whose other three channels were fine: measured, `padding cannot reach part of
        # Frying_Pan_emission_1024.png - the empty region is disconnected from every island`, and no
        # `_padded.blend` was written at all. Skipping the channel is both correct and what the material
        # does anyway, since its `_EMISSION` keyword is off.
        if filled == 0:
            log("  %-34s NO ISLANDS (fully empty) - nothing to pad, skipping" % img.name)
            continue
        req = required_reach(mask, img.size[0], img.size[1])
        if req is None:
            raise SystemExit("padding cannot reach part of %s - the empty region is disconnected "
                             "from every island" % img.name)
        reach_by_image[img.name] = req
        paddable.append(img)
        log("  %-34s islands %.1f%%  empty-reach needed %d texels"
            % (img.name, 100.0 * filled / float(img.size[0] * img.size[1]), req))

    if not paddable:
        raise SystemExit("every baked channel is fully empty - there is nothing to pad")
    targets = paddable

    driver = next((i for i in targets if "basecolor" in i.name.lower()), targets[0])
    needed = reach_by_image[driver.name]
    log("reach requirement taken from %s" % driver.name)

    requested = opts.reach
    if requested < needed and not opts.allow_partial_pad:
        raise SystemExit(
            "padding reach too small: --reach %d but this atlas needs %d texels (%d%% of the "
            "background would stay black, which filtering then averages into the islands). "
            "Re-run with --reach %d, or pass --allow-partial-pad to accept it."
            % (requested, needed, 100 * (needed - requested) // max(1, needed), needed))

    effective = max(requested, needed)
    log("padding %d images, reach %d texels (requested %d, needed %d)"
        % (len(targets), effective, requested, needed))
    rep["reach_needed"] = needed
    rep["reach_used"] = effective
    rep["reach_by_image"] = reach_by_image

    padded = {}
    saved = {}
    start_lum = {}
    padded_lum = {}
    for img in targets:
        # A normal map stores a direction, not a colour: scaling it by a brightness gain would tilt
        # every normal. Only the colour channels get the gain.
        lower = img.name.lower()
        is_normal = "normal" in lower
        img_gain = 1.0 if is_normal else opts.gain
        if opts.gain_image:
            img_gain = opts.gain if opts.gain_image.lower() in lower else 1.0
        if abs(img_gain - 1.0) >= 1e-4:
            log("  %-34s applying brightness gain x%.4f" % (img.name, img_gain))
        start_lum[img.name] = lum_percentiles(img)
        added = dilate_image(img, effective, img_gain, covered_by_size[(img.size[0], img.size[1])])
        padded[img.name] = added
        # What this file must measure if the DILATED pixels are the ones that were written. A PNG is
        # 8-bit, so a gain-scaled value quantises by up to ~1/255; the on-disk check allows for that.
        padded_lum[img.name] = lum_percentiles(img)
        stem = img.name if img.name.lower().endswith(".png") else "%s.png" % img.name
        path = os.path.join(out_dir, stem)
        try:
            # UNPACK BEFORE SAVING, or the padded pixels are not the ones that survive.
            #
            # Stage 2 packs its bake outputs, so these images arrive here PACKED. With a packed buffer in
            # place, `save()` writes to disk but the following `reload()` keeps the EXISTING packed buffer
            # rather than re-reading the file - and the `pack_all()` at the end of this stage then re-packs
            # from that stale buffer. The failure is invisible: the PNG on disk verifies as padded while the
            # .blend still carries the unpadded atlas. Measured before this fix, on this exact swap in
            # `rig_with_padded.py`: the log said "swapped 4 channels" and the shipped file still measured
            # `p50=0.0000 black=0.580` - the unpadded values - against `p50=0.2340 black=0.110` on disk.
            #
            # `unpack(method="REMOVE")` drops the packed buffer, so `save()` persists the dilated pixels and
            # `reload()` genuinely re-reads them. `pack_all()` below then re-packs the correct data.
            if img.packed_file:
                img.unpack(method="REMOVE")
            img.filepath_raw = path
            img.file_format = "PNG"
            img.save()
            img.filepath = path
            img.reload()
            saved[img.name] = path
            log("  %-34s +%d texels  -> %s" % (img.name, added, path))
        except Exception as exc:  # noqa: BLE001
            log("  %-34s +%d texels  SAVE FAILED: %s" % (img.name, added, exc))
    rep["padded"] = padded
    rep["saved"] = saved
    if not saved:
        raise SystemExit("no padded image could be written - nothing would change")
    missing = [img.name for img in targets if img.name not in saved]
    if missing:
        raise SystemExit("padded pixels were not written for %s - that channel would ship the "
                         "unpadded atlas" % ", ".join(missing))

    # Verify on disk, so "padded" is a measured claim rather than an in-memory one.
    #
    # EVERY saved channel, not `list(saved.items())[:1]`: a per-image `save()` failure is caught above
    # and skipped, so the old loop verified one image while three of four channels could keep bytes that
    # were never padded, and `rep["verify"]` described whichever image was written first. A channel is
    # stale when the FILE still measures what that channel measured BEFORE padding, while the dilation
    # moved its percentiles in memory. That guard is what makes the check usable on all four channels: a
    # nearly black emission map and a normal map whose background and islands are both near flat move
    # their p05/p50 by less than the tolerance, so "unchanged" is only a failure where the padding was
    # observable to begin with. The driver (basecolour) is verified LAST so the two callers that read the
    # last VERIFY line from the log still get the basecolour rather than an arbitrary channel.
    rep["verify"] = {}
    wrong = []
    for name in sorted(saved, key=lambda n: n == driver.name):
        p05, p50, p95 = lum_percentiles(bpy.data.images.load(saved[name]))
        log("  VERIFY %s on disk: lum p05=%.3f p50=%.3f p95=%.3f" % (name, p05, p50, p95))
        rep["verify"][name] = {"p05": round(p05, 4), "p50": round(p50, 4)}
        start = start_lum[name]
        want = padded_lum[name]
        moved = abs(want[0] - start[0]) > 0.02 or abs(want[1] - start[1]) > 0.02
        stale = abs(p05 - start[0]) <= 0.02 and abs(p50 - start[1]) <= 0.02
        if moved and stale:
            wrong.append("%s (p50 %.3f on disk, still the %.3f measured before padding)"
                         % (name, p50, start[1]))
    if wrong:
        raise SystemExit("padded pixels did not reach disk for %s - the .blend would reference the "
                         "unpadded atlas" % ", ".join(wrong))

    # Pack them into the .blend so the result is self-contained, as the bake step does.
    try:
        bpy.ops.file.pack_all()
        log("packed images into the .blend")
    except Exception as exc:  # noqa: BLE001
        log("pack_all failed: %s" % exc)

    if os.path.dirname(opts.output):
        os.makedirs(os.path.dirname(os.path.abspath(opts.output)), exist_ok=True)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("SAVED %s" % opts.output)
    rep["ok"] = True
    log("DONE_PAD")


def main():
    import json
    opts = parse_opts()
    run(opts)
    path = os.path.splitext(opts.output)[0] + ".pad.json"
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(STATE["report"], fh, indent=2)
    log("report: %s" % path)


main()
