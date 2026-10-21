"""Export the UMA body mesh out of Master_with_UMA.blend as a standalone, mesh-only FBX.

WHY THIS SOURCE AND NOT THE UMA FBX
-----------------------------------
The authored UMA sources (`Assets/UMA/Content/Core/HumanMale/FBX/Male_Unified.fbx`) are FBX 6.1 **ASCII**
and their mesh arrives in a different frame from the skeleton - measured in `PrepareUmaBody.py`, every
deform bone sat ~2.1 m from the vertices it drives. A raw mesh lift out of that file is therefore displaced,
and an uploader that reads the rig as well gets a 120-bone skeleton glued to it.

`Master_with_UMA.blend` already holds the repaired, aligned, human-scaled body - object `UMA_Human_Male`,
3,328 verts, one UV set, material `Skin_Pink`. That is the mesh to export.

TWO THINGS THAT DECIDE WHETHER THE FILE IS USABLE ELSEWHERE
----------------------------------------------------------
1. **The 0.01 world scale comes from the parent armature.** The object reports `scale = 1.0` while its
   `matrix_world` scale is `0.01`, so an export that carries the node transform ships a 0.01-scaled node
   around a 200 m mesh. The fix is to unparent with the transform kept, then APPLY it - the vertices end up
   in metres and the node is identity.
2. **A posed armature bakes its pose into the export.** The mesh data itself is the bind pose (T-pose), but
   an armature modifier left in place makes `use_mesh_modifiers` evaluate whatever pose the scene is in.
   Dropping the modifier exports the T-pose, which is what a re-rig or re-texture wants.

The source .blend is never saved - everything below happens in memory.

USAGE
-----
blender --background --factory-startup --python scripts/blender/export_uma_body_mesh.py -- ^
    --blend "C:\\...\\Master\\Master_with_UMA.blend" ^
    --object UMA_Human_Male ^
    --outdir A:\\Zombera\\artifacts\\master-body-export
"""

import argparse
import json
import os
import sys

import bpy
from mathutils import Vector

STATE = {"report": {}}


def log(message):
    print("[body-export] %s" % message, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="export_uma_body_mesh")
    parser.add_argument("--blend", required=True, help="source .blend (never written to)")
    parser.add_argument("--object", default="UMA_Human_Male", help="mesh object to lift out")
    parser.add_argument("--outdir", required=True)
    parser.add_argument("--stem", default="UMA_Human_Male_Body")
    parser.add_argument("--render", action="store_true", help="render front/side/three-quarter previews")
    return parser.parse_args(args)


# --------------------------------------------------------------------------- measurement


def world_points(obj):
    return [obj.matrix_world @ v.co for v in obj.data.vertices]


def bounds_of(points):
    return [
        [round(min(p[i] for p in points), 4) for i in range(3)],
        [round(max(p[i] for p in points), 4) for i in range(3)],
    ]


def measure(obj):
    """Everything worth asserting about the mesh, measured in WORLD space."""
    me = obj.data
    points = world_points(obj)
    uv_layer = me.uv_layers.active
    uv_range = None
    if uv_layer is not None and len(uv_layer.data):
        us = [d.uv[0] for d in uv_layer.data]
        vs = [d.uv[1] for d in uv_layer.data]
        uv_range = {"u": [round(min(us), 4), round(max(us), 4)],
                    "v": [round(min(vs), 4), round(max(vs), 4)]}

    info = {
        "object": obj.name,
        "vertices": len(me.vertices),
        "polygons": len(me.polygons),
        "tris": sum(max(0, len(p.vertices) - 2) for p in me.polygons),
        "uv_layers": [u.name for u in me.uv_layers],
        "uv_range": uv_range,
        "materials": [m.name if m else None for m in me.materials],
        "vertex_groups": len(obj.vertex_groups),
        "shape_keys": len(me.shape_keys.key_blocks) if me.shape_keys else 0,
        "matrix_world_scale": [round(v, 5) for v in obj.matrix_world.to_scale()],
        "bounds": bounds_of(points),
    }
    info["height_m"] = round(info["bounds"][1][2] - info["bounds"][0][2], 4)
    return info


# --------------------------------------------------------------------------- preparation


def only_active(obj):
    """Deselect everything, select `obj`, make it active - operators act on the selection."""
    if bpy.context.object is not None and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    for other in bpy.context.view_layer.objects:
        other.select_set(False)
    obj.hide_viewport = False
    obj.hide_set(False)
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


