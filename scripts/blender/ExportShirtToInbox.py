"""Export the finished shirt to the pipeline inbox, then verify by re-importing it.

Target: Assets/00_Inbox/Models/Chest/TestShirt/TestShirt.fbx

Two traps this works around, both measured rather than assumed:

1. THE ARMATURE IS HIDDEN (eye icon / hide_get() == True). A hidden object cannot be
   selected -- select_set() fails SILENTLY -- and is also skipped by use_visible. An export
   filtered by either therefore produces a static mesh with no skin: 1 Model, 0 Deformers.
   So this reduces the scene to exactly the armature and the mesh and exports with NO filter.

2. use_armature_deform_only MUST stay False. On this rig Hips / Spine / Spine1 / Neck / Head
   / LeftArm / RightArm are NON-deforming -- the "*Adjust" children carry the weights -- and
   those are exactly the bones UmaValidateRigStage.RequiredBones checks for.

Runs headless, opens the blend read-only and never saves it.
"""

import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

WORK = r"A:\Zombera\artifacts\uma-export\uma_work.blend"
TARGET = r"A:\Zombera\Assets\00_Inbox\Models\TestShirt\TestShirt.fbx"
REPORT = r"A:\Zombera\artifacts\uma-export\inbox-export.txt"

# Optional override: blender --background --python this.py -- <target.fbx> [report.txt]
# The pipeline has more than one inbox item and they MUST all be written in the same unit convention
# (metres -- see the normalisation below), so the same export has to be repeatable at another path.
#
# The export exists for more than one garment, so the source blend and mesh are overridable too. Everything
# below this point is the same recipe either way -- the three space bugs are properties of THIS RIG, not of
# one mesh, so a second garment must go through exactly the same normalise -> face -> wrapper -> bake steps.
#   --blend <path>       source .blend (default: the uma_work working file)
#   --mesh <name>        the garment object (default: Shirt_Fix)
#   --clearance <m>      outward displacement along normals (default 0.018). Pass 0 for a garment that was
#                        modelled ON the body surface and is therefore already clear of it, otherwise the
#                        cloth is pushed a further 18 mm off and reads as baggy.
#   --no-rotate          do not apply the 180-degree facing rotation
#   --flip-winding       reverse the face winding before export. MEASURED on Shirt_Shell: with the position
#                        correct (identity fits the race body at 3.7 mm) the garment still rendered inside-out
#                        in Unity - the back wall drew and the front was culled away, leaving a bare chest
#                        with two sleeve flaps. That is a handedness flip introduced by the axis conversion,
#                        and reversing the winding is what cancels it. The blend is not touched.
#   --offset x,y,z       translate the garment in the exported mesh space (metres). MEASURED on Shirt_Shell:
#                        the body imported into the blend sits 31 mm forward of UMA's own race body in depth,
#                        so a garment fitted to THAT body lands 31 mm behind the race torso when worn - its
#                        chest inside the body and its back poking out. The offset is the correction, and it
#                        is a property of the reference body, not of the garment.
_positionals = []
_clearance = 0.018
_rotate = True
_mesh_override = None
_flip_winding = False
_offset = (0.0, 0.0, 0.0)
_extra = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
_i = 0
while _i < len(_extra):
    _arg = _extra[_i]
    if _arg == "--blend":
        _i += 1
        WORK = _extra[_i]
    elif _arg == "--mesh":
        _i += 1
        _mesh_override = _extra[_i]
    elif _arg == "--clearance":
        _i += 1
        _clearance = float(_extra[_i])
    elif _arg == "--no-rotate":
        _rotate = False
    elif _arg == "--flip-winding":
        _flip_winding = True
    elif _arg == "--offset":
        _i += 1
        _parts = _extra[_i].split(",")
        _offset = (float(_parts[0]), float(_parts[1]), float(_parts[2]))
    else:
        _positionals.append(_arg)
    _i += 1
if len(_positionals) > 0:
    TARGET = _positionals[0]
if len(_positionals) > 1:
    REPORT = _positionals[1]

