"""Export the finished garments from the UMA master into the Item Pipeline inbox, one folder per item.

    blender --background --factory-startup --python scripts/blender/ExportGarmentsToInbox.py
    blender --background --factory-startup --python scripts/blender/ExportGarmentsToInbox.py -- Backpack Boots

Output, per item:

    Assets/00_Inbox/Models/<Item>/<Item>.fbx      the skinned model
    Assets/00_Inbox/Models/<Item>/<Item>_*.png    its textures, beside the model

which is the item-folder shape ItemPipelineDiscovery accepts (exactly ONE model per folder, textures
alongside). See docs/uma-content-pipeline.md.

BUILT ON ExportShirtToInbox.py, which established the five rig facts below the hard way. Each is load-bearing
and each fails silently if dropped:

 1. THE ARMATURE MUST NOT BE HIDDEN. A hidden object cannot be selected - select_set() fails with no error -
   and is skipped by use_visible. An export filtered either way emits a static mesh with no skin.
 2. use_armature_deform_only MUST stay False. On this rig Hips/Spine/Spine1/Neck/Head/LeftArm/RightArm are
   NON-deforming - the '*Adjust' children carry the weights - and those non-deform bones are exactly the ones
   UmaValidateRigStage checks for.
 3. THE ARMATURE'S 0.01 SCALE BREAKS THE MESH SPACE. Blender writes a skinned mesh's vertices in ARMATURE
   space and compensates on the mesh node, so at 0.01 the vertices land 100x too small next to a x100 node.
   UMA pairs those mesh-local numbers with the RACE's bindposes, which are authored at unit scale. So the
   0.01 is baked into the BONE DATA (armature.data.transform) and the object left at scale 1.
 4. UMA's slot builder resolves a bone named 'Root' and throws without one, and RequiredBones[0] is 'Hips'.
   Neither exists in this rig - its roots are LowerBack / LeftUpLeg / RightUpLeg - so the wrapper chain is
   synthesised as bones.
 5. THE MESH TRANSFORM IS BAKED INTO THE VERTICES. UMA reads sharedMesh.vertices and pairs them with the
   race's bindposes via AlignBindPoses, so the garment has to sit in that space: metres, Z-up, origin at the
   feet, object transform identity.

WHAT THIS SCRIPT DELIBERATELY DOES NOT DO, unlike its predecessor: rotate the model 180 degrees. That
rotation corrected a DOWNLOADED shirt that was authored facing the wrong way. These garments were cut from
the body in the master and are already in its space, and that is measured rather than assumed - in the
master's world space the foot->toe direction is (0.434, -0.901) i.e. forward is -Y, the nose sits at
y -0.145 against a head at -0.023, the hat's brim points -Y and the backpack sits at y +0.236. A 180 degree
spin here would reverse a correct model. Exporting with axis_forward=-Z / axis_up=Y then maps Blender -Y
onto Unity +Z, which is Unity's forward.
"""

import json
import math
import os
import sys
import traceback

import bpy
from mathutils import Matrix, Vector

PROJECT = r"A:\Zombera"
WORK_BLEND = os.path.join(PROJECT, "artifacts", "uma-export", "garment_light.blend")
TEXTURE_STAGE = os.path.join(PROJECT, "artifacts", "uma-export", "textures")
INBOX = os.path.join(PROJECT, "Assets", "00_Inbox", "Models")
REPORT = os.path.join(PROJECT, "artifacts", "uma-export", "garment-export.json")

ARMATURE_NAME = "Hips"

# Item name -> the master objects that make it. The backpack is two objects on purpose: the straps are
# weighted to the shoulders and the pack hangs off them, and they are joined here so the pipeline sees one
# model. Which staged texture folder to copy from is named explicitly because the pack and the straps were
# baked into one shared material, so either folder holds the same maps.
ITEMS = {
    "Shirt_White": {"objects": ["Shirt_Shell"], "textures_from": "Shirt_Shell"},
    "Camo_Pants": {"objects": ["Pants_Shell"], "textures_from": "Pants_Shell"},
    "Backpack": {"objects": ["BackPack_Retopo", "BackPack_Retopo.001"], "textures_from": "BackPack_Retopo.001"},
    "Boots": {"objects": ["Boots"], "textures_from": "Boots"},
    "Camo_Hat": {"objects": ["Camo_Hat_Retopo"], "textures_from": "Camo_Hat_Retopo"},
}

