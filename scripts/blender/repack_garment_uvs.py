"""Re-unwrap a garment so its vertices can be SHARED, and bake the original texture into the new layout.

WHY THIS EXISTS. The imported Meshy garment has a unique UV per corner: measured on the white T-shirt, 22,399
vertices for 31,100 triangles but only 15,717 distinct POSITIONS, and 22,296 distinct (position + UV) pairs. That
makes the mesh a triangle soup, and it breaks three things downstream in Unity:

  * the decimator's border detection sees nearly every edge as an open border, so PreserveBorderEdges blocks almost
    every collapse and the triangle budget silently stops having any effect (measured: 6,000 and 9,000 both produced
    11,848 triangles);
  * every fit pass has to work in POSITION space instead of using the index graph;
  * a weld cannot merge anything without discarding the UVs that index the texture.

Welding positions and unwrapping fresh gives a surface with shared seams. That invalidates the old UVs, so the
original texture has to be baked into the new layout - the same two-step `reunwrap_rebake.py` documents:
`unwrap, no bake -> new UVs index a texture authored for the old ones (garbage)`.

Only the ALBEDO is baked. The Unity pipeline generates the normal and metallic channels itself (it currently writes a
flat normal and a flat metallic), so baking them here would produce files nothing reads.

Usage
    blender -b --factory-startup --python scripts/blender/repack_garment_uvs.py -- ^
        --fbx "Assets/00_Inbox/Meshy/Meshy_AI_White_T_Shirt_1017133504_texture 1.fbx" ^
        --out-fbx "artifacts/garment-uv/Meshy_TShirt_Repacked.fbx" ^
        --out-dir "artifacts/garment-uv" --name Meshy_TShirt_Repacked --res 1024

Exits non-zero (via SystemExit with a message) on any failure; prints `DONE_REPACK ok=True` on success.
"""

import argparse
import math
import os
import sys

import bpy
import bmesh


def say(message):
    print(message, flush=True)


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="repack_garment_uvs")
    p.add_argument("--fbx", required=True)
    p.add_argument("--out-fbx", required=True)
    p.add_argument("--out-dir", required=True)
    p.add_argument("--name", default="Garment_Repacked")
    p.add_argument("--res", type=int, default=1024)
    p.add_argument("--weld", type=float, default=0.0002,
                   help="position weld distance in metres (0.2 mm)")
    p.add_argument("--angle", type=float, default=66.0,
                   help="smart_project angle limit in degrees")
    p.add_argument("--margin", type=float, default=0.004,
                   help="smart_project island margin (0..1 of the atlas)")
    p.add_argument("--bake-margin", type=int, default=16, help="bake bleed in pixels")
    return p.parse_args(argv)


def largest_mesh():
    best = None
    best_tris = -1
    for obj in bpy.data.objects:
        if obj.type != "MESH":
            continue
        tris = len(obj.data.polygons)
        if tris > best_tris:
            best, best_tris = obj, tris
    return best


def uv_summary(mesh):
    """Distinct positions vs distinct (position, uv) corners - the number that says whether it is soup."""
    positions = set()
    corners = set()
    uv_layer = mesh.uv_layers.active
    for poly in mesh.polygons:
        for loop_index in poly.loop_indices:
            v = mesh.vertices[mesh.loops[loop_index].vertex_index].co
            key = (round(v.x, 4), round(v.y, 4), round(v.z, 4))
            positions.add(key)
            if uv_layer is not None:
                uv = uv_layer.data[loop_index].uv
                corners.add((key, round(uv.x, 5), round(uv.y, 5)))
    return len(positions), len(corners)


