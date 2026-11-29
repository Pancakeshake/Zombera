"""Headless Blender batch converter for ALL shipped Zombera Clothing & Hair FBXs -> Modular Rig FBXs.

Runs with `--factory-startup` (fast ~0.4s startup, no third-party addon noise).
For every paired `*_M.fbx` / `*_F.fbx` under `Assets/01_Game/03_Characters/Clothing/` (plus hair FBXs):
  1. Loads our normalized `Base_Male.fbx` / `Base_Female.fbx` reference skeleton & BlendShapes ONCE.
  2. Imports each shipped garment FBX and solves the exact rigid alignment (det +1, Kabsch/orthogonal
     fit on matching landmark bones `LowerBack`, `Spine1`, `Neck`, `Head`, `LeftArm`, `RightArm`,
     `LeftUpLeg`, `RightUpLeg`) onto our normalized base skeleton — eliminating every +/-Y yaw trap!
  3. Re-skins cleanly onto our normalized 154-bone Hips-rooted Armature with normalized weights [1,1].
  4. Transfers the 6 body BlendShapes (+ headSize for helmets/hair) via smooth k-NN from the base body.
  5. Bakes per-vertex UV2 `UVSever` (automatic sleeve/trouser/glove/boot/head dismemberment clipping).
  6. Copies best available Albedo/Normal textures into `Assets/02_Shared/Models/ModularCharacters/Textures/`.
  7. Exports clean `Assets/02_Shared/Models/ModularCharacters/Garments/<Id>_M.fbx` & `_F.fbx` + manifest JSON!
"""

from __future__ import annotations

import argparse
import json
import math
import os
import shutil
import sys
from typing import Dict, List, Optional, Sequence, Tuple

import bpy
from mathutils import Matrix, Vector

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

from modular_rig_common import (  # noqa: E402
    BODY_MORPH_NAMES,
    RACE_SPECS,
    bake_sever_uv2,
    build_bone_sever_zone_map,
    build_normalized_armature,
    compute_race_recenter_offset,
    deselect_all_view_layer,
    ensure_object_mode,
    export_fbx_unity,
    generate_body_blendshapes,
    transfer_blendshapes_knn,
    verify_rest_pose_and_orientation,
)

SKIP_STEMS = {
    "Hoodie_RoundTrip",
    "MaleHoodie_Control",
    "MaleHoodie_RT",
    "Meshy_Test_NPC",
    "Meshy_Test_Platform",
    "Meshy_Test_TShirt",
    "Meshy_TShirt_HiRes",
    "Shirt_Shell",
    "Shirt_Shell_Fit",
    "Shirt_Shell_Uma",
    "Shirt_Shell_Uma2",
    "Shirt_Shell_Uma3",
    "Shirt_White",
    "TestShirt",
    "T-Shirt",
    "T-Shirttest",
    "Pants_Shell",
    "Backpack_Straps",
    "Straps",
}

LANDMARK_BONES = (
    "LowerBack",
    "Spine",
    "Spine1",
    "Neck",
    "Head",
    "LeftShoulder",
    "RightShoulder",
    "LeftArm",
    "RightArm",
    "LeftUpLeg",
    "RightUpLeg",
    "LeftLeg",
    "RightLeg",
    "LeftFoot",
    "RightFoot",
)

# Already exported cleanly directly from Master_with_UMA.blend / UMA Hair (keep untouched on re-runs)
MASTER_EXPORTED_IDS = {
    "White_Shirt",
    "Camo_Pants",
    "Camo_Boots",
    "Camo_Hat",
    "Backpack",
    "Hair_Short",
    "Hair_Long",
    "Hair_LongScrunchi",
}


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    p = argparse.ArgumentParser(description="Batch convert shipped Clothing & Hair FBXs to Modular Rig")
    p.add_argument("--clothing-root", default="Assets/01_Game/03_Characters/Clothing")
    p.add_argument("--out-garments", default="Assets/02_Shared/Models/ModularCharacters/Garments")
    p.add_argument("--out-textures", default="Assets/02_Shared/Models/ModularCharacters/Textures")
    p.add_argument("--manifest", default="Assets/02_Shared/Models/ModularCharacters/Garments/catalog_manifest.json")
    return p.parse_args(argv)


