#!/usr/bin/env python3
"""
BuildModularHairAndBeards.py
----------------------------
Generates additional modular hairstyles (Hair_BuzzCut, Hair_CrewCut for Male & Female)
and 3 real male beards (Beard_Goatee, Beard_Trimmed, Beard_Full) directly from
Master_with_UMA.blend (read-only!), matching Zombera's normalized 154-bone Hips-rooted
skeleton, UV2=SEVER_HEAD, and all 10 curated BlendShapes.

Also upserts all 5 items into catalog_manifest.json and locks the open-front jacket
and shorts BodyHideZone fixes in catalog_manifest.json.

Usage:
  blender --factory-startup --background Master_with_UMA.blend \
      --python scripts/blender/BuildModularHairAndBeards.py -- \
      --out-dir Assets/02_Shared/Models/ModularCharacters
"""

from __future__ import annotations

import argparse
import json
import math
import os
import sys
from typing import Dict, List, Set, Tuple

import bmesh
import bpy
import numpy as np
from mathutils import Vector

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

from modular_rig_common import (  # noqa: E402
    ALL_MORPH_NAMES,
    RACE_SPECS,
    SEVER_HEAD,
    build_bone_sever_zone_map,
    build_normalized_armature,
    compute_race_recenter_offset,
    export_fbx_unity,
    generate_body_blendshapes,
    verify_rest_pose_and_orientation,
)
from ExportModularBaseBody import (  # noqa: E402
    classify_head_uv_islands,
    create_normalized_body_copy,
    ensure_material,
)


def load_alpha_grid(png_path: str) -> np.ndarray:
    """Loads PNG alpha channel as (H, W) float32 where row 0 = bottom (UV v=0)."""
    img = bpy.data.images.load(png_path, check_existing=False)
    w, h = img.size[0], img.size[1]
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    bpy.data.images.remove(img)
    return buf.reshape((h, w, 4))[..., 3]


def sample_alpha(grid: np.ndarray, u: float, v: float) -> float:
    h, w = grid.shape
    px = max(0, min(w - 1, int(u * (w - 1))))
    py = max(0, min(h - 1, int(v * (h - 1))))
    # 3x3 max neighborhood so fine hair edges never get dropped at coarse mesh vertices
    y0, y1 = max(0, py - 2), min(h, py + 3)
    x0, x1 = max(0, px - 2), min(w, px + 3)
    return float(grid[y0:y1, x0:x1].max())


def select_face_polys_by_alpha(
    full_body: bpy.types.Object,
    face_polys: Set[int],
    alpha_grid: np.ndarray,
    threshold: float = 0.02,
    dilate_rings: int = 1,
) -> List[int]:
    """Selects face polygons overlapping non-zero alpha in alpha_grid (+ N-ring border margin)."""
    mesh = full_body.data
    uv_layer = mesh.uv_layers.active
    active_polys: Set[int] = set()

    for pi in face_polys:
        p = mesh.polygons[pi]
        u_sum, v_sum = 0.0, 0.0
        hit = False
        for li in p.loop_indices:
            uv = uv_layer.data[li].uv
            u_sum += uv.x
            v_sum += uv.y
            if sample_alpha(alpha_grid, uv.x, uv.y) >= threshold:
                hit = True
                break
        if not hit:
            n = len(p.loop_indices)
            if sample_alpha(alpha_grid, u_sum / n, v_sum / n) >= threshold:
                hit = True
        if hit:
            active_polys.add(pi)

    # Dilate by 1 ring within face_polys so alpha-feathered edges sit smoothly on geometry
    for _ in range(dilate_rings):
        active_verts = {vi for pi in active_polys for vi in mesh.polygons[pi].vertices}
        expanded = set(active_polys)
        for pi in face_polys:
            if pi in expanded:
                continue
            if any(vi in active_verts for vi in mesh.polygons[pi].vertices):
                expanded.add(pi)
        active_polys = expanded

    return sorted(active_polys)


