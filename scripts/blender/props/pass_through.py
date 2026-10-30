"""Light publish pass for props already inside their triangle budget.

One prop per Blender job: import from D: (read-only), remove the helper objects
the discovery probe flagged, apply the v5 scale, join to one mesh, put the pivot
at the bbox bottom-centre, fix materials, write the textures a material actually
uses, export SM_<AssetName>.fbx + <AssetName>.json + preview.png.

No decimation and no baking happen here.
"""
import argparse
import hashlib
import json
import math
import os
import re
import shutil
import sys
import time
import traceback

import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import pb_import  # noqa: E402
from pb_common import log, tri_count, write_json  # noqa: E402

ROLES = {
    "Base Color": "BaseColor",
    "Normal": "Normal",
    "Roughness": "Roughness",
    "Metallic": "Metallic",
    "Alpha": "Alpha",
    "Emission Color": "Emission",
    "Emission": "Emission",
}


def parse_args():
    a = argparse.ArgumentParser()
    a.add_argument("--fbx", required=True)
    a.add_argument("--relpath", required=True)
    a.add_argument("--name", required=True)
    a.add_argument("--out", required=True)
    a.add_argument("--category", required=True)
    a.add_argument("--subcategory", required=True)
    a.add_argument("--library-category", default="")
    a.add_argument("--scale", type=float, required=True)
    a.add_argument("--scale-source", default="")
    a.add_argument("--expected-bbox", required=True, help="x,y,z metres")
    a.add_argument("--expected-tris", type=int, default=0)
    a.add_argument("--helper-detail", default="")
    a.add_argument("--keep-helpers", action="store_true",
                   help="QA override: the flagged helpers are structural, keep them")
    a.add_argument("--rough-floor", type=float, default=0.2)
    a.add_argument("--preview-size", type=int, default=512)
    a.add_argument("--probe-only", action="store_true")
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    return a.parse_args(argv)


def _expected_box(text):
    vals = [float(v) for v in text.replace(" ", "").split(",") if v]
    if len(vals) != 3:
        raise ValueError("--expected-bbox needs 3 comma separated values")
    return vals


def _parse_helpers(text):
    out = []
    for piece in (text or "").split(";"):
        piece = piece.strip()
        m = re.match(r"^(.*?)\((.+)\)$", piece)
        if m:
            out.append({"name": m.group(1).strip(), "reason": m.group(2).strip()})
    return out


def _remove_helpers(helpers):
    removed, not_found = [], []
    for h in helpers:
        ob = bpy.data.objects.get(h["name"])
        if ob is None:
            hits = [o for o in bpy.data.objects if o.name.split(".")[0] == h["name"]]
            ob = hits[0] if hits else None
        if ob is None:
            not_found.append(h["name"])
            log("HELPER not found %s (%s)" % (h["name"], h["reason"]))
            continue
        removed.append({"name": ob.name, "reason": h["reason"], "type": ob.type,
                        "tris": tri_count(ob) if ob.type == 'MESH' else 0})
        log("HELPER removed %s type=%s reason=%s" % (ob.name, ob.type, h["reason"]))
        data = ob.data if ob.type == 'MESH' else None
        bpy.data.objects.remove(ob, do_unlink=True)
        if data is not None and data.users == 0:
            bpy.data.meshes.remove(data)
    return removed, not_found


def _bake_world_to_mesh(meshes, scale):
    """Bake parents/rotation/scale into mesh data so every object is identity."""
    for ob in meshes:
        if ob.data.users > 1:
            ob.data = ob.data.copy()
        mw = ob.matrix_world.copy()
        ob.parent = None
        ob.matrix_world = Matrix.Scale(float(scale), 4) @ mw
        ob.data.transform(ob.matrix_world)
        ob.matrix_world = Matrix.Identity(4)
    bpy.context.view_layer.update()


