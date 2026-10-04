"""PrepareUmaBody.py - turn a UMA body FBX into a usable fit-and-skin reference in Blender.

WHY THIS EXISTS
---------------
UMA's source bodies (Male_Unified.fbx / Female_Unified.fbx) are the authored, neutral, T-posed meshes -
the right thing to model clothing against, and better than a UMA-generated avatar, which is DNA-shaped
and whose skeleton is posed away from its bindpose.

But the source is FBX 6.1 ASCII written by Blender 2.69 in 2014, and modern Blender refuses ASCII FBX
outright. Unity reads it and re-exports it as binary (`UmaSourceBodyConverter`), which is how it gets here.

Two repairs are then needed, and neither is a workaround for a bug in our code:

1. BONE LENGTHS DO NOT EXIST IN THE FILE. Checked directly: the ASCII source has no `LimbNode` objects
   and no `Size` property anywhere - FBX 6.1 from Blender 2.69 wrote bones as bare Model transforms. So
   Blender invents a tail for every bone without exactly one child, scaled to the armature, which lands at
   metres on a 2 m body. Setting a chain bone's tail to its child's head is not a fudge; it is the
   definition of a connected bone.

2. THE MESH AND THE SKELETON ARRIVE IN DIFFERENT FRAMES. Measured on import: every deform bone sat ~2.1 m
   from the vertices it drives, and rotating a wrist swung vertices half a metre. Blender's armature
   modifier takes the armature's REST pose as the bind, so the vertices have to sit where the bones are.
   Rather than hard-code a rotation - the FBX root carries a strange (0, -96, 90) - the alignment is
   SOLVED: a least-squares rigid fit from each bone to the vertices it drives, applied to the geometry.

USAGE
-----
Open in Blender's Text Editor and Run Script, or:
    exec(open(r"A:\\Zombera\\scripts\\blender\\PrepareUmaBody.py").read())

Idempotent: it deletes a previous import of the same body first. Reports before/after numbers so the
result is verifiable rather than asserted.
"""

import math
import os

import bpy
import numpy as np
from mathutils import Matrix, Vector

# --------------------------------------------------------------------------- configuration

SOURCE_FBX = r"A:\Zombera\artifacts\uma-export\source\Male_Unified_binary.fbx"

#: A leaf bone is a fingertip or a face bone. A short tail reads as a joint; the metres-long tail Blender
#: invents from the armature scale hides the whole body.
MAX_LEAF_TAIL_CM = 4.0

#: Hide bones shorter than this (after the tail repair), in centimetres.
#:
#: NOT "hide the non-deforming bones", which is what this did first and was BACKWARDS. Measured on this
#: rig: the mesh is weighted to the *Adjust helper bones - 52 of the 102 deform bones are Adjust, plus 40
#: face and 30 finger bones - while the STRUCTURAL chain does not deform at all:
#:     Spine, Spine1, LowerBack, Neck, Head, LeftArm, LeftForeArm, LeftUpLeg, LeftLeg, LeftShoulder  -> no
#:     LeftHand, LeftFoot, LeftToeBase, *Adjust, face, fingers                                    -> yes
#: So hiding "what does not deform" hid Spine, Head and LeftArm - the bones you would actually grab - and
#: left the clutter on screen. Length is the honest discriminator: after the repair the structural bones
#: carry real lengths (LeftLeg 0.30 m, LeftUpLeg 0.18 m, Head 0.13 m) while the helpers are millimetres.
HIDE_BONES_SHORTER_THAN_CM = 2.0

#: Above this, the alignment is reported as failed rather than quietly accepted.
MAX_ACCEPTABLE_GAP_M = 0.30

#: automatic_bone_orientation sets each bone's roll/axis from the direction to its child, taking the
#: single-child angle from 90 degrees off to ~1 degree. Measured on Male_Unified_binary.fbx:
#:     default                       angle median 90.00 deg, gap median 2.140 m, LeftHand deform 0.529 m
#:     automatic_bone_orientation    angle median  1.25 deg, gap median 2.140 m, LeftHand deform 0.529 m
#: It fixes DIRECTION only - the frame gap and the invented lengths are untouched by it. Worth having for
#: pose ergonomics; the tail repair below still does the real work.
IMPORT_OPTIONS = {"automatic_bone_orientation": True}