def build_uv_shell_garment(
    full_body: bpy.types.Object,
    arm_obj: bpy.types.Object,
    keep_polys: List[int],
    obj_name: str,
    mat: bpy.types.Material,
    offset_fn,
) -> bpy.types.Object:
    """
    Extracts a tight skinned shell from full_body polygons, offsetting vertices outward along
    smooth normals via offset_fn(v_co, v_normal, head_center) while preserving exact UV0,
    UV2=SEVER_HEAD, normalized vertex weights, and all 10 BlendShapes.
    """
    src_mesh = full_body.data
    src_uv = src_mesh.uv_layers.active
    head_b = arm_obj.data.bones.get("Head")
    head_center = head_b.head_local.copy() if head_b else Vector((0.0, 0.0, 1.75))

    old_to_new: Dict[int, int] = {}
    new_to_old: List[int] = []
    for pi in keep_polys:
        for vi in src_mesh.polygons[pi].vertices:
            if vi not in old_to_new:
                old_to_new[vi] = len(new_to_old)
                new_to_old.append(vi)

    offsets: List[Vector] = []
    verts_co: List[Vector] = []
    for ovi in new_to_old:
        v = src_mesh.vertices[ovi]
        d = offset_fn(v.co, v.normal, head_center)
        off_vec = v.normal.normalized() * d
        offsets.append(off_vec)
        verts_co.append(v.co + off_vec)

    faces_vi = [[old_to_new[vi] for vi in src_mesh.polygons[pi].vertices] for pi in keep_polys]
    new_mesh = bpy.data.meshes.new(f"{obj_name}_Mesh")
    new_mesh.from_pydata(verts_co, [], faces_vi)
    new_mesh.materials.append(mat)
    for p in new_mesh.polygons:
        p.material_index = 0
        p.use_smooth = True

    # Preserve exact Face UV0
    uv0 = new_mesh.uv_layers.new(name="UVSet0")
    for new_p, old_pi in zip(new_mesh.polygons, keep_polys):
        old_p = src_mesh.polygons[old_pi]
        for nli, oli in zip(new_p.loop_indices, old_p.loop_indices):
            uv0.data[nli].uv = src_uv.data[oli].uv

    # UV2 = SEVER_HEAD (zone/255.0 matching ZomberaModularCharacter.shader)
    uv2 = new_mesh.uv_layers.new(name="UVSever")
    sever_u = float(SEVER_HEAD) / 255.0
    for loop in new_mesh.loops:
        uv2.data[loop.index].uv = (sever_u, 0.5)

    obj = bpy.data.objects.new(obj_name, new_mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = arm_obj

    for vg in full_body.vertex_groups:
        obj.vertex_groups.new(name=vg.name)
    for new_vi, old_vi in enumerate(new_to_old):
        groups = [(g.group, g.weight) for g in src_mesh.vertices[old_vi].groups if g.weight > 1e-6]
        total = sum(w for _, w in groups)
        if total > 1e-6:
            inv = 1.0 / total
            for gi, w in groups:
                obj.vertex_groups[gi].add([new_vi], w * inv, "REPLACE")
        else:
            head_vg = obj.vertex_groups.get("Head") or obj.vertex_groups.new(name="Head")
            head_vg.add([new_vi], 1.0, "REPLACE")

    if src_mesh.shape_keys is not None:
        for src_kb in src_mesh.shape_keys.key_blocks:
            dst_kb = obj.shape_key_add(name=src_kb.name, from_mix=False)
            dst_kb.value = 0.0
            for new_vi, old_vi in enumerate(new_to_old):
                dst_kb.data[new_vi].co = src_kb.data[old_vi].co + offsets[new_vi]

    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj
    return obj


def build_volumetric_crew_cut(
    full_body: bpy.types.Object,
    arm_obj: bpy.types.Object,
    scalp_polys: List[int],
    obj_name: str,
    mat: bpy.types.Material,
) -> bpy.types.Object:
    """
    Creates a solid, closed volumetric tactical crew-cut hair mesh from the scalp shell:
    tall cropped crown (+17mm) with high-and-tight tapered sides (+5mm) and tucked hairline rim.
    Preserves Head/Neck vertex weights, directional hair-strand UV0, UV2=SEVER_HEAD, and BlendShapes.
    """
    src_mesh = full_body.data
    head_b = arm_obj.data.bones.get("Head")
    head_z = head_b.head_local.z if head_b else 1.75

    # Extract clean scalp surface first
    old_to_new: Dict[int, int] = {}
    new_to_old: List[int] = []
    for pi in scalp_polys:
        for vi in src_mesh.polygons[pi].vertices:
            if vi not in old_to_new:
                old_to_new[vi] = len(new_to_old)
                new_to_old.append(vi)

    # Identify hairline boundary vertices (edges with 1 adjacent face in scalp_polys)
    edge_count: Dict[Tuple[int, int], int] = {}
    for pi in scalp_polys:
        vs = [old_to_new[vi] for vi in src_mesh.polygons[pi].vertices]
        n = len(vs)
        for i in range(n):
            a, b = vs[i], vs[(i + 1) % n]
            key = (a, b) if a < b else (b, a)
            edge_count[key] = edge_count.get(key, 0) + 1

    boundary_verts: Set[int] = set()
    adj: List[Set[int]] = [set() for _ in range(len(new_to_old))]
    for (a, b), c in edge_count.items():
        adj[a].add(b)
        adj[b].add(a)
        if c == 1:
            boundary_verts.add(a)
            boundary_verts.add(b)

    # BFS topological distance from hairline boundary for smooth fade transition
    dist = [99] * len(new_to_old)
    frontier = list(boundary_verts)
    for v in frontier:
        dist[v] = 0
    qi = 0
    while qi < len(frontier):
        cur = frontier[qi]
        qi += 1
        for nb in adj[cur]:
            if dist[nb] > dist[cur] + 1:
                dist[nb] = dist[cur] + 1
                frontier.append(nb)

    # Compute skull centroid for directional hair-strand UVs
    pts = [src_mesh.vertices[ovi].co for ovi in new_to_old]
    cx = sum(p.x for p in pts) / len(pts)
    cy = sum(p.y for p in pts) / len(pts)
    min_z = min(p.z for p in pts)
    max_z = max(p.z for p in pts)
    z_span = max(0.05, max_z - min_z)

    # Build outer extruded shell + tucked inner skirt at boundary so zero gaps ever show
    outer_offsets: List[Vector] = []
    outer_verts: List[Vector] = []
    for ni, ovi in enumerate(new_to_old):
        v = src_mesh.vertices[ovi]
        p = v.co
        nrm = v.normal.normalized()
        z01 = max(0.0, min(1.0, (p.z - min_z) / z_span))
        fade = min(1.0, dist[ni] / 3.0)
        # Crown height +17mm, upper sides +8mm, fade border +2.5mm, hairline edge tucked -1.5mm
        if dist[ni] == 0:
            h = -0.0015
            up_boost = 0.0
        else:
            crown_weight = max(0.0, min(1.0, (z01 - 0.35) / 0.55))
            side_h = 0.0035 + 0.0045 * fade
            crown_h = 0.0155 * crown_weight * fade
            h = side_h + crown_h
            # Subtle flat-top upward lift on upper front/crown
            up_boost = 0.005 * (crown_weight ** 1.4) * fade
        off = nrm * h + Vector((0.0, 0.0, up_boost))
        outer_offsets.append(off)
        outer_verts.append(p + off)

    faces_vi = [[old_to_new[vi] for vi in src_mesh.polygons[pi].vertices] for pi in scalp_polys]

    # Mild Laplacian smoothing on interior AND hairline boundary vertices so the crew-cut silhouette
    # has a clean curved hairline with zero jagged forehead notches
    for _ in range(3):
        nxt = [p.copy() for p in outer_verts]
        for ni in range(len(outer_verts)):
            if not adj[ni]:
                continue
            if dist[ni] == 0:
                b_nbs = [nb for nb in adj[ni] if dist[nb] == 0]
                if len(b_nbs) >= 2:
                    avg = sum((outer_verts[nb] for nb in b_nbs), Vector((0, 0, 0))) / len(b_nbs)
                    nxt[ni] = outer_verts[ni].lerp(avg, 0.45)
            elif dist[ni] >= 1:
                avg = sum((outer_verts[nb] for nb in adj[ni]), Vector((0, 0, 0))) / len(adj[ni])
                nxt[ni] = outer_verts[ni].lerp(avg, 0.35)
        outer_verts = nxt

    # Recompute final offsets relative to src basis so BlendShapes deform cleanly
    final_offsets = [outer_verts[ni] - src_mesh.vertices[ovi].co for ni, ovi in enumerate(new_to_old)]

    new_mesh = bpy.data.meshes.new(f"{obj_name}_Mesh")
    new_mesh.from_pydata(outer_verts, [], faces_vi)
    new_mesh.materials.append(mat)
    for p in new_mesh.polygons:
        p.material_index = 0
        p.use_smooth = True

    # Cylindrical/spherical directional strand UVs (vertical strands flowing along scalp)
    uv0 = new_mesh.uv_layers.new(name="UVSet0")
    for poly in new_mesh.polygons:
        for li in poly.loop_indices:
            co = new_mesh.vertices[new_mesh.loops[li].vertex_index].co
            dx, dy, dz = co.x - cx, co.y - cy, (co.z - min_z) / z_span
            ang = (math.atan2(dx, -dy) / (2.0 * math.pi)) + 0.5
            uv0.data[li].uv = ((ang * 3.0) % 1.0, max(0.02, min(0.98, dz)))

    uv2 = new_mesh.uv_layers.new(name="UVSever")
    sever_u = float(SEVER_HEAD) / 255.0
    for loop in new_mesh.loops:
        uv2.data[loop.index].uv = (sever_u, 0.5)

    obj = bpy.data.objects.new(obj_name, new_mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = arm_obj

    for vg in full_body.vertex_groups:
        obj.vertex_groups.new(name=vg.name)
    for new_vi, old_vi in enumerate(new_to_old):
        groups = [(g.group, g.weight) for g in src_mesh.vertices[old_vi].groups if g.weight > 1e-6]
        total = sum(w for _, w in groups)
        if total > 1e-6:
            inv = 1.0 / total
            for gi, w in groups:
                obj.vertex_groups[gi].add([new_vi], w * inv, "REPLACE")
        else:
            head_vg = obj.vertex_groups.get("Head") or obj.vertex_groups.new(name="Head")
            head_vg.add([new_vi], 1.0, "REPLACE")

    if src_mesh.shape_keys is not None:
        for src_kb in src_mesh.shape_keys.key_blocks:
            dst_kb = obj.shape_key_add(name=src_kb.name, from_mix=False)
            dst_kb.value = 0.0
            for new_vi, old_vi in enumerate(new_to_old):
                dst_kb.data[new_vi].co = src_kb.data[old_vi].co + final_offsets[new_vi]

    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj
    return obj


def update_catalog_manifest(garments_dir: str) -> None:
    manifest_path = os.path.join(garments_dir, "catalog_manifest.json")
    with open(manifest_path, "r", encoding="utf-8") as fh:
        data = json.load(fh)

    entries_by_id: Dict[str, dict] = {e["id"]: e for e in data.get("garments", [])}

    # Lock open-front jackets & shorts BodyHideZone fixes permanently in manifest
    for jid in ("Brown_Leather_Jacket", "Denim_Jacket", "Plaid_Jacket"):
        if jid in entries_by_id:
            entries_by_id[jid]["hideBodyZones"] = "Back, UpperArms, Forearms"
    if "Denim_Shorts" in entries_by_id:
        entries_by_id["Denim_Shorts"]["hideBodyZones"] = "Pelvis"

    new_entries = [
        {
            "id": "Hair_BuzzCut",
            "rawName": "Hair_BuzzCut",
            "slot": "Hair",
            "hideBodyZones": "None",
            "hideWhenSevered": "Head",
            "attachToSeveredHead": True,
            "albedoTex": "Hair_BuzzCut_Albedo.png",
            "normalTex": "",
            "maleFbx": "Hair_BuzzCut_M.fbx",
            "femaleFbx": "Hair_BuzzCut_F.fbx",
            "alphaClip": True,
            "alphaCutoff": 0.22,
        },
        {
            "id": "Hair_CrewCut",
            "rawName": "Hair_CrewCut",
            "slot": "Hair",
            "hideBodyZones": "None",
            "hideWhenSevered": "Head",
            "attachToSeveredHead": True,
            "albedoTex": "Hair_CrewCut_Albedo.png",
            "normalTex": "Hair_CrewCut_Normal.png",
            "maleFbx": "Hair_CrewCut_M.fbx",
            "femaleFbx": "Hair_CrewCut_F.fbx",
            "alphaClip": False,
            "alphaCutoff": 0.25,
        },
        {
            "id": "Beard_Goatee",
            "rawName": "Beard_Goatee",
            "slot": "Beard",
            "hideBodyZones": "None",
            "hideWhenSevered": "Head",
            "attachToSeveredHead": True,
            "albedoTex": "Beard_Goatee_Albedo.png",
            "normalTex": "",
            "maleFbx": "Beard_Goatee_M.fbx",
            "femaleFbx": "",
            "alphaClip": True,
            "alphaCutoff": 0.14,
        },
        {
            "id": "Beard_Trimmed",
            "rawName": "Beard_Trimmed",
            "slot": "Beard",
            "hideBodyZones": "None",
            "hideWhenSevered": "Head",
            "attachToSeveredHead": True,
            "albedoTex": "Beard_Trimmed_Albedo.png",
            "normalTex": "",
            "maleFbx": "Beard_Trimmed_M.fbx",
            "femaleFbx": "",
            "alphaClip": True,
            "alphaCutoff": 0.14,
        },
        {
            "id": "Beard_Full",
            "rawName": "Beard_Full",
            "slot": "Beard",
            "hideBodyZones": "None",
            "hideWhenSevered": "Head",
            "attachToSeveredHead": True,
            "albedoTex": "Beard_Full_Albedo.png",
            "normalTex": "",
            "maleFbx": "Beard_Full_M.fbx",
            "femaleFbx": "",
            "alphaClip": True,
            "alphaCutoff": 0.08,
        },
    ]

    for e in new_entries:
        entries_by_id[e["id"]] = e

    ordered = [entries_by_id[k] for k in sorted(entries_by_id.keys())]
    with open(manifest_path, "w", encoding="utf-8") as fh:
        json.dump({"garments": ordered}, fh, indent=2)
    print(f"[hair-beard] Updated {manifest_path} -> {len(ordered)} total definitions.")


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--out-dir", required=True)
    args = parser.parse_args(argv)

    out_dir = os.path.abspath(args.out_dir)
    tex_dir = os.path.join(out_dir, "Textures")
    garments_dir = os.path.join(out_dir, "Garments")
    os.makedirs(garments_dir, exist_ok=True)

    buzz_alpha = load_alpha_grid(os.path.join(tex_dir, "Hair_BuzzCut_Albedo.png"))
    beard_specs = [
        ("Beard_Goatee", load_alpha_grid(os.path.join(tex_dir, "Beard_Goatee_Albedo.png")), 0.0020, 0.0026),
        ("Beard_Trimmed", load_alpha_grid(os.path.join(tex_dir, "Beard_Trimmed_Albedo.png")), 0.0024, 0.0034),
        ("Beard_Full", load_alpha_grid(os.path.join(tex_dir, "Beard_Full_Albedo.png")), 0.0030, 0.0052),
    ]

    for race in ("Male", "Female"):
        spec = RACE_SPECS[race]
        suffix = "_M" if race == "Male" else "_F"
        src_body = bpy.data.objects[spec["mesh"]]
        src_rig = bpy.data.objects[spec["rig"]]

        verify_rest_pose_and_orientation(src_body, src_rig)
        offset = compute_race_recenter_offset(src_body, src_rig)
        arm_obj = build_normalized_armature(src_rig, offset, arm_name=f"{spec['base_name']}_Rig")
        skin_mat = ensure_material(f"_TmpSkin_{race}", (0.8, 0.7, 0.6, 1.0))
        hair_mat = ensure_material(f"ModularHair_{race}", (0.28, 0.19, 0.12, 1.0))

        full_body = create_normalized_body_copy(src_body, arm_obj, offset, skin_mat, f"_TmpFull_{race}")
        bmap = build_bone_sever_zone_map(arm_obj)
        generate_body_blendshapes(full_body, arm_obj, bmap)
        face_polys, _, _ = classify_head_uv_islands(full_body, arm_obj)

        # 1. Hair_BuzzCut (tight +2.2mm alpha-clip scalp cap)
        buzz_polys = select_face_polys_by_alpha(full_body, face_polys, buzz_alpha, threshold=0.05, dilate_rings=1)
        buzz_obj = build_uv_shell_garment(
            full_body, arm_obj, buzz_polys, f"Hair_BuzzCut{suffix}", hair_mat,
            lambda co, nrm, hc: 0.0022,
        )
        export_fbx_unity(os.path.join(garments_dir, f"Hair_BuzzCut{suffix}.fbx"), [arm_obj, buzz_obj])
        print(f"[hair-beard] Exported Hair_BuzzCut{suffix}.fbx (polys={len(buzz_obj.data.polygons)})")
        bpy.data.objects.remove(buzz_obj, do_unlink=True)

        # 2. Hair_CrewCut (solid volumetric short military crew cut)
        crew_polys = select_face_polys_by_alpha(full_body, face_polys, buzz_alpha, threshold=0.18, dilate_rings=0)
        crew_obj = build_volumetric_crew_cut(
            full_body, arm_obj, crew_polys, f"Hair_CrewCut{suffix}", hair_mat,
        )
        export_fbx_unity(os.path.join(garments_dir, f"Hair_CrewCut{suffix}.fbx"), [arm_obj, crew_obj])
        print(f"[hair-beard] Exported Hair_CrewCut{suffix}.fbx (polys={len(crew_obj.data.polygons)})")
        bpy.data.objects.remove(crew_obj, do_unlink=True)

        # 3. Male Beards (Goatee, Trimmed, Full)
        if race == "Male":
            for beard_id, bgrid, min_off, max_off in beard_specs:
                b_polys = select_face_polys_by_alpha(full_body, face_polys, bgrid, threshold=0.03, dilate_rings=1)
                # Slightly fuller at chin/lower jaw (co.z < head_z + 0.03), tight on upper cheeks/lip
                def make_offset(lo=min_off, hi=max_off):
                    def fn(co: Vector, nrm: Vector, hc: Vector) -> float:
                        t = max(0.0, min(1.0, (hc.z + 0.04 - co.z) / 0.09))
                        return lo + (hi - lo) * t
                    return fn

                b_obj = build_uv_shell_garment(
                    full_body, arm_obj, b_polys, f"{beard_id}_M", hair_mat, make_offset()
                )
                export_fbx_unity(os.path.join(garments_dir, f"{beard_id}_M.fbx"), [arm_obj, b_obj])
                print(f"[hair-beard] Exported {beard_id}_M.fbx (polys={len(b_obj.data.polygons)})")
                bpy.data.objects.remove(b_obj, do_unlink=True)

        bpy.data.objects.remove(full_body, do_unlink=True)
        bpy.data.objects.remove(arm_obj, do_unlink=True)

    update_catalog_manifest(garments_dir)
    print("[hair-beard] ALL hair & beard exports complete!")


if __name__ == "__main__":
    main()