def _world_bbox(objs):
    pts = [ob.matrix_world @ Vector(c) for ob in objs for c in ob.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def _join(meshes, name):
    bpy.ops.object.select_all(action='DESELECT')
    for ob in meshes:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    ob = bpy.context.view_layer.objects.active
    ob.name = name
    ob.data.name = name
    return ob


def _pivot_bottom_centre(ob):
    lo, hi = _world_bbox([ob])
    offset = Vector(((lo.x + hi.x) / 2.0, (lo.y + hi.y) / 2.0, lo.z))
    ob.data.transform(Matrix.Translation(-offset))
    ob.matrix_world = Matrix.Identity(4)
    ob.location = (0.0, 0.0, 0.0)
    bpy.context.view_layer.update()
    return _world_bbox([ob])


def _principled(mat):
    if mat is None or not mat.use_nodes or mat.node_tree is None:
        return None
    return next((n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None)


def _set_scalar(node, name, value):
    sock = node.inputs.get(name)
    if sock is None:
        return False
    for link in list(sock.links):
        node.id_data.links.remove(link)
    sock.default_value = value
    return True


def _classify(mats):
    records = {}
    for mat in mats:
        p = _principled(mat)
        if p is None:
            kind = "unsupported"
            alpha = None
            alpha_linked = False
        else:
            sock = p.inputs.get("Alpha")
            alpha = None if sock is None else float(sock.default_value)
            alpha_linked = bool(sock is not None and sock.links)
            if alpha_linked:
                kind = "cutout"
            elif alpha is not None and alpha < 0.3:
                kind = "glass"
            elif alpha is not None and alpha < 0.999:
                kind = "translucent"
            else:
                kind = "opaque"
        base = p.inputs.get("Base Color") if p is not None else None
        records[mat.name] = {
            "original_name": mat.name,
            "kind": kind,
            "alpha": alpha,
            "alpha_linked": alpha_linked,
            "base_color": list(base.default_value) if base is not None else [1, 1, 1, 1],
            "base_color_linked": bool(base is not None and base.links),
        }
        log("MATERIAL %s kind=%s alpha=%s basecolor_linked=%s" % (
            mat.name, kind, "linked" if alpha_linked else alpha, records[mat.name]["base_color_linked"]))
    return records


def _apply_fixes(mats, records, rough_floor):
    stats = {"metallic_zeroed": 0, "rough_clamped_linked": 0, "rough_clamped_const": 0,
             "glass_roughness": 0}
    for mat in mats:
        p = _principled(mat)
        if p is None:
            continue
        if abs(float(p.inputs["Metallic"].default_value)) > 1e-6 or p.inputs["Metallic"].links:
            stats["metallic_zeroed"] += 1
        _set_scalar(p, "Metallic", 0.0)
        rec = records[mat.name]
        if rec["kind"] == "glass":
            _set_scalar(p, "Roughness", 0.05)
            rec["roughness"] = 0.05
            rec["roughness_linked"] = False
            stats["glass_roughness"] += 1
            if hasattr(mat, "surface_render_method"):
                mat.surface_render_method = 'BLENDED'
            if hasattr(mat, "blend_method"):
                mat.blend_method = 'BLEND'
            if hasattr(mat, "use_transparent_shadow"):
                mat.use_transparent_shadow = True
            continue
        sock = p.inputs.get("Roughness")
        if sock is None:
            rec["roughness"] = None
            rec["roughness_linked"] = False
            continue
        if sock.links:
            src = sock.links[0].from_socket
            src_node = sock.links[0].from_node
            for link in list(sock.links):
                mat.node_tree.links.remove(link)
            mx = mat.node_tree.nodes.new("ShaderNodeMath")
            mx.operation = 'MAXIMUM'
            mx.inputs[1].default_value = float(rough_floor)
            mx.location = (src_node.location.x + 220, src_node.location.y)
            mat.node_tree.links.new(src, mx.inputs[0])
            mat.node_tree.links.new(mx.outputs[0], sock)
            rec["roughness"] = None
            rec["roughness_linked"] = True
            rec["roughness_floor"] = float(rough_floor)
            stats["rough_clamped_linked"] += 1
        else:
            if float(sock.default_value) < rough_floor:
                sock.default_value = float(rough_floor)
                stats["rough_clamped_const"] += 1
            rec["roughness"] = float(sock.default_value)
            rec["roughness_linked"] = False
    log("FIXES %s" % stats)
    return stats


def _assign_material_names(mats, records, asset_name):
    """Deterministic numbering: glass M_<A>_Glass<n>, everything else M_<A>_<n>."""
    ordered = sorted(mats, key=lambda m: m.name)
    original = [m.name for m in ordered]
    kinds = [records[name]["kind"] for name in original]
    plan = []
    n_glass = n_plain = 0
    for mat, kind in zip(ordered, kinds):
        if kind == "glass":
            n_glass += 1
            plan.append((mat, "M_%s_Glass%d" % (asset_name, n_glass)))
        else:
            n_plain += 1
            plan.append((mat, "M_%s_%d" % (asset_name, n_plain)))
    # temporary names first so a final name cannot clash with a not-yet-renamed one
    for i, mat in enumerate(ordered):
        mat.name = "__pt_%d__" % i
    out = {}
    for i, (mat, final) in enumerate(plan):
        mat.name = final
        out[final] = records.pop(original[i])
    return out


def _role_for_socket(name):
    return ROLES.get(name, "Other")


def _roles_for_image(mat, node):
    """Which Principled input a TEX_IMAGE node ultimately feeds."""
    roles = set()
    stack = [(out, 0) for out in node.outputs]
    seen = set()
    while stack:
        sock, depth = stack.pop()
        if depth > 12:
            continue
        for link in sock.links:
            key = (link.to_node.name, link.to_socket.name)
            if key in seen:
                continue
            seen.add(key)
            to_node, to_sock = link.to_node, link.to_socket
            if to_node.type == 'BSDF_PRINCIPLED':
                roles.add(_role_for_socket(to_sock.name))
                continue
            if to_node.type in ('OUTPUT_MATERIAL', 'GROUP_OUTPUT'):
                roles.add("Other")
                continue
            for out in to_node.outputs:
                stack.append((out, depth + 1))
    return roles or {"Other"}


def _image_ext(img):
    src = (img.filepath or "").lower()
    ext = os.path.splitext(src)[1]
    if ext in (".png", ".jpg", ".jpeg"):
        return ext.lstrip(".")
    fmt = (getattr(img, "file_format", "") or "").upper()
    if fmt in ("JPEG", "JPG"):
        return "jpg"
    if fmt == "PNG":
        return "png"
    return "png"


def _sha1_file(path):
    h = hashlib.sha1()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def _save_image(img, dest, ext):
    os.makedirs(os.path.dirname(dest), exist_ok=True)
    src = bpy.path.abspath(img.filepath) if img.filepath else ""
    packed = bool(getattr(img, "packed_file", None))
    if (not packed and src and os.path.isfile(src)
            and os.path.splitext(src)[1].lower() in (".png", ".jpg", ".jpeg")):
        shutil.copy2(src, dest)
    else:
        img.filepath_raw = dest
        img.file_format = 'JPEG' if ext == "jpg" else 'PNG'
        img.save()
    if not os.path.isfile(dest) or os.path.getsize(dest) == 0:
        raise RuntimeError("texture write failed: %s" % dest)
    return os.path.getsize(dest)


def _export_textures(ob, records, asset_name, out_dir):
    tex_dir = os.path.join(out_dir, "Textures")
    os.makedirs(tex_dir, exist_ok=True)
    mats = sorted([s.material for s in ob.material_slots if s.material is not None],
                  key=lambda m: m.name)
    cache = {}
    index = 0
    out = []
    for mat in mats:
        if not mat.use_nodes or not mat.node_tree:
            continue
        nodes = sorted([n for n in mat.node_tree.nodes if n.type == 'TEX_IMAGE'],
                       key=lambda n: n.name)
        for node in nodes:
            img = node.image
            if img is None:
                continue
            roles = _roles_for_image(mat, node)
            for role in sorted(roles):
                key = (img.name, role)
                if key in cache:
                    node.image = cache[key]["image"]
                    cache[key]["materials"].add(mat.name)
                    continue
                index += 1
                ext = _image_ext(img)
                filename = "T_%s_%d_%s.%s" % (asset_name, index, role, ext)
                dest = os.path.join(tex_dir, filename)
                if not _image_loaded(img):
                    raise RuntimeError("image has no data after relink: %s (material %s)" % (
                        img.name, mat.name))
                size = _save_image(img, dest, ext)
                new = bpy.data.images.load(dest, check_existing=False)
                new.name = filename
                new.colorspace_settings.name = (
                    'sRGB' if role == "BaseColor" else 'Non-Color')
                if role == "Normal":
                    new.colorspace_settings.name = 'Non-Color'
                src_path = bpy.path.abspath(img.filepath) if img.filepath else ""
                src_ok = bool(src_path and os.path.isfile(src_path))
                node.image = new
                cache[key] = {"image": new, "file": filename, "role": role,
                              "colorspace": new.colorspace_settings.name,
                              "bytes": size, "materials": {mat.name},
                              "sha1": _sha1_file(dest),
                              "source_path": src_path if src_ok else None,
                              "source_reason": None if src_ok else (
                                  "packed/embedded image"
                                  if getattr(img, "packed_file", None)
                                  else "source filepath missing or not a file")}
                log("TEXTURE %s role=%s <- %s" % (filename, role, img.name))
    for key, rec in cache.items():
        out.append({"file": rec["file"], "role": rec["role"],
                    "colorspace": rec["colorspace"], "bytes": rec["bytes"],
                    "sha1": rec["sha1"], "source_path": rec["source_path"],
                    "source_reason": rec["source_reason"],
                    "source_image": key[0], "materials": sorted(rec["materials"])})
    if not out:
        log("TEXTURE none (procedural / constant materials)")
    return out


def export_fbx(path, ob):
    bpy.ops.object.select_all(action='DESELECT')
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={'MESH'},
        use_mesh_modifiers=False,
        mesh_smooth_type='OFF',
        use_tspace=True,
        add_leaf_bones=False,
        apply_scale_options='FBX_SCALE_ALL',
        axis_forward='-Z',
        axis_up='Y',
        embed_textures=False,
        path_mode='STRIP',
        bake_anim=False,
        use_custom_props=False,
    )
    log("FBX wrote %s bytes=%d" % (path, os.path.getsize(path)))


def roundtrip(path, ob):
    expected = {
        "tris": tri_count(ob),
        "uv": [len(ob.data.uv_layers)],
        "materials": sorted({s.material.name for s in ob.material_slots
                             if s.material is not None}),
        "bbox": pb_import.bbox_of([ob]),
    }
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    meshes = [o for o in bpy.data.objects if o.type == 'MESH']
    if not meshes:
        raise RuntimeError("round-trip FBX imported no meshes")
    actual_tris = sum(tri_count(o) for o in meshes)
    actual_uv = [len(o.data.uv_layers) for o in meshes]
    actual_mats = sorted({s.material.name for o in meshes for s in o.material_slots
                          if s.material is not None})
    actual_box = pb_import.bbox_of(meshes)
    max_diff = max(abs(a - b) for a, b in zip(
        expected["bbox"]["min"] + expected["bbox"]["max"],
        actual_box["min"] + actual_box["max"]))
    uv_ok = sorted(set(actual_uv)) == sorted(set(expected["uv"]))
    result = {
        "tris_equal": actual_tris == expected["tris"],
        "uv_equal": uv_ok,
        "materials_equal": actual_mats == expected["materials"],
        "bbox_within_1mm": max_diff <= 0.001,
        "expected_tris": expected["tris"], "actual_tris": actual_tris,
        "expected_uv": expected["uv"], "actual_uv": actual_uv,
        "expected_materials": expected["materials"], "actual_materials": actual_mats,
        "bbox_max_diff_mm": round(max_diff * 1000.0, 5),
        "mesh_objects": len(meshes),
    }
    result["pass"] = bool(result["tris_equal"] and result["uv_equal"]
                          and result["materials_equal"] and result["bbox_within_1mm"])
    log("ROUNDTRIP pass=%s tris=%d/%d uv=%s mats=%d/%d bbox_diff_mm=%.4f" % (
        result["pass"], actual_tris, expected["tris"], uv_ok,
        len(actual_mats), len(expected["materials"]), max_diff * 1000.0))
    return result


def _human_figure(height=1.8):
    parts = []

    def cube(name, scale, loc):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=loc)
        ob = bpy.context.object
        ob.name = name
        ob.scale = scale
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        parts.append(ob)

    cube("figure_torso", (0.18, 0.10, 0.30), (0, 0, 1.25))
    cube("figure_hips", (0.17, 0.095, 0.09), (0, 0, 0.91))
    cube("figure_leg_l", (0.065, 0.07, 0.45), (-0.085, 0, 0.45))
    cube("figure_leg_r", (0.065, 0.07, 0.45), (0.085, 0, 0.45))
    cube("figure_arm_l", (0.045, 0.045, 0.28), (-0.225, 0, 1.22))
    cube("figure_arm_r", (0.045, 0.045, 0.28), (0.225, 0, 1.22))
    bpy.ops.mesh.primitive_cylinder_add(radius=0.045, depth=0.10, location=(0, 0, 1.58))
    bpy.context.object.name = "figure_neck"
    parts.append(bpy.context.object)
    bpy.ops.mesh.primitive_uv_sphere_add(radius=0.095, location=(0, 0, 1.705))
    bpy.context.object.name = "figure_head"
    parts.append(bpy.context.object)
    # join into an identity-transform root so no part's scale rescales the rest
    mesh = bpy.data.meshes.new("ScaleFigure_1m80")
    root = bpy.data.objects.new("ScaleFigure_1m80", mesh)
    bpy.context.scene.collection.objects.link(root)
    bpy.ops.object.select_all(action='DESELECT')
    for ob in parts + [root]:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.ops.object.join()
    fig = bpy.context.object
    fig.name = "ScaleFigure_1m80"
    mat = bpy.data.materials.new("figure_grey")
    mat.use_nodes = True
    p = _principled(mat)
    p.inputs["Base Color"].default_value = (0.50, 0.52, 0.55, 1.0)
    p.inputs["Roughness"].default_value = 0.7
    p.inputs["Metallic"].default_value = 0.0
    fig.data.materials.clear()
    fig.data.materials.append(mat)
    return fig


