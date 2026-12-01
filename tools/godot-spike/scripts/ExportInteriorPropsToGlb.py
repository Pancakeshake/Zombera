"""ExportInteriorPropsToGlb.py — G26 Headless Blender 5.1 batch exporter for Zombera's
55 curated game-ready interior props (interior-prop-bindings.json v22 -> 51 unique .glb meshes).

Run ONCE in a single Blender process (NEVER spawn per-prop Blender processes):
  & "C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" --background --python ExportInteriorPropsToGlb.py --
"""

import argparse
import datetime
import glob
import json
import math
import os
import re
import sys
import traceback

import bpy
from mathutils import Matrix, Vector


def make_slug(raw: str) -> str:
    return re.sub(r"[^a-z0-9]", "-", (raw or "").lower()).strip("-")


def index_condran_props(props_root: str) -> dict:
    index = {}
    if not os.path.isdir(props_root):
        return index
    for cat in os.listdir(props_root):
        cat_dir = os.path.join(props_root, cat)
        if not os.path.isdir(cat_dir):
            continue
        for sub in os.listdir(cat_dir):
            sub_dir = os.path.join(cat_dir, sub)
            if not os.path.isdir(sub_dir):
                continue
            for asset in os.listdir(sub_dir):
                asset_dir = os.path.join(sub_dir, asset)
                if not os.path.isdir(asset_dir):
                    continue
                index[make_slug(f"{cat}-{sub}-{asset}")] = asset_dir
                meta_path = os.path.join(asset_dir, f"{asset}.json")
                if os.path.isfile(meta_path):
                    try:
                        with open(meta_path, "r", encoding="utf-8") as mf:
                            meta = json.load(mf)
                        pub = meta.get("published") or {}
                        c2 = pub.get("category") or cat
                        s2 = pub.get("subcategory") or sub
                        a2 = meta.get("asset_name") or asset
                        index[make_slug(f"{c2}-{s2}-{a2}")] = asset_dir
                    except Exception:
                        pass
    return index


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def find_prop_assets(prop_dir: str):
    meta = {}
    meta_files = [
        f for f in glob.glob(os.path.join(prop_dir, "*.json"))
        if os.path.basename(f).lower() != "library-map.json"
    ]
    if meta_files:
        try:
            with open(meta_files[0], "r", encoding="utf-8") as f:
                meta = json.load(f)
        except Exception:
            meta = {}

    fbx_path = None
    outs = meta.get("outputs") or {}
    if outs.get("fbx"):
        cand = os.path.join(prop_dir, outs["fbx"])
        if os.path.isfile(cand):
            fbx_path = cand
    if not fbx_path:
        fbxs = [
            f for f in glob.glob(os.path.join(prop_dir, "*.fbx"))
            if "_lod" not in os.path.basename(f).lower()
        ]
        if not fbxs:
            fbxs = glob.glob(os.path.join(prop_dir, "*.fbx"))
        if fbxs:
            fbx_path = fbxs[0]

    tex_roles = {}
    tex_dir = os.path.join(prop_dir, "Textures")
    for entry in (meta.get("textures") or []):
        role = (entry.get("role") or "").lower()
        fname = entry.get("file") or ""
        for base in (tex_dir, prop_dir):
            cand = os.path.join(base, fname)
            if fname and os.path.isfile(cand):
                tex_roles[role] = cand
                break

    if os.path.isdir(tex_dir):
        for fn in os.listdir(tex_dir):
            fl = fn.lower()
            full = os.path.join(tex_dir, fn)
            if not os.path.isfile(full) or not fl.endswith((".png", ".jpg", ".jpeg")):
                continue
            if "basecolor" in fl or "albedo" in fl or "diffuse" in fl:
                tex_roles.setdefault("basecolor", full)
            elif "normal" in fl:
                tex_roles.setdefault("normal", full)
            elif "roughness" in fl:
                tex_roles.setdefault("roughness", full)
            elif "metallic" in fl:
                tex_roles.setdefault("metallicsmoothness", full)

    return meta, fbx_path, tex_roles


