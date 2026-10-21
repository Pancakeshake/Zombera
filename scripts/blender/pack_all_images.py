"""Pack every external image into the .blend, so the file is self-contained.

WHY. `retexture_from_source.py` points materials at the authored PNGs by path, and those files live in
`artifacts/`. In Master.blend the relative paths happen to resolve because of where the file sits, but a
move, a cleanup of `artifacts/`, or opening the file on another machine leaves every retopo material
sampling nothing - which renders as the white silhouette that has already cost time twice here.

Packing embeds the pixels in the .blend, so the character you can see in one place is the character you
get everywhere. It also makes the file a truthful record of what was built.

Usage:
    blender -b --factory-startup --python scripts/blender/pack_all_images.py -- ^
        --blend <in.blend> --output <out.blend>
"""
import argparse
import sys

import bpy


def log(m):
    print("[pack] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="pack_all_images")
    p.add_argument("--blend", required=True)
    p.add_argument("--output", required=True)
    return p.parse_args(args)


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    # Only images a material actually samples matter; a missing one is reported rather than skipped
    # silently, because "packed nothing" and "nothing to pack" look identical otherwise.
    used = []
    for mat in bpy.data.materials:
        if mat is None or not mat.use_nodes:
            continue
        for n in mat.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.image is not None:
                used.append((mat.name, n.image))

    seen = set()
    packed = failed = already = 0
    for mat_name, img in used:
        if img.name in seen:
            continue
        seen.add(img.name)

        if img.packed_file:
            already += 1
            log("  already packed: '%s' (%s)" % (img.name, mat_name))
            continue

        # A packed image with no file on disk cannot be re-read, so the buffer is forced to exist first.
        try:
            _ = img.pixels[0]
        except Exception:  # noqa: BLE001
            pass

        if img.size[0] == 0:
            log("  FAILED: '%s' has no pixel data (sampled by '%s')" % (img.name, mat_name))
            failed += 1
            continue

        try:
            img.pack()
            if img.packed_file:
                packed += 1
                log("  packed: '%s' %dx%d (%s)" % (img.name, img.size[0], img.size[1], mat_name))
            else:
                failed += 1
                log("  FAILED (pack() returned but nothing was stored): '%s'" % img.name)
        except Exception as exc:  # noqa: BLE001
            failed += 1
            log("  FAILED: '%s': %s: %s" % (img.name, type(exc).__name__, exc))

    log("images sampled by materials: %d unique" % len(seen))
    log("  newly packed=%d  already packed=%d  failed=%d" % (packed, already, failed))

    # Report any image still resolving to an external path, which is what would break on a move.
    external = []
    for img in bpy.data.images:
        if img.users == 0 or img.packed_file:
            continue
        try:
            p = img.filepath or img.filepath_raw or ""
        except Exception:  # noqa: BLE001
            p = "<unavailable>"
        if p:
            external.append((img.name, p))
    if external:
        log("STILL EXTERNAL (would break if files move):")
        for name, p in external:
            log("  '%s' -> %s" % (name, p))
    else:
        log("no material image is left pointing at an external file outside the pack")

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("saved %s" % opts.output)
    log("DONE_PACK")


main()