def sanitize_id(raw: str) -> str:
    return raw.strip().replace(" ", "_")


def infer_slot_and_hide(category: str, item_id: str) -> Tuple[str, str, str, bool]:
    """Returns (ModularWardrobeSlot, BodyHideZone expr, DismemberZone hideOnSever, attachToSeveredHead)."""
    cat = category.lower()
    low = item_id.lower()
    if cat == "helmet" or any(k in low for k in ("hat", "helmet", "cap")):
        return ("Helmet", "Scalp", "Head", True)
    if cat == "hair" or "hair" in low:
        return ("Hair", "None", "Head", True)
    if cat == "beard" or "beard" in low:
        return ("Beard", "None", "Head", True)
    if cat == "cape" or "backpack" in low:
        return ("Back", "None", "None", False)
    if cat == "hands" or "glove" in low:
        return ("Hands", "Hands", "None", False)
    if cat == "feet" or any(k in low for k in ("boot", "shoe", "jogger", "thong")):
        hide = "None" if "thong" in low else "Feet"
        return ("Feet", hide, "None", False)
    if cat == "legs" or any(k in low for k in ("pant", "short", "jean")):
        if "denim_short" in low:
            return ("Legs", "Pelvis", "None", False)
        hide = "Shorts" if "short" in low else "FullPants"
        return ("Legs", hide, "None", False)
    if cat == "face" or "mask" in low:
        return ("Face", "None", "Head", True)
    # Chest / jackets / shirts — open-front jackets keep Chest/Abdomen visible underneath
    if any(k in low for k in ("leather_jacket", "denim_jacket", "plaid_jacket")):
        return ("Chest", "Back | UpperArms | Forearms", "None", False)
    if any(k in low for k in ("jacket", "long_shirt", "swat", "hoodie")):
        return ("Chest", "LongSleeveShirt", "None", False)
    if "singlet" in low:
        return ("Chest", "Torso", "None", False)
    return ("Chest", "Torso", "None", False)


def compute_bone_vertex_centroids(obj: bpy.types.Object) -> Dict[str, Tuple[Vector, float]]:
    """Computes weighted world-space vertex centroid per vertex group on a skinned mesh."""
    mw = obj.matrix_world
    vgroups = obj.vertex_groups
    sums: Dict[str, Vector] = {}
    wts: Dict[str, float] = {}
    for v in obj.data.vertices:
        p = mw @ v.co
        for g in v.groups:
            if g.weight < 0.25 or g.group >= len(vgroups):
                continue
            name = vgroups[g.group].name
            if name not in sums:
                sums[name] = Vector((0.0, 0.0, 0.0))
                wts[name] = 0.0
            sums[name] += p * g.weight
            wts[name] += g.weight
    return {k: (sums[k] / wts[k], wts[k]) for k in sums if wts[k] > 1.0}


def solve_mesh_yaw_from_weights(
    src_mesh_obj: bpy.types.Object,
    ref_centroids: Dict[str, Tuple[Vector, float]],
) -> Tuple[float, float]:
    """Solves 0° vs 180° Z-yaw directly from the garment's own skinned vertices vs ref_body."""
    mc = compute_bone_vertex_centroids(src_mesh_obj)
    common = [b for b in mc if b in ref_centroids]
    if len(common) < 2:
        return 0.0, 0.0

    best_yaw = 0.0
    best_err = 1e9
    for yaw in (0.0, 180.0):
        rot = Matrix.Rotation(math.radians(yaw), 4, "Z")
        pairs = [(rot @ mc[b][0], ref_centroids[b][0], mc[b][1]) for b in common]
        wsum = sum(w for _, _, w in pairs)
        c_src = sum((a * w for a, _, w in pairs), Vector((0.0, 0.0, 0.0))) / wsum
        c_dst = sum((b * w for _, b, w in pairs), Vector((0.0, 0.0, 0.0))) / wsum
        t = c_dst - c_src
        err = sum(((a + t) - b).length * w for a, b, w in pairs) / wsum
        if err < best_err:
            best_err = err
            best_yaw = yaw
    return best_yaw, best_err