def measure_gltf_bounds(mesh_obj):
    # glTF Y-up: gx = bx, gy = bz, gz = -by
    verts = mesh_obj.data.vertices
    if not verts:
        return Vector((0, 0, 0)), Vector((0, 0, 0)), Vector((0, 0, 0)), Vector((0, 0, 0))
    mn = [1e18, 1e18, 1e18]
    mx = [-1e18, -1e18, -1e18]
    for v in verts:
        gx, gy, gz = v.co.x, v.co.z, -v.co.y
        if gx < mn[0]: mn[0] = gx
        if gy < mn[1]: mn[1] = gy
        if gz < mn[2]: mn[2] = gz
        if gx > mx[0]: mx[0] = gx
        if gy > mx[1]: mx[1] = gy
        if gz > mx[2]: mx[2] = gz
    vmin = Vector(mn)
    vmax = Vector(mx)
    size = vmax - vmin
    center = (vmin + vmax) * 0.5
    return vmin, vmax, size, center


def transform_mesh_vertices(mesh_obj, mat4: Matrix):
    mesh_obj.data.transform(mat4)
    mesh_obj.data.update()


def canonicalize_mesh(mesh_obj, meta: dict, spec: dict):
    # Bake object world transform into mesh vertices first
    if mesh_obj.matrix_world != Matrix.Identity(4):
        transform_mesh_vertices(mesh_obj, mesh_obj.matrix_world.copy())
        mesh_obj.matrix_world = Matrix.Identity(4)

    vmin, vmax, size, center = measure_gltf_bounds(mesh_obj)
    cur_max = max(size.x, size.y, size.z, 1e-4)

    want_arr = ((meta.get("bbox_m") or {}).get("size")) or spec.get("fallbackSize") or []
    want_max = max([float(x) for x in want_arr[:3]]) if len(want_arr) >= 3 else 0.0
    if want_max > 0.05 and (cur_max > want_max * 2.8 or cur_max < want_max * 0.35):
        s = want_max / cur_max
        transform_mesh_vertices(mesh_obj, Matrix.Scale(s, 4))
        vmin, vmax, size, center = measure_gltf_bounds(mesh_obj)

    # Center X/Z and seat bottom flush at Y=0 (Blender Z = glTF Y, Blender Y = -glTF Z)
    transform_mesh_vertices(mesh_obj, Matrix.Translation((-center.x, center.z, -vmin.y)))
    vmin, vmax, size, center = measure_gltf_bounds(mesh_obj)

    # Align mode: Blender rotZ(+theta) === Three.js/glTF/Godot rotY(+theta)
    align_mode = spec.get("alignMode") or ""
    if align_mode == "wideX" and size.z > size.x * 1.12:
        transform_mesh_vertices(mesh_obj, Matrix.Rotation(math.radians(90.0), 4, "Z"))
        vmin, vmax, size, center = measure_gltf_bounds(mesh_obj)
    elif align_mode == "longZ" and size.x > size.z * 1.12:
        transform_mesh_vertices(mesh_obj, Matrix.Rotation(math.radians(90.0), 4, "Z"))
        vmin, vmax, size, center = measure_gltf_bounds(mesh_obj)

    # backHigh: orient tall back toward -Z (glTF)
    if spec.get("backHigh") and size.y > 0.05:
        thresh = size.y * 0.70
        sx = sz = 0.0
        cnt = 0
        for v in mesh_obj.data.vertices:
            if v.co.z >= thresh:
                sx += v.co.x
                sz += -v.co.y
                cnt += 1
        if cnt > 0:
            hx, hz = sx / cnt, sz / cnt
            back_fix = 0.0
            if spec.get("role") == "chair" and abs(hx) > abs(hz) * 1.35 and abs(hx) > size.x * 0.04:
                back_fix = 90.0 if hx > 0.0 else -90.0
            elif hz > size.z * 0.04:
                back_fix = 180.0
            if back_fix != 0.0:
                transform_mesh_vertices(mesh_obj, Matrix.Rotation(math.radians(back_fix), 4, "Z"))
                vmin, vmax, size, center = measure_gltf_bounds(mesh_obj)

    # modestyFront: orient solid front panel toward +Z (customer side)
    if spec.get("modestyFront") and size.y > 0.05:
        lo_y, hi_y = size.y * 0.12, size.y * 0.65
        sz = 0.0
        cnt = 0
        for v in mesh_obj.data.vertices:
            if lo_y <= v.co.z <= hi_y:
                sz += -v.co.y
                cnt += 1
        if cnt > 0 and (sz / cnt) < -size.z * 0.03:
            transform_mesh_vertices(mesh_obj, Matrix.Rotation(math.radians(180.0), 4, "Z"))
            vmin, vmax, size, center = measure_gltf_bounds(mesh_obj)

    # Final exact floor seat & X/Z centering
    transform_mesh_vertices(mesh_obj, Matrix.Translation((-center.x, center.z, -vmin.y)))
    return measure_gltf_bounds(mesh_obj)