MESH_NAME = _mesh_override or "Shirt_Fix"
ARMATURE_NAME = "Hips"
# The exported node name follows the target file, so each inbox item's GameObject is named after itself
# rather than every item being called "TestShirt".
EXPORT_NAME = os.path.splitext(os.path.basename(TARGET))[0]

# Every one of UmaValidateRigStage.RequiredBones. "Hips" is included: it is a real bone once the wrapper
# chain is synthesised.
REQUIRED_BONES = ["Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
                  "LeftShoulder", "LeftArm", "RightShoulder", "RightArm",
                  "LeftUpLeg", "RightUpLeg"]

lines = []


def say(text):
    lines.append(text)
    print(text)


def size_of(obj):
    world = [obj.matrix_world @ v.co for v in obj.data.vertices]
    return Vector((max(c.x for c in world) - min(c.x for c in world),
                   max(c.y for c in world) - min(c.y for c in world),
                   max(c.z for c in world) - min(c.z for c in world)))


bpy.ops.wm.open_mainfile(filepath=WORK)
shirt = bpy.data.objects[MESH_NAME]
armature = bpy.data.objects[ARMATURE_NAME]

source_size = size_of(shirt)
say("source: %s" % WORK)
say("  shirt verts=%d polys=%d groups=%d uv=%s"
    % (len(shirt.data.vertices), len(shirt.data.polygons), len(shirt.vertex_groups),
       ",".join(l.name for l in shirt.data.uv_layers)))
say("  armature bones=%d" % len(armature.data.bones))
say("  world size = %.4f x %.4f x %.4f m" % (source_size.x, source_size.y, source_size.z))
say("  armature hidden (hide_get)=%s visible_get=%s  <- a hidden object cannot be selected"
    % (armature.hide_get(), armature.visible_get()))
say("")

# Detach the armature from its EMPTY ancestor chain, preserving its world transform, so the
# garment does not move when those ancestors are dropped.
world_matrix = armature.matrix_world.copy()
armature.parent = None
armature.matrix_world = world_matrix

# ---------------------------------------------------------------- normalise the rig to unit scale
# THE ARMATURE'S 0.01 SCALE IS WHAT BREAKS THE MESH SPACE.
#
# Blender exports a SKINNED mesh's vertices in ARMATURE space, then compensates on the mesh node. With the
# armature at scale 0.01 that means the vertices are divided by 100 and the node carries x100 -- measured on
# import as mesh-local size 0.0061 with localScale 100. UMA pairs those mesh-local numbers with the RACE's
# bindposes, which are authored for UMA's own content at UNIT scale (its stock garment has mesh-local
# z 1.099..1.693, i.e. metres). 100x apart, AlignBindPoses overwrote them anyway, and the garment smeared.
#
# So bake the 0.01 into the bone data and leave the object at scale 1: armature-space coordinates become
# metres, the exporter stops compensating, and mesh-local lands in the same space as the race. World
# positions are unchanged, which is what keeps the skinning valid.
shirt_world_before = shirt.matrix_world.copy()
armature_world_before = armature.matrix_world.copy()
# Every bone's WORLD head, captured before the change, so "nothing moved" can be proven rather than asserted.
bones_world_before = {b.name: armature.matrix_world @ b.head_local for b in armature.data.bones}

loc, rot, scl = armature.matrix_world.decompose()
say("normalising the rig to unit scale (armature scale was %.4f, %.4f, %.4f)"
    % (scl.x, scl.y, scl.z))
if max(abs(scl.x - scl.y), abs(scl.y - scl.z)) > 1e-6:
    raise SystemExit("armature scale is not uniform (%s); this script assumes it is" % (tuple(scl),))

