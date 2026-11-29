"""Shared utilities for exporting Zombera's owned Modular Character base bodies and garments.

Strictly READ-ONLY with respect to Master_with_UMA.blend: all geometry and armature edits happen
on freshly constructed in-memory objects before FBX export.
"""

from __future__ import annotations

import math
from typing import Dict, List, Optional, Sequence, Tuple

import bpy
import mathutils
from mathutils import Matrix, Vector
from mathutils.kdtree import KDTree

RACE_SPECS = {
    "Male": {
        "mesh": "UMA_Human_Male",
        "rig": "Hips",
        "garment_collection": "Weighted_Optimised_Clothes_Male",
        "suffix": "_M",
        "base_name": "Base_Male",
    },
    "Female": {
        "mesh": "UMA_Human_Female",
        "rig": "Hips_Female",
        "garment_collection": "Weighted_Optimised_Clothes_Female",
        "suffix": "_F",
        "base_name": "Base_Female",
    },
}

# DismemberZone indices (must match Zombera.Characters.Modular.DismemberZone bit positions + 1)
SEVER_CORE = 0
SEVER_HEAD = 1
SEVER_LEFT_ARM = 2
SEVER_RIGHT_ARM = 3
SEVER_LEFT_LEG = 4
SEVER_RIGHT_LEG = 5

SEVER_NAMES = {
    SEVER_CORE: "Torso",
    SEVER_HEAD: "Head",
    SEVER_LEFT_ARM: "LeftArm",
    SEVER_RIGHT_ARM: "RightArm",
    SEVER_LEFT_LEG: "LeftLeg",
    SEVER_RIGHT_LEG: "RightLeg",
}

SEVER_PARENT_BONE = {
    SEVER_HEAD: "Neck",
    SEVER_LEFT_ARM: "LeftShoulder",
    SEVER_RIGHT_ARM: "RightShoulder",
    SEVER_LEFT_LEG: "Hips",
    SEVER_RIGHT_LEG: "Hips",
}

SEVER_CUT_BONE = {
    SEVER_HEAD: "Head",
    SEVER_LEFT_ARM: "LeftArm",
    SEVER_RIGHT_ARM: "RightArm",
    SEVER_LEFT_LEG: "LeftUpLeg",
    SEVER_RIGHT_LEG: "RightUpLeg",
}

# BodyHideZone 1-based indices (bit = index - 1 in C# BodyHideZone enum)
HIDE_NONE = 0
HIDE_SCALP = 1
HIDE_NECK = 2
HIDE_CHEST = 3
HIDE_ABDOMEN = 4
HIDE_BACK = 5
HIDE_PELVIS = 6
HIDE_UPPER_ARM_L = 7
HIDE_UPPER_ARM_R = 8
HIDE_FOREARM_L = 9
HIDE_FOREARM_R = 10
HIDE_HAND_L = 11
HIDE_HAND_R = 12
HIDE_THIGH_L = 13
HIDE_THIGH_R = 14
HIDE_CALF_L = 15
HIDE_CALF_R = 16
HIDE_FOOT_L = 17
HIDE_FOOT_R = 18

BODY_MORPH_NAMES = (
    "upperMuscle",
    "lowerMuscle",
    "belly",
    "waist",
    "shoulderWidth",
    "hipWidth",
)

FACE_MORPH_NAMES = (
    "headSize",
    "jawSize",
    "noseSize",
    "cheekSize",
)

ALL_MORPH_NAMES = BODY_MORPH_NAMES + FACE_MORPH_NAMES


def smoothstep(edge0: float, edge1: float, x: float) -> float:
    if edge1 == edge0:
        return 1.0 if x >= edge1 else 0.0
    t = max(0.0, min(1.0, (x - edge0) / (edge1 - edge0)))
    return t * t * (3.0 - 2.0 * t)


def bump(x: float, center: float, half_width: float) -> float:
    if half_width <= 1e-6:
        return 0.0
    d = abs(x - center) / half_width
    if d >= 1.0:
        return 0.0
    t = 1.0 - d
    return t * t * (3.0 - 2.0 * t)


