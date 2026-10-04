"""AddGarmentToBody.py - put a UMA garment FBX onto the prepared reference body in Blender.

WHY THIS IS NOT JUST "IMPORT AND MOVE IT"
-----------------------------------------
Three things have to be right, and two of them are traps that produce a plausible-looking scene while
being wrong.

1. A GARMENT NEEDS NO ALIGNMENT TRANSFORM. This is the opposite of the body. `PrepareUmaBody.py` has to
   SOLVE a rigid fit, because the body FBX arrives with its mesh and skeleton ~1.7 m apart. A garment FBX
   does not: measured on T-Shirt1, its bone-to-vertex gap is ~0.067 m - which is simply what a garment
   looks like, since its vertices sit on the surface while the bones sit inside - and its skeleton
   registers onto the body's with a residual of 0.0000 m. Applying the body's fit to a garment COLLAPSES
   it: measured, the shirt became a 1 cm blob. So this script measures and REPORTS the gap instead of
   "correcting" it.

2. RE-PARENTING MOVES GEOMETRY UNLESS YOU PRESERVE matrix_world. Setting `parent` plus an identity
   `matrix_parent_inverse`/`matrix_basis` relocates the mesh, because the vertices are stored in local
   space. Assigning `matrix_world` back AFTER parenting is what keeps it in place.

3. THE ARMOUR MODIFIER MUST POINT AT THE BODY'S ARMATURE. The garment arrives with its own armature, and
   the garment's vertex groups are named for the same bones, so retargeting is all that is needed - then
   the garment's own armature is deleted so poses cannot diverge.

USAGE
-----
Open in Blender's Text Editor and Run Script, or:
    exec(open(r"A:\\Zombera\\scripts\\blender\\AddGarmentToBody.py").read())

Set GARMENT_FBX to whichever garment you want. Idempotent: it removes its previous import first.
Requires `PrepareUmaBody.py` to have been run - it looks for the body by name.
"""

import os

import bpy
from mathutils import Matrix, Vector

# --------------------------------------------------------------------------- configuration

GARMENT_FBX = r"A:\Zombera\Assets\01_Game\03_Characters\Clothing\Chest\T-Shirt1\Model\T-Shirt1.fbx"

#: The prepared body, as named by PrepareUmaBody.py.
BODY_ARMATURE = "Hips"
BODY_MESH = "UMA_Human_Male"

#: A garment whose bone-to-vertex gap exceeds this is reported as suspicious rather than silently accepted.
SUSPICIOUS_GAP_M = 0.30

#: Names of the objects this script created last time, so a re-run does not stack duplicates. A newline
#: string, not a list - see PrepareUmaBody.py for why.
LEDGER_KEY = "add_garment_objects"


# --------------------------------------------------------------------------- helpers


def log(message):
    print("[AddGarmentToBody] %s" % message)


def ledger_read():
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


def world_verts(obj):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(depsgraph)
    data = evaluated.to_mesh()
    points = [obj.matrix_world @ v.co for v in data.vertices]
    evaluated.to_mesh_clear()
    return points


def bbox(points):
    xs = [p.x for p in points]
    ys = [p.y for p in points]
    zs = [p.z for p in points]
    return "X %+.3f..%+.3f  Y %+.3f..%+.3f  Z %+.3f..%+.3f" % (
        min(xs), max(xs), min(ys), max(ys), min(zs), max(zs))


