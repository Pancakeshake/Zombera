"""Measure what the SOURCE material's Base Color actually evaluates to.

The bake harness is faithful (a known 0.5 bakes back as 0.494), and the baked atlas sits at 0.45 of the
source texture when both are sampled at identical UVs. Between those two facts the only place the light
can be lost is the source material's own Base Color input - a node graph that multiplies the texture by
something, a second decode, or an object-level colour.

This walks that graph and reports it, then evaluates it: the source material is put on a plane that is
UV-mapped 0..1 and baked with the same DIFFUSE + COLOR pass the albedo channel uses, so the number
reported is the material's own evaluated albedo rather than a guess from the node tree.

Usage:
    blender -b --factory-startup --python scripts/blender/inspect_source_material.py -- ^
        --blend <source .blend> --source-obj Nurse_source [--source-tex <albedo image>]
"""
import argparse
import sys

import bpy


def log(m):
    print("[mat] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="inspect_source_material")
    p.add_argument("--blend", required=True)
    p.add_argument("--source-obj", default="Nurse_source")
    p.add_argument("--source-tex", default=None)
    p.add_argument("--obj", default=None, help="object to carry the material (default: source obj)")
    return p.parse_args(args)


def describe_graph(node, depth=0, seen=None):
    """Print the node chain feeding a socket, so a multiply or a second decode is visible."""
    if seen is None:
        seen = set()
    pad = "    " * depth
    if node is None:
        log("%s<unlinked>" % pad)
        return
    if node.name in seen:
        log("%s%s (already shown)" % (pad, node.name))
        return
    seen.add(node.name)
    extra = ""
    if node.type == "TEX_IMAGE" and node.image:
        extra = " image='%s' colorspace=%s" % (node.image.name, node.image.colorspace_settings.name)
    elif node.type in ("MIX_RGB", "MIX"):
        extra = " blend_type=%s" % getattr(node, "blend_type", "?")
    elif node.type == "VALUE":
        extra = " value=%.4f" % node.outputs[0].default_value
    elif node.type == "RGB":
        extra = " color=%s" % (tuple(round(c, 4) for c in node.outputs[0].default_value),)
    log("%s%s (type=%s)%s" % (pad, node.name, node.type, extra))
    for inp in node.inputs:
        if not inp.is_linked:
            continue
        log("%s  <- input '%s':" % (pad, inp.name))
        describe_graph(inp.links[0].from_node, depth + 2, seen)


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    # The object whose material the bake samples. `--obj` overrides, because the retopo object in the
    # merged scene is the one actually rendered during the bake.
    carrier = bpy.data.objects.get(opts.obj) if opts.obj else None
    source = bpy.data.objects.get(opts.source_obj)

    target = carrier or source
    if target is None:
        raise SystemExit("object %r not found" % (opts.obj or opts.source_obj))
    log("material carrier: '%s'  (source object '%s' %s)"
        % (target.name, opts.source_obj, "found" if source else "MISSING"))

    if not target.data.materials:
        raise SystemExit("carrier has no material")
    mats = [m for m in target.data.materials if m]
    log("carrier materials: %s" % [m.name for m in mats])

    # Object-level colour multiplies into the bake and is easy to overlook.
    try:
        oc = target.color
        log("object color = %s" % (tuple(round(c, 4) for c in oc),))
    except Exception as exc:  # noqa: BLE001
        log("object color unavailable (%s)" % exc)

    mesh = target.data
    vcol = [l.name for l in mesh.color_attributes] if hasattr(mesh, "color_attributes") else []
    log("mesh color attributes: %s" % (vcol or "none"))
    log("mesh uv layers: %s" % [l.name for l in mesh.uv_layers])

    for mat in mats:
        if not mat.use_nodes:
            log("material '%s' does not use nodes" % mat.name)
            continue
        bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if bsdf is None:
            log("material '%s' has no Principled BSDF" % mat.name)
            continue
        log("")
        log("=== material '%s' -> Base Color chain ===" % mat.name)
        base = bsdf.inputs.get("Base Color")
        if base is None:
            log("  no Base Color input")
            continue
        if not base.is_linked:
            log("  Base Color is a constant: %s" % (tuple(round(c, 4) for c in base.default_value),))
        else:
            describe_graph(base.links[0].from_node, 1)

    # ---- Evaluate it, rather than trusting the graph reading.
    # Put the carrier's material on a plane that maps 0..1 and bake Base Color. With UVs spanning the
    # whole texture, the evaluated result is the material's albedo over the entire sheet - directly
    # comparable to the source texture's own mean.
    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(0.0, 0.0, 5.0))
    probe = bpy.context.active_object
    probe.name = "mat_probe"
    probe.data.materials.clear()
    for m in mats:
        probe.data.materials.append(m)
    if not probe.data.uv_layers:
        probe.data.uv_layers.new(name="UVMap")

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 1
    scene.cycles.use_denoising = False

    bake_img = bpy.data.images.new("probe_bake", width=16, height=16, alpha=False)
    bake_img.colorspace_settings.name = "sRGB"
    pm = bpy.data.materials.new("probe_bake_mat")
    pm.use_nodes = True
    nt = pm.node_tree
    tn = nt.nodes.new("ShaderNodeTexImage")
    tn.image = bake_img
    nt.nodes.active = tn
    probe.data.materials.clear()
    probe.data.materials.append(pm)

    # Bake the carrier's material by rendering the carrier itself into the probe plane.
    bpy.ops.object.select_all(action="DESELECT")
    probe.select_set(True)
    target.select_set(True)
    bpy.context.view_layer.objects.active = probe
    try:
        bpy.ops.object.bake(type="DIFFUSE", use_selected_to_active=True, cage_extrusion=0.05,
                            use_clear=True, margin=2, pass_filter={"COLOR"})
        px = list(bake_img.pixels)
        n = 16 * 16
        lum = sorted((px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0 for i in range(n))
        log("")
        log("evaluated Base Color on the carrier (linear): p05=%.4f p50=%.4f p95=%.4f mean=%.4f"
            % (lum[int(n * 0.05)], lum[n // 2], lum[int(n * 0.95)], sum(lum) / n))
    except Exception as exc:  # noqa: BLE001
        log("probe bake failed: %s: %s" % (type(exc).__name__, exc))

    # Reference: the source texture's own linear mean.
    if opts.source_tex:
        img = bpy.data.images.load(opts.source_tex)
        p = list(img.pixels)
        m = len(p) // 4
        stride = max(1, m // 40000)
        vals = sorted((p[i * 4] + p[i * 4 + 1] + p[i * 4 + 2]) / 3.0 for i in range(0, m, stride))
        k = len(vals)
        log("source texture '%s' (linear): p05=%.4f p50=%.4f p95=%.4f mean=%.4f"
            % (img.name, vals[int(k * 0.05)], vals[k // 2], vals[int(k * 0.95)], sum(vals) / k))

    log("DONE_MAT")


main()
