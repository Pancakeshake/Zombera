"""ExportBoughtAssetsToGlb.py - Single-process headless Blender 5.1 batch exporter for
Milestone G42 licensed Unity assets -> compact self-contained .glb + bought-assets-manifest.json.
Categories: horses (LPHorse_Version_2_9), animals (Animal pack deluxe x10),
weapons (01_Game/05_Combat/Weapons x14), military (StylizedMilitaryVehiclesPack outpost props x7).
"""
import argparse, json, os, sys
import bmesh, bpy
from mathutils import Vector

DEFAULT_ASSETS = r"A:\Zombera\Assets"
DEFAULT_OUT = r"A:\Zombera\artifacts\orch\gamesim-assets\bought-assets"
IMG_EXTS = (".png", ".jpg", ".jpeg", ".tga", ".psd")
SKIP_TEX = ("normal", "nrm", "nrml", "bump", "rough", "metal", "spec", "ao", "mask", "icon", "height", "emit")

ANIMAL_SPECS = [
    ("wolf", "Wolf_Rig.fbx", ["wolf"]), ("deer", "Deer_Rig.fbx", ["deer", "stag"]),
    ("bear", "Bear_Rig.fbx", ["bear"]), ("wildboar", "WildBoar_Rig.fbx", ["boar"]),
    ("wildrabbit", "WildRabbit_Rig.fbx", ["rabbit"]), ("cattle", "Cattle_Rig.fbx", ["cattle", "cow"]),
    ("goat", "Goat_Rig.fbx", ["goat"]), ("pig", "iron_age_pig_rig_exp.FBX", ["pig"]),
    ("chicken", "Chicken_Rig.fbx", ["chicken", "hen"]), ("crab", "crab_rig.FBX", ["crab"]),
]

WEAPON_SPECS = [
    ("glock", r"Pistol\Glock\Model\Glock.fbx"), ("revolver", r"Pistol\Revolver\Model\Revolver.fbx"),
    ("shotgun", r"Shotgun\Shotgun\Model\Shotgun.fbx"), ("uzi", r"Pistol\Uzi\Model\Uzi.fbx"),
    ("m14", r"Rifle\M14\Model\M14.fbx"), ("lmg", r"Rifle\LMG\Model\LMG.fbx"),
    ("50_cal", r"Rifle\50_Cal\Model\50_Cal.fbx"),
    ("rocket_propelled_rifl", r"Rifle\Rocket_Propelled_Rifl\Model\Rocket_Propelled_Rifl.fbx"),
    ("crossbow", r"Bow\CrossBow\Model\CrossBow.fbx"), ("katana", r"Melee\Katana\Model\Katana.fbx"),
    ("fire_axe", r"Melee\Fire_Axe\Model\Fire_Axe.fbx"), ("sledgehammer", r"Melee\SledgeHammer\Model\SledgeHammer.fbx"),
    ("fryingpan", r"Melee\FryingPan\Model\FryingPan.fbx"), ("pool_cue", r"Melee\Pool_cue\Model\Pool_cue.fbx"),
]

MILITARY_SPECS = [
    ("angar", r"Models\Environment\Angar\Angar.fbx"),
    ("defencehedgehog", r"Models\Environment\DefenceHedgehog\DefenceHedgehog.fbx"),
    ("sandbarricade", r"Models\Environment\SandBarricade\SandBarricade.fbx"),
    ("barricade", r"Models\Environment\SandBarricade\Barricade.fbx"),
    ("fueltank", r"Models\Environment\FuelTank\FuelTank.fbx"),
    ("helicopterplatform", r"Models\Environment\HelicopterPlatform\HelicopterPlatform.fbx"),
    ("ammobox1", r"Models\Environment\AmmoBox\AmmoBox1.fbx"),
]


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser()
    p.add_argument("--assets-root", default=DEFAULT_ASSETS)
    p.add_argument("--out-dir", default=DEFAULT_OUT)
    return p.parse_args(argv)


def find_diffuse_texture(search_dirs, keywords):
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
                score = (10 if any(k in low for k in keywords) else 0)
                score += (5 if any(w in low for w in ("col", "albedo", "diff", "base", "palette", "horse", "saddle")) else 0)
                score += (2 if low.endswith((".png", ".tga")) else 0)
                cands.append((score, os.path.join(root, fn)))
    if not cands:
        return None
    cands.sort(key=lambda t: (-t[0], len(t[1])))
    return cands[0][1]


def ensure_material_textures(mesh_objs, fallback_tex):
    has_tex, img_cache = False, {}

    def get_img(path):
        if not path or not os.path.exists(path):
            return None
        if path not in img_cache:
            im = bpy.data.images.load(path, check_existing=True)
            try:
                im.pack()
            except Exception:
                pass
            img_cache[path] = im
        return img_cache[path]

    for obj in mesh_objs:
        if not obj.data.materials:
            obj.data.materials.append(bpy.data.materials.new(name=f"Mat_{obj.name}"))
        for mat in obj.data.materials:
            if not mat:
                continue
            if not getattr(mat, "node_tree", None):
                mat.use_nodes = True
            nt = mat.node_tree
            linked = False
            for node in nt.nodes:
                if node.type == "TEX_IMAGE" and node.image is not None:
                    try:
                        node.image.pack()
                    except Exception:
                        pass
                    linked = has_tex = True
            if not linked and fallback_tex:
                im = get_img(fallback_tex)
                if im:
                    nt.nodes.clear()
                    out = nt.nodes.new("ShaderNodeOutputMaterial")
                    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
                    tex = nt.nodes.new("ShaderNodeTexImage")
                    tex.image = im
                    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
                    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
                    bsdf.inputs["Roughness"].default_value = 0.62
                    has_tex = True
    return has_tex