if abs(scl.x - 1.0) > 1e-9:
    # Armature.transform() applies the matrix to the BONE DATA in armature space and, unlike assigning
    # edit_bone.head/tail in a loop, it respects the hierarchy. That distinction is not cosmetic: this rig has
    # long CONNECTED chains, and setting a connected child's head also moves its parent's tail, so a naive
    # per-bone loop scales every connected child twice. Measured on a toy rig with one connected chain, the
    # loop drifted bones 0.350 m; on the real rig 1.047 m. Both APIs below measure 0.000000.
    # (bpy.ops.object.transform_apply(scale=True) works too, but needs the object selected and active.)
    armature.data.transform(Matrix.Scale(scl.x, 4))
    armature.matrix_world = Matrix.Translation(loc) @ rot.to_matrix().to_4x4()
    shirt.matrix_world = shirt_world_before  # the armature move must not drag the garment
    bpy.context.view_layer.update()

# ---------------------------------------------------------------- face the way UMA's body faces
# THE MODEL WAS 180 DEGREES ROUND, and only an anatomical measurement could see it.
#
# Bounds cannot catch this: a torso is roughly elliptical, so a garment rotated front-for-back still has
# near-identical extents and still "roughly covers" the torso, which is why every earlier check passed.
#
# Measured instead by nearest-neighbour distance from the garment's vertices to the RACE's own MaleTorso
# vertices -- the space the race bindposes are authored for -- over candidate transforms:
#
#     rotZ 180   median 0.0222 m   <-- a garment sits 5-40 mm off the surface, so this is the right space
#     identity   median 0.0468 m   <-- twice as far, i.e. backwards
#     rotY +-90  median 1.4590 m
#     rotX +-90  median 1.6663 m
#
# rotZ 180 ties with mirror-Y, which fits equally because the body is left-right symmetric; a ROTATION is
# the sane reading, and a mirror would ship a handedness flip. Rotating the armature and the mesh together
# preserves their relationship, so the skinning is unaffected.
say("  armature now at loc (%.4f, %.4f, %.4f) scale (%.4f, %.4f, %.4f)"
    % (armature.matrix_world.translation.x, armature.matrix_world.translation.y,
       armature.matrix_world.translation.z,
       armature.matrix_world.to_scale().x, armature.matrix_world.to_scale().y,
       armature.matrix_world.to_scale().z))

# The whole point of baking the scale is that nothing MOVES -- only the split between object scale and
# coordinate magnitudes changes. Verify that on the bones, in world space. THIS CHECK MUST RUN BEFORE THE
# ROTATION BELOW: the rotation moves everything on purpose, and running the check after it makes the guard
# fire on the fix rather than on a fault. (It did, first time.)
bone_shift = max((armature.matrix_world @ b.head_local - bones_world_before[b.name]).length
                 for b in armature.data.bones)
say("  worst bone world shift after normalising: %.6f" % bone_shift)

shirt_shift = (shirt.matrix_world.translation - shirt_world_before.translation).length
say("  garment world shift after normalising: %.6f" % shirt_shift)
if bone_shift > 1e-4 or shirt_shift > 1e-4:
    raise SystemExit("normalising the rig moved geometry (bones %.6f, garment %.6f) -- aborting"
                     % (bone_shift, shirt_shift))

FACE_UMA_SPACE = _rotate
if FACE_UMA_SPACE:
    rotation = Matrix.Rotation(math.pi, 4, "Z")
    armature.matrix_world = rotation @ armature.matrix_world
    shirt.matrix_world = rotation @ shirt.matrix_world
    bpy.context.view_layer.update()
    say("rotated the model 180 degrees about the up axis to match UMA's mesh space")

# ---------------------------------------------------------------- synthesise the wrapper chain
# TWO separate things need these bones and neither exists in the source rig:
#   * UmaValidateRigStage.RequiredBones[0] is "Hips";
#   * UMA's slot builder resolves a bone literally named "Root" -- UMAMeshData.FindRoot walks up from
#     rootBone and then RecursiveFindBone(top, RootBoneName), called from CreateSlotData. With no "Root"
#     it returns null and the slot build throws.
# Blender turned those nodes into the armature OBJECT plus EMPTYs, so they were never bones here.
#
# Measured from a freshly generated avatar (scripts/blender/ReadUmaWrapperChain.py), the chain is:
#
#     Uma_HumanMale -> Root -> Global -> Position -> Hips -> { LeftUpLeg, LowerBack, RightUpLeg }
#
# with rootBone = Uma_HumanMale, giving 158 bones = the 153 skeleton bones + these 5.
#
# Every wrapper is placed at the PELVIS and the three existing roots are only REPARENTED, never moved.
# edit_bone head/tail are armature-space, so leaving the 153 untouched preserves each one's rest position
# and the skinning is unchanged no matter where the wrappers sit.
SYNTHESISE_WRAPPERS = True
WRAPPER_CHAIN = ["Uma_HumanMale", "Root", "Global", "Position", "Hips"]
ROOT_BONES = ["LowerBack", "LeftUpLeg", "RightUpLeg"]