def main():
    opts = parse_args()

    bpy.ops.wm.read_factory_settings(use_empty=True)
    if not os.path.exists(opts.fbx):
        raise SystemExit("REPACK_FAILED: no such fbx: %s" % opts.fbx)

    bpy.ops.import_scene.fbx(filepath=opts.fbx)
    source = largest_mesh()
    if source is None:
        raise SystemExit("REPACK_FAILED: the fbx contained no mesh")

    positions, corners = uv_summary(source.data)
    say("SOURCE %r: %d vert(s), %d tri(s), %d distinct position(s), %d distinct (pos,uv) corner(s)"
        % (source.name, len(source.data.vertices), len(source.data.polygons), positions, corners))
    if positions <= 0:
        raise SystemExit("REPACK_FAILED: source has no geometry")

    # ---- duplicate, then WELD. The weld is what makes the mesh a surface; it necessarily destroys the old UVs, which
    # is why the bake below is not optional.
    for obj in bpy.data.objects:
        obj.select_set(obj is source)
    bpy.context.view_layer.objects.active = source
    bpy.ops.object.duplicate()
    target = bpy.context.view_layer.objects.active
    target.name = opts.name
    target.data.name = opts.name + "_mesh"

    for layer in list(target.data.uv_layers):
        target.data.uv_layers.remove(layer)
    say("cleared %r's UV layer(s)" % target.name)

    bm = bmesh.new()
    bm.from_mesh(target.data)
    before = len(bm.verts)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=opts.weld)
    after = len(bm.verts)
    bm.to_mesh(target.data)
    bm.free()
    target.data.update()
    say("WELD: %d -> %d vert(s) (merged %d, dist=%.5f m)" % (before, after, before - after, opts.weld))

    # ---- fresh unwrap. With the duplicates gone this produces island borders that mean something, which is what the
    # Unity decimator's border preservation needs.
    for obj in bpy.data.objects:
        obj.select_set(obj is target)
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(opts.angle),
                            island_margin=opts.margin,
                            correct_aspect=True,
                            scale_to_bounds=False)
    bpy.ops.object.mode_set(mode="OBJECT")
    have_uv = target.data.uv_layers.active is not None
    say("UNWRAP: uv layer=%r" % (target.data.uv_layers.active.name if have_uv else None))
    if not have_uv:
        raise SystemExit("REPACK_FAILED: smart_project produced no UV layer")

    positions2, corners2 = uv_summary(target.data)
    say("TARGET: %d vert(s), %d distinct position(s), %d distinct (pos,uv) corner(s)"
        % (len(target.data.vertices), positions2, corners2))

    # ---- bake the albedo from the original into the new layout.
    bake_image = bpy.data.images.new("bake_albedo", width=opts.res, height=opts.res, alpha=False)
    bake_image.colorspace_settings.name = "sRGB"

    bake_material = bpy.data.materials.new("bake_albedo_mat")
    bake_material.use_nodes = True
    tree = bake_material.node_tree
    for node in list(tree.nodes):
        if node.type != "OUTPUT_MATERIAL":
            tree.nodes.remove(node)
    tex_node = tree.nodes.new("ShaderNodeTexImage")
    tex_node.image = bake_image
    tex_node.select = True
    tree.nodes.active = tex_node
    target.data.materials.clear()
    target.data.materials.append(bake_material)

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 1

    for obj in bpy.data.objects:
        obj.select_set(obj is source or obj is target)
    bpy.context.view_layer.objects.active = target

    say("BAKING albedo %dx%d from %r to %r ..." % (opts.res, opts.res, source.name, target.name))
    try:
        bpy.ops.object.bake(type="DIFFUSE",
                            use_selected_to_active=True,
                            cage_extrusion=0.001,
                            use_clear=True,
                            margin=opts.bake_margin,
                            pass_filter={"COLOR"})
    except Exception as exc:  # noqa: BLE001
        raise SystemExit("REPACK_FAILED: bake raised %s: %s" % (type(exc).__name__, exc))

    os.makedirs(opts.out_dir, exist_ok=True)
    out_png = os.path.join(opts.out_dir, opts.name + "_Albedo.png")
    bake_image.filepath_raw = out_png
    bake_image.file_format = "PNG"
    bake_image.save()
    say("wrote %s (%d bytes)" % (out_png, os.path.getsize(out_png) if os.path.exists(out_png) else -1))

    # The exported FBX has to carry the baked albedo, or Unity imports a white garment.
    baked = bpy.data.images.load(out_png)
    baked.colorspace_settings.name = "sRGB"
    bsdf = next((n for n in tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = (1.0, 1.0, 1.0, 1.0)
        tree.links.new(tex_node.outputs["Color"], bsdf.inputs["Base Color"])
        tex_node.image = baked

    # ---- export ONLY the welded target, in the same axes the fitter expects (Z-up, no space transform baked).
    for obj in bpy.data.objects:
        obj.select_set(obj is target)
    bpy.context.view_layer.objects.active = target

    os.makedirs(os.path.dirname(os.path.abspath(opts.out_fbx)), exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=opts.out_fbx,
        object_types={"MESH"},
        apply_unit_scale=False,
        apply_scale_options="FBX_SCALE_NONE",
        axis_forward="-Z",
        axis_up="Y",
        bake_space_transform=False,
        use_mesh_modifiers=False,
        add_leaf_bones=False,
        bake_anim=False,
        mesh_smooth_type="OFF",
        path_mode="AUTO",
        embed_textures=False,
    )
    say("wrote %s (%d bytes)" % (opts.out_fbx, os.path.getsize(opts.out_fbx)))
    say("DONE_REPACK ok=True verts %d -> %d, uv corners %d -> %d"
        % (len(source.data.vertices), len(target.data.vertices), corners, corners2))


main()
