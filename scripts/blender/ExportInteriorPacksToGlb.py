"""ExportInteriorPacksToGlb.py - Single-process headless Blender 5.1 batch exporter for
Milestone G60: interiors, workbenches, hand tools, fuse boxes, lockers, fire sets, toilets,
racks and extra weapons -> compact self-contained .glb + prop-packs-manifest.json.
Run: & "C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" --background --python this.py
"""
import bpy, os, sys, json, argparse
from mathutils import Vector

DEFAULT_SRC = r"A:\Zombera\Assets\03_ThirdParty"
DEFAULT_OUT = r"A:\Zombera\artifacts\orch\gamesim-assets\prop-packs"
MODEL_EXTS = (".fbx", ".obj")
IMG_EXTS = (".png", ".jpg", ".jpeg", ".tga", ".psd")
SKIP_TEX = ("normal", "nrm", "nrml", "bump", "rough", "metal", "spec", "ao", "mask", "height", "emit")
# (pack folder, max models) in priority order.
PACKS = [
    ("Furniture Mega Pack", 12), ("ConstructionPropsBundle", 8), ("WorkbenchPack", 6),
    ("HandToolsPack", 6), ("FuseBoxPack", 4), ("LockersPack", 4), ("FiresetPack", 4),
    ("ToiletSet", 4), ("RacksPack", 4), ("Low Poly Weapons VOL.1", 8), ("Free medieval weapons", 6),
]


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser()
    p.add_argument("--src", default=DEFAULT_SRC)
    p.add_argument("--out", default=DEFAULT_OUT)
    return p.parse_args(argv)


def scan_models(pack_dir, cap):
    """All .fbx/.obj under a pack, shortest-path first (prefers top-level clean exports), capped."""
    found = []
    for root, _, files in os.walk(pack_dir):
        for fn in files:
            if fn.lower().endswith(MODEL_EXTS):
                found.append(os.path.join(root, fn))
    found.sort(key=lambda p: (len(p), p.lower()))
    return found[:cap]


def find_diffuse_texture(search_dirs):
    cands = []
    for d in search_dirs:
        if not d or not os.path.isdir(d):
            continue
        for root, _, files in os.walk(d):
            if "icons" in root.lower():
                continue
            for fn in files:
                low = fn.lower()
                if not low.endswith(IMG_EXTS) or any(w in low for w in SKIP_TEX):
                    continue
                score = 2 if any(w in low for w in ("col", "albedo", "diff", "base", "color")) else 0
                cands.append((score, os.path.join(root, fn)))
    if not cands:
        return None
    cands.sort(key=lambda t: (-t[0], len(t[1])))
    return cands[0][1]


def apply_diffuse(mesh_objs, tex_path):
    if not tex_path or not os.path.exists(tex_path):
        return False
    try:
        img = bpy.data.images.load(tex_path, check_existing=True)
    except Exception:
        return False
    for obj in mesh_objs:
        if not obj.data.materials:
            obj.data.materials.append(bpy.data.materials.new(name=f"Mat_{obj.name}"))
        for mat in obj.data.materials:
            if not mat:
                continue
            mat.use_nodes = True
            nt = mat.node_tree
            bsdf = nt.nodes.get("Principled BSDF") or nt.nodes.new("ShaderNodeBsdfPrincipled")
            tex = nt.nodes.new("ShaderNodeTexImage")
            tex.image = img
            nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
            out = nt.nodes.get("Material Output") or nt.nodes.new("ShaderNodeOutputMaterial")
            nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
            bsdf.inputs["Roughness"].default_value = 0.62
    return True