# The channel tokens the staged texture filenames carry, longest first so 'basecolor' is never matched
# by a shorter token that happens to be a substring of it.
TEXTURE_CHANNELS = ["transmission", "basecolor", "roughness", "metallic", "emission",
                    "specular", "opacity", "occlusion", "normal"]

# THE EXPORTED FILE NAME IS THE CONTRACT, NOT DECORATION.
#
# The pipeline finds a garment's textures by FILE-NAME SUFFIX in <Item>/Material/ - see
# UmaOverlayTextures.AlbedoSuffixes / NormalSuffixes / MetallicSuffixes and docs/uma-content-pipeline.md
# section 18. The suffix must be the LAST thing in the stem, because the match is
# `stem.EndsWith(suffix)`: the accepted spellings are _Albedo, _Normal and _Metallic.
#
# This export originally wrote '<Item>_basecolor_2048.png'. Nothing matched - 'basecolor' is not in any
# suffix list, and the trailing '_2048' would have broken the match even if it were. Every overlay channel
# therefore fell back to a generated flat default and the garment rendered WHITE: measured, the four
# textureless icons were white and the pipeline logged `generated '<Item>_Albedo_Mask'` for each.
PIPELINE_SUFFIX = {
    "basecolor": "Albedo",
    "normal": "Normal",
    "metallic": "Metallic",
}

# Channels a UMA overlay has nowhere to put. The overlay material declares exactly three channels -
# _BaseMap, _BumpMap and _MetallicGlossMap - so roughness and emission are dropped rather than shipped
# under a name nothing reads. (They are also the two that carry no information on these garments: every
# emission map exports at ~54 KB, i.e. black.)
UNUSED_CHANNELS = ("roughness", "emission", "opacity", "specular", "transmission", "occlusion")

# Every name in UmaValidateRigStage.RequiredBones. 'Hips' is included because the wrapper synthesis below
# creates it as a real bone.
REQUIRED_BONES = ["Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
                  "LeftShoulder", "LeftArm", "RightShoulder", "RightArm",
                  "LeftUpLeg", "RightUpLeg"]

# The chain UMA looks up by name. Measured from a freshly generated avatar by ReadUmaWrapperChain.py:
#     Uma_HumanMale -> Root -> Global -> Position -> Hips -> { LeftUpLeg, LowerBack, RightUpLeg }
WRAPPER_CHAIN = ["Uma_HumanMale", "Root", "Global", "Position", "Hips"]
ROOT_BONES = ["LowerBack", "LeftUpLeg", "RightUpLeg"]

lines = []


def say(text):
    lines.append(text)
    print(text)


def size_of(obj):
    points = [obj.matrix_world @ v.co for v in obj.data.vertices]
    return Vector((max(p.x for p in points) - min(p.x for p in points),
                   max(p.y for p in points) - min(p.y for p in points),
                   max(p.z for p in points) - min(p.z for p in points)))


def objects_from_argv():
    if "--" not in sys.argv:
        return sorted(ITEMS)
    extra = [a for a in sys.argv[sys.argv.index("--") + 1:] if a.strip()]
    return extra or sorted(ITEMS)


def reduce_to(keep_names):
    """Leave only `keep_names` in the file, preserving every survivor's world transform.

    The empties in the master's ancestor chain (UMA_Male_Rig -> Global -> Position) are already gone in the
    work blend, so this is mostly deleting sibling garments - but it still unparents before deleting and
    restores after, because getting that wrong rescales the rig by 100 and the result looks plausible.
    """
    keep = [o for o in bpy.data.objects if o.name in keep_names]
    saved = {o.name: o.matrix_world.copy() for o in keep}

    for obj in keep:
        obj.parent = None
    for obj in [o for o in bpy.data.objects if o.name not in keep_names]:
        bpy.data.objects.remove(obj, do_unlink=True)
    for obj in keep:
        obj.matrix_world = saved[obj.name]
    bpy.context.view_layer.update()

    drift = max((obj.matrix_world.to_translation() - saved[obj.name].to_translation()).length
                for obj in keep) if keep else 0.0
    if drift > 1e-5:
        raise RuntimeError("reducing the scene moved an object by %.6f m" % drift)
    return keep


