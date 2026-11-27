"""export_uma_animated_glbs.py - Retarget Zombera's 21 real UAL1/UAL2 animation clips onto
the actual Zombera UMA Male (UMA_Human_Male) and UMA Female (UMA_Human_Female) rigs from
Master_with_UMA_female.blend, and export Three.js-ready Y-up GLBs for Orch Game Sim.

Outputs:
  - artifacts/orch/gamesim-assets/uma_male_animated.glb
  - artifacts/orch/gamesim-assets/uma_female_animated.glb

Note: Target is Three.js/WebGL in Orch Hub (NOT Unity Humanoid import).
"""
import os
import sys
import math
import bpy
from mathutils import Matrix, Quaternion, Vector

MASTER_BLEND = r"A:\Zombera\master-uma-export\Master_with_UMA_female.blend"
UAL1_PATH = r"A:\Zombera\Assets\02_Shared\Animations\Animation Packs\UAL1.fbx"
UAL2_PATH = r"A:\Zombera\Assets\02_Shared\Animations\Animation Packs\UAL2.fbx"
OUT_DIR = r"A:\Zombera\artifacts\orch\gamesim-assets"

UAL1_CLIPS = {
    "Idle":       "Armature|Armature|Idle_Loop",
    "IdleTalk":   "Armature|Armature|Idle_Talking_Loop",
    "Walk":       "Armature|Armature|Walk_Loop",
    "Jog":        "Armature|Armature|Jog_Fwd_Loop",
    "Sprint":     "Armature|Armature|Sprint_Loop",
    "CrouchIdle": "Armature|Armature|Crouch_Idle_Loop",
    "CrouchWalk": "Armature|Armature|Crouch_Fwd_Loop",
    "SitIdle":    "Armature|Armature|Sitting_Idle_Loop",
    "SitTalk":    "Armature|Armature|Sitting_Talking_Loop",
    "Work":       "Armature|Armature|Fixing_Kneeling",
    "Sleep":      "Armature|Armature|Crawl_Idle_Loop",
    "Exercise":   "Armature|Armature|Punch_Cross",
    "Attack":     "Armature|Armature|Sword_Attack",
    "Hit":        "Armature|Armature|Hit_Chest",
    "Dead":       "Armature|Armature|Death01",
}

UAL2_CLIPS = {
    "Consume":       "Armature|Armature|Consume",
    "ZombieIdle":    "Armature|Armature|Zombie_Idle_Loop",
    "ZombieWalk":    "Armature|Armature|Zombie_Walk_Fwd_Loop",
    "ZombieRun":     "Armature|Armature|Zombie_Run_Fwd_Loop",
    "ZombieBite":    "Armature|Armature|Zombie_Bite",
    "ZombieScratch": "Armature|Armature|Zombie_Scratch",
}

# Ordered top-down: (uma_bone, ual_bone, uma_child_for_dir, ual_child_for_dir)
BONE_MAP = [
    ("Hips",          "pelvis",     None,            None),
    ("LowerBack",     "spine_01",   None,            None),
    ("Spine",         "spine_02",   None,            None),
    ("Spine1",        "spine_03",   None,            None),
    ("Neck",          "neck_01",    None,            None),
    ("Head",          "Head",       None,            None),
    ("LeftShoulder",  "clavicle_l", None,            None),
    ("LeftArm",       "upperarm_l", "LeftForeArm",   "lowerarm_l"),
    ("LeftForeArm",   "lowerarm_l", "LeftHand",      "hand_l"),
    ("LeftHand",      "hand_l",     None,            None),
    ("RightShoulder", "clavicle_r", None,            None),
    ("RightArm",      "upperarm_r", "RightForeArm",  "lowerarm_r"),
    ("RightForeArm",  "lowerarm_r", "RightHand",     "hand_r"),
    ("RightHand",     "hand_r",     None,            None),
    ("LeftUpLeg",     "thigh_l",    "LeftLeg",       "calf_l"),
    ("LeftLeg",       "calf_l",     "LeftFoot",      "foot_l"),
    ("LeftFoot",      "foot_l",     "LeftToeBase",   "ball_l"),
    ("LeftToeBase",   "ball_l",     None,            None),
    ("RightUpLeg",    "thigh_r",    "RightLeg",      "calf_r"),
    ("RightLeg",      "calf_r",     "RightFoot",     "foot_r"),
    ("RightFoot",     "foot_r",     "RightToeBase",  "ball_r"),
    ("RightToeBase",  "ball_r",     None,            None),
]