if SYNTHESISE_WRAPPERS and "Uma_HumanMale" not in armature.data.bones:
    bpy.context.view_layer.objects.active = armature
    for obj in bpy.context.view_layer.objects:
        obj.select_set(False)
    armature.select_set(True)

    bpy.ops.object.mode_set(mode="EDIT")
    try:
        edit_bones = armature.data.edit_bones
        existing_roots = [edit_bones[name] for name in ROOT_BONES if name in edit_bones]
        if existing_roots:
            pelvis = Vector((0.0, 0.0, 0.0))
            for bone in existing_roots:
                pelvis += bone.head
            pelvis /= len(existing_roots)
        else:
            pelvis = Vector((0.0, 0.0, 0.0))

        # edit_bone head/tail are ARMATURE-space, which the normalisation above has just put into metres.
        # The wrappers only need to exist as named nodes -- nothing is weighted to them and UMA looks them up
        # by name -- so the length is cosmetic. Take it from a real limb bone so it is a sensible size in
        # whatever space the rig is actually in, rather than a hardcoded number that means 8 cm in one rig
        # and 8 m in another.
        wrapper_length = 0.08
        for name in ROOT_BONES:
            probe = edit_bones.get(name)
            if probe is not None and (probe.tail - probe.head).length > 1e-6:
                wrapper_length = (probe.tail - probe.head).length
                break

        # WHERE THE WRAPPERS GO IS NOT COSMETIC - IT DECIDES THE SPACE THE MESH IS DECLARED IN.
        #
        # All five used to be placed at the pelvis, which put `Global` ~1.02 m up. `Global` is the bone whose
        # rest space the slot's vertices are expressed in (every UMA base slot reports RootBoneName='Global'),
        # so the garment was declaring its vertices in a space offset by the pelvis height. MEASURED
        # consequence: UmaAlignBindPosesStage logged "worstPositionDeltaBefore=1.046715 m" - the pelvis height
        # to the millimetre - and replacing the bindposes to reconcile that applied a NON-UNIFORM scale to the
        # garment (1.17x taller, 0.82x narrower) while the body stayed 1:1, which is the distortion seen when
        # worn. So the chain now matches UMA's canonical layout: only `Hips` sits at the pelvis, and the bones
        # above it - the ones that define the rest space - sit at the armature origin.
        previous = None
        for name in WRAPPER_CHAIN:
            bone = edit_bones.get(name) or edit_bones.new(name)
            head = pelvis if name == "Hips" else Vector((0.0, 0.0, 0.0))
            bone.head = head
            bone.tail = head + Vector((0.0, 0.0, wrapper_length))
            bone.use_connect = False
            # Nothing is weighted to a wrapper, so calling it a deform bone would be a lie. They exist so
            # the hierarchy has the nodes UMA looks up by name.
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

    say("synthesised the wrapper chain (origin-anchored, Hips at the pelvis): %s"
        % " -> ".join(WRAPPER_CHAIN))
    say("  Hips head at pelvis (%.4f, %.4f, %.4f), bone length %.4f"
        % (pelvis.x, pelvis.y, pelvis.z, wrapper_length))
    say("  reparented %s under 'Hips'" % reparented)
    say("  bones now: %d (153 skeleton + %d wrapper)"
        % (len(armature.data.bones), len(WRAPPER_CHAIN)))