def normalise_armature(armature):
    """Bake the rig's 0.01 object scale into its bone data, leaving object scale at 1.

    Blender exports a skinned mesh's vertices in armature space and compensates on the mesh node. With the
    armature at 0.01 the vertices come out 100x small against a x100 node, while UMA's race bindposes are
    authored at unit scale - so the garment smears on AlignBindPoses. Baking the scale into the bones makes
    armature-space coordinates BE metres and the exporter stops compensating.

    armature.data.transform() is used rather than assigning edit_bone.head/tail in a loop, because this rig
    has long CONNECTED chains and setting a connected child's head also moves its parent's tail, which
    scales every connected child twice. Measured elsewhere on this rig: the loop drifted bones 1.047 m,
    transform() measures 0.000000.
    """
    loc, rot, scl = armature.matrix_world.decompose()
    if max(abs(scl.x - scl.y), abs(scl.y - scl.z)) > 1e-6:
        raise RuntimeError("armature scale is not uniform (%s)" % (tuple(scl),))
    if abs(scl.x - 1.0) <= 1e-9:
        return {"changed": False, "scale": round(scl.x, 6), "worst_bone_shift": 0.0}

    before = {b.name: armature.matrix_world @ b.head_local for b in armature.data.bones}

    armature.data.transform(Matrix.Scale(scl.x, 4))
    armature.matrix_world = Matrix.Translation(loc) @ rot.to_matrix().to_4x4()
    bpy.context.view_layer.update()

    worst = max((armature.matrix_world @ armature.data.bones[n].head_local - p).length
                for n, p in before.items())
    if worst > 1e-4:
        raise RuntimeError("normalising the rig moved bones by %.6f m" % worst)

    return {"changed": True, "scale": round(scl.x, 6), "worst_bone_shift": round(worst, 9)}


def set_active(obj):
    """Make `obj` the view layer's active, sole selected object.

    A temp_override carrying active_object is NOT enough to drive bpy.ops.object.mode_set in background
    mode: the override sets context.active_object, but mode_set switches the mode of view_layer.basact,
    which the override does not touch. Measured - every item failed with 'none of [LowerBack, LeftUpLeg,
    RightUpLeg] found' because mode_set had left the armature in OBJECT mode and edit_bones was empty.
    Setting the view layer's active object and selection directly is what actually moves basact.
    """
    for other in bpy.context.view_layer.objects:
        other.select_set(False)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)


