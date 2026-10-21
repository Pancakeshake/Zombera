"""Bake a KNOWN colour through the same flags qr_bake_textures.py uses, and check the result.

Everything else in the pipeline is already proven: the image save round-trips faithfully, and sampling
the source texture against the baked atlas at identical UVs gives a median ratio of 0.451. That ratio
is what an sRGB transfer applied once too often looks like, but it does not say WHICH step did it.

This removes every unknown. A plane is given a material whose Base Color is an image filled with a known
LINEAR value, and it is baked with the same `bpy.ops.object.bake(type='DIFFUSE', pass_filter={'COLOR'})`
call. If the harness is faithful, the baked image reads back the same value it went in as.

Usage:
    blender -b --factory-startup --python scripts/blender/check_bake_harness.py
"""
import os
import sys
import tempfile

import bpy


def log(m):
    print("[harness] %s" % m, flush=True)
    sys.stdout.flush()


def build_plane(name, z):
    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(0.0, 0.0, z))
    ob = bpy.context.active_object
    ob.name = name
    return ob


def main():
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 1
    scene.cycles.use_denoising = False

    # ---- a source texture holding ONE known linear colour
    known = 0.5
    src = bpy.data.images.new("known_source", width=8, height=8, alpha=False)
    src.colorspace_settings.name = "sRGB"
    src.pixels = [known, known, known, 1.0] * (8 * 8)
    src_path = os.path.join(tempfile.gettempdir(), "known_source.png")
    src.filepath_raw = src_path
    src.file_format = "PNG"
    src.save()
    log("source image written with linear %.3f (its reloaded linear mean is checked below)"
        % known)
    src = bpy.data.images.load(src_path)
    got_src = sum(src.pixels[i * 4] for i in range(8 * 8)) / (8 * 8)
    log("  source reloads as linear %.4f (colorspace=%s)"
        % (got_src, src.colorspace_settings.name))

    # ---- source object: plain principled material fed by that texture
    source = build_plane("h_source", 0.0)
    mat = bpy.data.materials.new("h_source_mat")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = src
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    source.data.materials.append(mat)

    # ---- target: what gets baked into
    target = build_plane("h_target", 0.02)
    bake_img = bpy.data.images.new("h_bake", width=8, height=8, alpha=False)
    bake_img.colorspace_settings.name = "sRGB"
    bake_mat = bpy.data.materials.new("h_bake_mat")
    bake_mat.use_nodes = True
    nt = bake_mat.node_tree
    node = nt.nodes.new("ShaderNodeTexImage")
    node.image = bake_img
    nt.nodes.active = node
    target.data.materials.append(bake_mat)

    uv = target.data.uv_layers.active
    if uv is None:
        target.data.uv_layers.new(name="UVMap")

    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    source.select_set(True)
    bpy.context.view_layer.objects.active = target

    # The exact flags the pipeline's albedo bake uses.
    bpy.ops.object.bake(type="DIFFUSE", use_selected_to_active=True, cage_extrusion=0.05,
                        use_clear=True, margin=4, pass_filter={"COLOR"})
    log("bake completed")

    bake_path = os.path.join(tempfile.gettempdir(), "known_bake.png")
    bake_img.filepath_raw = bake_path
    bake_img.file_format = "PNG"
    bake_img.save()

    back = bpy.data.images.load(bake_path)
    px = list(back.pixels)
    vals = [px[i * 4] for i in range(0, 8 * 8)]
    vals.sort()
    mid = vals[len(vals) // 2]
    log("baked image reloads as linear median %.4f  (expected %.3f)" % (mid, known))
    ratio = mid / known if known else 0.0
    log("ratio = %.4f" % ratio)
    if abs(ratio - 1.0) < 0.02:
        log("HARNESS_FAITHFUL - the bake preserves the colour it is given")
    elif abs(ratio - 0.45) < 0.08:
        log("HARNESS_APPLIES_SRGB_DECODE - the bake itself applies one extra sRGB transfer")
    else:
        log("HARNESS_UNEXPECTED ratio %.4f" % ratio)
    log("DONE_HARNESS")


main()