def clean_and_triangulate(mesh_objs):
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
    bounds = [round(max(0.0, bmax.x - bmin.x), 3), round(max(0.0, bmax.z - bmin.z), 3), round(max(0.0, bmax.y - bmin.y), 3)]
    return verts, tris, bounds


def export_single(category, asset_id, fbx_path, tex_dirs, tex_keywords, out_root):
    if not os.path.exists(fbx_path):
        print(f"SKIP missing: {category}/{asset_id} -> {fbx_path}")
        return None
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=fbx_path, ignore_leaf_bones=True)
    for obj in list(bpy.data.objects):
        if obj.type == "ARMATURE":
            for ch in list(obj.children):
                mw = ch.matrix_world.copy()
                ch.parent = None
                ch.matrix_world = mw
            bpy.data.objects.remove(obj, do_unlink=True)
        elif obj.type in ("LIGHT", "CAMERA") or (obj.type == "MESH" and len(obj.data.polygons) == 0):
            bpy.data.objects.remove(obj, do_unlink=True)
    mesh_objs = [o for o in bpy.data.objects if o.type == "MESH" and len(o.data.polygons) > 0]
    if not mesh_objs:
        print(f"FAIL no-mesh: {category}/{asset_id}")
        return None

    has_tex = ensure_material_textures(mesh_objs, find_diffuse_texture(tex_dirs, tex_keywords))
    verts, tris, bounds = clean_and_triangulate(mesh_objs)
    cat_dir = os.path.join(out_root, category)
    os.makedirs(cat_dir, exist_ok=True)
    rel_glb, out_glb = f"{category}/{asset_id}.glb", os.path.join(cat_dir, f"{asset_id}.glb")
    bpy.ops.export_scene.gltf(
        filepath=out_glb, export_format="GLB", export_yup=True, export_apply=True,
        export_texcoords=True, export_normals=True, export_materials="EXPORT", export_animations=False,
    )
    size_bytes = os.path.getsize(out_glb) if os.path.exists(out_glb) else 0
    print(f"OK {rel_glb} verts={verts} tris={tris} tex={has_tex} kb={size_bytes // 1024}")
    return {
        "category": category, "id": asset_id, "glbFile": rel_glb, "sourceFbx": fbx_path,
        "verts": verts, "tris": tris, "boundsM": bounds, "hasTextures": has_tex, "bytes": size_bytes,
    }


def main():
    args = parse_args()
    ar, out = args.assets_root, args.out_dir
    os.makedirs(out, exist_ok=True)
    horse_root = os.path.join(ar, "LPHorse_Version_2_9", "Version_2_9")
    anim_root = os.path.join(ar, "Animal pack deluxe")
    wpn_root = os.path.join(ar, "01_Game", "05_Combat", "Weapons")
    mil_root = os.path.join(ar, "StylizedMilitaryVehiclesPack")

    jobs = [
        ("horses", "lp_horse", os.path.join(horse_root, "Mesh", "LP_Horse_Mesh_2_9.fbx"), [os.path.join(horse_root, "Textures")], ["horse", "brown", "coat"]),
        ("horses", "saddle_english", os.path.join(horse_root, "Saddle", "Mesh", "Saddle_English.fbx"), [os.path.join(horse_root, "Saddle"), os.path.join(horse_root, "Textures")], ["saddle", "leather"]),
    ]
    jobs += [("animals", aid, os.path.join(anim_root, "Models", fn), [os.path.join(anim_root, "Textures")], kws) for aid, fn, kws in ANIMAL_SPECS]
    jobs += [("weapons", wid, os.path.join(wpn_root, rel), [os.path.dirname(os.path.dirname(os.path.join(wpn_root, rel)))], [wid]) for wid, rel in WEAPON_SPECS]
    jobs += [("military", mid, os.path.join(mil_root, rel), [os.path.join(mil_root, "Materials")], ["palette", "trucks"]) for mid, rel in MILITARY_SPECS]

    entries, failed = [], 0
    for cat, aid, fbx, tdirs, tkws in jobs:
        try:
            rec = export_single(cat, aid, fbx, tdirs, tkws, out)
            if rec:
                entries.append(rec)
            else:
                failed += 1
        except Exception as exc:
            failed += 1
            print(f"ERR {cat}/{aid}: {exc}")

    manifest_path = os.path.join(out, "bought-assets-manifest.json")
    counts = {c: sum(1 for e in entries if e["category"] == c) for c in ("horses", "animals", "weapons", "military")}
    with open(manifest_path, "w", encoding="utf-8") as fh:
        json.dump({"ok": failed == 0, "total": len(entries), "failed": failed, "counts": counts, "assets": entries}, fh, indent=2)
    print(f"BOUGHT_ASSETS_EXPORT_DONE total={len(entries)} failed={failed} counts={counts} manifest={manifest_path}")


if __name__ == "__main__":
    main()
