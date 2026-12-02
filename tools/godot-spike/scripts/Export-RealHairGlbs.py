# Export-RealHairGlbs.py — headless Blender 5.1 converter: authored UMA hair/beard FBX -> skinned GLB.
# The hair shares the UMA Garments rig, so we export it SKINNED and let Godot's garment binder
# (BindAndAttachGarment) place it on the live Skeleton3D — no manual head-local fitting / flip math.
# It also inspects the "Head" bone rest of a reference garment GLB and each hair FBX so rig parity
# (and therefore clean alignment) is verified numerically, CPU-only, before anything ships.
#
# Usage:
#   blender --background --python Export-RealHairGlbs.py -- <srcFbxDir> <outGlbDir> [refGarmentGlb]
import bpy, sys, os

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
SRC = argv[0]
OUT = argv[1]
REF = argv[2] if len(argv) > 2 else ""
os.makedirs(OUT, exist_ok=True)

NAMES = [
    "Hair_Short_M", "Hair_Short_F", "Hair_CrewCut_M", "Hair_CrewCut_F",
    "Hair_BuzzCut_M", "Hair_BuzzCut_F", "Hair_Long_M", "Hair_Long_F",
    "Hair_LongScrunchi_M", "Hair_LongScrunchi_F",
    "Beard_Full_M", "Beard_Goatee_M", "Beard_Trimmed_M",
]


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def head_rest(tag):
    # Print the "Head" bone local rest matrix + mesh world bounds for rig-parity comparison.
    arms = [o for o in bpy.data.objects if o.type == 'ARMATURE']
    for a in arms:
        hb = a.data.bones.get("Head") or a.data.bones.get("HeadAdjust")
        if hb:
            t = hb.head_local
            print(f"REST {tag} Head=({t.x:.4f},{t.y:.4f},{t.z:.4f}) bones={len(a.data.bones)}")
            return
    print(f"REST {tag} NO-HEAD-BONE arms={len(arms)}")


if REF and os.path.exists(REF):
    reset()
    bpy.ops.import_scene.gltf(filepath=REF)
    head_rest("REF_GARMENT_GLB")

for name in NAMES:
    fbx = os.path.join(SRC, name + ".fbx")
    if not os.path.exists(fbx):
        print("MISSING", fbx)
        continue
    reset()
    bpy.ops.import_scene.fbx(filepath=fbx, automatic_bone_orientation=False, ignore_leaf_bones=True)
    meshes = [o for o in bpy.data.objects if o.type == 'MESH']
    arms = [o for o in bpy.data.objects if o.type == 'ARMATURE']
    skinned = any(any(m.type == 'ARMATURE' for m in ob.modifiers) for ob in meshes)
    nverts = sum(len(m.data.vertices) for m in meshes)
    print(f"INSPECT {name} meshes={len(meshes)} arms={len(arms)} skinned={skinned} verts={nverts}")
    head_rest(name)
    out = os.path.join(OUT, name + ".glb")
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.export_scene.gltf(
        filepath=out, export_format='GLB', use_selection=True,
        export_skins=True, export_animations=False, export_yup=True)
    print("WROTE", out, os.path.getsize(out))

print("DONE")