def synthesise_wrappers(armature):
    """Create the Root/Global/Position/Hips chain UMA resolves by name, and reparent the real roots under it.

    Two separate consumers need these: UmaValidateRigStage.RequiredBones[0] is 'Hips', and UMA's
    CreateSlotData calls RecursiveFindBone(top, 'Root') - with no bone of that name it returns null and the
    slot build throws. Blender turned those nodes into the armature OBJECT and EMPTYs, so they are not bones
    here and have to be recreated.

    Only `Hips` sits at the pelvis; the four bones above it define the slot's REST SPACE and must sit at the
    armature origin IN WORLD SPACE - the feet - as they do on a generated UMA avatar. The three existing
    roots are only REPARENTED, never moved: edit_bone head/tail are armature-space, so leaving the 153 real
    bones untouched preserves each rest position and the skinning is unchanged wherever the wrappers sit.
    """
    if armature.data.bones.get("Root") is not None:
        return {"synthesised": False, "reason": "a bone named Root already exists"}

    # Everything that reads edit_bones sits inside one try/finally, so a failure anywhere still returns the
    # armature to OBJECT mode rather than leaving it stuck in EDIT for the next item.
    set_active(armature)
    bpy.ops.object.mode_set(mode="EDIT")
    try:
        if armature.mode != "EDIT":
            raise RuntimeError("armature is in %s mode, not EDIT" % armature.mode)

        edit_bones = armature.data.edit_bones

        # Fail loudly with the actual names rather than a bare 'not found'. If this ever fires again the
        # question is immediately 'what ARE the bones called', and the answer is in the log.
        if not len(edit_bones):
            raise RuntimeError("edit mode reports 0 edit bones for %s" % armature.name)

        roots = [edit_bones[n] for n in ROOT_BONES if n in edit_bones]
        if not roots:
            raise RuntimeError("none of %s found; edit_bones holds %d, first: %s"
                               % (ROOT_BONES, len(edit_bones),
                                  ", ".join(b.name for b in edit_bones[:8])))

        pelvis = Vector((0.0, 0.0, 0.0))
        for bone in roots:
            pelvis += bone.head
        pelvis /= len(roots)

        # The wrappers exist only as named nodes - nothing is weighted to them - so the length is
        # cosmetic. Take it from a real limb bone so it is sensible in whatever space the rig is in
        # rather than a hardcoded number that means 8 cm in one rig and 8 m in another.
        length = 0.08
        for name in ROOT_BONES:
            probe = edit_bones.get(name)
            if probe is not None and (probe.tail - probe.head).length > 1e-6:
                length = (probe.tail - probe.head).length
                break

        # The wrappers above Hips have to reach the FEET - the world origin of the space the meshes are baked
        # into. Measured, the shirt spans z 0.971..1.744 m there and UMA's own MaleTorso slot spans
        # z 1.056..1.736. `normalise_armature` removes only the rig's 0.01 SCALE, so the armature OBJECT is
        # still at the pelvis ((-0.0161, -0.0539, 1.0197) m) and armature-space (0, 0, 0) is NOT the feet.
        # Converting the point (rather than assuming the two spaces share an origin) is what makes the export
        # land where UMA expects it however the rig happens to be placed.
        foot = armature.matrix_world.inverted() @ Vector((0.0, 0.0, 0.0))

        previous = None
        for name in WRAPPER_CHAIN:
            bone = edit_bones.get(name) or edit_bones.new(name)
            # Hips and only Hips belongs at the pelvis. The four above it are the rest space the slot is
            # expressed in; ExportShirtShellToBody.py measured the all-at-the-pelvis form as
            # worstPositionDeltaBefore=1.046715 m in UmaAlignBindPosesStage, which then applied a non-uniform
            # scale to the garment (1.17x taller, 0.82x narrower) against a 1:1 body.
            head = pelvis if name == "Hips" else foot
            bone.head = head
            bone.tail = head + Vector((0.0, 0.0, length))
            bone.use_connect = False
            bone.use_deform = False
            if previous is not None:
                bone.parent = previous
            previous = bone

        hips = edit_bones["Hips"]
        reparented = []
        for name in ROOT_BONES:
            bone = edit_bones.get(name)
            if bone is not None and bone.parent is None:
                bone.parent = hips
                reparented.append(name)
    finally:
        bpy.ops.object.mode_set(mode="OBJECT")

    return {"synthesised": True, "chain": WRAPPER_CHAIN, "reparented": reparented,
            "pelvis": [round(v, 4) for v in pelvis], "foot_armature": [round(v, 4) for v in foot],
            "bone_length": round(length, 4)}