def verify_rest_pose_and_orientation(
    body_obj: bpy.types.Object, rig_obj: bpy.types.Object
) -> Dict[str, float]:
    """Verifies raw vertices match depsgraph rest pose (moved>1mm == 0) and toes face -Y."""
    # Clear any pose bone overrides on rig_obj in memory so rest pose is guaranteed
    if rig_obj.pose:
        for pb in rig_obj.pose.bones:
            pb.location = (0.0, 0.0, 0.0)
            pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
            pb.rotation_euler = (0.0, 0.0, 0.0)
            pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()

    depsgraph = bpy.context.evaluated_depsgraph_get()
    eval_obj = body_obj.evaluated_get(depsgraph)
    eval_mesh = eval_obj.to_mesh()
    raw_mesh = body_obj.data

    moved_over_1mm = 0
    max_move = 0.0
    mw = body_obj.matrix_world
    if len(eval_mesh.vertices) == len(raw_mesh.vertices):
        for v_raw, v_eval in zip(raw_mesh.vertices, eval_mesh.vertices):
            dist = ((mw @ v_eval.co) - (mw @ v_raw.co)).length
            if dist > max_move:
                max_move = dist
            if dist > 0.001:
                moved_over_1mm += 1
    eval_obj.to_mesh_clear()

    pts = [mw @ v.co for v in raw_mesh.vertices]
    min_z = min(p.z for p in pts)
    max_z = max(p.z for p in pts)
    height = max_z - min_z
    z_cut = min_z + height * 0.04
    foot_pts = [p for p in pts if p.z <= z_cut]
    mean_y = sum(p.y for p in pts) / len(pts)
    foot_y = sum(p.y for p in foot_pts) / max(1, len(foot_pts))
    toes_minus_y = foot_y < mean_y

    det = mw.to_3x3().determinant()
    if det <= 0.0:
        raise RuntimeError(f"{body_obj.name} has non-positive determinant {det:.4f}")
    if not toes_minus_y:
        raise RuntimeError(
            f"{body_obj.name} toes do not face -Y (foot_y={foot_y:.4f}, mean_y={mean_y:.4f})"
        )

    return {
        "moved_over_1mm": moved_over_1mm,
        "max_move_m": max_move,
        "height_m": height,
        "min_z": min_z,
        "max_z": max_z,
        "foot_y": foot_y,
        "mean_y": mean_y,
        "det": det,
    }


def compute_race_recenter_offset(
    body_obj: bpy.types.Object, rig_obj: bpy.types.Object
) -> Vector:
    """Computes world-space translation placing pelvis X/Y at 0 and soles at Z=0."""
    mw = body_obj.matrix_world
    min_z = min((mw @ v.co).z for v in body_obj.data.vertices)
    lb = rig_obj.data.bones.get("LowerBack")
    if lb is not None:
        pelvis_world = rig_obj.matrix_world @ lb.head_local
        cx, cy = pelvis_world.x, pelvis_world.y
    else:
        pts = [mw @ v.co for v in body_obj.data.vertices]
        cx = 0.5 * (min(p.x for p in pts) + max(p.x for p in pts))
        cy = 0.5 * (min(p.y for p in pts) + max(p.y for p in pts))
    return Vector((-cx, -cy, -min_z))


def ensure_object_mode() -> None:
    """Safely ensures Object mode regardless of what mode the source .blend was saved in."""
    active = bpy.context.view_layer.objects.active
    if active is not None and active.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")


def deselect_all_view_layer() -> None:
    """Context-safe deselect across the active view layer."""
    for obj in bpy.context.view_layer.objects:
        obj.select_set(False)