def count_tris(mesh_obj) -> int:
    mesh = mesh_obj.data
    mesh.calc_loop_triangles()
    return len(mesh.loop_triangles)


def decimate_if_needed(mesh_obj, max_tris: int = 12000) -> int:
    tris = count_tris(mesh_obj)
    if tris <= max_tris:
        return tris
    ratio = max(0.12, min(0.95, 10000.0 / float(tris)))
    mod = mesh_obj.modifiers.new(name="G26Decimate", type="DECIMATE")
    mod.decimate_type = "COLLAPSE"
    mod.ratio = ratio
    bpy.context.view_layer.objects.active = mesh_obj
    mesh_obj.select_set(True)
    bpy.ops.object.modifier_apply(modifier=mod.name)
    return count_tris(mesh_obj)


def load_resized_image(path: str, max_dim: int, colorspace: str):
    img = bpy.data.images.load(path, check_existing=False)
    img.colorspace_settings.name = colorspace
    w, h = img.size[0], img.size[1]
    if max(w, h) > max_dim and w > 0 and h > 0:
        scale = float(max_dim) / float(max(w, h))
        nw = max(32, int(round(w * scale)))
        nh = max(32, int(round(h * scale)))
        img.scale(nw, nh)
    try:
        img.pack()
    except Exception:
        pass
    return img


def bind_atlas_pbr_material(mesh_obj, prop_id: str, tex_roles: dict, max_dim: int, role: str) -> list:
    bound = []
    if not tex_roles:
        return bound

    mat = bpy.data.materials.new(name=f"M_{prop_id}")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out_node = nt.nodes.new("ShaderNodeOutputMaterial")
    out_node.location = (400, 0)
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (100, 0)
    bsdf.inputs["Metallic"].default_value = 0.06
    bsdf.inputs["Roughness"].default_value = 0.64
    nt.links.new(bsdf.outputs["BSDF"], out_node.inputs["Surface"])

    if "basecolor" in tex_roles:
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.location = (-320, 220)
        img = load_resized_image(tex_roles["basecolor"], max_dim, "sRGB")
        tex.image = img
        nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
        if role in ("decor", "plant"):
            nt.links.new(tex.outputs["Alpha"], bsdf.inputs["Alpha"])
        bound.append("BaseColor")

    if "roughness" in tex_roles:
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.location = (-320, -40)
        tex.image = load_resized_image(tex_roles["roughness"], max_dim, "Non-Color")
        nt.links.new(tex.outputs["Color"], bsdf.inputs["Roughness"])
        bound.append("Roughness")

    if "normal" in tex_roles:
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.location = (-520, -320)
        tex.image = load_resized_image(tex_roles["normal"], max_dim, "Non-Color")
        nmap = nt.nodes.new("ShaderNodeNormalMap")
        nmap.location = (-200, -320)
        nmap.inputs["Strength"].default_value = 0.75
        nt.links.new(tex.outputs["Color"], nmap.inputs["Color"])
        nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
        bound.append("Normal")

    mesh_obj.data.materials.clear()
    mesh_obj.data.materials.append(mat)
    for poly in mesh_obj.data.polygons:
        poly.material_index = 0
    return bound


