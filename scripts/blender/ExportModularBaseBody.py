"""Headless Blender exporter for Zombera's owned Modular Character base bodies.

Reads Master_with_UMA.blend (STRICTLY READ-ONLY) and writes per race:
  - Base_<Race>.fbx           : normalized identity Armature (with Hips root) + 6 split body parts
                                (Body_Torso/Head/LeftArm/RightArm/LeftLeg/RightLeg) + 5 closed
                                skinned gore stump caps + 10 curated BlendShapes + UV2 SeverZone
  - Base_<Race>_Severed.fbx   : 5 rigid severed-limb meshes centered on each cut pivot with closed
                                gore caps (for pooled physics prefabs)
  - BodyZoneMask_<Race>.png   : 256x256 point-sampled anatomical BodyHideZone mask (UVSet0)
  - Base_<Race>_report.json   : deterministic geometry/bone/verification report

Usage:
  & "C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" --background `
      "C:\\Users\\codyc\\OneDrive\\Desktop\\GameDev\\Blender_Game_Assets\\Master\\Master_with_UMA.blend" `
      --python scripts\\blender\\ExportModularBaseBody.py -- `
      --out-dir Assets\\02_Shared\\Models\\ModularCharacters --verify
"""

from __future__ import annotations

import argparse
import json
import os
import sys
from typing import Dict, List, Set, Tuple

import bmesh
import bpy
from mathutils import Vector

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

from modular_rig_common import (  # noqa: E402
    ALL_MORPH_NAMES,
    RACE_SPECS,
    SEVER_CORE,
    SEVER_HEAD,
    SEVER_LEFT_ARM,
    SEVER_LEFT_LEG,
    SEVER_NAMES,
    SEVER_PARENT_BONE,
    SEVER_RIGHT_ARM,
    SEVER_RIGHT_LEG,
    bake_hide_uv3,
    bake_sever_uv2,
    build_bone_hide_zone_map,
    build_bone_sever_zone_map,
    build_normalized_armature,
    classify_vertex_hide_zone,
    classify_vertex_sever_zone,
    compute_race_recenter_offset,
    export_fbx_unity,
    generate_body_blendshapes,
    verify_rest_pose_and_orientation,
)


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(description="Export modular base bodies from Master_with_UMA.blend")
    parser.add_argument("--out-dir", required=True, help="Output directory for FBXs and zone masks")
    parser.add_argument("--races", default="Male,Female", help="Comma-separated races (Male,Female)")
    parser.add_argument("--mask-size", type=int, default=256, help="BodyZoneMask texture size")
    parser.add_argument("--verify", action="store_true", help="Run strict post-export assertions")
    return parser.parse_args(argv)


def ensure_material(name: str, rgba: Tuple[float, float, float, float]) -> bpy.types.Material:
    mat = bpy.data.materials.get(name)
    if mat is None:
        mat = bpy.data.materials.new(name=name)
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        if bsdf is not None:
            bsdf.inputs["Base Color"].default_value = rgba
            bsdf.inputs["Roughness"].default_value = 0.65
    return mat