def build_normalized_armature(
    src_rig_obj: bpy.types.Object,
    offset: Vector,
    arm_name: str = "Armature",
) -> bpy.types.Object:
    """Creates a clean identity-transform Armature preserving UMA bone names + root Hips."""
    ensure_object_mode()
    arm_data = bpy.data.armatures.new(arm_name)
    arm_obj = bpy.data.objects.new(arm_name, arm_data)
    bpy.context.scene.collection.objects.link(arm_obj)
    arm_obj.location = (0.0, 0.0, 0.0)
    arm_obj.rotation_euler = (0.0, 0.0, 0.0)
    arm_obj.scale = (1.0, 1.0, 1.0)

    deselect_all_view_layer()
    arm_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode="EDIT")

    mw = src_rig_obj.matrix_world
    rot_world = mw.to_3x3().normalized()
    src_bones = src_rig_obj.data.bones

    # Precompute transformed heads/tails/rolls
    edit_bones: Dict[str, bpy.types.EditBone] = {}
    for sb in src_bones:
        eb = arm_data.edit_bones.new(sb.name)
        head_w = (mw @ sb.head_local) + offset
        tail_w = (mw @ sb.tail_local) + offset
        if (tail_w - head_w).length < 1e-4:
            tail_w = head_w + Vector((0.0, 0.0, 0.02))
        eb.head = head_w
        eb.tail = tail_w
        eb.use_deform = sb.use_deform

        # Preserve exact world bone roll
        b_rot_w = rot_world @ sb.matrix_local.to_3x3()
        z_axis = b_rot_w @ Vector((0.0, 0.0, 1.0))
        if z_axis.length > 1e-6:
            eb.align_roll(z_axis.normalized())
        edit_bones[sb.name] = eb

    # Synthesize single root Hips bone for Unity Humanoid Avatar compliance
    lb = edit_bones.get("LowerBack")
    l_leg = edit_bones.get("LeftUpLeg")
    r_leg = edit_bones.get("RightUpLeg")
    if "Hips" in edit_bones:
        hips = edit_bones["Hips"]
    else:
        hips = arm_data.edit_bones.new("Hips")
        if lb and l_leg and r_leg:
            mid_leg = 0.5 * (l_leg.head + r_leg.head)
            hips.head = Vector((0.0, mid_leg.y, min(mid_leg.z, lb.head.z) - 0.015))
            hips.tail = lb.head.copy()
            if (hips.tail - hips.head).length < 0.02:
                hips.tail = hips.head + Vector((0.0, 0.0, 0.08))
        else:
            hips.head = Vector((0.0, 0.0, 0.98))
            hips.tail = Vector((0.0, 0.0, 1.08))
        hips.use_deform = True
        hips.align_roll(Vector((0.0, -1.0, 0.0)))
        edit_bones["Hips"] = hips

    # Reconstruct parent links; parent all root bones under Hips
    for sb in src_bones:
        eb = edit_bones[sb.name]
        if sb.parent is not None and sb.parent.name in edit_bones:
            eb.parent = edit_bones[sb.parent.name]
        elif eb != hips:
            eb.parent = hips

    bpy.ops.object.mode_set(mode="OBJECT")
    return arm_obj


def build_bone_sever_zone_map(arm_obj: bpy.types.Object) -> Dict[str, int]:
    """Maps every bone name in arm_obj to a DismemberZone integer (0..5)."""
    zone_map: Dict[str, int] = {}
    bones = arm_obj.data.bones
    for b in bones:
        cur = b
        assigned = SEVER_CORE
        while cur is not None:
            name = cur.name
            if name == "Head":
                assigned = SEVER_HEAD
                break
            if name == "LeftArm":
                assigned = SEVER_LEFT_ARM
                break
            if name == "RightArm":
                assigned = SEVER_RIGHT_ARM
                break
            if name == "LeftUpLeg":
                assigned = SEVER_LEFT_LEG
                break
            if name == "RightUpLeg":
                assigned = SEVER_RIGHT_LEG
                break
            cur = cur.parent
        zone_map[b.name] = assigned
    return zone_map


def dominant_bone_for_vertex(
    mesh_obj: bpy.types.Object,
    vertex: bpy.types.MeshVertex,
    valid_bones: Optional[set] = None,
) -> Tuple[Optional[str], float]:
    best_name = None
    best_w = -1.0
    vgroups = mesh_obj.vertex_groups
    for g in vertex.groups:
        if g.group < 0 or g.group >= len(vgroups):
            continue
        name = vgroups[g.group].name
        if valid_bones is not None and name not in valid_bones:
            continue
        if g.weight > best_w:
            best_w = g.weight
            best_name = name
    return best_name, best_w