def export_one_prop(prop_id: str, prop_keys: list, spec: dict, prop_dir: str, out_dir: str, max_tris: int):
    clear_scene()
    meta, fbx_path, tex_roles = find_prop_assets(prop_dir)
    if not fbx_path or not os.path.isfile(fbx_path):
        raise RuntimeError(f"FBX not found in {prop_dir}")

    bpy.ops.import_scene.fbx(filepath=fbx_path, use_image_search=False)
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH" and o.data and len(o.data.vertices) > 0]
    if not meshes:
        raise RuntimeError(f"No mesh objects imported from {fbx_path}")

    bpy.ops.object.select_all(action="DESELECT")
    for m in meshes:
        m.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    obj.name = prop_id

    # Remove non-mesh helpers (empties/lamps/cameras/armatures)
    for o in list(bpy.context.scene.objects):
        if o != obj:
            bpy.data.objects.remove(o, do_unlink=True)

    vmin, vmax, size, _ = canonicalize_mesh(obj, meta, spec)
    tris = decimate_if_needed(obj, max_tris=max_tris)

    max_dim = 768 if max(size.x, size.y, size.z) >= 1.45 else 512
    bound_tex = bind_atlas_pbr_material(obj, prop_id, tex_roles, max_dim, spec.get("role") or "prop")

    out_glb = os.path.join(out_dir, f"{prop_id}.glb")
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

    bpy.ops.export_scene.gltf(
        filepath=out_glb,
        export_format="GLB",
        use_selection=True,
        export_yup=True,
        export_apply=True,
        export_texcoords=True,
        export_normals=True,
        export_materials="EXPORT",
        export_image_format="AUTO",
    )

    return {
        "propId": prop_id,
        "propKeys": prop_keys,
        "role": spec.get("role") or "prop",
        "alignMode": spec.get("alignMode") or "",
        "sourceFbx": fbx_path,
        "meshBoundsMin": [round(vmin.x, 4), round(vmin.y, 4), round(vmin.z, 4)],
        "meshBoundsMax": [round(vmax.x, 4), round(vmax.y, 4), round(vmax.z, 4)],
        "normalizedSize": [round(size.x, 4), round(size.y, 4), round(size.z, 4)],
        "triangles": tris,
        "texturesBound": bound_tex,
        "bytes": os.path.getsize(out_glb) if os.path.isfile(out_glb) else 0,
        "exportedUtc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
    }


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--bindings", default=r"A:\Zombera\scripts\orch\world-viewer\interior-lab\interior-prop-bindings.json")
    ap.add_argument("--props-root", default=r"A:\Condran_Game_Assets\Condran_Game_Ready\Props")
    ap.add_argument("--out-dir", default=r"A:\Zombera\artifacts\orch\gamesim-assets\interior-props")
    ap.add_argument("--max-tris", type=int, default=12000)
    args = ap.parse_args(argv)

    os.makedirs(args.out_dir, exist_ok=True)
    with open(args.bindings, "r", encoding="utf-8") as f:
        bindings = json.load(f)

    condran_idx = index_condran_props(args.props_root)
    print(f"[ExportInteriorProps] Indexed {len(condran_idx)} Condran props from {args.props_root}")

    unique_specs = {}
    unique_keys = {}
    for key, spec in (bindings.get("props") or {}).items():
        pid = spec.get("id") or ""
        if not pid:
            continue
        unique_keys.setdefault(pid, []).append(key)
        unique_specs.setdefault(pid, spec)

    manifest_props = []
    failed = []
    total = len(unique_specs)
    for i, (pid, spec) in enumerate(sorted(unique_specs.items()), start=1):
        prop_dir = condran_idx.get(pid)
        if not prop_dir:
            failed.append({"propId": pid, "error": "not found in Condran library"})
            print(f"[ExportInteriorProps] [{i}/{total}] MISS {pid}")
            continue
        try:
            rec = export_one_prop(pid, unique_keys[pid], spec, prop_dir, args.out_dir, args.max_tris)
            manifest_props.append(rec)
            print(f"[ExportInteriorProps] [{i}/{total}] OK {pid} tris={rec['triangles']} size={rec['normalizedSize']} kb={rec['bytes']//1024}")
        except Exception as exc:
            failed.append({"propId": pid, "error": str(exc)})
            print(f"[ExportInteriorProps] [{i}/{total}] FAIL {pid}: {exc}")
            traceback.print_exc()

    manifest = {
        "schemaVersion": 1,
        "generatedUtc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
        "bindingsPath": args.bindings,
        "totalPropKeys": len(bindings.get("props") or {}),
        "uniquePropIds": total,
        "exportedCount": len(manifest_props),
        "failedCount": len(failed),
        "props": manifest_props,
        "failed": failed,
    }
    manifest_path = os.path.join(args.out_dir, "manifest.json")
    with open(manifest_path, "w", encoding="utf-8") as mf:
        json.dump(manifest, mf, indent=2)

    total_kb = sum(p["bytes"] for p in manifest_props) // 1024
    print(f"[ExportInteriorProps] DONE exported={len(manifest_props)}/{total} failed={len(failed)} totalKB={total_kb} manifest={manifest_path}")


if __name__ == "__main__":
    main()
