"""Bake a known colour through `use_selected_to_active` projection, the path the real bake uses.

`check_bake_harness.py` proved a self-bake of a known 0.5 comes back faithful (0.494). The real albedo
bake differs in exactly one respect: it transfers from a separate source object through the cage
(`use_selected_to_active=True`), not from the target's own surface. Every other explanation has been
measured and eliminated - the source material's Base Color is a single bright texture (linear mean
0.5237) with nothing multiplying it, and the save round-trips faithfully.

So this isolates the remaining step. Two parallel planes: one carries the known colour and is the
projection SOURCE, the other receives it as the selected-to-active TARGET. If the projected value comes
back darker than the value that went in, the transfer path is where the light is lost.

Usage:
    blender -b --factory-startup --python scripts/blender/check_bake_projection.py
"""
import os
import sys
import tempfile

import bpy


def log(m):
    print("[proj] %s" % m, flush=True)
    sys.stdout.flush()


def make_plane(name, z, size=1.0):
    bpy.ops.mesh.primitive_plane_add(size=size, location=(0.0, 0.0, z))
    ob = bpy.context.active_object
    ob.name = name
    if not ob.data.uv_layers:
        ob.data.uv_layers.new(name="UVMap")
    return ob


def emissive_material(name, value):
    """A material whose Base Color is a KNOWN constant, so nothing else can darken it."""
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = (value, value, value, 1.0)
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["Roughness"].default_value = 1.0
    return mat


def main():
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 1
    scene.cycles.use_denoising = False

    known = 0.5

    # SOURCE: carries the known colour, sits just BELOW the target so the projection ray travels down.
    source = make_plane("p_source", 0.0)
    source.data.materials.append(emissive_material("p_source_mat", known))

    # TARGET: receives the projection, sits just above.
    target = make_plane("p_target", 0.01)
    bake_img = bpy.data.images.new("p_bake", width=8, height=8, alpha=False)
    bake_img.colorspace_settings.name = "sRGB"
    tmat = bpy.data.materials.new("p_target_mat")
    tmat.use_nodes = True
    nt = tmat.node_tree
    tn = nt.nodes.new("ShaderNodeTexImage")
    tn.image = bake_img
    nt.nodes.active = tn
    target.data.materials.append(tmat)

    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    source.select_set(True)
    bpy.context.view_layer.objects.active = target

    # The exact call the albedo channel makes.
    bpy.ops.object.bake(type="DIFFUSE", use_selected_to_active=True, cage_extrusion=0.02,
                        use_clear=True, margin=2, pass_filter={"COLOR"})
    log("projection bake completed")

    out = os.path.join(tempfile.gettempdir(), "projection_bake.png")
    bake_img.filepath_raw = out
    bake_img.file_format = "PNG"
    bake_img.save()

    back = bpy.data.images.load(out)
    px = list(back.pixels)
    n = 8 * 8
    vals = sorted(px[i * 4] for i in range(n))
    mid = vals[n // 2]
    log("source constant (linear) = %.4f" % known)
    log("projected result (linear) = %.4f  (p05=%.4f p95=%.4f)"
        % (mid, vals[int(n * 0.05)], vals[int(n * 0.95)]))
    ratio = mid / known
    log("ratio = %.4f" % ratio)
    if abs(ratio - 1.0) < 0.03:
        log("PROJECTION_FAITHFUL - selected-to-active transfer preserves the colour")
    elif abs(ratio - 0.45) < 0.08:
        log("PROJECTION_DARKENS - the transfer path applies an extra sRGB decode")
    else:
        log("PROJECTION_UNEXPECTED ratio %.4f" % ratio)
    log("DONE_PROJ")


main()
