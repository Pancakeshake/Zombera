"""Repair a source material's textured channels, then run the standard UV + bake.

WHY THIS IS NEEDED. The SWAT FBX arrives with a half-wired material, measured:

    Base Color      <- Material_1_basecolor (2048, packed)    OK
    Normal          <- a NORMAL_MAP node with NO image        would bake a flat normal
    Roughness       unlinked, constant 1.0                    would bake fully rough
    Metallic        unlinked, constant 1.0                    fully metallic - wrong for cloth
    Emission Color  <- the BASECOLOR map                      bakes a duplicate of the albedo

Baking that as-is produces a character with no surface detail and a second copy of its albedo in the
emission slot. The four authored maps do exist beside the FBX, so they are wired up here before the bake,
and the bake step is then run unchanged.

This deliberately does the repair and the bake in one Blender session: the repair lives only in memory
until the bake consumes it, so there is no half-repaired asset left on disk to be mistaken for the source.

Usage:
    blender -b --factory-startup --python scripts/blender/repair_material_and_bake.py -- ^
        --blend <rest-pose source.blend> --object char1 --tex-dir <folder with the maps> ^
        --out-blend <baked.blend> --out-dir <where the baked PNGs go> [--res 2048] [--margin 16]
"""
import argparse
import os
import sys

import bpy


