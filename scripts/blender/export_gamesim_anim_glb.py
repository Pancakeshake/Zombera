"""export_gamesim_anim_glb.py - Export rigged humanoid + 20 real Unity animation clips to GLB.

Sources:
  - Assets/02_Shared/Animations/Animation Packs/UAL1.fbx (shared 65-bone armature + Mannequin mesh + human clips)
  - Assets/02_Shared/Animations/Animation Packs/UAL2.fbx (zombie + consume/work clips on same 65-bone armature)

Output:
  - artifacts/orch/gamesim-assets/humanoid_animated.glb
    Clean Y-up glTF 2.0 SkinnedMesh with 20 named NLA animation clips matching Unity's
    Player_Default.controller, Civilian_Locomotion.controller, and Zombie_Default.controller.
"""
import os
import sys
import bpy

UAL1_PATH = r"A:\Zombera\Assets\02_Shared\Animations\Animation Packs\UAL1.fbx"
UAL2_PATH = r"A:\Zombera\Assets\02_Shared\Animations\Animation Packs\UAL2.fbx"
OUT_GLB = r"A:\Zombera\artifacts\orch\gamesim-assets\humanoid_animated.glb"

UAL1_CLIPS = {
    "Idle":         "Armature|Armature|Idle_Loop",
    "IdleTalk":     "Armature|Armature|Idle_Talking_Loop",
    "Walk":         "Armature|Armature|Walk_Loop",
    "Jog":          "Armature|Armature|Jog_Fwd_Loop",
    "Sprint":       "Armature|Armature|Sprint_Loop",
    "CrouchIdle":   "Armature|Armature|Crouch_Idle_Loop",
    "CrouchWalk":   "Armature|Armature|Crouch_Fwd_Loop",
    "SitIdle":      "Armature|Armature|Sitting_Idle_Loop",
    "SitTalk":      "Armature|Armature|Sitting_Talking_Loop",
    "Work":         "Armature|Armature|Fixing_Kneeling",
    "Sleep":        "Armature|Armature|Crawl_Idle_Loop",
    "Exercise":     "Armature|Armature|Punch_Cross",
    "Attack":       "Armature|Armature|Sword_Attack",
    "Hit":          "Armature|Armature|Hit_Chest",
    "Dead":         "Armature|Armature|Death01",
}

UAL2_CLIPS = {
    "Consume":       "Armature|Armature|Consume",
    "ZombieIdle":    "Armature|Armature|Zombie_Idle_Loop",
    "ZombieWalk":    "Armature|Armature|Zombie_Walk_Fwd_Loop",
    "ZombieRun":     "Armature|Armature|Zombie_Run_Fwd_Loop",
    "ZombieBite":    "Armature|Armature|Zombie_Bite",
    "ZombieScratch": "Armature|Armature|Zombie_Scratch",
}


def find_action(exact_name):
    if exact_name in bpy.data.actions:
        return bpy.data.actions[exact_name]
    short = exact_name.split("|")[-1].lower()
    for act in bpy.data.actions:
        if act.name.split("|")[-1].lower() == short:
            return act
    return None


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=UAL1_PATH, automatic_bone_orientation=False)

    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    mesh = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if arm is None or mesh is None:
        raise RuntimeError("Missing armature or mesh in UAL1.fbx")

    kept = {}
    for clip_name, act_name in UAL1_CLIPS.items():
        act = find_action(act_name)
        if act:
            act.name = clip_name
            act.use_fake_user = True
            kept[clip_name] = act
        else:
            print(f"WARN missing UAL1 action: {act_name}")

    # Remove unused UAL1 actions before importing UAL2
    for act in list(bpy.data.actions):
        if act.name not in kept:
            bpy.data.actions.remove(act)

    before_objs = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=UAL2_PATH, automatic_bone_orientation=False)
    for clip_name, act_name in UAL2_CLIPS.items():
        act = find_action(act_name)
        if act:
            act.name = clip_name
            act.use_fake_user = True
            kept[clip_name] = act
        else:
            print(f"WARN missing UAL2 action: {act_name}")

    # Remove imported UAL2 duplicate objects and unused actions
    for obj in list(bpy.data.objects):
        if obj not in before_objs:
            bpy.data.objects.remove(obj, do_unlink=True)
    for act in list(bpy.data.actions):
        if act.name not in kept:
            bpy.data.actions.remove(act)

    # Lightly clean mesh material to neutral white so Three.js can tint per outfit/zombie/squad
    mesh.data.materials.clear()
    mat = bpy.data.materials.new("HumanoidTintBase")
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = (0.92, 0.92, 0.92, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.72
        bsdf.inputs["Metallic"].default_value = 0.0
    mesh.data.materials.append(mat)

    # Clear active action and mount each clip on its own named NLA track
    if not arm.animation_data:
        arm.animation_data_create()
    arm.animation_data.action = None
    for trk in list(arm.animation_data.nla_tracks):
        arm.animation_data.nla_tracks.remove(trk)

    for clip_name, act in kept.items():
        trk = arm.animation_data.nla_tracks.new()
        trk.name = clip_name
        f0, f1 = act.frame_range
        strip = trk.strips.new(clip_name, int(round(f0)), act)
        strip.name = clip_name
        trk.mute = True

    # Print dimensions to verify scale (should be ~1.75m tall)
    bbox = [mesh.matrix_world @ v.co for v in mesh.data.vertices]
    zs = [p.z for p in bbox]
    ys = [p.y for p in bbox]
    xs = [p.x for p in bbox]
    print(f"MESH_BOUNDS x=[{min(xs):.2f},{max(xs):.2f}] y=[{min(ys):.2f},{max(ys):.2f}] z=[{min(zs):.2f},{max(zs):.2f}] clips={len(kept)}")

    os.makedirs(os.path.dirname(OUT_GLB), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    mesh.select_set(True)
    bpy.context.view_layer.objects.active = arm

    bpy.ops.export_scene.gltf(
        filepath=OUT_GLB,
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
    size_kb = os.path.getsize(OUT_GLB) / 1024.0
    print(f"EXPORT_OK path={OUT_GLB} size_kb={size_kb:.1f} clips={sorted(kept.keys())}")


if __name__ == "__main__":
    main()
