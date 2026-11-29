"""Headless Blender exporter for Zombera's owned Modular Character garments.

Reads Master_with_UMA.blend (STRICTLY READ-ONLY), applies the exact same per-race world recenter
and normalized Hips-rooted Armature as ExportModularBaseBody.py, transfers the 6 body BlendShapes
(plus headSize for headgear), bakes per-vertex UV2 SeverZone IDs for automatic sleeve/trouser
dismemberment clipping, and exports clean Unity-native FBX files + verification JSON.

Usage:
  & "C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" --background `
      "C:\\Users\\codyc\\OneDrive\\Desktop\\GameDev\\Blender_Game_Assets\\Master\\Master_with_UMA.blend" `
      --python scripts\\blender\\ExportModularGarment.py -- `
      --out-dir Assets\\02_Shared\\Models\\ModularCharacters\\Garments --verify
"""

from __future__ import annotations

import argparse
import json
import os
import sys
from typing import Dict, List, Sequence

import bpy
from mathutils import Vector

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
    export_fbx_unity,
    generate_body_blendshapes,
    transfer_blendshapes_knn,
    verify_rest_pose_and_orientation,
)


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(description="Export modular garments from Master_with_UMA.blend")
    parser.add_argument("--out-dir", required=True, help="Output directory for garment FBXs")
    parser.add_argument("--races", default="Male,Female", help="Comma-separated races (Male,Female)")
    parser.add_argument("--only", default="", help="Optional comma-separated garment name filter")
    parser.add_argument("--verify", action="store_true", help="Run strict post-export assertions")
    return parser.parse_args(argv)


def canonical_garment_stem(obj_name: str) -> str:
    """Normalizes e.g. 'Camo_boots_M' -> 'Camo_Boots_M' while keeping race suffix clean."""
    replacements = {
        "Camo_boots_": "Camo_Boots_",
    }
    out = obj_name
    for old, new in replacements.items():
        if out.startswith(old):
            out = new + out[len(old) :]
    return out


def prepare_normalized_reference_body(
    src_body: bpy.types.Object, arm_obj: bpy.types.Object, offset: Vector
) -> bpy.types.Object:
    """Builds a temporary normalized body with the 10 BlendShapes for k-NN garment transfer."""
    mesh = src_body.data.copy()
    mw = src_body.matrix_world
    for v in mesh.vertices:
        v.co = (mw @ v.co) + offset
    mesh.update()

    obj = bpy.data.objects.new("_RefBodyTemp", mesh)
    bpy.context.scene.collection.objects.link(obj)
    for vg in src_body.vertex_groups:
        obj.vertex_groups.new(name=vg.name)
    for v_src in src_body.data.vertices:
        for g in v_src.groups:
            if g.weight > 1e-6:
                obj.vertex_groups[g.group].add([v_src.index], g.weight, "REPLACE")

    bone_sever_map = build_bone_sever_zone_map(arm_obj)
    generate_body_blendshapes(obj, arm_obj, bone_sever_map)
    return obj