def classify_vertex_sever_zone(
    mesh_obj: bpy.types.Object,
    vertex: bpy.types.MeshVertex,
    bone_sever_map: Dict[str, int],
) -> int:
    """Computes vertex DismemberZone by summing skin weights per zone (tie-breaks cleanly)."""
    zone_weights = [0.0] * 6
    vgroups = mesh_obj.vertex_groups
    for g in vertex.groups:
        if g.group < 0 or g.group >= len(vgroups):
            continue
        bname = vgroups[g.group].name
        z = bone_sever_map.get(bname, SEVER_CORE)
        zone_weights[z] += g.weight

    # Prefer limb sever zone if it carries >= 0.45 of the vertex's weight
    best_zone = SEVER_CORE
    best_w = zone_weights[SEVER_CORE]
    for z in range(1, 6):
        if zone_weights[z] >= 0.45 and zone_weights[z] >= best_w:
            best_zone = z
            best_w = zone_weights[z]
    return best_zone


def build_bone_hide_zone_map(arm_obj: bpy.types.Object) -> Dict[str, int]:
    """Maps bone names to coarse BodyHideZone IDs; refined by vertex position for Chest/Back/Scalp."""
    bones = arm_obj.data.bones
    result: Dict[str, int] = {}
    for b in bones:
        cur = b
        z = HIDE_PELVIS
        while cur is not None:
            n = cur.name
            if n == "Head":
                z = HIDE_SCALP
                break
            if n == "Neck":
                z = HIDE_NECK
                break
            if n.startswith("LeftHand"):
                z = HIDE_HAND_L
                break
            if n.startswith("RightHand"):
                z = HIDE_HAND_R
                break
            if n.startswith("LeftForeArm"):
                z = HIDE_FOREARM_L
                break
            if n.startswith("RightForeArm"):
                z = HIDE_FOREARM_R
                break
            if n == "LeftArm":
                z = HIDE_UPPER_ARM_L
                break
            if n == "RightArm":
                z = HIDE_UPPER_ARM_R
                break
            if n.startswith("LeftFoot") or n.startswith("LeftToe"):
                z = HIDE_FOOT_L
                break
            if n.startswith("RightFoot") or n.startswith("RightToe"):
                z = HIDE_FOOT_R
                break
            if n == "LeftLeg":
                z = HIDE_CALF_L
                break
            if n == "RightLeg":
                z = HIDE_CALF_R
                break
            if n == "LeftUpLeg":
                z = HIDE_THIGH_L
                break
            if n == "RightUpLeg":
                z = HIDE_THIGH_R
                break
            if n in ("Spine1", "LeftShoulder", "RightShoulder"):
                z = HIDE_CHEST
                break
            if n in ("Spine", "LowerBack"):
                z = HIDE_ABDOMEN
                break
            if n == "Hips":
                z = HIDE_PELVIS
                break
            cur = cur.parent
        result[b.name] = z
    return result


def classify_vertex_hide_zone(
    mesh_obj: bpy.types.Object,
    vertex: bpy.types.MeshVertex,
    arm_obj: bpy.types.Object,
    bone_hide_map: Dict[str, int],
) -> int:
    bname, _ = dominant_bone_for_vertex(mesh_obj, vertex)
    coarse = bone_hide_map.get(bname, HIDE_PELVIS) if bname else HIDE_PELVIS
    co = vertex.co

    head_b = arm_obj.data.bones.get("Head")
    neck_b = arm_obj.data.bones.get("Neck")
    spine_b = arm_obj.data.bones.get("Spine")
    lb_b = arm_obj.data.bones.get("LowerBack")
    l_upleg_b = arm_obj.data.bones.get("LeftUpLeg")

    # Refine Head: strictly the top crown of the skull ABOVE forehead/eyebrows is HIDE_SCALP.
    # Eyes, cheeks, ears, and temples must NEVER be hidden by hats or helmets.
    if coarse == HIDE_SCALP and head_b is not None:
        crown_z = head_b.head_local.z + 0.155
        if co.z < crown_z:
            return HIDE_NONE
        return HIDE_SCALP

    # Refine Torso into Chest / Abdomen / Back / Pelvis
    if coarse in (HIDE_CHEST, HIDE_ABDOMEN, HIDE_PELVIS):
        pelvis_y = lb_b.head_local.y if lb_b else 0.0
        pelvis_z = (l_upleg_b.head_local.z + 0.04) if l_upleg_b else 1.05
        chest_z = (spine_b.head_local.z + 0.06) if spine_b else 1.32
        neck_z = (neck_b.head_local.z - 0.02) if neck_b else 1.62

        if co.z < pelvis_z:
            return HIDE_PELVIS
        if co.z >= neck_z and abs(co.x) < 0.095:
            return HIDE_NECK
        # Keep the upper-front collarbone / V-neck hollow visible beneath open-collar shirts
        if co.z >= (neck_z - 0.075) and co.y < pelvis_y + 0.01 and abs(co.x) < 0.085:
            return HIDE_NECK
        if co.y > pelvis_y + 0.035:
            return HIDE_BACK
        if co.z >= chest_z:
            return HIDE_CHEST
        return HIDE_ABDOMEN

    return coarse