def make_static(obj):
    """Strip the rig relationship and bake the world transform into the vertices.

    Order matters: the armature modifier must go BEFORE the pose could be evaluated into the mesh, and the
    parent must be cleared with the transform KEPT or the 0.01 armature scale is silently discarded - which
    is the difference between a 2 m body and a 200 m one.
    """
    only_active(obj)
    cleared_parent = obj.parent.name if obj.parent else None

    if obj.parent is not None:
        bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")

    removed_mods = []
    for modifier in list(obj.modifiers):
        if modifier.type == "ARMATURE":
            removed_mods.append(modifier.object.name if modifier.object else "(none)")
            obj.modifiers.remove(modifier)
        else:
            # A non-armature modifier left in place would be evaluated at export time.
            obj.modifiers.remove(modifier)

    groups = len(obj.vertex_groups)
    obj.vertex_groups.clear()

    keys = 0
    if obj.data.shape_keys is not None:
        keys = len(obj.data.shape_keys.key_blocks)
        only_active(obj)
        obj.shape_key_clear()

    only_active(obj)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    bpy.context.view_layer.update()

    log("unparented from %r, removed armature modifier(s) %s, cleared %d vertex groups, "
        "%d shape keys, applied transform" % (cleared_parent, removed_mods or "[]", groups, keys))
    return {"parent_cleared": cleared_parent, "armature_modifiers": removed_mods,
            "vertex_groups_cleared": groups, "shape_keys_cleared": keys}


def drop_everything_else(keep):
    """Delete every other object so the export cannot silently include scene furniture."""
    doomed = [o for o in bpy.data.objects if o is not keep]
    for obj in doomed:
        bpy.data.objects.remove(obj, do_unlink=True)
    for collection in (bpy.data.meshes, bpy.data.armatures):
        for block in list(collection):
            if block.users == 0:
                collection.remove(block)
    log("deleted %d other objects; %d mesh(es) remain" % (len(doomed), len(bpy.data.objects)))