else:
    say("armature already carries the wrapper chain; nothing synthesised")

for obj in list(bpy.data.objects):
    if obj.name not in (MESH_NAME, ARMATURE_NAME):
        bpy.data.objects.remove(obj, do_unlink=True)

shirt.name = EXPORT_NAME
say("scene reduced to: %s" % ", ".join(sorted(o.name for o in bpy.data.objects)))
# Read the armature's CURRENT matrix, not the `world_matrix` copy taken before the normalisation -- that copy
# is stale by this point and reporting it said "scale 0.01" for a rig that had just been put at scale 1.
live = armature.matrix_world
say("  mesh parent=%s  armature at loc (%.4f, %.4f, %.4f) scale (%.4f, %.4f, %.4f)"
    % (shirt.parent.name if shirt.parent else "None",
       live.translation.x, live.translation.y, live.translation.z,
       live.to_scale().x, live.to_scale().y, live.to_scale().z))
say("")

# ---------------------------------------------------------------- bake the mesh transform
# THE GARMENT MUST BE IN UMA'S MESH SPACE, NOT BLENDER'S OBJECT SPACE.
#
# UMA reads sharedMesh.vertices -- the MESH-LOCAL space -- and pairs them with bindposes. AlignBindPoses
# then overwrites those bindposes with the RACE's, which are authored for UMA's own body content and are
# therefore only valid for a garment sitting in that same space. Measured: UMA's shipped FemaleTshirt01
# has mesh-local z 1.099..1.693 (torso height, Z-up, origin at the feet). Ours had z -0.256..0.160 with
# its height in X, because the object's transform (inherited from the armature) stayed on the node instead
# of being baked into the vertices.
#
# The symptom was AlignBindPoses reporting "worstBindPoseDelta before=2.198087 after=0.000000": forcing
# that delta to zero is exactly what smeared the mesh, because the bindposes stopped describing the space
# the vertices were actually in.
#
# So: bake the world transform into the vertex data and leave the object transform identity. World
# positions are UNCHANGED, which is what keeps the rest pose and the skinning valid -- at rest the
# armature deform is the identity regardless of the mesh's transform.
before = [v.co.copy() for v in shirt.data.vertices]
before_world = [shirt.matrix_world @ co for co in before]

mesh_world = shirt.matrix_world.copy()
shirt.parent = None
shirt.matrix_world = Matrix.Identity(4)
shirt.data.transform(mesh_world)
shirt.data.update()