def bake_sever_uv2(
    mesh_obj: bpy.types.Object,
    arm_obj: bpy.types.Object,
    bone_sever_map: Dict[str, int],
) -> Dict[int, int]:
    """Writes per-vertex SeverZone (UV2.x = zone/255) & normalized cut distance (UV2.y) strictly into uv_layers[1] (TEXCOORD1)."""
    mesh = mesh_obj.data
    # Strip any stray extra UV layers from source clothing FBXs (e.g. UVMap.001 / LightmapUV)
    # so UV0 stays the primary texture UV and UVSever is GUARANTEED to occupy uv_layers[1] (TEXCOORD1 / Mesh.uv2).
    if len(mesh.uv_layers) == 0:
        mesh.uv_layers.new(name="UVSet0")
    primary_uv = mesh.uv_layers.active or mesh.uv_layers[0]
    for layer in list(mesh.uv_layers):
        if layer != primary_uv and layer.name != "UVSever":
            mesh.uv_layers.remove(layer)
    uv2 = mesh.uv_layers.get("UVSever") or mesh.uv_layers.new(name="UVSever")

    # Reference cut bone origins in normalized armature space
    cut_origins: Dict[int, Vector] = {}
    for z, bname in SEVER_CUT_BONE.items():
        b = arm_obj.data.bones.get(bname)
        if b is not None:
            cut_origins[z] = b.head_local.copy()

    vert_zones: List[int] = []
    vert_cut_fade: List[float] = []
    counts = {i: 0 for i in range(6)}

    l_upleg = arm_obj.data.bones.get("LeftUpLeg")
    hip_cut_z = (l_upleg.head_local.z + 0.025) if l_upleg is not None else 1.04

    for v in mesh.vertices:
        z = classify_vertex_sever_zone(mesh_obj, v, bone_sever_map)
        # Ensure coarse hip/thigh trouser vertices below the hip joint belong cleanly to LeftLeg/RightLeg
        # so severing a leg never leaves dangling angular trouser flaps below the hip stump.
        if z == SEVER_CORE and v.co.z < hip_cut_z:
            if v.co.x > 0.015:
                z = SEVER_LEFT_LEG
            elif v.co.x < -0.015:
                z = SEVER_RIGHT_LEG
        vert_zones.append(z)
        counts[z] += 1
        # Compute distance to nearest cut seam for bloodied cut-edge gradient (0 at seam -> 1 at >= 8 cm)
        min_d = 1.0
        if z != SEVER_CORE and z in cut_origins:
            min_d = (v.co - cut_origins[z]).length
        else:
            for co_cut in cut_origins.values():
                d = (v.co - co_cut).length
                if d < min_d:
                    min_d = d
        vert_cut_fade.append(max(0.0, min(1.0, min_d / 0.08)))

    for poly in mesh.polygons:
        for li in poly.loop_indices:
            vi = mesh.loops[li].vertex_index
            uv2.data[li].uv = (vert_zones[vi] / 255.0, vert_cut_fade[vi])

    return counts