TARGETS = [
    ("male",   "Hips",        "UMA_Human_Male",   "uma_male_animated.glb",   1.76),
    ("female", "Hips_Female", "UMA_Human_Female", "uma_female_animated.glb", 1.66),
]


def find_action(exact_name):
    if exact_name in bpy.data.actions:
        return bpy.data.actions[exact_name]
    short = exact_name.split("|")[-1].lower()
    for act in bpy.data.actions:
        if act.name.split("|")[-1].lower() == short:
            return act
    return None


def make_pbr_mat(name, rgba, rough=0.72):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = rgba
        bsdf.inputs["Roughness"].default_value = rough
        bsdf.inputs["Metallic"].default_value = 0.0
    return mat


def assign_uma_zone_materials(mesh_obj, sex):
    """Assign 4 clean tintable material slots (UMA_Skin, UMA_Top, UMA_Bottom, UMA_Shoes)
    so Three.js can tint shirts/pants per character while keeping natural skin & hair/shoes."""
    skin_rgba = (0.88, 0.72, 0.62, 1.0)
    top_rgba = (0.85, 0.85, 0.88, 1.0)
    bot_rgba = (0.28, 0.34, 0.44, 1.0)
    shoe_rgba = (0.18, 0.16, 0.16, 1.0)

    m_skin = make_pbr_mat("UMA_Skin", skin_rgba, 0.68)
    m_top = make_pbr_mat("UMA_Top", top_rgba, 0.78)
    m_bot = make_pbr_mat("UMA_Bottom", bot_rgba, 0.82)
    m_shoe = make_pbr_mat("UMA_Shoes", shoe_rgba, 0.75)

    # Check if mesh already has semantic slots (Female has Face/Torso/Legs/Hands/Feet/Eyes)
    old_names = [m.name.lower() if m else "" for m in mesh_obj.data.materials]
    has_semantic = any("torso" in n for n in old_names) and any("legs" in n for n in old_names)

    old_mat_idx_to_new = {}
    if has_semantic:
        for i, n in enumerate(old_names):
            if "torso" in n:
                old_mat_idx_to_new[i] = 1
            elif "legs" in n:
                old_mat_idx_to_new[i] = 2
            elif "feet" in n:
                old_mat_idx_to_new[i] = 3
            else:
                old_mat_idx_to_new[i] = 0
        poly_targets = [old_mat_idx_to_new.get(p.material_index, 0) for p in mesh_obj.data.polygons]
    else:
        # Classify each polygon by dominant anatomical vertex group (keeps Male matching Female slots)
        vg_names = {vg.index: vg.name.lower() for vg in mesh_obj.vertex_groups}
        verts = mesh_obj.data.vertices
        mw = mesh_obj.matrix_world
        poly_targets = []
        for p in mesh_obj.data.polygons:
            scores = [0.0, 0.0, 0.0, 0.0]
            cz = 0.0
            for vi in p.vertices:
                v = verts[vi]
                cz += (mw @ v.co).z
                for g in v.groups:
                    bn = vg_names.get(g.group, "")
                    w = g.weight
                    if any(k in bn for k in ("foot", "toe")):
                        scores[3] += w
                    elif any(k in bn for k in ("upleg", "leg", "glute", "hips", "pelvis", "thigh", "calf")):
                        scores[2] += w
                    elif any(k in bn for k in ("spine", "lowerback", "shoulder", "chest", "belly", "rib", "upperarm", "leftarm", "rightarm")):
                        scores[1] += w
                    elif any(k in bn for k in ("head", "neck", "jaw", "eye", "ear", "nose", "lip", "cheek", "brow", "hand", "finger", "forearm")):
                        scores[0] += w
                    else:
                        scores[0] += w * 0.2
            cz /= max(1, len(p.vertices))
            best = max(range(4), key=lambda k: scores[k])
            # Keep forearms/hands skin, waist-to-ankles pants, ankles-down shoes
            if cz < 0.14:
                best = 3
            elif cz > 1.56:
                best = 0
            poly_targets.append(best)

    mesh_obj.data.materials.clear()
    for m in (m_skin, m_top, m_bot, m_shoe):
        mesh_obj.data.materials.append(m)
    for p, idx in zip(mesh_obj.data.polygons, poly_targets):
        p.material_index = idx