def solve_rigid_alignment_det_plus1(
    src_arm: Optional[bpy.types.Object],
    dst_arm: bpy.types.Object,
) -> Tuple[Matrix, float]:
    """Solves exact rigid transform (translation + 0°/180° yaw about Z, det=+1) from src_arm to dst_arm."""
    if src_arm is None:
        return Matrix.Identity(4), 0.0

    src_mw = src_arm.matrix_world
    dst_mw = dst_arm.matrix_world
    pairs: List[Tuple[Vector, Vector]] = []
    for bname in LANDMARK_BONES:
        sb = src_arm.data.bones.get(bname)
        db = dst_arm.data.bones.get(bname)
        if sb is not None and db is not None:
            pairs.append((src_mw @ sb.head_local, dst_mw @ db.head_local))

    if len(pairs) < 3:
        return Matrix.Identity(4), 0.0

    # Test 0° and 180° yaw (the ONLY two valid det+1 upright human orientations in Blender)
    best_mat = Matrix.Identity(4)
    best_err = 1e9
    for yaw_deg in (0.0, 180.0):
        rot = Matrix.Rotation(math.radians(yaw_deg), 4, "Z")
        rot_src = [rot @ p for p, _ in pairs]
        c_src = sum(rot_src, Vector((0, 0, 0))) / len(pairs)
        c_dst = sum((q for _, q in pairs), Vector((0, 0, 0))) / len(pairs)
        t = c_dst - c_src
        err = sum(((p + t) - q).length for p, (_, q) in zip(rot_src, pairs)) / len(pairs)
        if err < best_err:
            best_err = err
            best_mat = Matrix.Translation(t) @ rot

    return best_mat, best_err


def find_best_textures(item_dir: str) -> Tuple[Optional[str], Optional[str]]:
    """Finds best Albedo and Normal textures inside a garment's Model/ or Material/ folder."""
    albedo = None
    normal = None
    for sub in ("Model", "Material"):
        d = os.path.join(item_dir, sub)
        if not os.path.isdir(d):
            continue
        for fn in sorted(os.listdir(d)):
            low = fn.lower()
            if not low.endswith((".png", ".tga", ".jpg")):
                continue
            full = os.path.join(d, fn)
            if albedo is None and any(k in low for k in ("basecolor", "base_map", "albedo", "diffuse")):
                albedo = full
            if normal is None and "normal" in low and "flat" not in low:
                normal = full
    return albedo, normal


def discover_clothing_items(clothing_root: str) -> Dict[str, Dict[str, object]]:
    """Discovers all paired _M / _F garments under Clothing/<Category>/<Item>_M|F/Model/*.fbx."""
    catalog: Dict[str, Dict[str, object]] = {}
    if not os.path.isdir(clothing_root):
        return catalog

    for category in sorted(os.listdir(clothing_root)):
        cat_dir = os.path.join(clothing_root, category)
        if not os.path.isdir(cat_dir):
            continue
        for folder in sorted(os.listdir(cat_dir)):
            item_dir = os.path.join(cat_dir, folder)
            if not os.path.isdir(item_dir):
                continue

            race = None
            raw_base = folder
            if folder.endswith("_M"):
                race = "Male"
                raw_base = folder[:-2]
            elif folder.endswith("_F"):
                race = "Female"
                raw_base = folder[:-2]
            else:
                continue

            if raw_base in SKIP_STEMS or sanitize_id(raw_base) in SKIP_STEMS:
                continue

            model_dir = os.path.join(item_dir, "Model")
            if not os.path.isdir(model_dir):
                continue
            fbxs = [f for f in sorted(os.listdir(model_dir)) if f.lower().endswith(".fbx")]
            if not fbxs:
                continue

            item_id = sanitize_id(raw_base)
            entry = catalog.setdefault(
                item_id,
                {
                    "id": item_id,
                    "raw_name": raw_base,
                    "category": category,
                    "male_fbx": None,
                    "female_fbx": None,
                    "albedo": None,
                    "normal": None,
                },
            )
            fbx_path = os.path.join(model_dir, fbxs[0])
            if race == "Male":
                entry["male_fbx"] = fbx_path
            else:
                entry["female_fbx"] = fbx_path

            alb, nrm = find_best_textures(item_dir)
            if alb and not entry["albedo"]:
                entry["albedo"] = alb
            if nrm and not entry["normal"]:
                entry["normal"] = nrm

    return catalog