def flatten_material(obj):
    """Replace image-texture references with a plain colour.

    An FBX/GLB that points at a texture path which does not travel with it is a common uploader complaint,
    and Meshy re-textures the model anyway - so the material is kept (the viewport is not grey) but its
    texture nodes are removed.
    """
    touched = []
    for slot in obj.material_slots:
        material = slot.material
        if material is None or not material.use_nodes:
            continue
        tree = material.node_tree
        removed = 0
        for node in list(tree.nodes):
            if node.type in {"TEX_IMAGE", "TEX_ENVIRONMENT"}:
                tree.nodes.remove(node)
                removed += 1
        principled = next((n for n in tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if principled is not None:
            colour = tuple(material.diffuse_color)
            principled.inputs["Base Color"].default_value = colour
            principled.inputs["Roughness"].default_value = 0.85
        touched.append({"material": material.name, "texture_nodes_removed": removed})
        log("flattened material %r (%d texture node(s) removed)" % (material.name, removed))
    for image in list(bpy.data.images):
        if image.users == 0:
            bpy.data.images.remove(image)
    return touched


# --------------------------------------------------------------------------- export


def export_fbx(obj, path):
    only_active(obj)
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=False,          # the scene now holds this mesh and nothing else
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_NONE",
        object_types={"MESH"},
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        use_tspace=True,
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="AUTO",
        embed_textures=False,
    )
    return path


def export_glb(obj, path):
    only_active(obj)
    bpy.ops.export_scene.gltf(
        filepath=path,
        export_format="GLB",
        use_selection=False,
        export_apply=True,
        export_yup=True,
        export_animations=False,
        export_skins=False,
        export_morph=False,
    )
    return path


def export_obj(obj, path):
    only_active(obj)
    bpy.ops.wm.obj_export(
        filepath=path,
        export_selected_objects=False,
        export_materials=True,
        export_uv=True,
        export_normals=True,
        forward_axis="NEGATIVE_Z",
        up_axis="Y",
    )
    return path


# --------------------------------------------------------------------------- verification


def verify_fbx(path):
    """Cold-read the FBX back into an empty scene. 'It exported' is not 'it imports'."""
    bpy.ops.wm.read_homefile(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not meshes:
        raise SystemExit("re-import produced no mesh - the FBX is not readable")
    body = max(meshes, key=lambda o: len(o.data.vertices))
    return {
        "empty_nodes": len([o for o in bpy.data.objects if o.type == "EMPTY"]),
        "armatures": len(armatures),
        "meshes": len(meshes),
        "report": measure(body),
    }


def pick_engine(scene):
    available = [i.identifier for i in
                 bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES", "BLENDER_WORKBENCH"):
        if candidate in available:
            scene.render.engine = candidate
            return candidate
    return scene.render.engine


def render_views(path, out_prefix, width=700, height=900):
    """Three orthogonal-ish views of the EXPORTED file, so the result is looked at rather than asserted."""
    bpy.ops.wm.read_homefile(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        raise SystemExit("nothing to render - re-import was empty")
    body = max(meshes, key=lambda o: len(o.data.vertices))
    points = world_points(body)
    low, high = bounds_of(points)
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    reach = max(high[i] - low[i] for i in range(3))

    scene = bpy.context.scene
    engine = pick_engine(scene)
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.film_transparent = False

    world = bpy.data.worlds.new("bg")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.18, 0.18, 0.20, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world

    sun_data = bpy.data.lights.new("sun", type="SUN")
    sun_data.energy = 3.5
    sun = bpy.data.objects.new("sun", sun_data)
    sun.rotation_euler = (0.9, 0.2, 0.7)
    bpy.context.collection.objects.link(sun)

    cam_data = bpy.data.cameras.new("cam")
    cam_data.lens = 60
    cam = bpy.data.objects.new("cam", cam_data)
    bpy.context.collection.objects.link(cam)
    scene.camera = cam

    views = {
        "front": Vector((0.0, -1.0, 0.0)),
        "side": Vector((-1.0, 0.0, 0.0)),
        "three_quarter": Vector((-0.85, -0.85, 0.25)),
    }
    os.makedirs(os.path.dirname(out_prefix), exist_ok=True)
    written = []
    distance = reach * 1.9
    for name, direction in views.items():
        cam.location = centre + direction.normalized() * distance
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = "%s-%s.png" % (out_prefix, name)
        bpy.ops.render.render(write_still=True)
        written.append(scene.render.filepath)
        log("rendered %s" % scene.render.filepath)
    return {"engine": engine, "views": written}


# --------------------------------------------------------------------------- entry point


def run(opts):
    rep = STATE["report"]
    rep["source_blend"] = opts.blend
    log("opening %s" % opts.blend)
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    target = bpy.data.objects.get(opts.object)
    if target is None:
        candidates = [o.name for o in bpy.data.objects if o.type == "MESH"]
        raise SystemExit("object %r not found. Meshes present: %s" % (opts.object, candidates))

    rep["source"] = measure(target)
    log("source %r verts=%d polys=%d uv=%s mats=%s world-scale=%.5f height=%.3fm"
        % (target.name, rep["source"]["vertices"], rep["source"]["polygons"],
           rep["source"]["uv_layers"], rep["source"]["materials"],
           rep["source"]["matrix_world_scale"][0], rep["source"]["height_m"]))
    if not rep["source"]["uv_layers"]:
        log("WARNING: source mesh has no UV layer")

    rep["prepared"] = make_static(target)
    drop_everything_else(target)
    rep["materials"] = flatten_material(target)

    rep["after_prepare"] = measure(target)
    log("after prepare: verts=%d uv=%s world-scale=%.5f height=%.3fm bounds=%s"
        % (rep["after_prepare"]["vertices"], rep["after_prepare"]["uv_layers"],
           rep["after_prepare"]["matrix_world_scale"][0], rep["after_prepare"]["height_m"],
           rep["after_prepare"]["bounds"]))

    os.makedirs(opts.outdir, exist_ok=True)
    written = {}
    for kind, function, extension in (("fbx", export_fbx, ".fbx"),
                                      ("glb", export_glb, ".glb"),
                                      ("obj", export_obj, ".obj")):
        path = os.path.join(opts.outdir, opts.stem + extension)
        try:
            function(target, path)
            size = os.path.getsize(path)
            written[kind] = {"path": path, "bytes": size, "mb": round(size / 1024 / 1024, 2)}
            log("WROTE %s (%.2f MB)" % (path, size / 1024 / 1024))
        except Exception as exc:  # noqa: BLE001 - one format failing must not lose the others
            written[kind] = {"path": path, "error": str(exc)}
            log("FAILED to write %s: %s" % (kind, exc))
    rep["written"] = written

    back = verify_fbx(written["fbx"]["path"])
    rep["reimport"] = back
    log("VERIFY re-imported: meshes=%d armatures=%d empties=%d verts=%d uv=%s height=%.3fm bounds=%s"
        % (back["meshes"], back["armatures"], back["empty_nodes"],
           back["report"]["vertices"], back["report"]["uv_layers"],
           back["report"]["height_m"], back["report"]["bounds"]))

    checks = {
        "has_uv": bool(back["report"]["uv_layers"]),
        "vertices_match": back["report"]["vertices"] == rep["after_prepare"]["vertices"],
        "polygons_match": back["report"]["polygons"] == rep["after_prepare"]["polygons"],
        "no_armature": back["armatures"] == 0,
        "single_mesh": back["meshes"] == 1,
        "scale_is_1": abs(back["report"]["matrix_world_scale"][0] - 1.0) < 0.001,
        "human_height": 1.5 <= back["report"]["height_m"] <= 2.5,
    }
    for name, value in checks.items():
        log("  check %-18s %s" % (name, "OK" if value else "FAIL"))
    rep["checks"] = checks
    rep["ok"] = all(checks.values())

    if opts.render:
        rep["renders"] = render_views(written["fbx"]["path"],
                                      os.path.join(opts.outdir, "renders", opts.stem))

    log("DONE ok=%s" % rep["ok"])


def main():
    opts = parse_opts()
    run(opts)
    path = os.path.join(opts.outdir, "export-report.json")
    os.makedirs(opts.outdir, exist_ok=True)
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(STATE["report"], handle, indent=2)
    log("report: %s" % path)


main()
