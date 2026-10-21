"""Measure the image datablocks the source material actually samples.

The bake reads a datablock, not a path. This project's source material points at `Image_0.018`, and a
datablock can be stale, packed, or pointing at a different file than its name suggests - so measuring
"the file next to the FBX" answers a question nobody asked. This measures what the bake reads.

Usage:
    blender -b --factory-startup --python scripts/blender/inspect_source_images.py -- ^
        --blend <blend> --obj Nurse_source
"""
import argparse
import sys

import bpy


def log(m):
    print("[img] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="inspect_source_images")
    p.add_argument("--blend", required=True)
    p.add_argument("--obj", default="Nurse_source")
    return p.parse_args(args)


def describe(img):
    p = list(img.pixels)
    n = len(p) // 4
    stride = max(1, n // 30000)
    vals = sorted((p[i * 4] + p[i * 4 + 1] + p[i * 4 + 2]) / 3.0 for i in range(0, n, stride))
    k = len(vals)
    black = sum(1 for v in vals if v < 0.01) / float(k)

    src = ""
    try:
        src = img.filepath or img.filepath_raw or ""
    except Exception:  # noqa: BLE001
        src = "<unavailable>"

    log("  '%s'" % img.name)
    log("      source      : %s" % (src or "<none>"))
    log("      packed      : %s   size=%dx%d  colorspace=%s"
        % (bool(img.packed_file), img.size[0], img.size[1], img.colorspace_settings.name))
    log("      LINEAR luma : p05=%.4f p50=%.4f p95=%.4f mean=%.4f  frac_black<0.01=%.1f%%"
        % (vals[int(k * 0.05)], vals[k // 2], vals[int(k * 0.95)], sum(vals) / k, 100 * black))


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    ob = bpy.data.objects.get(opts.obj)
    if ob is None:
        raise SystemExit("object %r not found" % opts.obj)

    log("object '%s' materials: %s" % (ob.name, [m.name for m in ob.data.materials if m]))

    seen = set()
    for mat in ob.data.materials:
        if not mat or not mat.use_nodes:
            continue
        log("")
        log("=== material '%s' image nodes ===" % mat.name)
        for node in mat.node_tree.nodes:
            if node.type != "TEX_IMAGE" or node.image is None:
                continue
            if node.image.name in seen:
                log("  (already measured '%s')" % node.image.name)
                continue
            seen.add(node.image.name)
            describe(node.image)
            # Which Base Color sockets does this node actually feed?
            for link in mat.node_tree.links:
                if link.from_node == node:
                    log("      feeds -> %s.%s" % (link.to_node.name, link.to_socket.name))

    # Sibling datablocks with similar names are a common way for a bake to read the wrong one.
    log("")
    log("=== all image datablocks whose name starts with 'Image_0' ===")
    for img in bpy.data.images:
        if img.name.startswith("Image_0"):
            src = ""
            try:
                src = img.filepath or img.filepath_raw or ""
            except Exception:  # noqa: BLE001
                src = "<unavailable>"
            log("  '%s'  users=%d  size=%dx%d  packed=%s  %s"
                % (img.name, img.users, img.size[0], img.size[1], bool(img.packed_file), src))

    log("DONE_IMG")


main()