def export_single_garment(
    src_garment: bpy.types.Object,
    ref_body: bpy.types.Object,
    arm_obj: bpy.types.Object,
    offset: Vector,
    bone_sever_map: Dict[str, int],
    out_dir: str,
    verify: bool,
) -> Dict[str, object]:
    stem = canonical_garment_stem(src_garment.name)
    mesh = src_garment.data.copy()
    mesh.name = f"{stem}_Mesh"

    mw = src_garment.matrix_world
    for v in mesh.vertices:
        v.co = (mw @ v.co) + offset
    for poly in mesh.polygons:
        poly.use_smooth = True
    mesh.update()

    obj = bpy.data.objects.new(stem, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = (0.0, 0.0, 0.0)
    obj.rotation_euler = (0.0, 0.0, 0.0)
    obj.scale = (1.0, 1.0, 1.0)

    # Clear any inherited MDeformVert indices copied from src_garment.data before re-populating
    for vg in src_garment.vertex_groups:
        obj.vertex_groups.new(name=vg.name)
    obj.vertex_groups.clear()

    # Copy only vertex groups that match bones in arm_obj and actually carry weight
    valid_bones = set(arm_obj.data.bones.keys())
    group_weights: Dict[str, List[tuple]] = {}
    for v_src in src_garment.data.vertices:
        for g in v_src.groups:
            if g.weight <= 1e-6 or g.group >= len(src_garment.vertex_groups):
                continue
            gname = src_garment.vertex_groups[g.group].name
            if gname not in valid_bones:
                continue
            group_weights.setdefault(gname, []).append((v_src.index, g.weight))

    for gname, pairs in group_weights.items():
        vg = obj.vertex_groups.new(name=gname)
        for vi, w in pairs:
            vg.add([vi], w, "REPLACE")

    # Normalize per-vertex weight sums strictly to 1.000
    min_sum = 999.0
    max_sum = 0.0
    unweighted = 0
    for v in mesh.vertices:
        total = sum(g.weight for g in v.groups)
        if total <= 1e-6:
            unweighted += 1
            fallback = obj.vertex_groups.get("Spine1") or obj.vertex_groups.new(name="Spine1")
            fallback.add([v.index], 1.0, "REPLACE")
            total = 1.0
        else:
            inv = 1.0 / total
            for g in v.groups:
                g.weight *= inv
            total = sum(g.weight for g in v.groups)
        min_sum = min(min_sum, total)
        max_sum = max(max_sum, total)

    # Bake UV2 SeverZone IDs & cut-edge gradient for automatic sleeve/trouser clipping
    uv2_counts = bake_sever_uv2(obj, arm_obj, bone_sever_map)

    # Transfer body BlendShapes (+ headSize for headgear)
    morphs_to_transfer: Sequence[str] = (
        BODY_MORPH_NAMES + ("headSize",)
        if any(k in stem.lower() for k in ("hat", "helmet", "cap", "hood"))
        else BODY_MORPH_NAMES
    )
    transferred = transfer_blendshapes_knn(ref_body, obj, morphs_to_transfer, k=6)

    obj.parent = arm_obj
    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj

    os.makedirs(out_dir, exist_ok=True)
    fbx_path = os.path.join(out_dir, f"{stem}.fbx")
    export_fbx_unity(fbx_path, [arm_obj, obj])

    pts = [v.co for v in mesh.vertices]
    min_z = min(p.z for p in pts)
    max_z = max(p.z for p in pts)

    report = {
        "garment": stem,
        "source": src_garment.name,
        "fbx": os.path.basename(fbx_path),
        "fbx_bytes": os.path.getsize(fbx_path),
        "verts": len(mesh.vertices),
        "polys": len(mesh.polygons),
        "active_bones": len(obj.vertex_groups),
        "unweighted_fixed": unweighted,
        "weight_sum_range": [round(min_sum, 5), round(max_sum, 5)],
        "transferred_shapes": transferred,
        "uv2_sever_vert_counts": uv2_counts,
        "z_range": [round(min_z, 4), round(max_z, 4)],
    }

    if verify:
        assert report["verts"] > 0, f"{stem} has 0 verts"
        assert 0.999 <= min_sum and max_sum <= 1.001, f"{stem} bad weight sum [{min_sum}, {max_sum}]"
        assert transferred >= len(BODY_MORPH_NAMES), f"{stem} missing shapes ({transferred})"
        assert report["fbx_bytes"] > 1000, f"{stem} suspiciously small FBX"

    bpy.data.objects.remove(obj, do_unlink=True)
    return report


def export_race_garments(
    race: str, out_dir: str, only_filter: set, verify: bool
) -> List[Dict[str, object]]:
    spec = RACE_SPECS[race]
    src_body = bpy.data.objects.get(spec["mesh"])
    src_rig = bpy.data.objects.get(spec["rig"])
    col = bpy.data.collections.get(spec["garment_collection"])
    if src_body is None or src_rig is None or col is None:
        raise RuntimeError(f"Missing objects/collection for race {race}")

    verify_rest_pose_and_orientation(src_body, src_rig)
    offset = compute_race_recenter_offset(src_body, src_rig)
    arm_obj = build_normalized_armature(src_rig, offset, arm_name=f"{spec['base_name']}_Rig")
    bone_sever_map = build_bone_sever_zone_map(arm_obj)
    ref_body = prepare_normalized_reference_body(src_body, arm_obj, offset)

    reports = []
    for obj in sorted(col.objects, key=lambda o: o.name):
        if obj.type != "MESH":
            continue
        if only_filter and obj.name not in only_filter and canonical_garment_stem(obj.name) not in only_filter:
            continue
        rep = export_single_garment(
            obj, ref_body, arm_obj, offset, bone_sever_map, out_dir, verify
        )
        rep["race"] = race
        reports.append(rep)
        print(
            f"[ExportModularGarment] {rep['garment']:18s} verts={rep['verts']:4d} "
            f"bones={rep['active_bones']:2d} shapes={rep['transferred_shapes']} "
            f"w=[{rep['weight_sum_range'][0]:.3f},{rep['weight_sum_range'][1]:.3f}] "
            f"sever={rep['uv2_sever_vert_counts']} OK"
        )

    bpy.data.objects.remove(ref_body, do_unlink=True)
    bpy.data.objects.remove(arm_obj, do_unlink=True)
    return reports


def main() -> None:
    args = parse_args()
    races = [r.strip() for r in args.races.split(",") if r.strip()]
    only_filter = {s.strip() for s in args.only.split(",") if s.strip()}

    all_reports: List[Dict[str, object]] = []
    for race in races:
        all_reports.extend(export_race_garments(race, args.out_dir, only_filter, args.verify))

    os.makedirs(args.out_dir, exist_ok=True)
    manifest_path = os.path.join(args.out_dir, "garments_export_report.json")
    with open(manifest_path, "w", encoding="utf-8") as fh:
        json.dump(all_reports, fh, indent=2)
    print(f"DONE_EXPORT_MODULAR_GARMENTS ok=True count={len(all_reports)}")


if __name__ == "__main__":
    main()