def ensure_hips_root_bone(arm_obj):
    """Ensure the UMA armature has a single 'Hips' root bone parenting all top-level bones."""
    if "Hips" in arm_obj.data.bones:
        return
    bpy.ops.object.select_all(action="DESELECT")
    arm_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode="EDIT")
    ebones = arm_obj.data.edit_bones
    roots = [eb for eb in ebones if eb.parent is None]
    hips = ebones.new("Hips")
    # Place Hips at the midpoint of existing roots (pelvis center in armature-local space)
    if roots:
        avg = sum((r.head for r in roots), Vector((0.0, 0.0, 0.0))) / len(roots)
    else:
        avg = Vector((0.0, 0.0, 0.0))
    hips.head = avg
    hips.tail = avg + Vector((10.0, 0.0, 0.0))
    for r in roots:
        r.use_connect = False
        r.parent = hips
    bpy.ops.object.mode_set(mode="OBJECT")


def world_rot3(mat):
    return mat.to_3x3().normalized()


def compute_rest_data(arm_obj):
    """Return dict of bone_name -> (world_head, world_rot3, arm_rest_rot3)."""
    mw = arm_obj.matrix_world
    mw_r = world_rot3(mw)
    data = {}
    for b in arm_obj.data.bones:
        wh = mw @ b.head_local
        br = world_rot3(b.matrix_local)
        wr = mw_r @ br
        data[b.name] = (wh, wr, br)
    return data


def import_ual_with_clips():
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=UAL1_PATH, automatic_bone_orientation=False)
    ual_objs = [o for o in bpy.data.objects if o not in before]
    ual_arm = next((o for o in ual_objs if o.type == "ARMATURE"), None)
    if ual_arm is None:
        raise RuntimeError("Failed to import UAL1 armature")

    # Parent UAL1 armature under a 180-deg Z wrapper empty so even when UAL1 actions
    # keyframe Armature.rotation_euler.z = pi on every frame, the net world facing stays
    # -Y in Blender (= +Z forward in glTF/Three.js), matching UMA's rest pose!
    ual_flip = bpy.data.objects.new("UAL_FacingFlip", None)
    bpy.context.collection.objects.link(ual_flip)
    ual_flip.rotation_euler = (0.0, 0.0, math.pi)
    ual_arm.parent = ual_flip
    ual_objs.append(ual_flip)
    bpy.context.view_layer.update()

    kept = {}
    for clip_name, act_name in UAL1_CLIPS.items():
        act = find_action(act_name)
        if act:
            act.name = "SRC_" + clip_name
            act.use_fake_user = True
            kept[clip_name] = act
        else:
            print(f"WARN missing UAL1 clip: {act_name}")

    for act in list(bpy.data.actions):
        if act not in kept.values():
            bpy.data.actions.remove(act)

    before2 = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=UAL2_PATH, automatic_bone_orientation=False)
    for clip_name, act_name in UAL2_CLIPS.items():
        act = find_action(act_name)
        if act:
            act.name = "SRC_" + clip_name
            act.use_fake_user = True
            kept[clip_name] = act
        else:
            print(f"WARN missing UAL2 clip: {act_name}")

    for o in list(bpy.data.objects):
        if o not in before and o not in ual_objs:
            bpy.data.objects.remove(o, do_unlink=True)
    for act in list(bpy.data.actions):
        if act not in kept.values():
            bpy.data.actions.remove(act)

    return ual_arm, ual_objs, kept


