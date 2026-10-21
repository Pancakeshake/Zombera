"""Fix a character material to use the mesh's OWN UV layout and the original texture - no bake.

WHY THIS IS THE RIGHT PATH FOR A DECIMATED MESH. Decimation keeps the UV coordinates its dense original
was unwrapped with, and those coordinates still index the original texture correctly. Measured on the SWAT
at 999 polys: 133 island clusters, 56.5% UV coverage, u[0.000..0.972] v[0.000..0.989] - a usable layout.

Baking a new atlas onto that mesh is therefore both unnecessary and actively harmful, because the baker
samples a surface that is already unwrapped, so each 4-vertex island can only carry a flat colour and the
transferred detail is a smear. The correct fix is the opposite: point the material at the ORIGINAL texture
and let the existing UVs do the mapping.

This wires the material to the authored maps, sets Metallic to 0 (tactical gear is not metal) and switches
off the emission that was wrongly fed the albedo.

Usage:
    blender -b --factory-startup --python scripts/blender/retexture_from_source.py -- ^
        --blend <in.blend> --output <out.blend> --tex-dir <folder with the maps> [--object char1]
"""
import argparse
import glob
import os
import sys

import bpy


def log(m):
    print("[retex] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="retexture_from_source")
    p.add_argument("--blend", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--tex-dir", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--basecolor", default="texture_0.png")
    p.add_argument("--normal", default="texture_0_normal.png")
    p.add_argument("--roughness", default="texture_0_roughness.png")
    return p.parse_args(args)


def find(tex_dir, name, kind=None):
    """Exact name first, then a case-insensitive match on the whole basename, then a scan for files
    whose name contains `kind` and NOT any of the other channel words.

    The naive fallback (`*<last underscore segment>*`) was measured matching five files at once - the last
    segment of `texture_0.png` is `png` - so it is not used.
    """
    exact = os.path.join(tex_dir, name)
    if os.path.exists(exact):
        return exact

    files = [f for f in glob.glob(os.path.join(tex_dir, "*")) if os.path.isfile(f)]
    for f in files:
        if os.path.basename(f).lower() == name.lower():
            return f

    if not kind:
        return None
    others = {"basecolor": ("normal", "roughness", "metallic"),
              "normal": ("roughness", "metallic"),
              "roughness": ("normal", "metallic")}.get(kind, ())
    hits = []
    for f in files:
        low = os.path.basename(f).lower()
        if not low.endswith((".png", ".jpg", ".jpeg", ".tga")):
            continue
        # A plain albedo export is often named `..._texture_0.png`, so "texture_0" is as good a marker
        # for the colour channel as the word "basecolor" is - and it is the name Meshy actually uses.
        if kind == "basecolor":
            if not any(t in low for t in ("basecolor", "albedo", "diffuse", "texture_0")):
                continue
        elif kind not in low:
            continue
        if any(o in low for o in others):
            continue
        hits.append(f)
    if len(hits) == 1:
        return hits[0]
    if hits:
        hits.sort(key=len)
        log("  note: %d files match the %s channel; using '%s'"
            % (len(hits), kind, os.path.basename(hits[0])))
        return hits[0]
    return None


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    obj = bpy.data.objects.get(opts.object) if opts.object else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh")

    if not obj.data.uv_layers:
        raise SystemExit("mesh '%s' has no UV layer - it cannot map a texture" % obj.name)
    log("mesh '%s' verts=%d polys=%d uv=%s"
        % (obj.name, len(obj.data.vertices), len(obj.data.polygons),
           [l.name for l in obj.data.uv_layers]))

    wanted = [("Base Color", opts.basecolor, "sRGB", False, "basecolor"),
              ("Roughness", opts.roughness, "Non-Color", False, "roughness"),
              ("Normal", opts.normal, "Non-Color", True, "normal")]

    paths = {}
    packed_basecolor = None
    for socket, fname, cs, is_normal, kind in wanted:
        p = find(opts.tex_dir, fname, kind)
        if p is None:
            log("  WARNING: no file for %s (%s) in %s" % (socket, fname, opts.tex_dir))
            continue
        paths[socket] = (p, cs, is_normal)
        log("  %-12s -> %s" % (socket, os.path.basename(p)))

    # Basecolour fallback: the material it arrived with already samples the authored texture. Prefer a
    # REAL FILE, because a packed buffer that cannot reload renders blank - measured in Unity, the model
    # came back as a white silhouette. Only if no file exists at all is the packed buffer used, and the
    # choice is logged either way so it is never a silent one.
    #
    # Note the naming: Meshy exports call the albedo `..._texture_0.png`, but this project's re-imported
    # zombies use `Image_0.jpg`, so the search covers both conventions.
    if "Base Color" not in paths:
        for kind, fname in (("basecolor", "Image_0.jpg"), ("basecolor", "Image_0.png"),
                            ("basecolor", "Albedo.png")):
            p = find(opts.tex_dir, fname, kind)
            if p is not None:
                paths["Base Color"] = (p, "sRGB", False)
                log("  Base Color  -> %s (found via the project's naming)" % os.path.basename(p))
                break

    if "Base Color" not in paths:
        for mat in obj.data.materials:
            if mat is None or not mat.use_nodes:
                continue
            for n in mat.node_tree.nodes:
                if n.type == "TEX_IMAGE" and n.image is not None and n.image.size[0] > 0:
                    paths["Base Color"] = (None, "sRGB", False)
                    packed_basecolor = n.image
                    log("  Base Color  -> PACKED image '%s' (%dx%d) - no file found in %s"
                        % (n.image.name, n.image.size[0], n.image.size[1], opts.tex_dir))
                    break
            if "Base Color" in paths:
                break

    if "Base Color" not in paths:
        raise SystemExit("no basecolour found; refusing to ship an untextured character")

    # Build the material from scratch: a decimated mesh's imported material may be half-wired, and
    # rebuilding is clearer than patching nodes whose roles are unknown.
    mat = bpy.data.materials.new("%s_retopo" % obj.name)
    mat.use_nodes = True
    nt = mat.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    bsdf.inputs["Metallic"].default_value = 0.0
    if "Emission Strength" in bsdf.inputs:
        bsdf.inputs["Emission Strength"].default_value = 0.0
    if "Emission Color" in bsdf.inputs:
        bsdf.inputs["Emission Color"].default_value = (0.0, 0.0, 0.0, 1.0)

    for idx, (socket, (path, cs, is_normal)) in enumerate(paths.items()):
        if path is None and packed_basecolor is not None:
            img = packed_basecolor
            img.colorspace_settings.name = cs
            label = img.name
        else:
            img = bpy.data.images.load(path, check_existing=False)
            img.colorspace_settings.name = cs
            label = os.path.basename(path)
        node = nt.nodes.new("ShaderNodeTexImage")
        node.image = img
        node.label = label
        node.location = (-450, 250 - 250 * idx)
        sock = bsdf.inputs.get(socket)
        if sock is None:
            continue
        if is_normal:
            nm = nt.nodes.new("ShaderNodeNormalMap")
            nt.links.new(node.outputs["Color"], nm.inputs["Color"])
            nt.links.new(nm.outputs["Normal"], sock)
        else:
            nt.links.new(node.outputs["Color"], sock)

    obj.data.materials.clear()
    obj.data.materials.append(mat)
    log("material '%s' applied with %d channel(s)" % (mat.name, len(paths)))

    # Report the final wiring so "textured" is a measurement.
    for socket in ("Base Color", "Roughness", "Normal", "Metallic"):
        s = bsdf.inputs.get(socket)
        if s is None:
            continue
        if s.is_linked:
            n = s.links[0].from_node
            img = getattr(n, "image", None)
            if img is None and n.type == "NORMAL_MAP" and n.inputs["Color"].is_linked:
                img = getattr(n.inputs["Color"].links[0].from_node, "image", None)
            log("  %-12s <- %s" % (socket, img.name if img else n.type))
        else:
            try:
                v = tuple(round(x, 3) for x in s.default_value)
            except TypeError:
                v = s.default_value
            log("  %-12s constant %s" % (socket, v))

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("saved %s" % opts.output)
    log("DONE_RETEX")


main()