sampled = range(0, len(shirt.data.vertices), max(1, len(shirt.data.vertices) // 5))
drift = max((shirt.matrix_world @ shirt.data.vertices[i].co - before_world[i]).length
            for i in sampled)
say("baked the mesh transform into the vertex data:")
say("  object transform now identity, vertices are now WORLD coordinates")
say("  largest world-position drift over sampled vertices: %.6f m" % drift)

# ---------------------------------------------------------------- give the garment clearance
# THE SHIRT WAS SITTING INSIDE THE BODY.
#
# With the mesh in the right space and correctly oriented, the remaining defect was the body poking through
# the cloth. Measured as the garment's front-most depth minus the body's, per height slice, restricted to
# |x| < 0.25 so MaleTorso's arms do not contaminate it:
#
#     height   body max|y|   shirt max|y|   clearance
#     1.10        0.1636        0.1488       -0.0148   <- body in FRONT of the cloth
#     1.30        0.1709        0.1636       -0.0073
#     1.50        0.1507        0.1433       -0.0074
#     1.70        0.0405        0.0502       +0.0096   <- clear at the shoulders
#
# A near-uniform 7-15 mm INWARD offset over the whole torso: the garment had no clearance at all. This is
# what UMA's own garments have and why all 99 of their shirts hide nothing -- `Hides` was reached for
# originally because this symptom is real, and hiding the body was the wrong cure (it deleted the arms).
#
# Displace along the vertex normals, which pushes the front of the shirt forwards, the back backwards and
# opens the collar and hem, exactly like adding fabric thickness. The offset is 18 mm against a measured
# worst deficit of 14.8 mm, so it clears with margin.
#
# READ EVERY NORMAL FIRST. Writing v.co updates the mesh's normals, so displacing in the same pass as
# reading them makes each vertex move along an already-perturbed normal and the surface drifts.
OUTWARD_CLEARANCE_M = _clearance
if OUTWARD_CLEARANCE_M > 0.0:
    mesh = shirt.data
    normals = [v.normal.copy() for v in mesh.vertices]
    moved = 0
    for i, vert in enumerate(mesh.vertices):
        normal = normals[i]
        if normal.length_squared < 1e-12:
            continue  # a degenerate normal has no meaningful outward direction
        vert.co = vert.co + normal.normalized() * OUTWARD_CLEARANCE_M
        moved += 1
    mesh.update()
    say("displaced %.4f m along the vertex normals for garment clearance (%d of %d verts)"
        % (OUTWARD_CLEARANCE_M, moved, len(mesh.vertices)))

local = [v.co for v in shirt.data.vertices]
say("  mesh-local bounds now: x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
    % (min(c.x for c in local), max(c.x for c in local),
       min(c.y for c in local), max(c.y for c in local),
       min(c.z for c in local), max(c.z for c in local)))
say("  (UMA's own garment sits at z ~1.1..1.7 with up in Z -- this should now match)")
say("")

# ---------------------------------------------------------------- measured offset
# A translation applied to the exported vertices only: the garment's relationship to the SKELETON is unchanged,
# so the skinning stays valid, and the whole garment simply lands where the race body actually is.
if any(abs(component) > 1e-9 for component in _offset):
    shirt.data.transform(Matrix.Translation(Vector(_offset)))
    shirt.data.update()
    say("translated the garment by (%.4f, %.4f, %.4f) m to compensate the reference body's depth offset"
        % _offset)

# ---------------------------------------------------------------- winding
# A handedness flip survives the round trip as an INSIDE-OUT garment: the walls that face the camera are culled
# and the far ones draw, which reads as "the front is missing" rather than "the model is reversed". Reversing
# the winding here cancels it. Positions are unaffected, so the space checks above remain valid.
if _flip_winding:
    shirt.data.flip_normals()
    shirt.data.update()
    say("reversed the face winding before export (cancels the axis-conversion handedness flip)")

os.makedirs(os.path.dirname(TARGET), exist_ok=True)
# DELETE THE STALE TARGET FIRST. The byte count below is read from whatever is at TARGET, so an export that
# wrote nothing used to report the PREVIOUS run's file - and the re-import then certified that file, because
# it opens TARGET rather than the mesh this run exported. A fresh target is also what makes "it exists"
# mean "this run produced it".
if os.path.exists(TARGET):
    os.remove(TARGET)
exported_verts = len(shirt.data.vertices)
export_result = bpy.ops.export_scene.fbx(
    filepath=TARGET,
    object_types={"ARMATURE", "MESH"},
    global_scale=1.0,
    apply_unit_scale=False,
    apply_scale_options="FBX_SCALE_NONE",
    axis_forward="-Z",
    axis_up="Y",
    use_mesh_modifiers=False,
    add_leaf_bones=False,
    use_armature_deform_only=False,
    bake_anim=False,
    mesh_smooth_type="OFF",
    path_mode="AUTO",
    embed_textures=False,
)
# The operator's own result, not the file's existence: 'FINISHED' is what the exporter returns on a real
# write, and a bare getsize() below would raise OSError (or succeed on a zero-byte file) without this.
if "FINISHED" not in export_result or not os.path.exists(TARGET):
    raise SystemExit("export did not write %s (operator result %s); refusing to verify a stale file"
                     % (TARGET, export_result))
say("wrote %s (%d bytes)" % (TARGET, os.path.getsize(TARGET)))
say("")

# ---------------------------------------------------------------- verify by re-import
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=TARGET, automatic_bone_orientation=True)

meshes = [o for o in bpy.data.objects if o.type == "MESH"]
armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]