def bake_mesh_transform(obj):
    """Move the object's world transform into its vertices, leaving the object at identity.

    World positions are unchanged, which is what keeps the skinning valid: at rest the armature deform is
    the identity, so a mesh and its armature can be moved between spaces together without altering the bind.
    """
    before = [obj.matrix_world @ v.co for v in obj.data.vertices]
    mesh_world = obj.matrix_world.copy()

    if obj.data.users > 1:
        obj.data = obj.data.copy()

    obj.parent = None
    obj.matrix_world = Matrix.Identity(4)
    obj.data.transform(mesh_world)
    obj.data.update()

    sampled = range(0, len(obj.data.vertices), max(1, len(obj.data.vertices) // 8))
    drift = max((obj.matrix_world @ obj.data.vertices[i].co - before[i]).length for i in sampled)
    if drift > 1e-5:
        raise RuntimeError("%s moved %.6f m while baking its transform" % (obj.name, drift))
    return round(drift, 9)


def ensure_uv(obj, island_margin=0.02):
    """Give the mesh a UV layer if it has none. Only Shirt_Shell needed this.

    A garment with no UV layer cannot be textured and ExportShirtToInbox's own verification treats it as a
    defect. Smart UV Project is used because the shirt's material is a flat colour with no texture, so there
    is no existing layout to preserve and a clean non-overlapping unwrap is the useful result.
    """
    if obj.data.uv_layers:
        return {"created": False, "layers": [l.name for l in obj.data.uv_layers]}

    set_active(obj)
    bpy.ops.object.mode_set(mode="EDIT")
    try:
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=island_margin)
    finally:
        bpy.ops.object.mode_set(mode="OBJECT")

    obj.data.update()
    return {"created": True, "layers": [l.name for l in obj.data.uv_layers],
            "island_margin": island_margin}


def join_meshes(objects):
    """Join several meshes into the first. All must already be baked to identity and share one armature."""
    if len(objects) == 1:
        return objects[0]

    target = objects[0]
    set_active(target)
    for obj in objects:
        obj.select_set(True)
    bpy.ops.object.join()
    return target


def weed_material_slots(obj):
    """Collapse duplicate material slots, which join() creates for parts sharing one material."""
    seen = {}
    for index, slot in enumerate(obj.material_slots):
        name = slot.material.name if slot.material else None
        seen.setdefault(name, index)

    if len(seen) == len(obj.material_slots):
        return [s.material.name if s.material else None for s in obj.material_slots]

    remap = {}
    for index, slot in enumerate(obj.material_slots):
        name = slot.material.name if slot.material else None
        remap[index] = seen[name]

    for polygon in obj.data.polygons:
        polygon.material_index = remap.get(polygon.material_index, 0)

    set_active(obj)
    for index in sorted(set(range(len(obj.material_slots))) - set(seen.values()), reverse=True):
        obj.active_material_index = index
        bpy.ops.object.material_slot_remove()

    return [s.material.name if s.material else None for s in obj.material_slots]


def copy_textures(item, source_folder):
    """Copy the staged maps into the item folder under the ITEM's name, so filenames self-describe.

    The staged name is <Object>_<channel>_<size>.png and the object name is NOT a single token, so the
    prefix cannot be stripped by splitting on '_' - 'Camo_Hat_Retopo_basecolor_2048.png' came out as
    'Camo_Hat_Hat_Retopo_basecolor_2048.png' that way. The channel is the stable landmark, so both the
    split and the rename key off that.

    The output name is the one the pipeline matches on: <Item>_Albedo.png, <Item>_Normal.png,
    <Item>_Metallic.png. See PIPELINE_SUFFIX.
    """
    source_dir = os.path.join(TEXTURE_STAGE, source_folder)
    if not os.path.isdir(source_dir):
        return [], []

    target_dir = os.path.join(INBOX, item)
    os.makedirs(target_dir, exist_ok=True)

    # Clear stale maps first. A renamed map would otherwise leave BOTH the old and the new file in the item
    # folder and the pipeline would import the pair. Only .png is removed - the .meta files Unity writes
    # are left alone so their GUIDs, and any references already pointing at them, survive a re-export.
    for stale in os.listdir(target_dir):
        if stale.lower().endswith(".png"):
            os.remove(os.path.join(target_dir, stale))

    copied = []
    skipped = []
    for name in sorted(os.listdir(source_dir)):
        if not name.lower().endswith(".png"):
            continue

        stem = name[:-4]
        channel = None
        for candidate in TEXTURE_CHANNELS:
            if "_" + candidate + "_" in stem:
                channel = candidate
                break
        if channel is None:
            raise RuntimeError("cannot identify the channel in %r; expected one of %s"
                               % (name, TEXTURE_CHANNELS))

        if channel in UNUSED_CHANNELS:
            skipped.append(channel)
            continue

        renamed = "%s_%s.png" % (item, PIPELINE_SUFFIX[channel])
        source = os.path.join(source_dir, name)
        dest = os.path.join(target_dir, renamed)
        with open(source, "rb") as src, open(dest, "wb") as dst:
            dst.write(src.read())
        copied.append({"file": renamed, "kb": round(os.path.getsize(dest) / 1024.0, 1)})
    return copied, skipped


def export_item(item, spec):
    keep_names = set(spec["objects"]) | {ARMATURE_NAME}
    result = {"item": item, "objects": spec["objects"], "ok": False}

    bpy.ops.wm.open_mainfile(filepath=WORK_BLEND)
    keep = reduce_to(keep_names)

    armature = bpy.data.objects[ARMATURE_NAME]
    meshes = [o for o in keep if o.type == "MESH"]
    if not meshes:
        raise RuntimeError("no mesh objects survived for %s" % item)

    # A pose left on the rig does not change exported rest data, but it does change every render used to
    # check the result, so it is cleared here.
    for bone in armature.pose.bones:
        bone.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()

    result["armature_normalise"] = normalise_armature(armature)
    result["wrappers"] = synthesise_wrappers(armature)

    # Order matters: the armature is normalised FIRST so the wrappers are created in metre space.
    for obj in meshes:
        result.setdefault("bake_drift", {})[obj.name] = bake_mesh_transform(obj)

    export_name = item
    joined = join_meshes(meshes)
    joined.name = export_name
    joined.data.name = export_name

    result["materials"] = weed_material_slots(joined)
    result["uv"] = ensure_uv(joined)

    bounds = size_of(joined)

    item_dir = os.path.join(INBOX, item)
    os.makedirs(item_dir, exist_ok=True)
    out_path = os.path.join(item_dir, export_name + ".fbx")

    bpy.ops.export_scene.fbx(
        filepath=out_path,
        object_types={"ARMATURE", "MESH"},
        global_scale=1.0,
        apply_unit_scale=False,
        apply_scale_options="FBX_SCALE_NONE",
        axis_forward="-Z",
        axis_up="Y",
        use_mesh_modifiers=False,
        add_leaf_bones=False,
        # MUST stay False: Hips/Spine/Spine1/Neck/Head/LeftArm/RightArm do not deform on this rig - the
        # '*Adjust' children hold the weights - and those are exactly the bones UMA validates for.
        use_armature_deform_only=False,
        bake_anim=False,
        mesh_smooth_type="OFF",
        path_mode="AUTO",
        embed_textures=False,
    )

    result["fbx"] = os.path.relpath(out_path, PROJECT).replace("\\", "/")
    result["fbx_kb"] = round(os.path.getsize(out_path) / 1024.0, 1)
    result["verts"] = len(joined.data.vertices)
    result["polys"] = len(joined.data.polygons)
    result["world_size"] = [round(v, 4) for v in bounds]
    result["textures"], result["textures_skipped"] = copy_textures(item, spec["textures_from"])
    result["ok"] = True
    return result


def verify(item, spec, result):
    """Re-import the exported file and check it against what UMA and the pipeline need.

    Re-importing is the point: it reads the file back off disk, so it catches anything the exporter dropped
    rather than re-reporting the scene it was handed.
    """
    checks = []
    fbx = os.path.join(INBOX, item, item + ".fbx")

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=fbx, automatic_bone_orientation=True)

    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]

    if not armatures:
        checks.append(("armature present", False, "exported file holds no armature"))
    else:
        bones = {b.name for b in armatures[0].data.bones}
        missing = [b for b in REQUIRED_BONES if b not in bones]
        checks.append(("required bones", not missing,
                       "%d/%d" % (len(REQUIRED_BONES) - len(missing), len(REQUIRED_BONES))
                       + ("" if not missing else " MISSING " + ", ".join(missing))))
        wrapper_missing = [b for b in WRAPPER_CHAIN if b not in bones]
        checks.append(("wrapper chain", not wrapper_missing,
                       " -> ".join(WRAPPER_CHAIN) + ("" if not wrapper_missing
                                                     else " MISSING " + ", ".join(wrapper_missing))))
        checks.append(("bone count", len(bones) >= 153, str(len(bones))))

    if not meshes:
        checks.append(("mesh present", False, "no mesh in the exported file"))
    else:
        mesh = meshes[0]
        # A skinned import gives the mesh an Armature modifier and an armature parent. Without them the
        # file is a static mesh however many bones the armature above carries.
        bound = any(m.type == "ARMATURE" for m in mesh.modifiers) or mesh.parent in armatures
        checks.append(("mesh is skinned", bound,
                       "modifiers=%s parent=%s" % ([m.type for m in mesh.modifiers],
                                                   mesh.parent.name if mesh.parent else None)))

        weighted = sum(1 for v in mesh.data.vertices if any(g.weight > 0.0 for g in v.groups))
        checks.append(("all verts weighted", weighted == len(mesh.data.vertices),
                       "%d/%d" % (weighted, len(mesh.data.vertices))))

        influences = {}
        for vert in mesh.data.vertices:
            count = sum(1 for g in vert.groups if g.weight > 0.0)
            influences[count] = influences.get(count, 0) + 1
        worst = max(influences) if influences else 0
        # Unity's default skinning is FourBones; a fifth influence is silently dropped there.
        checks.append(("<=4 influences", worst <= 4,
                       "max=%d histogram=%s" % (worst, {k: influences[k] for k in sorted(influences)})))

        checks.append(("uv layer", len(mesh.data.uv_layers) > 0,
                       ",".join(l.name for l in mesh.data.uv_layers) or "(none)"))

        # Every vertex group must name a bone the armature actually has. A group matching no bone is
        # silently ignored, so those vertices collapse to the origin with no error anywhere.
        if armatures:
            bone_names = {b.name for b in armatures[0].data.bones}
            orphans = sorted(g.name for g in mesh.vertex_groups if g.name not in bone_names)
            checks.append(("groups map to bones", not orphans,
                           "%d groups" % len(mesh.vertex_groups)
                           + ("" if not orphans else " ORPHANS " + ", ".join(orphans))))

        # Normalised weights. A vertex summing to 0.5 is under-deformed and one summing to 2 over-deforms,
        # and neither is visible in a vertex count.
        sums = []
        for vert in mesh.data.vertices:
            total = sum(g.weight for g in vert.groups if g.weight > 0.0)
            if total > 0.0:
                sums.append(total)
        if sums:
            worst_low = min(sums)
            worst_high = max(sums)
            checks.append(("weights normalised", worst_low > 0.99 and worst_high < 1.01,
                           "sum range %.4f .. %.4f" % (worst_low, worst_high)))

    result["checks"] = [{"name": n, "pass": bool(p), "detail": d} for n, p, d in checks]
    result["verified"] = all(p for _, p, _ in checks)
    return result