def generate_body_blendshapes(
    body_obj: bpy.types.Object,
    arm_obj: bpy.types.Object,
    bone_sever_map: Dict[str, int],
) -> None:
    """Authors the 10 curated BlendShapes cleanly onto the normalized, unsplit base body."""
    mesh = body_obj.data
    if mesh.shape_keys is None:
        body_obj.shape_key_add(name="Basis", from_mix=False)

    bones = arm_obj.data.bones
    lb_pos = bones["LowerBack"].head_local.copy()
    spine_pos = bones["Spine"].head_local.copy()
    spine1_pos = bones["Spine1"].head_local.copy()
    neck_pos = bones["Neck"].head_local.copy()
    head_pos = bones["Head"].head_local.copy()
    l_arm = bones["LeftArm"].head_local.copy()
    r_arm = bones["RightArm"].head_local.copy()
    l_fore = bones["LeftForeArm"].head_local.copy()
    r_fore = bones["RightForeArm"].head_local.copy()
    l_upleg = bones["LeftUpLeg"].head_local.copy()
    r_upleg = bones["RightUpLeg"].head_local.copy()
    l_leg = bones["LeftLeg"].head_local.copy()
    r_leg = bones["RightLeg"].head_local.copy()
    l_foot = bones["LeftFoot"].head_local.copy()
    r_foot = bones["RightFoot"].head_local.copy()

    # Precompute vertex rest coords, smooth normals, and sever zones
    n_verts = len(mesh.vertices)
    coords = [v.co.copy() for v in mesh.vertices]
    normals = [v.normal.copy() for v in mesh.vertices]
    zones = [classify_vertex_sever_zone(body_obj, v, bone_sever_map) for v in mesh.vertices]

    def radial_from_segment(p: Vector, a: Vector, b: Vector) -> Tuple[Vector, float]:
        ab = b - a
        denom = ab.dot(ab)
        t = max(0.0, min(1.0, (p - a).dot(ab) / denom)) if denom > 1e-8 else 0.0
        closest = a + ab * t
        diff = p - closest
        return (diff.normalized() if diff.length > 1e-6 else Vector((0, 0, 0))), t

    def add_key(name: str, delta_fn) -> None:
        sk = body_obj.shape_key_add(name=name, from_mix=False)
        sk.value = 0.0
        for i in range(n_verts):
            sk.data[i].co = coords[i] + delta_fn(i, coords[i], normals[i], zones[i])

    # 1. upperMuscle: chest, upper back, shoulders, upper arms
    def d_upper_muscle(i, p, n, z):
        if z in (SEVER_LEFT_ARM, SEVER_RIGHT_ARM):
            a, b = (l_arm, l_fore) if z == SEVER_LEFT_ARM else (r_arm, r_fore)
            rdir, t = radial_from_segment(p, a, b)
            w = smoothstep(0.0, 0.25, t) * (1.0 - smoothstep(0.7, 1.0, t))
            return rdir * (0.018 * w)
        if z == SEVER_CORE:
            w = bump(p.z, 0.5 * (spine_pos.z + neck_pos.z), 0.22)
            # Stronger chest/deltoid push, zero neck distortion
            w *= 1.0 - smoothstep(neck_pos.z - 0.03, neck_pos.z + 0.02, p.z)
            d = Vector((p.x, p.y - lb_pos.y, 0.0))
            rdir = d.normalized() if d.length > 1e-5 else n
            return (0.65 * rdir + 0.35 * n).normalized() * (0.026 * w)
        return Vector((0, 0, 0))

    # 2. lowerMuscle: thighs and calves
    def d_lower_muscle(i, p, n, z):
        if z not in (SEVER_LEFT_LEG, SEVER_RIGHT_LEG):
            return Vector((0, 0, 0))
        up, knee, foot = (
            (l_upleg, l_leg, l_foot) if z == SEVER_LEFT_LEG else (r_upleg, r_leg, r_foot)
        )
        if p.z >= knee.z:
            rdir, t = radial_from_segment(p, up, knee)
            w = smoothstep(0.05, 0.30, t) * (1.0 - smoothstep(0.80, 1.0, t))
            return rdir * (0.022 * w)
        rdir, t = radial_from_segment(p, knee, foot)
        w = smoothstep(0.08, 0.35, t) * (1.0 - smoothstep(0.75, 0.98, t))
        return rdir * (0.014 * w)

    # 3. belly: smooth forward + mild lateral abdomen protrusion
    def d_belly(i, p, n, z):
        if z != SEVER_CORE:
            return Vector((0, 0, 0))
        belly_z = lb_pos.z + 0.07
        wz = bump(p.z, belly_z, 0.21)
        # Front (-Y) strongest, tapers off toward back (+Y)
        front = smoothstep(lb_pos.y + 0.06, lb_pos.y - 0.08, p.y)
        wx = bump(p.x, 0.0, 0.22)
        forward = Vector((0.0, -0.070 * wz * front * (0.4 + 0.6 * wx), -0.008 * wz * front))
        lateral = Vector((math.copysign(0.018 * wz * (1.0 - front * 0.3), p.x) * smoothstep(0.04, 0.14, abs(p.x)), 0.0, 0.0))
        return forward + lateral

    # 4. waist: radial midsection fullness
    def d_waist(i, p, n, z):
        if z != SEVER_CORE:
            return Vector((0, 0, 0))
        wz = bump(p.z, 0.5 * (lb_pos.z + spine_pos.z), 0.20)
        d = Vector((p.x, p.y - lb_pos.y, 0.0))
        rdir = d.normalized() if d.length > 1e-5 else Vector((0, 0, 0))
        return rdir * (0.036 * wz)

    # 5. shoulderWidth: broadens upper chest and shifts arms cleanly outward (seamless across arm cut!)
    def d_shoulder_width(i, p, n, z):
        if z == SEVER_LEFT_ARM:
            w = 1.0 - smoothstep(l_fore.z - 0.10, l_fore.z - 0.35, p.z)
            return Vector((0.028 * w, 0.0, 0.0))
        if z == SEVER_RIGHT_ARM:
            w = 1.0 - smoothstep(r_fore.z - 0.10, r_fore.z - 0.35, p.z)
            return Vector((-0.028 * w, 0.0, 0.0))
        if z == SEVER_CORE:
            wz = smoothstep(spine_pos.z, spine1_pos.z + 0.12, p.z) * (
                1.0 - smoothstep(neck_pos.z, neck_pos.z + 0.06, p.z)
            )
            wx = smoothstep(0.04, 0.16, abs(p.x))
            return Vector((math.copysign(0.028 * wz * wx, p.x), 0.0, 0.0))
        return Vector((0, 0, 0))

    # 6. hipWidth: widens pelvis & upper thigh seamlessly across leg cut
    def d_hip_width(i, p, n, z):
        if z not in (SEVER_CORE, SEVER_LEFT_LEG, SEVER_RIGHT_LEG):
            return Vector((0, 0, 0))
        hip_z = l_upleg.z
        wz = bump(p.z, hip_z, 0.22)
        wx = smoothstep(0.03, 0.13, abs(p.x))
        return Vector((math.copysign(0.028 * wz * wx, p.x), 0.0, 0.0))

    # 7. headSize: uniform scale around Head bone pivot (blended cleanly at neck)
    def d_head_size(i, p, n, z):
        if z != SEVER_HEAD:
            return Vector((0, 0, 0))
        w = smoothstep(head_pos.z - 0.02, head_pos.z + 0.05, p.z)
        return (p - head_pos) * (0.10 * w)

    # 8. jawSize: widens & projects lower jaw / chin
    def d_jaw_size(i, p, n, z):
        if z != SEVER_HEAD:
            return Vector((0, 0, 0))
        jaw_z = head_pos.z + 0.03
        wz = bump(p.z, jaw_z, 0.055)
        front = smoothstep(head_pos.y + 0.01, head_pos.y - 0.07, p.y)
        return Vector((math.copysign(0.012 * wz * front * smoothstep(0.01, 0.05, abs(p.x)), p.x), -0.010 * wz * front, -0.005 * wz * front))

    # 9. noseSize: projects nose tip forward
    def d_nose_size(i, p, n, z):
        if z != SEVER_HEAD:
            return Vector((0, 0, 0))
        nose_center = Vector((0.0, head_pos.y - 0.095, head_pos.z + 0.09))
        d = (p - nose_center).length
        w = 1.0 - smoothstep(0.0, 0.042, d)
        return Vector((math.copysign(0.004 * w * smoothstep(0.003, 0.02, abs(p.x)), p.x), -0.012 * w, -0.002 * w))

    # 10. cheekSize: expands mid-face cheeks laterally & slightly forward
    def d_cheek_size(i, p, n, z):
        if z != SEVER_HEAD:
            return Vector((0, 0, 0))
        cheek_z = head_pos.z + 0.075
        wz = bump(p.z, cheek_z, 0.045)
        wx = bump(abs(p.x), 0.055, 0.035)
        front = smoothstep(head_pos.y, head_pos.y - 0.06, p.y)
        w = wz * wx * front
        return Vector((math.copysign(0.010 * w, p.x), -0.005 * w, 0.0))

    add_key("upperMuscle", d_upper_muscle)
    add_key("lowerMuscle", d_lower_muscle)
    add_key("belly", d_belly)
    add_key("waist", d_waist)
    add_key("shoulderWidth", d_shoulder_width)
    add_key("hipWidth", d_hip_width)
    add_key("headSize", d_head_size)
    add_key("jawSize", d_jaw_size)
    add_key("noseSize", d_nose_size)
    add_key("cheekSize", d_cheek_size)