def prepare_reference_race(race: str) -> Tuple[bpy.types.Object, bpy.types.Object, Dict[str, int]]:
    spec = RACE_SPECS[race]
    src_body = bpy.data.objects.get(spec["mesh"])
    src_rig = bpy.data.objects.get(spec["rig"])
    verify_rest_pose_and_orientation(src_body, src_rig)
    offset = compute_race_recenter_offset(src_body, src_rig)
    arm_obj = build_normalized_armature(src_rig, offset, arm_name=f"{spec['base_name']}_Rig")
    bone_sever_map = build_bone_sever_zone_map(arm_obj)

    mesh = src_body.data.copy()
    mw = src_body.matrix_world
    for v in mesh.vertices:
        v.co = (mw @ v.co) + offset
    mesh.update()

    ref_body = bpy.data.objects.new(f"_RefBody_{race}", mesh)
    bpy.context.scene.collection.objects.link(ref_body)
    for vg in src_body.vertex_groups:
        ref_body.vertex_groups.new(name=vg.name)
    for v_src in src_body.data.vertices:
        for g in v_src.groups:
            if g.weight > 1e-6:
                ref_body.vertex_groups[g.group].add([v_src.index], g.weight, "REPLACE")

    generate_body_blendshapes(ref_body, arm_obj, bone_sever_map)
    return arm_obj, ref_body, bone_sever_map