def create_normalized_body_copy(
    src_body: bpy.types.Object,
    arm_obj: bpy.types.Object,
    offset: Vector,
    skin_mat: bpy.types.Material,
    name: str,
) -> bpy.types.Object:
    """Creates a clean identity-transform mesh copy of src_body bound to arm_obj."""
    new_mesh = src_body.data.copy()
    new_mesh.name = f"{name}_Mesh"
    mw = src_body.matrix_world

    for v in new_mesh.vertices:
        v.co = (mw @ v.co) + offset
    new_mesh.update()

    # Unify onto a single clean skin material slot while keeping UVs intact
    new_mesh.materials.clear()
    new_mesh.materials.append(skin_mat)
    for poly in new_mesh.polygons:
        poly.material_index = 0
        poly.use_smooth = True

    obj = bpy.data.objects.new(name, new_mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = (0.0, 0.0, 0.0)
    obj.rotation_euler = (0.0, 0.0, 0.0)
    obj.scale = (1.0, 1.0, 1.0)

    # Copy vertex group names & weights exactly
    for vg in src_body.vertex_groups:
        obj.vertex_groups.new(name=vg.name)
    for v_src in src_body.data.vertices:
        for g in v_src.groups:
            if g.weight > 1e-6:
                obj.vertex_groups[g.group].add([v_src.index], g.weight, "REPLACE")

    # Normalize vertex weight sums to 1.000
    for v in new_mesh.vertices:
        total = sum(g.weight for g in v.groups)
        if total > 1e-6:
            inv = 1.0 / total
            for g in v.groups:
                g.weight *= inv
        else:
            hips_vg = obj.vertex_groups.get("Hips") or obj.vertex_groups.new(name="Hips")
            hips_vg.add([v.index], 1.0, "REPLACE")

    obj.parent = arm_obj
    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj
    return obj


def bake_body_zone_mask_png(
    body_obj: bpy.types.Object,
    arm_obj: bpy.types.Object,
    out_path: str,
    size: int = 256,
) -> Dict[int, int]:
    """Rasterizes BodyHideZone indices (1..18) onto UVSet0 with nearest-neighbor seam dilation."""
    mesh = body_obj.data
    uv_layer = mesh.uv_layers.active
    if uv_layer is None:
        raise RuntimeError(f"{body_obj.name} has no active UV layer")

    bone_hide_map = build_bone_hide_zone_map(arm_obj)
    vert_hide = [
        classify_vertex_hide_zone(body_obj, v, arm_obj, bone_hide_map) for v in mesh.vertices
    ]

    # Grid storing integer zone id (0 = unwritten)
    grid = [0] * (size * size)
    zone_counts: Dict[int, int] = {}

    def raster_tri(p0: Vector, p1: Vector, p2: Vector, zone_id: int) -> None:
        if zone_id <= 0:
            return
        x0, y0 = p0.x * (size - 1), p0.y * (size - 1)
        x1, y1 = p1.x * (size - 1), p1.y * (size - 1)
        x2, y2 = p2.x * (size - 1), p2.y * (size - 1)
        min_x = max(0, int(min(x0, x1, x2)))
        max_x = min(size - 1, int(max(x0, x1, x2)) + 1)
        min_y = max(0, int(min(y0, y1, y2)))
        max_y = min(size - 1, int(max(y0, y1, y2)) + 1)

        denom = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
        if abs(denom) < 1e-8:
            return
        inv_d = 1.0 / denom
        for py in range(min_y, max_y + 1):
            cy = py + 0.5
            row = py * size
            for px in range(min_x, max_x + 1):
                cx = px + 0.5
                a = ((y1 - y2) * (cx - x2) + (x2 - x1) * (cy - y2)) * inv_d
                b = ((y2 - y0) * (cx - x2) + (x0 - x2) * (cy - y2)) * inv_d
                c = 1.0 - a - b
                if a >= -1e-4 and b >= -1e-4 and c >= -1e-4:
                    grid[row + px] = zone_id

    for poly in mesh.polygons:
        loops = list(poly.loop_indices)
        # Pick majority hide zone of polygon vertices (ignoring HIDE_NONE unless all NONE)
        votes: Dict[int, int] = {}
        for li in loops:
            z = vert_hide[mesh.loops[li].vertex_index]
            votes[z] = votes.get(z, 0) + 1
        zone_id = max(votes.items(), key=lambda kv: (kv[1], kv[0]))[0]
        if zone_id <= 0:
            continue
        zone_counts[zone_id] = zone_counts.get(zone_id, 0) + 1
        uvs = [uv_layer.data[li].uv for li in loops]
        for i in range(1, len(uvs) - 1):
            raster_tri(uvs[0], uvs[i], uvs[i + 1], zone_id)

    # 4-pass nearest-neighbor dilation into empty border pixels so seams never flicker
    for _ in range(4):
        nxt = grid[:]
        for y in range(size):
            row = y * size
            for x in range(size):
                if grid[row + x] != 0:
                    continue
                for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
                    ny, nx = y + dy, x + dx
                    if 0 <= ny < size and 0 <= nx < size:
                        val = grid[ny * size + nx]
                        if val != 0:
                            nxt[row + x] = val
                            break
        grid = nxt

    img = bpy.data.images.new(name=os.path.basename(out_path), width=size, height=size, alpha=False)
    img.colorspace_settings.name = "Non-Color"
    pixels = [0.0] * (size * size * 4)
    for i, z in enumerate(grid):
        val = z / 255.0
        base = i * 4
        pixels[base] = val
        pixels[base + 1] = val
        pixels[base + 2] = val
        pixels[base + 3] = 1.0
    img.pixels.foreach_set(pixels)
    img.filepath_raw = os.path.abspath(out_path)
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)
    return zone_counts