say("=== re-imported verification ===")
say("  objects: %s" % ", ".join(sorted(o.name for o in bpy.data.objects)))

problems = []

if armatures:
    bones = [b.name for b in armatures[0].data.bones]
    bone_set = set(bones)

    # Every one of UmaValidateRigStage.RequiredBones, INCLUDING "Hips" -- which is a real bone now that the
    # wrapper chain is synthesised, so it is no longer excluded the way it was when it was the armature
    # object's name.
    required_missing = [b for b in REQUIRED_BONES if b not in bone_set]
    wrapper_missing = [b for b in WRAPPER_CHAIN if b not in bone_set]

    say("  armature=%s bones=%d" % (armatures[0].name, len(bones)))
    say("  wrapper chain %s: %s" % ("OK" if not wrapper_missing else "INCOMPLETE",
                                    " -> ".join(WRAPPER_CHAIN)))
    if wrapper_missing:
        say("    MISSING=" + ", ".join(wrapper_missing))
    say("  required bones: %d/%d%s"
        % (len(REQUIRED_BONES) - len(required_missing), len(REQUIRED_BONES),
           "" if not required_missing else "  MISSING=" + ", ".join(required_missing)))

    if required_missing:
        problems.append("missing bones: " + ", ".join(required_missing))
    if wrapper_missing:
        problems.append("wrapper chain incomplete: " + ", ".join(wrapper_missing))
else:
    say("  NO ARMATURE IN EXPORT")
    problems.append("no armature in the exported file")

if meshes:
    mesh = meshes[0]
    size = size_of(mesh)
    say("  mesh=%s verts=%d polys=%d groups=%d uv=%s"
        % (mesh.name, len(mesh.data.vertices), len(mesh.data.polygons),
           len(mesh.vertex_groups), ",".join(l.name for l in mesh.data.uv_layers)))
    say("  world size = %.4f x %.4f x %.4f m   delta = %+.4f %+.4f %+.4f"
        % (size.x, size.y, size.z,
           size.x - source_size.x, size.y - source_size.y, size.z - source_size.z))

    weighted = sum(1 for v in mesh.data.vertices
                   if any(g.weight > 0.0 for g in v.groups))
    say("  weighted verts: %d / %d" % (weighted, len(mesh.data.vertices)))
    if weighted < len(mesh.data.vertices):
        problems.append("%d unweighted verts in export"
                        % (len(mesh.data.vertices) - weighted))

    influences = {}
    for vert in mesh.data.vertices:
        n = sum(1 for g in vert.groups if g.weight > 0.0)
        influences[n] = influences.get(n, 0) + 1
    say("  influences per vertex: %s" % {k: influences[k] for k in sorted(influences)})
    if max(influences) > 4:
        problems.append("up to %d influences per vertex (Unity is FourBones)" % max(influences))

    # The file this run wrote, not merely a file at TARGET: a re-import of the PREVIOUS garment passes every
    # check above (they only measure what was imported), so the count is what ties the verdict to the export.
    if len(mesh.data.vertices) != exported_verts:
        problems.append("vertex count %d != source %d"
                        % (len(mesh.data.vertices), exported_verts))

    if len(mesh.data.uv_layers) == 0:
        problems.append("no UV layer in export")
else:
    say("  NO MESH IN EXPORT")
    problems.append("no mesh in the exported file")

say("")
say("VERDICT: %s" % ("OK - garment is skinnable and rig-complete" if not problems
                      else "PROBLEMS - " + "; ".join(problems)))

with open(REPORT, "w", encoding="utf-8") as fh:
    fh.write("\n".join(lines))
print("WROTE %s" % REPORT)

# The verdict is the gate. Without this the script printed PROBLEMS and exited 0, so neither a caller nor
# Blender could tell a failed verification from a passing one. The report is written first so the evidence
# survives the failure; SystemExit then quits the Blender process (docs/quad-remesher-cli.md:369-372) and
# `--python-exit-code 1` is what makes that non-zero.
if problems:
    raise SystemExit("export verification FAILED: " + "; ".join(problems))