def retarget_clip(uma_arm, ual_arm, src_action, clip_name, uma_rest, ual_rest, t2a_map, hip_scale):
    if not ual_arm.animation_data:
        ual_arm.animation_data_create()
    ual_arm.animation_data.action = src_action

    # Create fresh action for UMA armature
    dst_action = bpy.data.actions.new(name=clip_name)
    dst_action.use_fake_user = True
    if not uma_arm.animation_data:
        uma_arm.animation_data_create()
    uma_arm.animation_data.action = dst_action

    # Reset UMA pose bones to identity quaternion mode
    for pb in uma_arm.pose.bones:
        pb.rotation_mode = "QUATERNION"
        pb.location = (0.0, 0.0, 0.0)
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)

    f0 = int(round(src_action.frame_range[0]))
    f1 = int(round(src_action.frame_range[1]))
    frames = list(range(f0, f1 + 1, 2))
    if not frames or frames[-1] != f1:
        frames.append(f1)

    uma_mw = uma_arm.matrix_world
    uma_mw_r = world_rot3(uma_mw)
    uma_mw_r_inv = uma_mw_r.inverted()
    ual_mw = ual_arm.matrix_world
    ual_mw_r = world_rot3(ual_mw)

    hips_rest_mat = uma_arm.data.bones["Hips"].matrix_local
    hips_world_mat = uma_mw @ hips_rest_mat
    hips_world_inv3 = hips_world_mat.to_3x3().inverted()
    ual_pelvis_rest_w = ual_rest["pelvis"][0]

    prev_quats = {}
    scene = bpy.context.scene

    for fr in frames:
        scene.frame_set(fr)
        bpy.context.view_layer.update()

        posed_arm_rot = {}

        # 1. Hips root translation (scaled from UAL pelvis world displacement)
        ual_pb_pelvis = ual_arm.pose.bones.get("pelvis")
        if ual_pb_pelvis:
            ual_pelvis_w = ual_mw @ ual_pb_pelvis.matrix.translation
            delta_w = (ual_pelvis_w - ual_pelvis_rest_w) * hip_scale
            local_loc = hips_world_inv3 @ delta_w
            uma_pb_hips = uma_arm.pose.bones["Hips"]
            uma_pb_hips.location = local_loc
            uma_pb_hips.keyframe_insert(data_path="location", frame=fr)

        # 2. Top-down bone rotations
        for uma_name, ual_name, _, _ in BONE_MAP:
            uma_pb = uma_arm.pose.bones.get(uma_name)
            ual_pb = ual_arm.pose.bones.get(ual_name)
            if uma_pb is None or ual_pb is None:
                continue

            # World rotation of UAL bone at current frame
            ual_cur_w = ual_mw_r @ world_rot3(ual_pb.matrix)
            ual_rest_w = ual_rest[ual_name][1]
            uma_rest_w = uma_rest[uma_name][1]
            q_t2a_m = t2a_map[uma_name]

            # R_uma_world(t) = R_ual(t) * R_ual_rest^-1 * Q_t2a * R_uma_rest
            uma_target_w = ual_cur_w @ ual_rest_w.inverted() @ q_t2a_m @ uma_rest_w
            uma_target_arm = uma_mw_r_inv @ uma_target_w

            # Walk parent chain to find posed parent rotation in armature space
            b = uma_arm.data.bones[uma_name]
            br = uma_rest[uma_name][2]
            if b.parent is None:
                rest_rel = br
            else:
                p_name = b.parent.name
                p_br = uma_rest[p_name][2]
                p_pr = posed_arm_rot.get(p_name, p_br)
                rest_rel = p_pr @ p_br.inverted() @ br

            basis_r = rest_rel.inverted() @ uma_target_arm
            q = basis_r.to_quaternion().normalized()
            pq = prev_quats.get(uma_name)
            if pq is not None and q.dot(pq) < 0.0:
                q = -q
            prev_quats[uma_name] = q.copy()

            uma_pb.rotation_quaternion = q
            uma_pb.keyframe_insert(data_path="rotation_quaternion", frame=fr)
            posed_arm_rot[uma_name] = uma_target_arm

    return dst_action