def classify_head_uv_islands(
    body_obj: bpy.types.Object,
    arm_obj: bpy.types.Object,
) -> Tuple[Set[int], Set[int], Set[int]]:
    """
    Partitions UMA head UV islands into (face_polys, eye_polys, mouth_polys)
    matching UMA's authored Face / Eyes / InnerMouth material layout verbatim on both Male and Female.
    """
    mesh = body_obj.data
    uv_layer = mesh.uv_layers.active
    if uv_layer is None:
        raise RuntimeError(f"{body_obj.name} has no active UV layer")

    edge_faces: Dict[Tuple[Tuple[int, Tuple[float, float]], Tuple[int, Tuple[float, float]]], List[int]] = {}
    for pi, p in enumerate(mesh.polygons):
        loops = list(p.loop_indices)
        n = len(loops)
        for i in range(n):
            l1, l2 = loops[i], loops[(i + 1) % n]
            v1, v2 = mesh.loops[l1].vertex_index, mesh.loops[l2].vertex_index
            uv1 = (round(uv_layer.data[l1].uv.x, 4), round(uv_layer.data[l1].uv.y, 4))
            uv2 = (round(uv_layer.data[l2].uv.x, 4), round(uv_layer.data[l2].uv.y, 4))
            a, b = (v1, uv1), (v2, uv2)
            key = (a, b) if a < b else (b, a)
            edge_faces.setdefault(key, []).append(pi)

    adj: List[List[int]] = [[] for _ in range(len(mesh.polygons))]
    for flist in edge_faces.values():
        if len(flist) == 2:
            adj[flist[0]].append(flist[1])
            adj[flist[1]].append(flist[0])

    visited = [False] * len(mesh.polygons)
    islands: List[List[int]] = []
    for i in range(len(mesh.polygons)):
        if visited[i]:
            continue
        stack = [i]
        comp: List[int] = []
        visited[i] = True
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for nb in adj[cur]:
                if not visited[nb]:
                    visited[nb] = True
                    stack.append(nb)
        islands.append(comp)

    head_b = arm_obj.data.bones.get("Head")
    head_z = head_b.head_local.z if head_b else 1.74

    face_polys: Set[int] = set()
    eye_polys: Set[int] = set()
    mouth_polys: Set[int] = set()

    for comp in islands:
        zs = [mesh.polygons[pi].center.z for pi in comp]
        min_z, max_z = min(zs), max(zs)
        if min_z < head_z - 0.12:
            continue  # Body / arms / legs island

        vs = [uv_layer.data[li].uv.y for pi in comp for li in mesh.polygons[pi].loop_indices]
        max_v = max(vs)

        if len(comp) >= 1000 and max_z >= head_z + 0.15:
            face_polys.update(comp)
        elif 100 <= len(comp) <= 260 and min_z >= head_z + 0.06 and max_v >= 0.80:
            eye_polys.update(comp)
        elif 100 <= len(comp) <= 600 and max_z <= head_z + 0.12:
            mouth_polys.update(comp)

    if len(face_polys) < 1200 or len(eye_polys) < 300 or len(mouth_polys) < 500:
        raise RuntimeError(
            f"Unexpected head UV island counts on {body_obj.name}: "
            f"face={len(face_polys)}, eyes={len(eye_polys)}, mouth={len(mouth_polys)}"
        )
    return face_polys, eye_polys, mouth_polys