def transfer_blendshapes_knn(
    src_body: bpy.types.Object,
    dst_garment: bpy.types.Object,
    morph_names: Sequence[str],
    k: int = 6,
) -> int:
    """Transfers shape keys from src_body onto dst_garment via smooth inverse-distance k-NN."""
    src_sk = src_body.data.shape_keys
    if src_sk is None:
        return 0

    src_basis = src_sk.key_blocks["Basis"].data
    n_src = len(src_basis)
    kd = KDTree(n_src)
    for i, item in enumerate(src_basis):
        kd.insert(item.co, i)
    kd.balance()

    dst_mesh = dst_garment.data
    if dst_mesh.shape_keys is None:
        dst_garment.shape_key_add(name="Basis", from_mix=False)

    # Precompute k-NN weights once for all target vertices
    neighbors: List[List[Tuple[int, float]]] = []
    for v in dst_mesh.vertices:
        hits = kd.find_n(v.co, k)
        w_list: List[Tuple[int, float]] = []
        w_sum = 0.0
        for _, idx, dist in hits:
            w = 1.0 / ((dist + 0.008) ** 2)
            w_list.append((idx, w))
            w_sum += w
        inv = 1.0 / w_sum if w_sum > 1e-12 else 0.0
        neighbors.append([(idx, w * inv) for idx, w in w_list])

    transferred = 0
    for name in morph_names:
        if name not in src_sk.key_blocks:
            continue
        src_block = src_sk.key_blocks[name].data
        deltas = [src_block[i].co - src_basis[i].co for i in range(n_src)]

        dst_key = dst_garment.shape_key_add(name=name, from_mix=False)
        dst_key.value = 0.0
        for vi, v in enumerate(dst_mesh.vertices):
            acc = Vector((0.0, 0.0, 0.0))
            for idx, w in neighbors[vi]:
                acc += deltas[idx] * w
            dst_key.data[vi].co = v.co + acc
        transferred += 1

    return transferred