def main():
    if not os.path.exists(WORK_BLEND):
        raise SystemExit("work blend missing: %s (run extract_garment_textures.py first)" % WORK_BLEND)

    wanted = objects_from_argv()
    unknown = [n for n in wanted if n not in ITEMS]
    if unknown:
        raise SystemExit("unknown item(s): %s. Known: %s" % (", ".join(unknown), ", ".join(sorted(ITEMS))))

    results = []
    for item in wanted:
        spec = ITEMS[item]
        say("")
        say("=== %s  <- %s ===" % (item, ", ".join(spec["objects"])))
        try:
            result = export_item(item, spec)
            result = verify(item, spec, result)
            results.append(result)

            say("  armature scale %s -> 1 (bones moved %.6f m)"
                % (result["armature_normalise"]["scale"], result["armature_normalise"]["worst_bone_shift"]))
            say("  wrappers: %s" % ("synthesised" if result["wrappers"].get("synthesised")
                                    else "skipped (%s)" % result["wrappers"].get("reason")))
            say("  mesh %d verts / %d polys  size %.3f x %.3f x %.3f m"
                % (result["verts"], result["polys"], *result["world_size"]))
            say("  uv: %s" % ("CREATED (smart project)" if result["uv"]["created"]
                              else "already present %s" % result["uv"]["layers"]))
            say("  materials: %s" % result["materials"])
            say("  textures: %d exported %s%s"
                % (len(result["textures"]),
                   ", ".join(t["file"] for t in result["textures"]) or "(none)",
                   "" if not result["textures_skipped"]
                   else "   [dropped: %s - no UMA overlay channel]"
                        % ", ".join(sorted(set(result["textures_skipped"])))))
            say("  wrote %s (%.1f KB)" % (result["fbx"], result["fbx_kb"]))
            for check in result["checks"]:
                say("    [%s] %-20s %s" % ("PASS" if check["pass"] else "FAIL",
                                           check["name"], check["detail"]))
            say("  VERDICT: %s" % ("OK" if result["verified"] else "PROBLEMS"))
        except Exception as exc:  # noqa: BLE001 - one bad item must not stop the batch
            say("  FAILED: %s: %s" % (type(exc).__name__, exc))
            say(traceback.format_exc())
            results.append({"item": item, "ok": False, "error": "%s: %s" % (type(exc).__name__, exc),
                            "trace": traceback.format_exc()})

    ok = sum(1 for r in results if r.get("verified"))
    say("")
    say("EXPORT_DONE  %d/%d verified  -> %s" % (ok, len(results), INBOX))

    os.makedirs(os.path.dirname(REPORT), exist_ok=True)
    with open(REPORT, "w", encoding="utf-8") as handle:
        json.dump(results, handle, indent=2)
    print("WROTE %s" % REPORT)

    # A caller that reads the exit status must be able to see a failed item without parsing stdout.
    # `verified` (not `ok`) is the count: export_item hard-codes `"ok": True` before verify() runs.
    sys.exit(0 if ok == len(results) else 1)


main()