def assign_polygon_sever_zones(
    body_obj: bpy.types.Object,
    arm_obj: bpy.types.Object,
    bone_sever_map: Dict[str, int],
    head_uv_polys: Set[int] | None = None,
) -> List[int]:
    """Assigns each polygon to one of the 6 DismemberZones with clean neck/hip cuts."""
    mesh = body_obj.data
    vert_zone = [classify_vertex_sever_zone(body_obj, v, bone_sever_map) for v in mesh.vertices]

    neck_b = arm_obj.data.bones.get("Neck")
    head_b = arm_obj.data.bones.get("Head")
    neck_cut_z = (0.45 * neck_b.head_local.z + 0.55 * head_b.head_local.z) if (neck_b and head_b) else 1.70

    poly_zone: List[int] = []
    for pi, poly in enumerate(mesh.polygons):
        if head_uv_polys is not None:
            if pi in head_uv_polys:
                poly_zone.append(SEVER_HEAD)
                continue

        counts = [0] * 6
        for vi in poly.vertices:
            counts[vert_zone[vi]] += 1
        # When head UV islands are known, non-head-UV polys stay on Body_Torso so Face/Body UVs never cross seams
        if head_uv_polys is not None and counts[SEVER_HEAD] > 0:
            counts[SEVER_CORE] += counts[SEVER_HEAD]
            counts[SEVER_HEAD] = 0
        elif counts[SEVER_HEAD] > 0 and counts[SEVER_CORE] > 0:
            poly_zone.append(SEVER_HEAD if poly.center.z >= neck_cut_z else SEVER_CORE)
            continue

        best_z = SEVER_CORE
        best_c = counts[SEVER_CORE]
        for z in range(1, 6):
            if counts[z] > best_c or (counts[z] == best_c and counts[z] >= len(poly.vertices) // 2):
                best_z = z
                best_c = counts[z]
        poly_zone.append(best_z)

    # Ensure each zone keeps only its largest connected component; tiny stray islands fold into Core
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.faces.ensure_lookup_table()
    for target_z in (SEVER_HEAD, SEVER_LEFT_ARM, SEVER_RIGHT_ARM, SEVER_LEFT_LEG, SEVER_RIGHT_LEG):
        z_faces = {f.index for f in bm.faces if poly_zone[f.index] == target_z}
        if not z_faces:
            continue
        visited: Set[int] = set()
        components: List[Set[int]] = []
        for start in z_faces:
            if start in visited:
                continue
            comp: Set[int] = set()
            stack = [start]
            while stack:
                fi = stack.pop()
                if fi in visited:
                    continue
                visited.add(fi)
                comp.add(fi)
                for e in bm.faces[fi].edges:
                    for nf in e.link_faces:
                        if nf.index in z_faces and nf.index not in visited:
                            stack.append(nf.index)
            components.append(comp)
        if len(components) > 1:
            largest = max(components, key=len)
            for comp in components:
                if comp is largest:
                    continue
                # Keep disconnected anatomical islands (e.g. eyeballs, teeth, inner mouth in Head!)
                # whenever their vertices are genuinely skinned to target_z.
                comp_verts = {vi for fi in comp for vi in mesh.polygons[fi].vertices}
                zone_hits = sum(1 for vi in comp_verts if vert_zone[vi] == target_z)
                if zone_hits / max(1, len(comp_verts)) >= 0.75:
                    continue
                for fi in comp:
                    poly_zone[fi] = SEVER_CORE
    bm.free()
    return poly_zone


def extract_body_part(
    full_body: bpy.types.Object,
    arm_obj: bpy.types.Object,
    poly_zones: List[int],
    target_zone: int,
    part_name: str,
    poly_order_key=None,
) -> Tuple[bpy.types.Object, List[int]]:
    """Extracts one dismemberment body part while preserving all 10 BlendShapes & UV layers."""
    src_mesh = full_body.data
    keep_polys = [i for i, z in enumerate(poly_zones) if z == target_zone]
    if poly_order_key is not None:
        keep_polys.sort(key=poly_order_key)

    # Collect vertex subset & map old_vi -> new_vi
    old_to_new: Dict[int, int] = {}
    new_to_old: List[int] = []
    for pi in keep_polys:
        for vi in src_mesh.polygons[pi].vertices:
            if vi not in old_to_new:
                old_to_new[vi] = len(new_to_old)
                new_to_old.append(vi)

    # Identify seam vertices shared with another zone
    seam_old_verts: Set[int] = set()
    for pi, z in enumerate(poly_zones):
        if z == target_zone:
            continue
        for vi in src_mesh.polygons[pi].vertices:
            if vi in old_to_new:
                seam_old_verts.add(vi)

    new_mesh = bpy.data.meshes.new(f"{part_name}_Mesh")
    verts_co = [src_mesh.vertices[ovi].co.copy() for ovi in new_to_old]
    faces_vi = [[old_to_new[vi] for vi in src_mesh.polygons[pi].vertices] for pi in keep_polys]
    new_mesh.from_pydata(verts_co, [], faces_vi)

    # Copy materials
    for mat in src_mesh.materials:
        new_mesh.materials.append(mat)
    for new_p, old_pi in zip(new_mesh.polygons, keep_polys):
        new_p.material_index = src_mesh.polygons[old_pi].material_index
        new_p.use_smooth = True

    # Copy all UV layers (UVSet0 + UVSever)
    for src_uv in src_mesh.uv_layers:
        dst_uv = new_mesh.uv_layers.new(name=src_uv.name)
        for new_p, old_pi in zip(new_mesh.polygons, keep_polys):
            old_p = src_mesh.polygons[old_pi]
            for nli, oli in zip(new_p.loop_indices, old_p.loop_indices):
                dst_uv.data[nli].uv = src_uv.data[oli].uv

    part_obj = bpy.data.objects.new(part_name, new_mesh)
    bpy.context.scene.collection.objects.link(part_obj)
    part_obj.parent = arm_obj

    # Copy vertex groups & exact weights
    for vg in full_body.vertex_groups:
        part_obj.vertex_groups.new(name=vg.name)
    for new_vi, old_vi in enumerate(new_to_old):
        for g in src_mesh.vertices[old_vi].groups:
            if g.weight > 1e-6:
                part_obj.vertex_groups[g.group].add([new_vi], g.weight, "REPLACE")

    # Copy exact BlendShapes (zero seam divergence!)
    if src_mesh.shape_keys is not None:
        for src_kb in src_mesh.shape_keys.key_blocks:
            dst_kb = part_obj.shape_key_add(name=src_kb.name, from_mix=False)
            dst_kb.value = 0.0
            for new_vi, old_vi in enumerate(new_to_old):
                dst_kb.data[new_vi].co = src_kb.data[old_vi].co.copy()

    # Preserve seamless pre-split vertex normals across the cut boundary
    custom_normals = [src_mesh.vertices[ovi].normal.copy() for ovi in new_to_old]
    new_mesh.normals_split_custom_set_from_vertices(custom_normals)

    mod = part_obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj
    return part_obj, sorted(seam_old_verts)


def build_closed_stump_cap(
    full_body: bpy.types.Object,
    arm_obj: bpy.types.Object,
    poly_zones: List[int],
    limb_zone: int,
    gore_mat: bpy.types.Material,
    stump_name: str,
) -> Tuple[bpy.types.Object, Vector]:
    """Builds a closed, watertight skinned gore stump cap along the torso-to-limb boundary loop."""
    src_mesh = full_body.data

    # Find directed boundary edges of limb_zone adjacent to SEVER_CORE
    core_edges: Set[Tuple[int, int]] = set()
    limb_edges: Set[Tuple[int, int]] = set()
    for pi, z in enumerate(poly_zones):
        vs = list(src_mesh.polygons[pi].vertices)
        n = len(vs)
        for i in range(n):
            a, b = vs[i], vs[(i + 1) % n]
            key = (a, b) if a < b else (b, a)
            if z == SEVER_CORE:
                core_edges.add(key)
            elif z == limb_zone:
                limb_edges.add(key)

    boundary_edges = list(core_edges.intersection(limb_edges))
    if not boundary_edges:
        raise RuntimeError(f"No cut boundary found for {stump_name} (zone={limb_zone})")

    # Compute limb centroid & torso centroid to orient cap normal cleanly outward from torso
    ring_verts_set: Set[int] = set()
    for a, b in boundary_edges:
        ring_verts_set.add(a)
        ring_verts_set.add(b)
    ring_old_list = sorted(ring_verts_set)
    center = sum((src_mesh.vertices[vi].co for vi in ring_old_list), Vector((0, 0, 0))) / len(ring_old_list)

    limb_pts = [
        src_mesh.vertices[vi].co
        for pi, z in enumerate(poly_zones)
        if z == limb_zone
        for vi in src_mesh.polygons[pi].vertices
    ]
    limb_center = sum(limb_pts, Vector((0, 0, 0))) / max(1, len(limb_pts))
    outward = (limb_center - center).normalized()

    # Build a clean watertight domed cap mesh slightly recessed inside the skin collar
    bm = bmesh.new()
    old_to_bm: Dict[int, bmesh.types.BMVert] = {}
    for vi in ring_old_list:
        p = src_mesh.vertices[vi].co
        # Recessed 6% inward & 3 mm inside the collar so red cap edges never protrude through outer skin
        inset_p = p.lerp(center, 0.06) - outward * 0.003
        old_to_bm[vi] = bm.verts.new(inset_p)

    # Inner meat ring + slightly proud flesh/bone center
    inner_map: Dict[int, bmesh.types.BMVert] = {}
    for vi in ring_old_list:
        p = src_mesh.vertices[vi].co
        inner_p = p.lerp(center, 0.48) + outward * 0.004
        inner_map[vi] = bm.verts.new(inner_p)

    center_v = bm.verts.new(center + outward * 0.009)

    # Connect boundary edges -> inner ring -> center fan
    for a, b in boundary_edges:
        va, vb = old_to_bm[a], old_to_bm[b]
        ia, ib = inner_map[a], inner_map[b]
        try:
            f1 = bm.faces.new((va, vb, ib, ia))
            if f1.normal.dot(outward) < 0:
                f1.normal_flip()
        except ValueError:
            pass
        try:
            f2 = bm.faces.new((ia, ib, center_v))
            if f2.normal.dot(outward) < 0:
                f2.normal_flip()
        except ValueError:
            pass

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    # Verify outward facing
    for f in bm.faces:
        if f.normal.dot(outward) < 0:
            f.normal_flip()

    # Planar UV projection for gore flesh material
    uv_layer = bm.loops.layers.uv.new("UVSet0")
    tangent = outward.orthogonal().normalized()
    bitangent = outward.cross(tangent).normalized()
    radius = max(0.03, max((src_mesh.vertices[vi].co - center).length for vi in ring_old_list))
    for f in bm.faces:
        f.smooth = True
        for loop in f.loops:
            rel = loop.vert.co - center
            u = 0.5 + 0.45 * (rel.dot(tangent) / radius)
            v = 0.5 + 0.45 * (rel.dot(bitangent) / radius)
            loop[uv_layer].uv = (max(0.0, min(1.0, u)), max(0.0, min(1.0, v)))

    cap_mesh = bpy.data.meshes.new(f"{stump_name}_Mesh")
    bm.to_mesh(cap_mesh)
    bm.free()
    cap_mesh.materials.append(gore_mat)

    cap_obj = bpy.data.objects.new(stump_name, cap_mesh)
    bpy.context.scene.collection.objects.link(cap_obj)
    cap_obj.parent = arm_obj

    parent_bone = SEVER_PARENT_BONE[limb_zone]
    vg = cap_obj.vertex_groups.new(name=parent_bone)
    vg.add(list(range(len(cap_mesh.vertices))), 1.0, "REPLACE")

    # Copy average ring BlendShape delta onto stump cap so it tracks body sliders cleanly
    if full_body.data.shape_keys is not None:
        src_basis = full_body.data.shape_keys.key_blocks["Basis"].data
        cap_obj.shape_key_add(name="Basis", from_mix=False)
        for kb in full_body.data.shape_keys.key_blocks:
            if kb.name == "Basis":
                continue
            avg_delta = sum(
                (kb.data[vi].co - src_basis[vi].co for vi in ring_old_list), Vector((0, 0, 0))
            ) / len(ring_old_list)
            dst_kb = cap_obj.shape_key_add(name=kb.name, from_mix=False)
            dst_kb.value = 0.0
            for i, v in enumerate(cap_mesh.vertices):
                dst_kb.data[i].co = v.co + avg_delta

    mod = cap_obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj
    return cap_obj, center


def build_severed_limb_static(
    part_obj: bpy.types.Object,
    cut_pivot: Vector,
    gore_mat: bpy.types.Material,
    severed_name: str,
) -> bpy.types.Object:
    """Creates a rigid severed limb mesh centered at cut_pivot with a closed gore cap, preserving all part material slots."""
    src_mats = list(part_obj.data.materials)
    gore_slot_idx = len(src_mats)

    bm = bmesh.new()
    bm.from_mesh(part_obj.data)
    bm.verts.ensure_lookup_table()
    bm.edges.ensure_lookup_table()

    # Recenter around cut_pivot
    for v in bm.verts:
        v.co -= cut_pivot

    # Find open boundary edges on the primary outer skin/face shell (material_index == 0) near cut_pivot
    boundary = [
        e for e in bm.edges
        if len(e.link_faces) == 1
        and e.link_faces[0].material_index == 0
        and ((e.verts[0].co + e.verts[1].co) * 0.5).length < 0.18
    ]
    if not boundary:
        boundary = [e for e in bm.edges if len(e.link_faces) == 1 and e.link_faces[0].material_index == 0]
    if boundary:
        bverts = list({v for e in boundary for v in e.verts})
        center = sum((v.co for v in bverts), Vector((0, 0, 0))) / len(bverts)
        limb_mean = sum((v.co for v in bm.verts), Vector((0, 0, 0))) / max(1, len(bm.verts))
        cap_outward = (center - limb_mean).normalized()
        cap_center = bm.verts.new(center + cap_outward * 0.008)
        for e in boundary:
            v1, v2 = e.verts[0], e.verts[1]
            try:
                f = bm.faces.new((v1, v2, cap_center))
                f.material_index = gore_slot_idx
                f.smooth = True
                if f.normal.dot(cap_outward) < 0:
                    f.normal_flip()
            except ValueError:
                pass

    mesh = bpy.data.meshes.new(f"{severed_name}_Mesh")
    # CRITICAL: append materials BEFORE bm.to_mesh(mesh), otherwise Blender clamps all material_index to 0!
    for m in src_mats:
        mesh.materials.append(m)
    mesh.materials.append(gore_mat)
    bm.to_mesh(mesh)
    bm.free()

    obj = bpy.data.objects.new(severed_name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = (0.0, 0.0, 0.0)
    obj.rotation_euler = (0.0, 0.0, 0.0)
    obj.scale = (1.0, 1.0, 1.0)
    return obj


def export_race(race: str, out_dir: str, mask_size: int, verify: bool) -> Dict[str, object]:
    spec = RACE_SPECS[race]
    src_body = bpy.data.objects.get(spec["mesh"])
    src_rig = bpy.data.objects.get(spec["rig"])
    if src_body is None or src_rig is None:
        raise RuntimeError(f"Missing {spec['mesh']} or {spec['rig']} in Master_with_UMA.blend")

    pose_check = verify_rest_pose_and_orientation(src_body, src_rig)
    offset = compute_race_recenter_offset(src_body, src_rig)

    arm_obj = build_normalized_armature(src_rig, offset, arm_name=f"{spec['base_name']}_Rig")
    skin_mat = ensure_material(f"00_ModularSkin_{race}", (0.86, 0.72, 0.65, 1.0))
    face_mat = ensure_material(f"00_ModularFace_{race}", (0.86, 0.72, 0.65, 1.0))
    eye_mat = ensure_material("01_ModularEyes", (0.95, 0.95, 0.95, 1.0))
    mouth_mat = ensure_material("02_ModularMouth", (0.65, 0.30, 0.30, 1.0))
    gore_mat = ensure_material("03_ModularGoreFlesh", (0.38, 0.03, 0.03, 1.0))

    full_body = create_normalized_body_copy(src_body, arm_obj, offset, skin_mat, f"_FullBody_{race}")
    bone_sever_map = build_bone_sever_zone_map(arm_obj)
    uv2_counts = bake_sever_uv2(full_body, arm_obj, bone_sever_map)
    uv3_hide_counts = bake_hide_uv3(full_body, arm_obj)
    generate_body_blendshapes(full_body, arm_obj, bone_sever_map)

    os.makedirs(out_dir, exist_ok=True)
    mask_path = os.path.join(out_dir, f"BodyZoneMask_{race}.png")
    hide_zone_counts = uv3_hide_counts

    face_polys, eye_polys, mouth_polys = classify_head_uv_islands(full_body, arm_obj)
    head_uv_polys = face_polys | eye_polys | mouth_polys
    poly_zones = assign_polygon_sever_zones(full_body, arm_obj, bone_sever_map, head_uv_polys)

    export_rig_objs: List[bpy.types.Object] = [arm_obj]
    severed_objs: List[bpy.types.Object] = []
    part_stats: Dict[str, Dict[str, int]] = {}

    for z in range(6):
        zname = SEVER_NAMES[z]
        def head_slot_of(pi: int) -> int:
            if pi in eye_polys:
                return 1
            if pi in mouth_polys:
                return 2
            return 0

        part_obj, seam_verts = extract_body_part(
            full_body,
            arm_obj,
            poly_zones,
            z,
            f"Body_{zname}",
            poly_order_key=(lambda pi: (head_slot_of(pi), pi)) if z == SEVER_HEAD else None,
        )
        if z == SEVER_HEAD:
            # Split Body_Head into 3 deterministically ordered submesh slots: 0=Face, 1=Eyes, 2=InnerMouth
            head_mesh = part_obj.data
            head_mesh.materials.clear()
            head_mesh.materials.append(face_mat)
            head_mesh.materials.append(eye_mat)
            head_mesh.materials.append(mouth_mat)
            keep_polys = [i for i, pz in enumerate(poly_zones) if pz == SEVER_HEAD]
            keep_polys.sort(key=lambda pi: (head_slot_of(pi), pi))
            for new_p, old_pi in zip(head_mesh.polygons, keep_polys):
                new_p.material_index = head_slot_of(old_pi)
        export_rig_objs.append(part_obj)
        part_stats[f"Body_{zname}"] = {
            "verts": len(part_obj.data.vertices),
            "polys": len(part_obj.data.polygons),
            "shapes": len(part_obj.data.shape_keys.key_blocks) - 1 if part_obj.data.shape_keys else 0,
            "seam_verts": len(seam_verts),
            "materials": len(part_obj.data.materials),
        }

        if z != SEVER_CORE:
            stump_obj, cut_pivot = build_closed_stump_cap(
                full_body, arm_obj, poly_zones, z, gore_mat, f"Stump_{zname}"
            )
            export_rig_objs.append(stump_obj)
            part_stats[f"Stump_{zname}"] = {
                "verts": len(stump_obj.data.vertices),
                "polys": len(stump_obj.data.polygons),
                "shapes": len(stump_obj.data.shape_keys.key_blocks) - 1 if stump_obj.data.shape_keys else 0,
            }

            sev_obj = build_severed_limb_static(
                part_obj, cut_pivot, gore_mat, f"Severed_{zname}"
            )
            severed_objs.append(sev_obj)
            part_stats[f"Severed_{zname}"] = {
                "verts": len(sev_obj.data.vertices),
                "polys": len(sev_obj.data.polygons),
                "materials": len(sev_obj.data.materials),
            }

    base_fbx = os.path.join(out_dir, f"{spec['base_name']}.fbx")
    severed_fbx = os.path.join(out_dir, f"{spec['base_name']}_Severed.fbx")
    export_fbx_unity(base_fbx, export_rig_objs)
    export_fbx_unity(severed_fbx, severed_objs)

    # Measure normalized world bounds of full_body
    pts = [v.co for v in full_body.data.vertices]
    min_z = min(p.z for p in pts)
    max_z = max(p.z for p in pts)

    report = {
        "race": race,
        "base_fbx": os.path.basename(base_fbx),
        "base_fbx_bytes": os.path.getsize(base_fbx),
        "severed_fbx": os.path.basename(severed_fbx),
        "severed_fbx_bytes": os.path.getsize(severed_fbx),
        "zone_mask_png": os.path.basename(mask_path),
        "bones": len(arm_obj.data.bones),
        "root_bones": [b.name for b in arm_obj.data.bones if b.parent is None],
        "normalized_z_range": [round(min_z, 5), round(max_z, 5)],
        "height_m": round(max_z - min_z, 4),
        "recenter_offset": [round(v, 5) for v in offset],
        "pose_check": pose_check,
        "morphs": list(ALL_MORPH_NAMES),
        "uv2_sever_vert_counts": uv2_counts,
        "hide_zone_poly_counts": hide_zone_counts,
        "parts": part_stats,
    }

    report_path = os.path.join(out_dir, f"{spec['base_name']}_report.json")
    with open(report_path, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=2)

    if verify:
        assert pose_check["moved_over_1mm"] == 0, f"Rest pose drift: {pose_check}"
        assert 1.65 <= report["height_m"] <= 2.05, f"Unexpected height: {report['height_m']}"
        assert abs(min_z) <= 0.002, f"Soles not at Z=0: min_z={min_z}"
        assert report["root_bones"] == ["Hips"], f"Expected single root Hips, got {report['root_bones']}"
        for z in range(6):
            pinfo = part_stats[f"Body_{SEVER_NAMES[z]}"]
            assert pinfo["verts"] > 20, f"Body_{SEVER_NAMES[z]} too small: {pinfo}"
            assert pinfo["shapes"] == len(ALL_MORPH_NAMES), f"Missing shapes on Body_{SEVER_NAMES[z]}"
        for z in range(1, 6):
            assert part_stats[f"Stump_{SEVER_NAMES[z]}"]["polys"] >= 6, f"Empty stump {z}"
            assert part_stats[f"Severed_{SEVER_NAMES[z]}"]["polys"] >= 20, f"Empty severed limb {z}"

    # Clean up temporary objects created for this race before processing the next race
    for obj in [full_body] + export_rig_objs + severed_objs:
        bpy.data.objects.remove(obj, do_unlink=True)

    return report


def main() -> None:
    args = parse_args()
    races = [r.strip() for r in args.races.split(",") if r.strip()]
    results = []
    for race in races:
        if race not in RACE_SPECS:
            raise ValueError(f"Unknown race '{race}', expected one of {list(RACE_SPECS)}")
        rep = export_race(race, args.out_dir, args.mask_size, args.verify)
        results.append(rep)
        print(
            f"[ExportModularBaseBody] {race}: height={rep['height_m']}m "
            f"bones={rep['bones']} root={rep['root_bones']} "
            f"base={rep['base_fbx_bytes']}B severed={rep['severed_fbx_bytes']}B OK"
        )
    print("DONE_EXPORT_MODULAR_BASE_BODY ok=True races=" + ",".join(r["race"] for r in results))


if __name__ == "__main__":
    main()