def convert_imported_fbx(
    fbx_in: str,
    stem: str,
    arm_obj: bpy.types.Object,
    ref_body: bpy.types.Object,
    ref_centroids: Dict[str, Tuple[Vector, float]],
    bone_sever_map: Dict[str, int],
    out_fbx: str,
    is_headgear: bool,
) -> Dict[str, object]:
    existing_objs = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.abspath(fbx_in))
    imported = [o for o in bpy.data.objects if o not in existing_objs]

    imp_meshes = [o for o in imported if o.type == "MESH" and len(o.data.vertices) > 0]
    imp_arms = [o for o in imported if o.type == "ARMATURE"]
    if not imp_meshes:
        for o in imported:
            bpy.data.objects.remove(o, do_unlink=True)
        raise RuntimeError(f"No mesh in {fbx_in}")

    # Pick largest mesh (or join multiple mesh pieces if garment is split)
    src_arm = imp_arms[0] if imp_arms else None
    align_mat, align_err = solve_rigid_alignment_det_plus1(src_arm, arm_obj)

    if len(imp_meshes) > 1:
        ensure_object_mode()
        deselect_all_view_layer()
        for m in imp_meshes:
            m.select_set(True)
        bpy.context.view_layer.objects.active = imp_meshes[0]
        bpy.ops.object.join()
        src_mesh_obj = bpy.context.view_layer.objects.active
    else:
        src_mesh_obj = imp_meshes[0]

    # Copy geometry with exact world + mesh-solved yaw (0°/180°) + sole Z alignment.
    # Shipped Clothing FBXs have mesh vertices centered at UMA origin (X=0, Y=0, Z=0), while 64/66
    # face +Y (180° opposite our -Y normalized base body) and Female armatures sit at X=+1.784m.
    # Solving yaw from skinned vertex groups vs ref_body is 100% immune to displaced embedded armatures.
    new_mesh = src_mesh_obj.data.copy()
    new_mesh.name = f"{stem}_Mesh"
    ws_pre = [src_mesh_obj.matrix_world @ v.co for v in new_mesh.vertices]
    mesh_cx = 0.5 * (min(p.x for p in ws_pre) + max(p.x for p in ws_pre))
    if abs(mesh_cx) < 0.35:
        yaw_deg, mesh_err = solve_mesh_yaw_from_weights(src_mesh_obj, ref_centroids)
        rot_only = Matrix.Rotation(math.radians(yaw_deg), 4, "Z")
        t_orig = align_mat.to_translation()
        align_mat = Matrix.Translation(Vector((0.0, 0.0, t_orig.z))) @ rot_only
        align_err = mesh_err
    total_mat = align_mat @ src_mesh_obj.matrix_world
    for v in new_mesh.vertices:
        v.co = total_mat @ v.co
    for poly in new_mesh.polygons:
        poly.use_smooth = True
    new_mesh.update()

    obj = bpy.data.objects.new(stem, new_mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = (0.0, 0.0, 0.0)
    obj.rotation_euler = (0.0, 0.0, 0.0)
    obj.scale = (1.0, 1.0, 1.0)

    # Clear inherited vertex-group indices before repopulating filtered weights
    for vg in src_mesh_obj.vertex_groups:
        obj.vertex_groups.new(name=vg.name)
    obj.vertex_groups.clear()

    valid_bones = set(arm_obj.data.bones.keys())
    group_weights: Dict[str, List[tuple]] = {}
    for v_src in src_mesh_obj.data.vertices:
        for g in v_src.groups:
            if g.weight <= 1e-6 or g.group >= len(src_mesh_obj.vertex_groups):
                continue
            gname = src_mesh_obj.vertex_groups[g.group].name
            if gname not in valid_bones:
                continue
            group_weights.setdefault(gname, []).append((v_src.index, g.weight))

    for gname, pairs in group_weights.items():
        vg = obj.vertex_groups.new(name=gname)
        for vi, w in pairs:
            vg.add([vi], w, "REPLACE")

    # Normalize every vertex weight sum to 1.000
    fallback_bone = "Head" if is_headgear else "Spine1"
    for v in new_mesh.vertices:
        total = sum(g.weight for g in v.groups)
        if total <= 1e-6:
            vg = obj.vertex_groups.get(fallback_bone) or obj.vertex_groups.new(name=fallback_bone)
            vg.add([v.index], 1.0, "REPLACE")
        else:
            inv = 1.0 / total
            for g in v.groups:
                g.weight *= inv

    bake_sever_uv2(obj, arm_obj, bone_sever_map)
    morphs: Sequence[str] = BODY_MORPH_NAMES + ("headSize",) if is_headgear else BODY_MORPH_NAMES
    transferred = transfer_blendshapes_knn(ref_body, obj, morphs, k=6)

    obj.parent = arm_obj
    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj

    os.makedirs(os.path.dirname(os.path.abspath(out_fbx)), exist_ok=True)
    export_fbx_unity(out_fbx, [arm_obj, obj])

    result = {
        "stem": stem,
        "verts": len(new_mesh.vertices),
        "bones": len(obj.vertex_groups),
        "shapes": transferred,
        "align_err_mm": round(align_err * 1000.0, 2),
        "bytes": os.path.getsize(out_fbx),
    }

    bpy.data.objects.remove(obj, do_unlink=True)
    for o in list(imported):
        if o.name in bpy.data.objects:
            bpy.data.objects.remove(o, do_unlink=True)
    return result


def main() -> None:
    args = parse_args()
    os.makedirs(args.out_garments, exist_ok=True)
    os.makedirs(args.out_textures, exist_ok=True)

    discovered = discover_clothing_items(args.clothing_root)

    # Preserve already-exported starter Hair assets in manifest even after Assets/UMA is archived
    hair_sources = [
        ("Hair_Short", "Assets/UMA/Content/Hair/ShortHairCards.fbx"),
        ("Hair_Long", "Assets/UMA/Content/Hair/LongHairFront.fbx"),
        ("Hair_LongScrunchi", "Assets/UMA/Content/Hair/LongHairFrontScrunchi.fbx"),
    ]
    for hid, hpath in hair_sources:
        existing_m = os.path.join(args.out_garments, f"{hid}_M.fbx")
        if os.path.isfile(hpath) or os.path.isfile(existing_m):
            discovered[hid] = {
                "id": hid,
                "raw_name": hid,
                "category": "Hair",
                "male_fbx": hpath if os.path.isfile(hpath) else existing_m,
                "female_fbx": hpath if os.path.isfile(hpath) else os.path.join(args.out_garments, f"{hid}_F.fbx"),
                "albedo": None,
                "normal": None,
            }

    refs = {}
    ref_centroids_by_race = {}
    for race in ("Male", "Female"):
        arm_r, body_r, bsm_r = prepare_reference_race(race)
        refs[race] = (arm_r, body_r, bsm_r)
        ref_centroids_by_race[race] = compute_bone_vertex_centroids(body_r)

    manifest_entries: List[Dict[str, object]] = []
    converted = 0
    failed = 0

    for item_id in sorted(discovered.keys()):
        info = discovered[item_id]
        slot, hide_zones, hide_on_sever, attach_head = infer_slot_and_hide(info["category"], item_id)
        is_headgear = slot in ("Helmet", "Hair", "Beard", "Face")

        # Copy Albedo & Normal textures cleanly
        albedo_rel = ""
        normal_rel = ""
        if info["albedo"] and os.path.isfile(info["albedo"]):
            dst_a = os.path.join(args.out_textures, f"{item_id}_Albedo.png")
            shutil.copy2(info["albedo"], dst_a)
            albedo_rel = f"{item_id}_Albedo.png"
        elif os.path.isfile(os.path.join(args.out_textures, f"{item_id}_Albedo.png")):
            albedo_rel = f"{item_id}_Albedo.png"

        if info["normal"] and os.path.isfile(info["normal"]):
            dst_n = os.path.join(args.out_textures, f"{item_id}_Normal.png")
            shutil.copy2(info["normal"], dst_n)
            normal_rel = f"{item_id}_Normal.png"
        elif os.path.isfile(os.path.join(args.out_textures, f"{item_id}_Normal.png")):
            normal_rel = f"{item_id}_Normal.png"

        entry_out: Dict[str, object] = {
            "id": item_id,
            "rawName": info["raw_name"],
            "slot": slot,
            "hideBodyZones": hide_zones,
            "hideWhenSevered": hide_on_sever,
            "attachToSeveredHead": attach_head,
            "albedoTex": albedo_rel,
            "normalTex": normal_rel,
            "maleFbx": "",
            "femaleFbx": "",
        }

        if item_id in MASTER_EXPORTED_IDS:
            entry_out["maleFbx"] = f"{item_id}_M.fbx"
            entry_out["femaleFbx"] = f"{item_id}_F.fbx"
            manifest_entries.append(entry_out)
            continue

        for race, suffix, src_key, out_key in (
            ("Male", "_M", "male_fbx", "maleFbx"),
            ("Female", "_F", "female_fbx", "femaleFbx"),
        ):
            src_fbx = info[src_key]
            if not src_fbx or not os.path.isfile(src_fbx):
                continue
            stem = f"{item_id}{suffix}"
            out_fbx = os.path.join(args.out_garments, f"{stem}.fbx")
            arm_obj, ref_body, bone_sever_map = refs[race]
            ref_centroids = ref_centroids_by_race[race]
            try:
                res = convert_imported_fbx(
                    src_fbx, stem, arm_obj, ref_body, ref_centroids, bone_sever_map, out_fbx, is_headgear
                )
                entry_out[out_key] = f"{stem}.fbx"
                converted += 1
                print(
                    f"[BatchConvert] {stem:28s} v={res['verts']:5d} b={res['bones']:2d} "
                    f"sh={res['shapes']} err={res['align_err_mm']:5.1f}mm OK"
                )
            except Exception as ex:
                failed += 1
                print(f"[BatchConvert] FAILED {stem}: {ex}")

        if entry_out["maleFbx"] or entry_out["femaleFbx"]:
            manifest_entries.append(entry_out)

    os.makedirs(os.path.dirname(os.path.abspath(args.manifest)), exist_ok=True)
    with open(args.manifest, "w", encoding="utf-8") as fh:
        json.dump({"garments": manifest_entries}, fh, indent=2)

    print(
        f"DONE_BATCH_CONVERT ok={failed == 0} totalItems={len(manifest_entries)} "
        f"convertedFbxs={converted} failed={failed}"
    )


if __name__ == "__main__":
    main()
