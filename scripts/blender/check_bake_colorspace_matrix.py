"""Decide whether the bake target's colour space is what darkens the albedo.

`check_bake_projection.py` measured a known linear 0.5 coming back as 0.7294 through the projection
path - and sRGB(0.5) = 0.7354. In that test the value was injected with literal 0.5s into a group of
FOUR pixels at the top of an 8x8 image, so that number is a hint, not proof; this measures it properly.

The bake target's colour space is what decides how Cycles converts the value it computes into the
image's storage. `qr_bake_textures.py` sets it to "sRGB" for basecolor/emission and "Non-Color" for
roughness/normal. If "sRGB" is the wrong choice for a colour that Cycles already hands over in the
target's own space, every albedo bake lands one transfer too bright or too dark, by a fixed ratio.

Each case is baked in a FRESH scene so no material or image setting carries over, and the result is
compared against both candidate expectations.

Usage:
    blender -b --factory-startup --python scripts/blender/check_bake_colorspace_matrix.py
"""
import os
import sys
import tempfile

import bpy


def log(m):
    print("[matrix] %s" % m, flush=True)
    sys.stdout.flush()


def srgb_encode(x):
    return x * 12.92 if x <= 0.0031308 else 1.055 * (x ** (1 / 2.4)) - 0.055


def build_and_bake(colorspace, known, tag):
    """Fresh scene: a source plane holding `known`, projected onto a target image."""
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    for img in list(bpy.data.images):
        if img.users == 0:
            bpy.data.images.remove(img)

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 1
    scene.cycles.use_denoising = False

    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(0.0, 0.0, 0.0))
    source = bpy.context.active_object
    source.name = "src_%s" % tag
    if not source.data.uv_layers:
        source.data.uv_layers.new(name="UVMap")
    smat = bpy.data.materials.new("srcmat_%s" % tag)
    smat.use_nodes = True
    bsdf = next(n for n in smat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = (known, known, known, 1.0)
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["Roughness"].default_value = 1.0
    source.data.materials.append(smat)

    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(0.0, 0.0, 0.01))
    target = bpy.context.active_object
    target.name = "tgt_%s" % tag
    if not target.data.uv_layers:
        target.data.uv_layers.new(name="UVMap")

    img = bpy.data.images.new("bake_%s" % tag, width=16, height=16, alpha=False)
    img.colorspace_settings.name = colorspace
    tmat = bpy.data.materials.new("tgtmat_%s" % tag)
    tmat.use_nodes = True
    nt = tmat.node_tree
    node = nt.nodes.new("ShaderNodeTexImage")
    node.image = img
    nt.nodes.active = node
    target.data.materials.append(tmat)

    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    source.select_set(True)
    bpy.context.view_layer.objects.active = target

    bpy.ops.object.bake(type="DIFFUSE", use_selected_to_active=True, cage_extrusion=0.02,
                        use_clear=True, margin=2, pass_filter={"COLOR"})

    out = os.path.join(tempfile.gettempdir(), "matrix_%s.png" % tag)
    img.filepath_raw = out
    img.file_format = "PNG"
    img.save()

    # Read it back in a scene-neutral way: load the PNG as Non-Color so the stored bytes are read
    # literally, then decide what those bytes mean.
    chk = bpy.data.images.load(out)
    chk.colorspace_settings.name = "Non-Color"
    chk.reload()
    raw = sorted(list(chk.pixels)[i * 4] for i in range(16 * 16))
    stored = raw[len(raw) // 2]
    bpy.data.images.remove(chk)

    linear_if_srgb = (stored / 12.92 if stored <= 0.04045
                      else ((stored + 0.055) / 1.055) ** 2.4)
    log("colorspace=%-9s known=%.4f -> stored byte value=%.4f" % (colorspace, known, stored))
    log("               stored-as-sRGB decodes to linear %.4f   |  stored-as-linear is %.4f"
        % (linear_if_srgb, stored))
    log("               expected stored value if faithful as sRGB image: %.4f (sRGB encode of %.3f)"
        % (srgb_encode(known), known))
    log("               expected stored value if faithful as linear image: %.4f" % known)
    return stored, linear_if_srgb


def main():
    known = 0.5
    log("sRGB(%.3f) = %.4f" % (known, srgb_encode(known)))
    log("")
    build_and_bake("sRGB", known, "srgb")
    log("")
    build_and_bake("Non-Color", known, "noncolor")
    log("")
    log("READ: whichever setting stores a value that decodes back to %.3f is the faithful one for a"
        % known)
    log("      bake that already hands Cycles the colour in the target's own space.")
    log("DONE_MATRIX")


main()