def render_preview(ob, box, out_dir, size):
    lo, hi = box
    dims = hi - lo
    max_dim = max(dims.x, dims.y, dims.z)
    # Glass with a very low source alpha is technically right but reads as an
    # empty hole in a QA render. Lift the alpha for the preview only; the FBX
    # and the JSON keep the source value.
    preview_alpha_floor = 0.25
    restored = []
    for slot in ob.material_slots:
        mat = slot.material
        p = _principled(mat)
        if p is None:
            continue
        sock = p.inputs.get("Alpha")
        if sock is None or sock.links:
            continue
        if float(sock.default_value) < preview_alpha_floor:
            restored.append((sock, float(sock.default_value), mat))
            sock.default_value = preview_alpha_floor
            if hasattr(mat, "surface_render_method"):
                mat.surface_render_method = 'BLENDED'
            if hasattr(mat, "blend_method"):
                mat.blend_method = 'BLEND'
    fig_x = hi.x + max(0.35, 0.10 * max_dim) + 0.10
    fig = _human_figure()
    fig.location = (fig_x, 0.0, 0.0)

    ground_size = max(3.0, 2.2 * max_dim + 1.2)
    bpy.ops.mesh.primitive_plane_add(size=ground_size, location=(0, 0, -0.002))
    ground = bpy.context.object
    ground.name = "PreviewGround"
    gmat = bpy.data.materials.new("preview_ground")
    gmat.use_nodes = True
    gp = _principled(gmat)
    gp.inputs["Base Color"].default_value = (0.27, 0.28, 0.30, 1.0)
    gp.inputs["Roughness"].default_value = 0.9
    gp.inputs["Metallic"].default_value = 0.0
    ground.data.materials.append(gmat)

    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_EEVEE'
    scene.render.resolution_x = size
    scene.render.resolution_y = size
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = False
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGB'
    try:
        scene.eevee.taa_render_samples = 16
    except AttributeError:
        pass
    scene.view_settings.view_transform = 'Standard'
    scene.view_settings.look = 'None'

    world = bpy.data.worlds.new("preview_world")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.42, 0.44, 0.47, 1.0)
    bg.inputs[1].default_value = 0.7

    sun_data = bpy.data.lights.new("preview_sun", 'SUN')
    sun_data.energy = 2.0
    sun_data.angle = math.radians(12)
    sun = bpy.data.objects.new("preview_sun", sun_data)
    scene.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(52), 0, math.radians(38))

    fill_data = bpy.data.lights.new("preview_fill", 'AREA')
    fill_data.energy = 140.0
    fill_data.size = max(1.5, 0.8 * max_dim)
    fill = bpy.data.objects.new("preview_fill", fill_data)
    scene.collection.objects.link(fill)
    fill.location = (fig_x - max_dim, -1.8 * max_dim, 2.0 * max_dim)
    fill.rotation_euler = (math.radians(60), 0, math.radians(-30))

    # union bounds of prop + figure
    umin = Vector((min(lo.x, fig_x - 0.2), min(lo.y, -0.2), 0.0))
    umax = Vector((max(hi.x, fig_x + 0.2), max(hi.y, 0.2), max(hi.z, 1.8)))
    centre = (umin + umax) / 2.0
    radius = (umax - umin).length / 2.0
    cam_data = bpy.data.cameras.new("preview_cam")
    cam_data.lens = 50.0
    cam_data.sensor_width = 36.0
    cam = bpy.data.objects.new("preview_cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    yaw, pitch = math.radians(35.0), math.radians(18.0)
    direction = Vector((math.sin(yaw) * math.cos(pitch),
                        -math.cos(yaw) * math.cos(pitch),
                        math.sin(pitch)))
    fov = 2.0 * math.atan(cam_data.sensor_width / (2.0 * cam_data.lens))
    dist = radius / math.tan(fov / 2.0) * 1.28
    cam.location = centre + direction * dist
    cam.rotation_euler = (centre - cam.location).to_track_quat('-Z', 'Y').to_euler()

    path = os.path.join(out_dir, "preview.png")
    scene.render.filepath = path
    t0 = time.time()
    bpy.ops.render.render(write_still=True)
    log("PREVIEW %s %.1fs %.0fpx" % (path, time.time() - t0, size))
    for sock, value, _mat in restored:
        sock.default_value = value
    return path, fig_x, preview_alpha_floor


def _material_json(records, textures):
    out = []
    for name in sorted(records):
        rec = records[name]
        if rec is None:
            continue
        mats_tex = [{"file": t["file"], "role": t["role"],
                     "colorspace": t["colorspace"], "sha1": t.get("sha1"),
                     "source_path": t.get("source_path"),
                     "source_reason": t.get("source_reason")}
                    for t in textures if name in t["materials"]]
        out.append({
            "name": name,
            "original_name": rec["original_name"],
            "base_color": [round(float(v), 6) for v in rec["base_color"]],
            "base_color_linked": rec["base_color_linked"],
            "roughness": rec.get("roughness"),
            "roughness_linked": rec.get("roughness_linked"),
            "roughness_floor": rec.get("roughness_floor"),
            "alpha": rec["alpha"],
            "alpha_linked": rec["alpha_linked"],
            "metallic": 0.0,
            "glass": rec["kind"] == "glass",
            "translucent": rec["kind"] == "translucent",
            "cutout": rec["kind"] == "cutout",
            "textures": mats_tex,
        })
    return out


def _image_loaded(img):
    """True when the image has decoded pixels. has_data lags a reload in headless runs."""
    if img is None:
        return False
    try:
        if not img.size or img.size[0] <= 0 or img.size[1] <= 0:
            img.reload()
        return bool(img.size and img.size[0] > 0 and img.size[1] > 0)
    except (AttributeError, RuntimeError):
        return False


def probe(args):
    pb_import.clear_scene()
    meshes = pb_import.import_fbx(args.fbx)
    row = pb_import.inventory_row(args.relpath)
    if row is not None:
        pb_import.relink_images(meshes, row)
    missing = []
    for ob in meshes:
        for slot in ob.material_slots:
            m = slot.material
            if m is None or not m.use_nodes:
                continue
            for node in m.node_tree.nodes:
                if node.type == 'TEX_IMAGE' and node.image is not None:
                    if not _image_loaded(node.image):
                        missing.append(node.image.name)
    result = {
        "relpath": args.relpath,
        "tris": sum(tri_count(ob) for ob in meshes),
        "uv_layers": sorted({len(ob.data.uv_layers) for ob in meshes}),
        "objects": [{"name": ob.name, "type": ob.type} for ob in bpy.data.objects],
        "missing_after_relink": sorted(set(missing)),
        "material_count": len({s.material.name for ob in meshes
                               for s in ob.material_slots if s.material is not None}),
    }
    write_json(os.path.join(args.out, "probe.json"), result)
    log("PROBE missing=%s uv=%s tris=%d" % (
        result["missing_after_relink"], result["uv_layers"], result["tris"]))
    return result


def _images_of(meshes):
    out = []
    for ob in meshes:
        for slot in ob.material_slots:
            m = slot.material
            if m is None or not m.use_nodes or not m.node_tree:
                continue
            for node in m.node_tree.nodes:
                if node.type == 'TEX_IMAGE' and node.image is not None:
                    out.append(node.image)
    return out


def _bad_image_count(meshes):
    return len({img.name for img in _images_of(meshes) if not _image_loaded(img)})


def run(args):
    t0 = time.time()
    exp = _expected_box(args.expected_bbox)
    helpers = _parse_helpers(args.helper_detail)
    os.makedirs(args.out, exist_ok=True)

    pb_import.clear_scene()
    meshes = pb_import.import_fbx(args.fbx)
    log("START %s meshes=%d tris=%d" % (args.relpath, len(meshes),
                                        sum(tri_count(ob) for ob in meshes)))
    row = pb_import.inventory_row(args.relpath)
    missing_before = _bad_image_count(meshes)
    relink = pb_import.relink_images(meshes, row)
    relink["before"] = missing_before
    relink["after"] = _bad_image_count(meshes)

    if args.keep_helpers:
        kept = []
        for h in helpers:
            ob = bpy.data.objects.get(h["name"])
            if ob is None:
                hits = [o for o in bpy.data.objects if o.name.split(".")[0] == h["name"]]
                ob = hits[0] if hits else None
            kept.append({"name": h["name"], "reason": h["reason"],
                         "type": ob.type if ob is not None else "missing",
                         "tris": tri_count(ob) if ob is not None and ob.type == 'MESH' else 0})
            log("HELPER kept %s reason=%s" % (h["name"], h["reason"]))
        removed, not_found = [], []
    else:
        kept = []
        removed, not_found = _remove_helpers(helpers)
    meshes = [ob for ob in bpy.data.objects if ob.type == 'MESH']
    if not meshes:
        raise RuntimeError("no mesh objects left after helper removal")
    mats = []
    for ob in meshes:
        for slot in ob.material_slots:
            if slot.material is not None and slot.material not in mats:
                mats.append(slot.material)
    records = _classify(mats)
    fix_stats = _apply_fixes(mats, records, args.rough_floor)

    _bake_world_to_mesh(meshes, args.scale)
    ob = _join(meshes, "SM_%s" % args.name)
    lo, hi = _pivot_bottom_centre(ob)
    size = hi - lo
    bbox_after = {"min": [lo.x, lo.y, lo.z], "max": [hi.x, hi.y, hi.z],
                  "size": [size.x, size.y, size.z]}
    diffs = [abs(a - b) for a, b in zip(bbox_after["size"], exp)]
    tol = max(0.01 * max(exp), 0.0005)
    bbox_ok = all(d <= tol for d in diffs)
    log("BBOX size=%s expected=%s max_diff=%.4f mm tol=%.4f mm ok=%s" % (
        [round(v, 5) for v in bbox_after["size"]], exp,
        max(diffs) * 1000.0, tol * 1000.0, bbox_ok))
    if not bbox_ok:
        raise RuntimeError("bbox %.5f x %.5f x %.5f != expected %s (max diff %.2f mm > %.2f mm)" % (
            size.x, size.y, size.z, exp, max(diffs) * 1000.0, tol * 1000.0))

    final_tris = tri_count(ob)
    log("JOIN tris=%d materials=%d uv=%d" % (
        final_tris, len(ob.material_slots), len(ob.data.uv_layers)))

    records = _assign_material_names(mats, records, args.name)
    # some slots can share a material; records is keyed by the final name
    textures = _export_textures(ob, records, args.name, args.out)

    for mat in [s.material for s in ob.material_slots if s.material is not None]:
        rec = records.get(mat.name)
        if rec is not None:
            rec["texture_roles"] = sorted({t["role"] for t in textures
                                           if mat.name in t["materials"]})

    fbx_path = os.path.join(args.out, "SM_%s.fbx" % args.name)
    export_fbx(fbx_path, ob)
    uv_count = len(ob.data.uv_layers)
    preview_path, fig_x, preview_alpha_floor = render_preview(
        ob, (lo, hi), args.out, args.preview_size)
    result_rt = roundtrip(fbx_path, ob)

    materials = _material_json(records, textures)
    kinds = [r["kind"] for r in records.values() if r]
    flags = sorted({k for k in kinds if k in ("glass", "translucent", "cutout")})
    if uv_count == 0:
        flags.append("no_uv")
    if not textures:
        flags.append("no_textures")
    if relink["before"] or relink["after"]:
        flags.append("relinked_images")
    if not_found:
        flags.append("helper_not_found")
    if kept:
        flags.append("helper_removal_refused")

    report = {
        "status": "PASS" if result_rt["pass"] else "FAIL",
        "tool": "pass_through",
        "asset_name": args.name,
        "source": {"relpath": args.relpath, "fbx": os.path.abspath(args.fbx),
                   "library_category": args.library_category or args.category},
        "published": {"category": args.category, "subcategory": args.subcategory},
        "tris": {"source": args.expected_tris, "final": final_tris,
                 "helpers_removed": sum(r["tris"] for r in removed)},
        "bbox_m": bbox_after,
        "expected_bbox_m": exp,
        "bbox_max_diff_mm": round(max(diffs) * 1000.0, 4),
        "bbox_pct": [round(100.0 * d / e, 4) if e else 0.0 for d, e in zip(diffs, exp)],
        "scale_factor": args.scale,
        "scale_source": args.scale_source,
        "helpers_removed": removed,
        "helpers_kept": kept,
        "helpers_not_found": not_found,
        "materials": materials,
        "material_kinds": {k: kinds.count(k) for k in sorted(set(kinds))},
        "material_fixes": fix_stats,
        "textures": textures,
        "uv_layers": uv_count,
        "relink": {k: v for k, v in relink.items() if k != "relinked"},
        "flags": flags,
        "roundtrip": result_rt,
        "publish_time": time.strftime("%Y-%m-%dT%H:%M:%S"),
        "total_seconds": round(time.time() - t0, 2),
        "outputs": {"fbx": os.path.basename(fbx_path),
                    "preview": os.path.basename(preview_path),
                    "textures": "Textures"},
        "preview": {"size_px": args.preview_size,
                    "glass_alpha_floor": preview_alpha_floor,
                    "figure_height_m": 1.8},
    }
    write_json(os.path.join(args.out, "%s.json" % args.name), report)
    log("STATUS %s total=%.1fs" % (report["status"], report["total_seconds"]))
    return 0 if report["status"] == "PASS" else 2


def main():
    args = parse_args()
    os.makedirs(args.out, exist_ok=True)
    try:
        if args.probe_only:
            probe(args)
            return 0
        return run(args)
    except Exception as exc:
        err = {"status": "ERROR", "tool": "pass_through",
               "asset_name": args.name, "source": {"relpath": args.relpath},
               "error": "%s: %s" % (type(exc).__name__, exc),
               "traceback": traceback.format_exc(),
               "publish_time": time.strftime("%Y-%m-%dT%H:%M:%S")}
        try:
            write_json(os.path.join(args.out, "error.json"), err)
        except OSError:
            pass
        log("STATUS ERROR %s" % err["error"])
        log(err["traceback"])
        return 1


if __name__ == "__main__":
    sys.exit(main())