#: Names of the objects this script created last time, stored on the scene so a re-run is idempotent. The
#: import also brings in non-bone EMPTY nodes (Global, Position, ...), so removing only the mesh and the
#: armature would leave those behind and the next run would stack ".001" copies of them.
#:
#: Stored as ONE newline-joined STRING, not a Python list. Blender ID properties round-trip strings, but a
#: list of strings does NOT survive the assignment - measured: the ledger came back empty and the EMPTY
#: nodes piled up on every re-run.
LEDGER_KEY = "prepare_uma_body_objects"


# --------------------------------------------------------------------------- helpers


def log(message):
    print("[PrepareUmaBody] %s" % message)


def world_verts(obj):
    """Evaluated (as-rendered) vertex positions in world space."""
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(depsgraph)
    data = evaluated.to_mesh()
    points = [obj.matrix_world @ v.co for v in data.vertices]
    evaluated.to_mesh_clear()
    return points


def deform_group_names(mesh):
    return {g.name for g in mesh.vertex_groups}


def bone_vertex_pairs(arm, mesh, points):
    """(bone head world, weighted centroid of the vertices that bone drives) for every shared name."""
    pairs = []
    for group in mesh.vertex_groups:
        bone = arm.data.bones.get(group.name)
        if bone is None:
            continue
        acc = Vector((0.0, 0.0, 0.0))
        weight_sum = 0.0
        for v in mesh.data.vertices:
            for vg in v.groups:
                if vg.group == group.index and vg.weight > 0.0:
                    acc += points[v.index] * vg.weight
                    weight_sum += vg.weight
        if weight_sum <= 0.0:
            continue
        pairs.append((arm.matrix_world @ bone.head_local, acc / weight_sum))
    return pairs