def export_one_uma(sex, arm_name, mesh_name, out_filename, target_height):
    bpy.ops.wm.open_mainfile(filepath=MASTER_BLEND)

    arm = bpy.data.objects.get(arm_name)
    mesh = bpy.data.objects.get(mesh_name)
    if arm is None or mesh is None:
        raise RuntimeError(f"Missing {arm_name}/{mesh_name} in {MASTER_BLEND}")

    # Keep only target arm + mesh (detach arm from Position keeping world transform)
    arm_mw = arm.matrix_world.copy()
    arm.parent = None
    arm.matrix_world = arm_mw

    for obj in list(bpy.data.objects):
        if obj not in (arm, mesh):
            bpy.data.objects.remove(obj, do_unlink=True)

    bpy.context.view_layer.update()

    # Center horizontally at (0,0) and place feet on Z=0, scaling uniformly to target_height
    pts = [mesh.matrix_world @ v.co for v in mesh.data.vertices]
    min_x, max_x = min(p.x for p in pts), max(p.x for p in pts)
    min_y, max_y = min(p.y for p in pts), max(p.y for p in pts)
    min_z, max_z = min(p.z for p in pts), max(p.z for p in pts)
    cur_h = max(0.1, max_z - min_z)
    sc_fac = target_height / cur_h

    arm.scale = (arm.scale.x * sc_fac, arm.scale.y * sc_fac, arm.scale.z * sc_fac)
    bpy.context.view_layer.update()
    pts = [mesh.matrix_world @ v.co for v in mesh.data.vertices]
    cx = 0.5 * (min(p.x for p in pts) + max(p.x for p in pts))
    cy = 0.5 * (min(p.y for p in pts) + max(p.y for p in pts))
    mz = min(p.z for p in pts)
    arm.location.x -= cx
    arm.location.y -= cy
    arm.location.z -= mz
    bpy.context.view_layer.update()

    # Ensure single root Hips bone + clean 4-zone tintable materials
    ensure_hips_root_bone(arm)
    assign_uma_zone_materials(mesh, sex)
    arm.name = f"UMA_{sex.capitalize()}_Rig"
    mesh.name = f"UMA_{sex.capitalize()}_Mesh"

    # Import UAL1 + UAL2 clips
    ual_arm, ual_objs, src_clips = import_ual_with_clips()

    # Precompute rest data and T-pose <-> A-pose alignment matrices per mapped bone
    uma_rest = compute_rest_data(arm)
    ual_rest = compute_rest_data(ual_arm)

    t2a_map = {}
    for uma_b, ual_b, uma_ch, ual_ch in BONE_MAP:
        if uma_ch and ual_ch and uma_ch in uma_rest and ual_ch in ual_rest and uma_b in uma_rest and ual_b in ual_rest:
            v_uma = (uma_rest[uma_ch][0] - uma_rest[uma_b][0]).normalized()
            v_ual = (ual_rest[ual_ch][0] - ual_rest[ual_b][0]).normalized()
            if v_uma.length > 0.5 and v_ual.length > 0.5:
                t2a_map[uma_b] = v_uma.rotation_difference(v_ual).to_matrix()
            else:
                t2a_map[uma_b] = Matrix.Identity(3)
        else:
            t2a_map[uma_b] = Matrix.Identity(3)

    uma_hip_h = max(0.4, uma_rest["Hips"][0].z)
    ual_hip_h = max(0.4, ual_rest["pelvis"][0].z)
    hip_scale = uma_hip_h / ual_hip_h

    # Retarget all 21 clips onto UMA rig
    baked_clips = {}
    for clip_name, src_act in src_clips.items():
        baked_clips[clip_name] = retarget_clip(
            arm, ual_arm, src_act, clip_name, uma_rest, ual_rest, t2a_map, hip_scale
        )

    # Diagnostic check on Idle & Walk frame 1 (verify upright height AND +Z glTF forward!)
    for chk_name in ("Idle", "Walk"):
        arm.animation_data.action = baked_clips.get(chk_name)
        bpy.context.scene.frame_set(1)
        bpy.context.view_layer.update()
        dg = bpy.context.evaluated_depsgraph_get()
        eval_mesh = mesh.evaluated_get(dg)
        ev_pts = [eval_mesh.matrix_world @ v.co for v in eval_mesh.data.vertices]
        ev_min = [round(min(p[i] for p in ev_pts), 3) for i in range(3)]
        ev_max = [round(max(p[i] for p in ev_pts), 3) for i in range(3)]
        lf = arm.matrix_world @ arm.pose.bones["LeftFoot"].matrix.translation
        lt = arm.matrix_world @ arm.pose.bones["LeftToeBase"].matrix.translation
        gl_fwd_z = round(-(lt - lf).y, 3)
        print(f"VERIFY_{sex.upper()}_{chk_name.upper()}: min={ev_min} max={ev_max} h={round(ev_max[2]-ev_min[2],3)} glTF_fwd_Z={gl_fwd_z}")
        if gl_fwd_z <= 0.02:
            raise RuntimeError(f"{sex} {chk_name} is facing BACKWARDS (glTF_fwd_Z={gl_fwd_z})!")

    # Remove UAL objects & source actions
    for o in ual_objs:
        if o.name in bpy.data.objects:
            bpy.data.objects.remove(o, do_unlink=True)
    for act in list(bpy.data.actions):
        if act not in baked_clips.values():
            bpy.data.actions.remove(act)

    # Mount every baked clip on its own named NLA track
    arm.animation_data.action = None
    for trk in list(arm.animation_data.nla_tracks):
        arm.animation_data.nla_tracks.remove(trk)
    for pb in arm.pose.bones:
        pb.location = (0.0, 0.0, 0.0)
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)

    for clip_name, act in baked_clips.items():
        trk = arm.animation_data.nla_tracks.new()
        trk.name = clip_name
        f0 = int(round(act.frame_range[0]))
        strip = trk.strips.new(clip_name, f0, act)
        strip.name = clip_name
        trk.mute = True

    os.makedirs(OUT_DIR, exist_ok=True)
    out_path = os.path.join(OUT_DIR, out_filename)
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    mesh.select_set(True)
    bpy.context.view_layer.objects.active = arm

    bpy.ops.export_scene.gltf(
        filepath=out_path,
        export_format="GLB",
        use_selection=True,
        export_yup=True,
        export_skins=True,
        export_animations=True,
        export_animation_mode="NLA_TRACKS",
        export_nla_strips=True,
        export_frame_step=2,
        export_optimize_animation_size=True,
        export_optimize_animation_keep_anim_armature=True,
        export_materials="EXPORT",
        export_texcoords=False,
        export_normals=True,
        export_tangents=False,
    )
    size_kb = os.path.getsize(out_path) / 1024.0
    print(f"EXPORT_OK_{sex.upper()} path={out_path} size_kb={size_kb:.1f} clips={len(baked_clips)}")


def main():
    for sex, arm_name, mesh_name, out_filename, target_h in TARGETS:
        export_one_uma(sex, arm_name, mesh_name, out_filename, target_h)


if __name__ == "__main__":
    main()