def log(m):
    print("[fixbake] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="repair_material_and_bake")
    p.add_argument("--blend", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--tex-dir", required=True)
    p.add_argument("--out-blend", required=True)
    p.add_argument("--out-dir", required=True)
    p.add_argument("--res", type=int, default=2048)
    p.add_argument("--margin", type=int, default=16)
    p.add_argument("--reunwrap", action="store_true",
                   help="discard any existing UV layer and unwrap fresh. Required after a decimate: the "
                        "old layout was authored for the dense mesh, and reusing it on a coarse one "
                        "stretches every island (the texture reads as smeared).")
    return p.parse_args(args)


# label -> (bake type, Principled socket, colour space, filename hints)
CHANNELS = [
    ("basecolor", "DIFFUSE", "Base Color", "sRGB", ("basecolor", "texture_0.png", "albedo", "diffuse")),
    ("roughness", "ROUGHNESS", "Roughness", "Non-Color", ("roughness", "rough")),
    ("normal", "NORMAL", "Normal", "Non-Color", ("normal", "nrm")),
    ("emission", "EMIT", "Emission Color", "sRGB", ("emission", "emit")),
]


def find_texture(tex_dir, hints):
    """Pick the file whose name contains one of the hints, preferring the longest match."""
    if not os.path.isdir(tex_dir):
        return None
    files = [f for f in os.listdir(tex_dir)
             if f.lower().endswith((".png", ".jpg", ".jpeg", ".tga", ".exr"))]
    best = None
    best_len = 0
    for f in files:
        low = f.lower()
        for h in hints:
            if h in low and len(h) > best_len:
                best, best_len = f, len(h)
    return os.path.join(tex_dir, best) if best else None


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    obj = bpy.data.objects.get(opts.object) if opts.object else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh in %s" % opts.blend)

    mats = [m for m in obj.data.materials if m]
    if not mats:
        raise SystemExit("mesh '%s' has no material" % obj.name)
    mat = mats[0]
    log("object '%s'  material '%s'" % (obj.name, mat.name))

    if not mat.use_nodes:
        mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is None:
        raise SystemExit("material has no Principled BSDF")

    # ---- report what we are starting from
    for label, _bt, socket, _cs, _hints in CHANNELS:
        s = bsdf.inputs.get(socket)
        if s is None:
            continue
        if not s.is_linked:
            log("  before: %-14s unlinked (%s)" % (socket, "constant"))
        else:
            node = s.links[0].from_node
            img = getattr(node, "image", None)
            log("  before: %-14s <- %s%s" % (socket, node.type, " " + img.name if img else " (no image)"))

    def load(hints, colorspace):
        path = find_texture(opts.tex_dir, hints)
        if path is None:
            return None, None
        img = bpy.data.images.load(path, check_existing=False)
        img.colorspace_settings.name = colorspace
        return img, path

    def wire_image(socket_name, hints, colorspace):
        """Point a Principled socket at a plain image texture node."""
        path = find_texture(opts.tex_dir, hints)
        if path is None:
            return None
        img = bpy.data.images.load(path, check_existing=False)
        img.colorspace_settings.name = colorspace
        node = nt.nodes.new("ShaderNodeTexImage")
        node.image = img
        node.label = os.path.basename(path)
        sock = bsdf.inputs.get(socket_name)
        if sock is None:
            return None
        # Drop whatever was there, so a stale empty node cannot win.
        for link in list(sock.links):
            nt.links.remove(link)
        nt.links.new(node.outputs["Color"], sock)
        return path

    # ---- Normal: needs a Normal Map node between the image and the socket
    npath = find_texture(opts.tex_dir, ("normal", "nrm"))
    if npath:
        nimg = bpy.data.images.load(npath, check_existing=False)
        nimg.colorspace_settings.name = "Non-Color"
        nnode = nt.nodes.new("ShaderNodeTexImage")
        nnode.image = nimg
        nnode.label = os.path.basename(npath)
        nmap = nt.nodes.new("ShaderNodeNormalMap")
        nsock = bsdf.inputs.get("Normal")
        for link in list(nsock.links):
            nt.links.remove(link)
        nt.links.new(nnode.outputs["Color"], nmap.inputs["Color"])
        nt.links.new(nmap.outputs["Normal"], nsock)
        log("  fixed : Normal <- %s (via Normal Map)" % os.path.basename(npath))
    else:
        log("  WARN  : no normal map found in %s" % opts.tex_dir)

    for socket, hints, cs in (("Roughness", ("roughness", "rough"), "Non-Color"),
                              ("Base Color", ("basecolor", "texture_0.png"), "sRGB")):
        path = wire_image(socket, hints, cs)
        log("  fixed : %-14s <- %s" % (socket, os.path.basename(path) if path else "<not found>"))

    # Metallic has no map in this set; cloth/tactical gear is not metal.
    msock = bsdf.inputs.get("Metallic")
    if msock is not None and not msock.is_linked:
        msock.default_value = 0.0
        log("  fixed : Metallic -> 0.0")

    # Emission: the source wrongly fed it the albedo. There is no emission map, so switch it off.
    esock = bsdf.inputs.get("Emission Color")
    if esock is not None:
        for link in list(esock.links):
            nt.links.remove(link)
        esock.default_value = (0.0, 0.0, 0.0, 1.0)
        log("  fixed : Emission Color -> black (was the basecolor map)")
    est = bsdf.inputs.get("Emission Strength")
    if est is not None:
        est.default_value = 0.0

    # ---- UV unwrap the target: without a layout there is nothing to bake into.
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    if obj.data.uv_layers and opts.reunwrap:
        while obj.data.uv_layers:
            obj.data.uv_layers.remove(obj.data.uv_layers[0])
        log("removed the existing UV layers (--reunwrap)")
    if obj.data.uv_layers:
        log("existing UV layers: %s (keeping)" % [l.name for l in obj.data.uv_layers])
    else:
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=1.15, island_margin=0.004)
        bpy.ops.object.mode_set(mode="OBJECT")
        log("smart_project done; uv layer=%r loops=%d"
            % (obj.data.uv_layers.active.name, len(obj.data.uv_layers.active.data)))

    # ---- bake each channel
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False

    os.makedirs(opts.out_dir, exist_ok=True)
    src = obj
    baked = {}

    for label, bake_type, socket_name, colorspace, _hints in CHANNELS:
        sock = bsdf.inputs.get(socket_name)
        if sock is None:
            log("SKIP %s: no %r socket" % (label, socket_name))
            continue
        if bake_type == "EMIT" and not sock.is_linked:
            log("SKIP %s: emission is unlinked (no map)" % label)
            continue
        if bake_type in ("ROUGHNESS", "NORMAL", "DIFFUSE") and not sock.is_linked:
            log("SKIP %s: %r is not linked" % (label, socket_name))
            continue

        img = bpy.data.images.new("bake_%s" % label, width=opts.res, height=opts.res, alpha=False)
        img.colorspace_settings.name = colorspace

        # Bake the object onto ITSELF: the source material stays on the mesh and only the target image
        # node is made active, which is what tells Cycles where to write. Replacing the material here
        # would destroy the very inputs being baked, and clearing the material slots detaches them.
        tnode = nt.nodes.new("ShaderNodeTexImage")
        tnode.image = img
        nt.nodes.active = tnode
        for n in nt.nodes:
            n.select = (n == tnode)

        log("BAKING %s (%s) at %d ..." % (label, bake_type, opts.res))
        bpy.ops.object.select_all(action="DESELECT")
        src.select_set(True)
        bpy.context.view_layer.objects.active = src
        try:
            # No use_selected_to_active: there is no separate low-poly/high-poly pair here, the retopo IS
            # the bake target and the original texture supplies the colour.
            bpy.ops.object.bake(type=bake_type, use_clear=True, margin=opts.margin,
                                pass_filter={"COLOR"} if bake_type == "DIFFUSE" else set())
        except Exception as exc:  # noqa: BLE001
            log("BAKE_FAILED %s: %s: %s" % (label, type(exc).__name__, exc))
            continue

        out_path = os.path.join(opts.out_dir, "%s_%s_%d.png" % (obj.name, label, opts.res))
        img.filepath_raw = out_path
        img.file_format = "PNG"
        img.save()
        baked[label] = out_path
        log("BAKED %s -> %s" % (label, out_path))

        # Retire the target node so it cannot be mistaken for a source input by the next channel.
        nt.nodes.remove(tnode)

    log("BAKED_CHANNELS %s" % list(baked.keys()))

    # The bake overwrote the object's material with the scratch ones; put a real one back.
    new_mat = bpy.data.materials.new("%s_baked" % obj.name)
    new_mat.use_nodes = True
    nnt = new_mat.node_tree
    nbsdf = next(n for n in nnt.nodes if n.type == "BSDF_PRINCIPLED")
    for label, _bt, socket_name, colorspace, _hints in CHANNELS:
        if label not in baked:
            continue
        nimg = bpy.data.images.load(baked[label])
        nimg.colorspace_settings.name = colorspace
        tn = nnt.nodes.new("ShaderNodeTexImage")
        tn.image = nimg
        sock = nbsdf.inputs.get(socket_name)
        if sock is None:
            continue
        if socket_name == "Normal":
            nm = nnt.nodes.new("ShaderNodeNormalMap")
            nnt.links.new(tn.outputs["Color"], nm.inputs["Color"])
            nnt.links.new(nm.outputs["Normal"], sock)
        else:
            nnt.links.new(tn.outputs["Color"], sock)
    nbsdf.inputs["Metallic"].default_value = 0.0
    obj.data.materials.clear()
    obj.data.materials.append(new_mat)
    log("REBUILT_MATERIAL %s" % new_mat.name)

    bpy.ops.wm.save_as_mainfile(filepath=opts.out_blend)
    log("SAVED %s" % opts.out_blend)
    log("DONE_FIXBAKE")


main()