def gap_stats(arm, mesh, points):
    """How far each bone sits from the vertices it drives. The number that says whether this worked."""
    gaps = []
    for bone_pos, centroid in bone_vertex_pairs(arm, mesh, points):
        gaps.append((centroid - bone_pos).length)
    gaps.sort()
    if not gaps:
        return None
    return {
        "median": gaps[len(gaps) // 2],
        "p90": gaps[int(0.9 * len(gaps))],
        "max": gaps[-1],
        "n": len(gaps),
    }


def rigid_fit(sources, targets):
    """Least-squares rigid transform (R, t) minimising |R*source + t - target| (Kabsch)."""
    src = np.array([[p.x, p.y, p.z] for p in sources])
    dst = np.array([[p.x, p.y, p.z] for p in targets])
    src_centre = src.mean(axis=0)
    dst_centre = dst.mean(axis=0)
    covariance = (src - src_centre).T @ (dst - dst_centre)
    u, _, vt = np.linalg.svd(covariance)
    # Guard against a reflection: force a right-handed rotation.
    sign = np.sign(np.linalg.det(vt.T @ u.T))
    rotation = vt.T @ np.diag([1.0, 1.0, sign]) @ u.T
    translation = dst_centre - rotation @ src_centre
    return rotation, translation


# --------------------------------------------------------------------------- steps


def ledger_read():
    """Names recorded by the previous run. Tolerant of both storage shapes on purpose.

    A newline-joined string is what this writes, because that is unambiguous and easy to inspect. But a
    Python list assigned to an ID property also survives in some Blender versions, and one earlier run of
    this script left one behind - reading only the string form then threw "'list' object has no attribute
    'split'". Accept either rather than depend on which one an ID property chooses to hand back.
    """
    raw = bpy.context.scene.get(LEDGER_KEY)
    if raw is None:
        return []
    if isinstance(raw, str):
        return [name for name in raw.split("\n") if name]
    try:
        return [str(name) for name in raw]
    except TypeError:
        return []


def ledger_write(names):
    bpy.context.scene[LEDGER_KEY] = "\n".join(names)


def clean_previous(armature_name):
    """Remove an earlier import of this body so a re-run does not stack duplicates.

    Two mechanisms, because neither alone is enough:
      * the LEDGER, which names everything the import created - including the non-bone EMPTY nodes
        (Global, Position, ...) that would otherwise pile up as ".001" copies on every re-run;
      * a NAME-INDEPENDENT sweep for the armature and anything skinned to it, because the Blender mesh is
        named after the object inside the FBX ("UMA_Human_Male"), NOT after the file it came from.
    """
    doomed = set()

    for name in ledger_read():
        if bpy.data.objects.get(name) is not None:
            doomed.add(name)

    armature = bpy.data.objects.get(armature_name)
    if armature is not None:
        doomed.add(armature.name)
        for obj in bpy.data.objects:
            if obj.type != "MESH":
                continue
            for modifier in obj.modifiers:
                if modifier.type == "ARMATURE" and modifier.object is armature:
                    doomed.add(obj.name)

    for name in sorted(doomed):
        obj = bpy.data.objects.get(name)
        if obj is not None:
            bpy.data.objects.remove(obj, do_unlink=True)

    for collection in (bpy.data.meshes, bpy.data.armatures):
        for block in list(collection):
            if block.users == 0:
                collection.remove(block)

    ledger_write([])
    if doomed:
        log("removed previous import: %s" % ", ".join(sorted(doomed)))


def import_body(path):
    if not os.path.exists(path):
        raise RuntimeError("source FBX not found: %s" % path)

    before = {o.name for o in bpy.data.objects}
    bpy.ops.import_scene.fbx(filepath=path, **IMPORT_OPTIONS)
    added = [o for o in bpy.data.objects if o.name not in before]

    armatures = [o for o in added if o.type == "ARMATURE"]
    meshes = [o for o in added if o.type == "MESH"]
    if len(armatures) != 1 or len(meshes) != 1:
        raise RuntimeError("expected exactly 1 armature + 1 mesh, got %d + %d"
                           % (len(armatures), len(meshes)))

    # Everything the import created, not just the two we care about - see LEDGER_KEY.
    ledger_write([o.name for o in added])
    return armatures[0], meshes[0]


def align_mesh_to_skeleton(arm, mesh):
    """Move the geometry onto the skeleton.

    The armature modifier binds against the armature's rest pose, so vertices must sit where the bones are.
    The transform is SOLVED from bone-to-its-own-vertices correspondences rather than assumed, because the
    mismatch here is not a clean 90 degrees - the armature object carries a (0, -96, 90) rotation.
    """
    # Parent to the armature object with an identity local transform: the standard Blender arrangement, and
    # the one that makes the object matrices predictable.
    mesh.parent = arm
    mesh.parent_type = "OBJECT"
    mesh.matrix_parent_inverse = Matrix.Identity(4)
    mesh.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()

    before_points = world_verts(mesh)
    before = gap_stats(arm, mesh, before_points)
    log("before alignment: bone->its-vertices gap median=%.3f m  max=%.3f m  (%d bones)"
        % (before["median"], before["max"], before["n"]))

    pairs = bone_vertex_pairs(arm, mesh, before_points)
    rotation, translation = rigid_fit([c for _, c in pairs], [b for b, _ in pairs])

    inverse_world = mesh.matrix_world.inverted()
    matrix = mesh.matrix_world
    moved = []
    for v in mesh.data.vertices:
        world = matrix @ v.co
        aligned = Vector(rotation @ np.array([world.x, world.y, world.z]) + translation)
        moved.append(inverse_world @ aligned)
    for v, co in zip(mesh.data.vertices, moved):
        v.co = co

    mesh.data.update()
    bpy.context.view_layer.update()

    after_points = world_verts(mesh)
    after = gap_stats(arm, mesh, after_points)
    log("after  alignment: bone->its-vertices gap median=%.3f m  max=%.3f m"
        % (after["median"], after["max"]))
    return after


def repair_tails(arm, deform):
    """Give every deform bone a tail derived from its own children, then cap the leaves."""
    bpy.context.view_layer.objects.active = arm
    arm.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    edit_bones = arm.data.edit_bones

    chains = branches = leaves = 0
    for bone in edit_bones:
        if bone.name not in deform:
            continue
        kids = [k for k in bone.children if k.name in deform]
        if len(kids) == 1:
            bone.tail = kids[0].head
            chains += 1
        elif len(kids) > 1:
            mean = Vector((0.0, 0.0, 0.0))
            for k in kids:
                mean += (k.head - bone.head)
            mean /= len(kids)
            bone.tail = bone.head + (mean if mean.length > 1e-6 else (kids[0].head - bone.head))
            branches += 1
        else:
            parent = bone.parent
            reference = (bone.head - parent.head) if parent else Vector((0.0, 0.0, 1.0))
            if reference.length < 1e-6:
                reference = Vector((0.0, 0.0, 1.0))
            want = min(MAX_LEAF_TAIL_CM, max(0.75, reference.length * 0.25))
            bone.tail = bone.head + reference.normalized() * want
            leaves += 1

    bpy.ops.object.mode_set(mode="OBJECT")
    log("tails repaired from children: %d chain, %d branch, %d leaf (capped at %.1f cm)"
        % (chains, branches, leaves, MAX_LEAF_TAIL_CM))


def hide_short_bones(arm):
    """Hide the millimetre-scale helper bones so the structural skeleton is what you see.

    Hiding cannot change the deformation - the armature modifier works through the vertex weights, which
    are untouched - so this is purely about what the viewport shows.
    """
    visible = hidden = 0
    for bone in arm.data.bones:
        short = bone.length < HIDE_BONES_SHORTER_THAN_CM
        bone.hide = short
        if short:
            hidden += 1
        else:
            visible += 1
    log("bone visibility by length: %d shown (>= %.1f cm), %d hidden"
        % (visible, HIDE_BONES_SHORTER_THAN_CM, hidden))


def show_through_mesh(arm):
    """Draw the armature over the body instead of inside it.

    Without this the skeleton is INVISIBLE whatever its visibility flags say: spine, head, arm and leg
    bones sit inside an opaque mesh, so only the few that poke out at the fingers and face are ever seen.
    Measured - a front view before this was set showed markers at the hands and face and nothing else, while
    Spine/Head/LeftArm/LeftUpLeg all reported hidden=False with correct lengths.
    """
    arm.show_in_front = True
    log("armature set to draw in front of the mesh")


def report(arm, mesh, gap):
    points = world_verts(mesh)
    xs = [p.x for p in points]
    ys = [p.y for p in points]
    zs = [p.z for p in points]
    log("mesh world: X %.3f..%.3f  Y %.3f..%.3f  Z %.3f..%.3f"
        % (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs)))
    log("mesh %.3f m tall, %d verts, %d vertex groups"
        % (max(zs) - min(zs), len(mesh.data.vertices), len(mesh.vertex_groups)))
    log("armature '%s' %d bones" % (arm.name, len(arm.data.bones)))

    result = "OK" if gap["max"] <= MAX_ACCEPTABLE_GAP_M else "SUSPECT"
    log("VERDICT: %s - worst bone is %.3f m from the vertices it drives (limit %.2f m)"
        % (result, gap["max"], MAX_ACCEPTABLE_GAP_M))


# --------------------------------------------------------------------------- entry point


def main():
    log("source: %s" % SOURCE_FBX)

    clean_previous("Hips")
    arm, mesh = import_body(SOURCE_FBX)
    log("imported armature='%s' mesh='%s'" % (arm.name, mesh.name))

    deform = deform_group_names(mesh)
    gap = align_mesh_to_skeleton(arm, mesh)
    repair_tails(arm, deform)
    hide_short_bones(arm)
    show_through_mesh(arm)
    report(arm, mesh, gap)

    bpy.context.view_layer.update()
    log("done. NOT saved - review, then save yourself.")


main()
