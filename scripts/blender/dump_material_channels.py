"""Dump every image texture feeding a material's Principled BSDF, with its socket, colour space and size.

The bake step needs four channels - basecolor, normal, roughness, emission - and reads each from a named
Principled input. A material that carries only some of them silently bakes black for the rest, so this
reports which socket each image feeds and whether the image is packed or pointing at a missing path.

Usage:
    blender -b --factory-startup --python scripts/blender/dump_material_channels.py -- ^
        --blend <file.blend> [--object char1]
"""
import argparse
import sys

import bpy


def log(m):
    print("[chan] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="dump_material_channels")
    p.add_argument("--blend", required=True)
    p.add_argument("--object", default=None)
    return p.parse_args(args)


WANTED = ("Base Color", "Roughness", "Metallic", "Normal", "Emission Color", "Alpha")


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    obj = bpy.data.objects.get(opts.object) if opts.object else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh")

    log("object '%s' materials: %s" % (obj.name, [m.name for m in obj.data.materials if m]))

    for mat in obj.data.materials:
        if mat is None or not mat.use_nodes:
            continue
        bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if bsdf is None:
            log("material '%s' has no Principled BSDF" % mat.name)
            continue

        log("")
        log("=== material '%s' ===" % mat.name)
        for socket_name in WANTED:
            sock = bsdf.inputs.get(socket_name)
            if sock is None:
                log("  %-16s <no such socket>" % socket_name)
                continue
            if not sock.is_linked:
                try:
                    val = tuple(round(v, 3) for v in sock.default_value)
                except TypeError:
                    val = sock.default_value
                log("  %-16s unlinked, constant=%s" % (socket_name, val))
                continue
            # Walk back to the first image, reporting any intermediate node types.
            node = sock.links[0].from_node
            chain = []
            img = None
            guard = 0
            while node is not None and guard < 12:
                guard += 1
                chain.append(node.type)
                if node.type == "TEX_IMAGE":
                    img = node.image
                    break
                nxt = None
                for inp in node.inputs:
                    if inp.is_linked:
                        nxt = inp.links[0].from_node
                        break
                node = nxt

            if img is None:
                log("  %-16s linked via %s -> no image found" % (socket_name, "->".join(chain)))
                continue

            path = ""
            try:
                path = img.filepath or img.filepath_raw or ""
            except Exception:  # noqa: BLE001
                path = "<unavailable>"
            log("  %-16s <- '%s'  %dx%d  colorspace=%s  packed=%s  path=%s"
                % (socket_name, img.name, img.size[0], img.size[1],
                   img.colorspace_settings.name, bool(img.packed_file), path or "<none>"))
            if chain and chain[0] != "TEX_IMAGE":
                log("                   chain: %s" % "->".join(chain))

        # Emission strength matters: an emission map with strength 0 contributes nothing.
        es = bsdf.inputs.get("Emission Strength")
        if es is not None and not es.is_linked:
            log("  %-16s constant=%.3f" % ("EmissionStrength", es.default_value))

    log("")
    log("all images in file:")
    for img in bpy.data.images:
        if img.users == 0:
            continue
        path = ""
        try:
            path = img.filepath or img.filepath_raw or ""
        except Exception:  # noqa: BLE001
            path = "<unavailable>"
        log("  %-34s %dx%d packed=%s users=%d %s"
            % (img.name, img.size[0], img.size[1], bool(img.packed_file), img.users, path or "<none>"))
    log("DONE_CHAN")


main()