def bone_to_vertex_gap(armature, mesh, points):
    """Median/max distance from each bone to the centroid of the vertices it drives."""
    gaps = []
    for group in mesh.vertex_groups:
        bone = armature.data.bones.get(group.name)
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
        gaps.append(((acc / weight_sum) - (armature.matrix_world @ bone.head_local)).length)
    if not gaps:
        return None
    gaps.sort()
    return {"median": gaps[len(gaps) // 2], "max": gaps[-1], "n": len(gaps)}


# --------------------------------------------------------------------------- steps


def clean_previous():
    """Remove the previous garment import. Falls back to sweeping any armature that is not the body's and
    any mesh called Shirt*, so a run that died part-way does not leave a half-processed garment behind."""
    doomed = set()
    for name in ledger_read():
        if bpy.data.objects.get(name) is not None:
            doomed.add(name)
    for obj in bpy.data.objects:
        if obj.type == "ARMATURE" and obj.name != BODY_ARMATURE:
            doomed.add(obj.name)
        elif obj.type == "MESH" and obj.name.startswith("Shirt"):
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
        log("removed previous garment import: %s" % ", ".join(sorted(doomed)))


def import_garment(path):
    if not os.path.exists(path):
        raise RuntimeError("garment FBX not found: %s" % path)

    before = {o.name for o in bpy.data.objects}
    # automatic_bone_orientation takes the single-child bone angle from ~90 degrees off to ~1 degree.
    bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=True)
    added = [o for o in bpy.data.objects if o.name not in before]

    armatures = [o for o in added if o.type == "ARMATURE"]
    meshes = [o for o in added if o.type == "MESH"]
    if len(armatures) != 1 or len(meshes) != 1:
        raise RuntimeError("expected exactly 1 armature + 1 mesh, got %d + %d"
                           % (len(armatures), len(meshes)))

    ledger_write([o.name for o in added])
    return armatures[0], meshes[0]


def attach_to_body(garment_mesh, body_armature):
    """Retarget the skinning and re-parent WITHOUT moving the garment.

    The order matters. `matrix_world` is captured BEFORE parenting and restored AFTER, because assigning
    an identity `matrix_parent_inverse`/`matrix_basis` changes where the local vertices end up.
    """
    world = garment_mesh.matrix_world.copy()

    retargeted = 0
    for modifier in garment_mesh.modifiers:
        if modifier.type == "ARMATURE":
            modifier.object = body_armature
            retargeted += 1
    if retargeted == 0:
        modifier = garment_mesh.modifiers.new(name="Armature", type="ARMATURE")
        modifier.object = body_armature
        retargeted = 1
        log("garment had no armature modifier; added one")

    garment_mesh.parent = body_armature
    garment_mesh.parent_type = "OBJECT"
    garment_mesh.matrix_parent_inverse = Matrix.Identity(4)
    garment_mesh.matrix_world = world          # <- the step that keeps the geometry in place

    bpy.context.view_layer.update()
    log("retargeted %d armature modifier(s) to '%s'" % (retargeted, body_armature.name))


# --------------------------------------------------------------------------- entry point


def main():
    body_armature = bpy.data.objects.get(BODY_ARMATURE)
    body_mesh = bpy.data.objects.get(BODY_MESH)
    if body_armature is None or body_mesh is None:
        raise RuntimeError("body not found. Run PrepareUmaBody.py first (looking for '%s' + '%s')"
                           % (BODY_ARMATURE, BODY_MESH))

    log("garment: %s" % GARMENT_FBX)
    clean_previous()
    garment_armature, garment_mesh = import_garment(GARMENT_FBX)
    log("imported armature='%s' mesh='%s' (%d verts, %d vertex groups)"
        % (garment_armature.name, garment_mesh.name,
           len(garment_mesh.data.vertices), len(garment_mesh.vertex_groups)))

    # Measured, not corrected. A garment arrives correctly framed; see the header.
    gap = bone_to_vertex_gap(garment_armature, garment_mesh, world_verts(garment_mesh))
    if gap:
        verdict = "OK" if gap["max"] <= SUSPICIOUS_GAP_M else "SUSPECT - do NOT apply an alignment blind"
        log("garment bone-to-vertex gap: median=%.4f max=%.4f m over %d bones -> %s"
            % (gap["median"], gap["max"], gap["n"], verdict))

    attach_to_body(garment_mesh, body_armature)

    # The garment's own armature is now unused, and leaving it invites a pose that diverges from the body.
    if bpy.data.objects.get(garment_armature.name) is not None:
        bpy.data.objects.remove(garment_armature, do_unlink=True)
    for collection in (bpy.data.meshes, bpy.data.armatures):
        for block in list(collection):
            if block.users == 0:
                collection.remove(block)

    orphan_groups = [g.name for g in garment_mesh.vertex_groups
                     if not body_armature.data.bones.get(g.name)]
    log("vertex groups with no bone on the body rig: %d%s"
        % (len(orphan_groups), (" " + ", ".join(orphan_groups[:5])) if orphan_groups else ""))

    body_points = world_verts(body_mesh)
    garment_points = world_verts(garment_mesh)
    log("body   : " + bbox(body_points))
    log("garment: " + bbox(garment_points))
    zs = sorted(p.z for p in garment_points)
    log("garment spans Z %.3f..%.3f m (%.3f m tall)" % (zs[0], zs[-1], zs[-1] - zs[0]))

    # Does it actually follow the body? A garment parented to the wrong armature looks fine at rest.
    rest = garment_points
    probe = body_armature.pose.bones.get("LeftArm")
    if probe:
        probe.rotation_mode = "XYZ"
        probe.rotation_euler = (0.0, 0.0, 0.4)
        bpy.context.view_layer.update()
        moved = sorted((a - b).length for a, b in zip(world_verts(garment_mesh), rest))
        log("follows the body: LeftArm 0.4 rad -> garment moves %.4f m (0 would mean it is not skinned)"
            % moved[-1])
        probe.rotation_euler = (0.0, 0.0, 0.0)
        bpy.context.view_layer.update()

    log("done. NOT saved - review, then save yourself.")


main()