def bake_hide_uv3(
    body_obj: bpy.types.Object,
    arm_obj: bpy.types.Object,
) -> Dict[int, int]:
    """Writes per-vertex BodyHideZone (UV3.x = hideZone/255) into a 3rd UV layer (TEXCOORD2).

    Evaluating BodyHideZone per-vertex in the shader completely eliminates UV-overlap artifacts
    when Head/Torso/Legs/Hands/Feet share [0,1]x[0,1] UV space.
    """
    mesh = body_obj.data
    bone_hide_map = build_bone_hide_zone_map(arm_obj)
    uv3 = mesh.uv_layers.get("UVHide") or mesh.uv_layers.new(name="UVHide")

    vert_hide: List[int] = []
    counts: Dict[int, int] = {}
    for v in mesh.vertices:
        hz = classify_vertex_hide_zone(body_obj, v, arm_obj, bone_hide_map)
        vert_hide.append(hz)
        counts[hz] = counts.get(hz, 0) + 1

    for poly in mesh.polygons:
        for li in poly.loop_indices:
            vi = mesh.loops[li].vertex_index
            uv3.data[li].uv = (vert_hide[vi] / 255.0, 0.0)

    return counts


def export_fbx_unity(filepath: str, objects: Sequence[bpy.types.Object]) -> None:
    """Exports selected objects in Unity-native metres (+Z forward, +Y up, scale=1, 1:1 BlendShapes)."""
    ensure_object_mode()
    deselect_all_view_layer()
    for obj in objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]

    bpy.ops.export_scene.fbx(
        filepath=filepath,
        use_selection=True,
        object_types={"MESH", "ARMATURE"},
        use_mesh_modifiers=False,
        add_leaf_bones=False,
        bake_anim=False,
        apply_unit_scale=True,
        global_scale=1.0,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        bake_space_transform=False,
        mesh_smooth_type="FACE",
        use_custom_props=False,
        path_mode="AUTO",
        embed_textures=False,
    )