def clean_and_triangulate(mesh_objs):
    import bmesh
    verts = tris = 0
    bmin, bmax = Vector((1e9, 1e9, 1e9)), Vector((-1e9, -1e9, -1e9))
    for obj in mesh_objs:
        if obj.parent is not None:
            mw = obj.matrix_world.copy()
            obj.parent = None
            obj.matrix_world = mw
        for mod in list(obj.modifiers):
            if mod.type == "ARMATURE":
                obj.modifiers.remove(mod)
    bpy.ops.object.select_all(action="DESELECT")
    for obj in mesh_objs:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = mesh_objs[0]
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    for obj in mesh_objs:
        bm = bmesh.new()
        bm.from_mesh(obj.data)
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        bm.to_mesh(obj.data)
        bm.free()
        obj.data.update()
        verts += len(obj.data.vertices)
        tris += len(obj.data.polygons)
        for corner in obj.bound_box:
            wc = obj.matrix_world @ Vector(corner)
            bmin.x, bmin.y, bmin.z = min(bmin.x, wc.x), min(bmin.y, wc.y), min(bmin.z, wc.z)
            bmax.x, bmax.y, bmax.z = max(bmax.x, wc.x), max(bmax.y, wc.y), max(bmax.z, wc.z)
    bounds = [round(max(0.0, bmax.x - bmin.x), 3), round(max(0.0, bmax.y - bmin.y), 3),
              round(max(0.0, bmax.z - bmin.z), 3)]
    return verts, tris, bounds


def import_model(path):
    low = path.lower()
    if low.endswith(".fbx"):
        bpy.ops.import_scene.fbx(filepath=path, ignore_leaf_bones=True)
    else:
        bpy.ops.wm.obj_import(filepath=path)


def export_single(pack, asset_id, model_path, tex_dirs, out_root):
    if not os.path.exists(model_path):
        return None
    bpy.ops.wm.read_factory_settings(use_empty=True)
    import_model(model_path)
    for obj in list(bpy.data.objects):
        if obj.type in ("LIGHT", "CAMERA") or (obj.type == "MESH" and len(obj.data.polygons) == 0):
            bpy.data.objects.remove(obj, do_unlink=True)
    mesh_objs = [o for o in bpy.data.objects if o.type == "MESH" and len(o.data.polygons) > 0]
    if not mesh_objs:
        print(f"FAIL no-mesh: {pack}/{asset_id}")
        return None
    has_tex = apply_diffuse(mesh_objs, find_diffuse_texture([os.path.dirname(model_path)] + tex_dirs))
    verts, tris, bounds = clean_and_triangulate(mesh_objs)
    cat_dir = os.path.join(out_root, pack)
    os.makedirs(cat_dir, exist_ok=True)
    rel_glb = os.path.join(pack, f"{asset_id}.glb")
    out_glb = os.path.join(cat_dir, f"{asset_id}.glb")
    bpy.ops.export_scene.gltf(filepath=out_glb, export_format="GLB", export_yup=True,
                              export_apply=True, export_texcoords=True, export_normals=True,
                              export_materials="EXPORT", export_animations=False)
    print(f"OK {rel_glb} verts={verts} tris={tris}")
    return {"pack": pack, "id": asset_id, "glbFile": rel_glb.replace("\\", "/"), "verts": verts,
            "tris": tris, "boundsM": bounds, "hasTextures": has_tex, "sourceFbx": model_path}


def main():
    args = parse_args()
    os.makedirs(args.out, exist_ok=True)
    entries, discovered, failed = [], 0, 0
    for pack, cap in PACKS:
        pack_dir = os.path.join(args.src, pack)
        if not os.path.isdir(pack_dir):
            continue
        tex_dirs = [os.path.join(pack_dir, s) for s in ("Textures", "Materials", "textures", "Maps")]
        models = scan_models(pack_dir, cap)
        discovered += len(models)
        used = set()
        for mp in models:
            base = os.path.splitext(os.path.basename(mp))[0]
            aid = "".join(c if c.isalnum() else "_" for c in base)[:48] or "model"
            while aid in used:
                aid += "_x"
            used.add(aid)
            try:
                rec = export_single(pack, aid, mp, tex_dirs, args.out)
                if rec:
                    entries.append(rec)
                else:
                    failed += 1
            except Exception as exc:
                failed += 1
                print(f"ERR {pack}/{aid}: {exc}")
    manifest_path = os.path.join(args.out, "prop-packs-manifest.json")
    counts = {p: sum(1 for e in entries if e["pack"] == p) for p, _ in PACKS}
    payload = {"ok": failed == 0, "discoveredSources": discovered, "exportedGlbs": len(entries),
               "failed": failed, "counts": counts, "assets": entries}
    with open(manifest_path, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, indent=2)
    print(f"PROP_PACKS_EXPORT_DONE exported={len(entries)} discovered={discovered} "
          f"failed={failed} manifest={manifest_path}")


if __name__ == "__main__":
    main()
