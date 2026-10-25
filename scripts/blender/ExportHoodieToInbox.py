"""Export the round-tripped hoodie from Blender into the UMA item inbox as ONE single-rooted skeleton.

    blender --background --factory-startup --python scripts\\blender\\ExportHoodieToInbox.py
    blender --background --factory-startup --python scripts\\blender\\ExportHoodieToInbox.py -- \path\to\out.fbx

WHY THIS EXISTS. `Hoodie_rigged.blend` has the skeleton correctly INSIDE the garment (median bone ->
driven-vertex distance 6.1 cm, worst 17.2 cm), but as three armatures plus 108 loose empties, because
Unity's exporter only skins the deforming bones and Blender rebuilt an armature per skin cluster. UMA
cannot build a slot from that: it wants one rig whose bone names match the race.

WHAT IT DOES, and each step is a measurement rather than an assumption:

 1. BAKE the mesh transform into its vertices and each armature transform into its bone data, so every
    object ends at identity. The mesh arrives at object scale 0.01; a skinned mesh is written in ARMATURE
    space, so leaving the 0.01 on the node puts the vertices 100x off the bind poses.
 2. JOIN the three armatures. Safe ONLY because step 1 already made all three identity - joining before
    that collapses three different object transforms into one and mangles the mesh.
 3. REBUILD the skeleton as a faithful mirror of the stock MaleHoodie prefab's rest pose, read from
    `hoodie-roundtrip/uma-hoodie-restpose.json` (dumped by AgentScripts/DumpHoodieRestPose.cs). Every one
    of the 156 nodes becomes a bone at the race's own world position, so the four bones that Unity's
    skin dropped (Hips / LowerBack / LeftUpLeg / RightUpLeg) come back at the right places instead of
    being invented.
 4. MOVES THE MESH onto those bones with the rigid transform solved from the bones that exist in BOTH
    spaces (Kabsch/SVD). The imported garment sits ~1.04 m to the side of the race; a translation alone
    does not fix it because the two spaces also differ by a rotation.
 5. EXPORT with the flags the garment pipeline needs, then COLD RE-IMPORT the file and assert that every
    bone lands where the race puts it. "It exported" is not "it imports onto a body".

THE AXIS CONVERSION IS MEASURED, NOT GUESSED. AgentScripts/axis_probe_export.py writes five marker cubes
at known Blender coordinates with these exact flags; AgentScripts/ReadAxisProbe.cs reads back where Unity
puts them. Result: unity = (-bx, +bz, -by), and Blender's own round trip of that file is the identity. So
a UMA position u corresponds to the Blender position (-ux, -uz, uy) - that is `blender_from_uma` below.

Output:
    hoodie-roundtrip/MaleHoodie_RT.fbx
    hoodie-roundtrip/hoodie-export.json
"""

import json
import math
import os
import sys
import traceback

import bpy
import numpy as np
from mathutils import Matrix, Vector

PROJECT = r"A:\Zombera"
BLEND = os.path.join(PROJECT, "hoodie-roundtrip", "Hoodie_rigged.blend")
REST_POSE = os.path.join(PROJECT, "hoodie-roundtrip", "uma-hoodie-restpose.json")
DEFAULT_OUT = os.path.join(PROJECT, "hoodie-roundtrip", "MaleHoodie_RT.fbx")
REPORT = os.path.join(PROJECT, "hoodie-roundtrip", "hoodie-export.json")

# Outward clearance from the body, in metres, applied as a RADIAL offset about the vertical axis. See
# `inflate_along_normals`.
#
# DEFAULT IS 0, ON PURPOSE. A garment that was authored with proper clearance must NOT be pushed off the body
# again - that would only make it baggy. This is an explicit per-item decision, not a pipeline stage:
#
#   * the hoodie needs it. It is a ROUND TRIP of UMA's own asset, and the round trip does not preserve the few
#     millimetres of body clearance the original carries, so at 0 mm the worn render showed z-fighting patches
#     of chest skin coming through. Measured: 0 mm -> large patches, 5 mm -> smaller, 10 mm -> smaller again
#     with the back and side clean, and past that it starts to look inflated. Hence
#       -- --clearance 0.010
#   * the shirt does not. It is cut from the body in the master blend and measured at a signed clearance of
#     +0.0015 m median already, so it wants 0 here.
DEFAULT_CLEARANCE = 0.0

# Bones UmaValidateRigStage insists on, by name.
REQUIRED_BONES = ["Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
                  "LeftShoulder", "LeftArm", "RightShoulder", "RightArm",
                  "LeftUpLeg", "RightUpLeg"]

# Nodes in the stock prefab that are NOT bones: the prefab root and the skinned mesh itself.
NON_BONE_NODES = {"MaleHoodie_Skinned", "hoodie_blue"}

log_lines = []


def log(message):
    print(message)
    log_lines.append(message)


def output_path():
    if "--" in sys.argv:
        rest = sys.argv[sys.argv.index("--") + 1:]
        if rest and not rest[0].startswith("-"):
            return rest[0]
    return DEFAULT_OUT


def clearance_arg():
    """Outward clearance in metres, from `--clearance <m>`. Default 0."""
    if "--" not in sys.argv:
        return DEFAULT_CLEARANCE
    rest = sys.argv[sys.argv.index("--") + 1:]
    for index, token in enumerate(rest):
        if token != "--clearance":
            continue
        # A bare `--clearance` used to fall through to DEFAULT_CLEARANCE, i.e. export at 0 mm -
        # the one value this item was measured as wrong at (skin z-fighting through the chest).
        # Silently discarding the flag hides that, so it is an argument error instead.
        if index + 1 >= len(rest):
            raise SystemExit("--clearance needs a value in metres, e.g. '-- --clearance 0.010'; "
                             "got the flag as the last argument")
        try:
            return float(rest[index + 1])
        except ValueError:
            raise SystemExit("--clearance value %r is not a number of metres" % rest[index + 1])
    return DEFAULT_CLEARANCE


def inflate_along_normals(mesh_obj, metres):
    """Push the garment a fixed distance AWAY FROM THE BODY'S VERTICAL AXIS, so it stops clipping the skin.

    WHY CLEARANCE IS NEEDED AT ALL. A worn render showed the chest skin coming through the hoodie in irregular
    patches with jagged edges - two surfaces essentially coincident, i.e. z-fighting, not holes in the mesh.
    The garment's placement is already measured to within 1.3 cm of UMA's own hoodie, and a reconstruction
    cannot be expected to reproduce the few millimetres of body clearance the original asset carries, so the
    clearance has to be made explicit. UMA garments carry it implicitly.

    WHY NOT ALONG THE NORMALS, which is the obvious way. Measured twice and refuted twice:
      * pushing along +normal at 5 mm buried the whole garment inside the body, leaving only slivers at the
        silhouette, and the bounding box SHRANK (1.3414 -> 1.3330 in x) - the opposite of an inflation;
      * so the direction was measured instead of assumed: only 21.1% of vertices have a normal pointing away
        from the mesh centroid, and pushing the other way buried it again.
    The reason is that this is a solidified shell: about half its normals belong to the inner wall, and
    `normals_make_consistent(inside=False)` reports 0 changes, exactly as it did on the shirt.

    A RADIAL offset has none of those problems. It is monotonic, it cannot push a vertex into the body, and its
    magnitude is exactly the number asked for. It is horizontal only, so it does not lift the cloth off the
    tops of the shoulders; that is not where the clipping was.
    """
    if metres <= 0.0:
        log("clearance: none requested, garment left on the body surface")
        return {"metres": 0.0, "moved": 0}

    mesh = mesh_obj.data
    before = mesh_bounds(mesh_obj)

    moved = 0
    for vertex in mesh.vertices:
        radius = math.hypot(vertex.co.x, vertex.co.y)
        if radius < 1e-5:
            continue
        scale = (radius + metres) / radius
        vertex.co.x *= scale
        vertex.co.y *= scale
        moved += 1

    mesh.update()
    bpy.context.view_layer.update()
    after = mesh_bounds(mesh_obj)

    log("clearance: moved %d vertices %.1f mm radially away from the vertical axis" % (moved, metres * 1000.0))
    log("  bounds %s .. %s -> %s .. %s"
        % ([round(v, 4) for v in before[0]], [round(v, 4) for v in before[1]],
           [round(v, 4) for v in after[0]], [round(v, 4) for v in after[1]]))
    return {"metres": metres, "moved": moved, "axis": "vertical radial"}


def only_active(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


# --------------------------------------------------------------------------- axis + rigid solve


def blender_from_uma(uma):
    """Inverse of the measured export map unity = (-bx, +bz, -by)."""
    return Vector((-uma[0], -uma[2], uma[1]))


def uma_from_blender(point):
    """The measured export map unity = (-bx, +bz, -by)."""
    return Vector((-point.x, point.z, -point.y))


def solve_rigid(source, target):
    """Kabsch: the proper rotation + translation taking `source` points onto `target` points."""
    src = np.asarray([[p.x, p.y, p.z] for p in source], dtype=float)
    dst = np.asarray([[p.x, p.y, p.z] for p in target], dtype=float)
    src_mean = src.mean(axis=0)
    dst_mean = dst.mean(axis=0)
    covariance = (src - src_mean).T @ (dst - dst_mean)
    u, _, vt = np.linalg.svd(covariance)
    rotation = vt.T @ u.T
    if np.linalg.det(rotation) < 0:
        vt[2, :] *= -1.0
        rotation = vt.T @ u.T
    translation = dst_mean - rotation @ src_mean

    matrix = Matrix.Identity(4)
    for row in range(3):
        for column in range(3):
            matrix[row][column] = float(rotation[row][column])
        matrix[row][3] = float(translation[row])

    residuals = np.linalg.norm(src @ rotation.T + translation - dst, axis=1)
    stats = {
        "median_m": float(np.median(residuals)),
        "worst_m": float(residuals.max()),
        "mean_m": float(residuals.mean()),
        "implied_scale": float(np.sqrt(np.linalg.det(rotation))),
    }
    return matrix, rotation, translation, stats, residuals


# --------------------------------------------------------------------------- transforms


def bake_mesh_to_world(mesh_obj):
    """Bake the object transform into the vertices and leave the object at identity."""
    before = [mesh_obj.matrix_world @ v.co for v in mesh_obj.data.vertices]
    mesh_world = mesh_obj.matrix_world.copy()

    mesh_obj.parent = None
    mesh_obj.matrix_world = Matrix.Identity(4)
    mesh_obj.data.transform(mesh_world)
    mesh_obj.data.update()
    bpy.context.view_layer.update()

    sampled = range(0, len(mesh_obj.data.vertices), max(1, len(mesh_obj.data.vertices) // 16))
    drift = max((mesh_obj.matrix_world @ mesh_obj.data.vertices[i].co - before[i]).length for i in sampled)
    log("baked mesh transform into vertices: object identity, worst drift %.6f m (scale was %s)"
        % (drift, [round(v, 5) for v in mesh_world.to_scale()]))
    return drift


def bake_armature_to_world(armature):
    """Move the armature's object transform into its BONE data, so the object ends at identity.

    Bone WORLD positions are unchanged, which is the point. `Armature.transform()` respects the bone
    hierarchy; assigning edit_bone.head in a loop double-scales every connected child.
    """
    world = armature.matrix_world.copy()
    before = {bone.name: world @ bone.head_local for bone in armature.data.bones}

    armature.parent = None
    armature.data.transform(world)
    armature.matrix_world = Matrix.Identity(4)
    bpy.context.view_layer.update()

    shift = max((armature.matrix_world @ armature.data.bones[name].head_local - position).length
                for name, position in before.items())
    log("baked armature '%s' transform into bone data: scale was %s, worst bone world shift %.6f m"
        % (armature.name, [round(v, 5) for v in world.to_scale()], shift))
    return shift


def join_armatures(armatures):
    only_active(armatures[0])
    for armature in armatures:
        armature.select_set(True)
    bpy.context.view_layer.objects.active = armatures[0]
    if len(armatures) > 1:
        bpy.ops.object.join()
    survivor = bpy.context.view_layer.objects.active
    log("joined %d armatures into '%s' (%d bones)"
        % (len(armatures), survivor.name, len(survivor.data.bones)))
    return survivor


def fix_armature_modifiers(mesh_obj, armature):
    """After the join, the mesh keeps one modifier per original armature; the dead ones must go, or the
    same vertices get deformed two extra times."""
    removed = []
    for modifier in list(mesh_obj.modifiers):
        if modifier.type == "ARMATURE" and (modifier.object is None or modifier.object.name != armature.name):
            removed.append(modifier.name)
            mesh_obj.modifiers.remove(modifier)

    if not any(m.type == "ARMATURE" for m in mesh_obj.modifiers):
        mesh_obj.modifiers.new(name="Armature", type="ARMATURE")

    for modifier in mesh_obj.modifiers:
        if modifier.type == "ARMATURE":
            modifier.object = armature

    live = [m.name for m in mesh_obj.modifiers if m.type == "ARMATURE" and m.object is not None]
    log("armature modifiers: removed %s, live now %s" % (removed, live))
    return live


# --------------------------------------------------------------------------- skeleton rebuild


def rebuild_skeleton(armature, rest):
    """Mirror the stock prefab's rest pose: one bone per node, at the race's own world position.

    ONLY THE BONES THE SKIN CHAIN NEEDS ARE KEPT. The prefab has 156 nodes, because Unity exported the whole
    face and finger rig alongside the 31 deforming bones, but UMA's own garment meshes carry only the chain -
    the stock MaleHoodie slot has umaBones = 51 and bindPoses = 31. Exporting all 156 is not harmless:
    UMASlotProcessingUtil.CreateSlotData is called with keepAllBones = false, so it rebuilds a reduced bone
    list (BuildNewReducedBonesList) while the mesh's BoneWeight indices still address the original 156-entry
    order. Measured on the 156-bone export, that left the garment's weights CROSSED left-to-right: a vertex
    authored on the body's left (x +0.58) was driven by RightForeArmTwistAdjust, so both sleeves were pulled
    out to |x| 0.78 at y 1.90 instead of folding down to the hands at y 1.09.

    So a bone is kept when it is weighted, or when it is an ancestor of a weighted bone (which is what keeps
    Hips / LowerBack / Spine / Spine1 / Neck / Head / shoulders / arms / UpLegs - the 12 names
    UmaValidateRigStage requires - and the Global / Position wrapper chain above them).
    """
    nodes = rest["nodes"]
    targets = {node["name"]: Vector(node["worldPos"]) for node in nodes}
    parents = {node["name"]: node["parent"] for node in nodes}
    skin_bones = {node["name"] for node in nodes if node["skinBone"]}

    # weighted bones, plus every ancestor of one
    keep = set(skin_bones)
    for name in skin_bones:
        walk = parents.get(name, "")
        while walk and walk not in keep:
            keep.add(walk)
            walk = parents.get(walk, "")

    keep -= NON_BONE_NODES
    dropped = sorted(node["name"] for node in nodes
                     if node["name"] not in keep and node["name"] not in NON_BONE_NODES)
    bone_names = [node["name"] for node in nodes if node["name"] in keep]

    only_active(armature)
    bpy.ops.object.mode_set(mode="EDIT")
    try:
        edit_bones = armature.data.edit_bones

        # 1. unconnect everything first: moving a parent's tail would otherwise drag connected children
        for bone in edit_bones:
            bone.use_connect = False

        existing = {bone.name for bone in edit_bones}
        moved = []
        created = []

        # 2. snap the bones that survived the round trip onto the race's exact positions, translating
        #    head+tail together so the bone's length and roll (its rest orientation) are preserved
        for name in bone_names:
            target = blender_from_uma(targets[name])
            bone = edit_bones.get(name)
            if bone is None:
                continue
            delta = target - bone.head
            bone.head = bone.head + delta
            bone.tail = bone.tail + delta
            if delta.length > 1e-6:
                moved.append((name, round(delta.length, 5)))

        # 3. create the chain nodes Unity's skin dropped (Hips, LowerBack, LeftUpLeg, RightUpLeg, Global,
        #    Position ...) as real bones
        for name in bone_names:
            if name in existing:
                continue
            bone = edit_bones.new(name)
            head = blender_from_uma(targets[name])
            bone.head = head
            bone.tail = head + Vector((0.0, 0.0, 0.05))
            bone.use_connect = False
            created.append(name)

        # 4. remove every bone outside the chain, then re-establish the prefab's parent links and set the
        #    deform flag from Unity's own skin
        for bone in [b for b in edit_bones if b.name not in keep]:
            edit_bones.remove(bone)

        for name in bone_names:
            bone = edit_bones[name]
            parent_name = parents.get(name, "")
            bone.parent = edit_bones.get(parent_name) if parent_name in edit_bones else None
            bone.use_deform = name in skin_bones

        present = {bone.name for bone in edit_bones}
        missing_required = [name for name in REQUIRED_BONES if name not in present]
        roots = sorted(bone.name for bone in edit_bones if bone.parent is None)
    finally:
        bpy.ops.object.mode_set(mode="OBJECT")

    worst_move = max((d for _, d in moved), default=0.0)
    log("rebuilt skeleton: kept %d of %d nodes (%d created, %d snapped, %d outside the skin chain dropped)"
        % (len(present), len(nodes) - len(NON_BONE_NODES), len(created), len(moved), len(dropped)))
    log("  dropped e.g. %s" % dropped[:8])
    log("  worst snap %.5f m, deform bones %d, roots %s" % (worst_move, len(skin_bones), roots))
    log("  required UMA bones present: %d/%d, missing %s"
        % (len(REQUIRED_BONES) - len(missing_required), len(REQUIRED_BONES), missing_required))

    return {
        "bones": len(present),
        "kept_of": len(nodes) - len(NON_BONE_NODES),
        "created_count": len(created),
        "created": created,
        "dropped_count": len(dropped),
        "dropped": dropped,
        "snapped_count": len(moved),
        "worst_snap_m": round(worst_move, 6),
        "deform_bones": len(skin_bones),
        "roots": roots,
        "required_present": len(REQUIRED_BONES) - len(missing_required),
        "required_missing": missing_required,
    }


def mesh_bounds(obj):
    points = [obj.matrix_world @ v.co for v in obj.data.vertices]
    low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    return low, high


# --------------------------------------------------------------------------- export + verify


def export_fbx(armature, mesh_obj, path):
    only_active(mesh_obj)
    armature.select_set(True)
    bpy.context.view_layer.objects.active = armature
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={"ARMATURE", "MESH"},
        global_scale=1.0,
        apply_unit_scale=False,
        apply_scale_options="FBX_SCALE_NONE",
        axis_forward="-Z",
        axis_up="Y",
        use_mesh_modifiers=False,
        add_leaf_bones=False,
        use_armature_deform_only=False,   # 127 of the 158 nodes are non-deforming; they must survive
        bake_anim=False,
        mesh_smooth_type="OFF",
        path_mode="AUTO",
        embed_textures=False,
    )
    return path


def verify_fbx(path, rest, expect_verts, vertex_groups):
    """Cold-read the export into an empty scene and check it against the race rest pose."""
    bpy.ops.wm.read_homefile(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=True)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    report = {"file_bytes": os.path.getsize(path)}
    problems = []

    if len(armatures) != 1:
        problems.append("expected exactly ONE armature, got %d" % len(armatures))
    if not meshes:
        problems.append("no mesh in export")
        report["problems"] = problems
        report["ok"] = False      # this path used to omit "ok", and main() indexes it -> KeyError
        return report

    mesh = max(meshes, key=lambda o: len(o.data.vertices))
    report["mesh_verts"] = len(mesh.data.vertices)
    report["mesh_polys"] = len(mesh.data.polygons)
    report["uv_layers"] = [layer.name for layer in mesh.data.uv_layers]
    report["object_scale"] = [round(v, 6) for v in mesh.matrix_world.to_scale()]

    weighted = 0
    max_influences = 0
    for vertex in mesh.data.vertices:
        count = sum(1 for g in vertex.groups if g.weight > 1e-6)
        if count:
            weighted += 1
        max_influences = max(max_influences, count)
    report["weighted_verts"] = weighted
    report["weight_fraction"] = round(weighted / len(mesh.data.vertices), 6)
    report["max_influences"] = max_influences
    report["vertex_groups"] = len(mesh.vertex_groups)

    if weighted < expect_verts * 0.95:
        problems.append("only %d/%d vertices carry weights" % (weighted, expect_verts))
    if len(mesh.vertex_groups) != vertex_groups:
        problems.append("vertex group count %d != %d" % (len(mesh.vertex_groups), vertex_groups))

    low, high = mesh_bounds(mesh)
    report["bounds_min"] = [round(v, 5) for v in low]
    report["bounds_max"] = [round(v, 5) for v in high]
    report["size"] = [round(v, 5) for v in (high - low)]

    # Every bone must sit where the race puts it, compared in UNITY space through the measured axis map.
    if armatures:
        armature = armatures[0]
        names = {bone.name for bone in armature.data.bones}
        required_missing = [name for name in REQUIRED_BONES if name not in names]
        report["bones"] = len(names)
        report["required_present"] = len(REQUIRED_BONES) - len(required_missing)
        report["required_missing"] = required_missing
        if required_missing:
            problems.append("missing required bones: " + ", ".join(required_missing))

        targets = {node["name"]: Vector(node["worldPos"]) for node in rest["nodes"]}
        errors = []
        for bone in armature.data.bones:
            target = targets.get(bone.name)
            if target is None:
                continue
            world = armature.matrix_world @ bone.head_local
            errors.append(((uma_from_blender(world) - target).length, bone.name))

        if errors:
            errors.sort()
            report["bone_placement"] = {
                "matched": len(errors),
                "median_error_m": round(errors[len(errors) // 2][0], 6),
                "worst_error_m": round(errors[-1][0], 6),
                "worst_bone": errors[-1][1],
                "best_error_m": round(errors[0][0], 6),
            }
            if errors[-1][0] > 0.02:
                problems.append("worst bone is %.4f m from the race rest pose" % errors[-1][0])

    report["problems"] = problems
    report["ok"] = not problems
    return report


# --------------------------------------------------------------------------- main


def main():
    out = output_path()
    clearance = clearance_arg()
    with open(REST_POSE, "r", encoding="utf-8") as handle:
        rest = json.load(handle)
    log("race rest pose: %d nodes, %d skin bones (from %s)"
        % (len(rest["nodes"]), sum(1 for n in rest["nodes"] if n["skinBone"]), os.path.basename(REST_POSE)))

    bpy.ops.wm.open_mainfile(filepath=BLEND)

    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    armatures = [o for o in bpy.context.scene.objects if o.type == "ARMATURE"]
    if len(meshes) != 1:
        raise RuntimeError("expected exactly one mesh in the blend, found %d" % len(meshes))
    if not armatures:
        raise RuntimeError("no armature in the blend")
    mesh_obj = meshes[0]

    vertex_groups = len(mesh_obj.vertex_groups)
    source_verts = len(mesh_obj.data.vertices)
    log("source: mesh '%s' %d verts, %d groups, %d armatures, %d other objects"
        % (mesh_obj.name, source_verts, vertex_groups, len(armatures),
           len(bpy.data.objects) - len(meshes) - len(armatures)))

    # 1. every object to identity
    bake_mesh_to_world(mesh_obj)
    for armature in armatures:
        bake_armature_to_world(armature)

    # 2. one skeleton
    armature = join_armatures(armatures)
    fix_armature_modifiers(mesh_obj, armature)

    # 3. solve where the mesh has to move: bones that exist in both this file and the race rest pose
    targets = {node["name"]: Vector(node["worldPos"]) for node in rest["nodes"]}
    source_points, target_points, used = [], [], []
    for bone in armature.data.bones:
        target = targets.get(bone.name)
        if target is None:
            continue
        source_points.append(armature.matrix_world @ bone.head_local)
        target_points.append(blender_from_uma(target))
        used.append(bone.name)

    if len(used) < 6:
        raise RuntimeError("only %d bones are shared with the race rest pose; cannot solve the placement"
                           % len(used))

    matrix, rotation, translation, stats, _ = solve_rigid(source_points, target_points)
    log("solved mesh placement from %d shared bones: residual median %.4f m, worst %.4f m, "
        "implied scale %.4f" % (len(used), stats["median_m"], stats["worst_m"], stats["implied_scale"]))
    log("  translation = (%.4f, %.4f, %.4f) m" % (translation[0], translation[1], translation[2]))
    log("  rotation    = %s" % np.round(rotation, 3).tolist())

    pre_low, pre_high = mesh_bounds(mesh_obj)
    mesh_obj.data.transform(matrix)
    mesh_obj.data.update()
    bpy.context.view_layer.update()
    post_low, post_high = mesh_bounds(mesh_obj)
    log("mesh moved: centre %s -> %s"
        % ([round((a + b) / 2, 4) for a, b in zip(pre_low, pre_high)],
           [round((a + b) / 2, 4) for a, b in zip(post_low, post_high)]))

    # 3b. YAW THE GARMENT 180 DEGREES ABOUT THE VERTICAL, and this is the fix for the sleeves.
    #
    # The bones can be placed perfectly and the garment still render wrong, because the round trip left the
    # MESH yawed half a turn relative to the skeleton it came with. The Kabsch solve above cannot see that: a
    # hoodie is nearly left-right symmetric, so a left arm bone sits within a few centimetres of the right
    # sleeve's vertices too, and the fit looks healthy at a median residual of 0.0000 m while the pairing is
    # 180 degrees out.
    #
    # MEASURED, the way it was found: sweep all eight axis-sign transforms over this garment's slot vertices
    # against UMA's own stock MaleHoodie slot and take the nearest-neighbour median. Identity gives 0.0708 m;
    # (x,y,z) -> (-x,-y,z) gives 0.0126 m median / 0.0172 p90 / 0.0222 max, and every other combination is
    # ~2.43 m - not close. That transform is a 180 degree rotation about the slot-space vertical, determinant
    # +1, so it is a ROTATION and not a mirror: no geometry is reflected and no normals invert.
    #
    # Slot space is (x, y, z) = (-bx, by, bz) - measured from this export: blender x -0.6737..0.6677 became
    # slot -0.6677..0.6737 while blender y and z passed through unchanged. Undoing that, the correction in
    # BLENDER space is (bx, by, bz) -> (-bx, -by, bz), i.e. a 180 degree turn about Blender's Z, which is up
    # here. Independent check: it moves this garment's slot y span from -0.2145..0.2621 to -0.2621..0.2145,
    # against UMA's -0.2526..0.2095.
    #
    # The BONES are deliberately NOT turned with it. UmaAlignBindPosesStage replaces both the slot's bind
    # poses and its umaBones rest transforms with the race's, so the skeleton in this file only has to satisfy
    # UmaValidateRigStage by name - which is why the cold import below still checks bone positions against the
    # race and expects them to match. What survives into the item is the mesh's vertex positions, and those
    # have to be authored in the race's bind space.
    yaw = Matrix.Rotation(math.pi, 4, "Z")
    mesh_obj.data.transform(yaw)
    mesh_obj.data.update()
    bpy.context.view_layer.update()
    yawed_low, yawed_high = mesh_bounds(mesh_obj)
    log("yawed mesh 180 deg about Z (det +1 rotation): bounds %s .. %s"
        % ([round(v, 4) for v in yawed_low], [round(v, 4) for v in yawed_high]))

    # 4. skeleton mirroring the prefab rest pose
    skeleton = rebuild_skeleton(armature, rest)

    # 5. drop the loose empties, cameras and lights; only the skinned pair should reach the FBX
    keep = {mesh_obj.name, armature.name}
    dropped = []
    for obj in list(bpy.data.objects):
        if obj.name in keep:
            continue
        dropped.append(obj.name)
        bpy.data.objects.remove(obj, do_unlink=True)
    log("dropped %d non-export objects (%d empties + camera/lights)" % (len(dropped), len(dropped)))

    # 6. export + cold verify
    clearance_result = inflate_along_normals(mesh_obj, clearance)
    export_fbx(armature, mesh_obj, out)
    log("exported %s (%d bytes)" % (out, os.path.getsize(out)))

    report = {
        "output": out,
        "source": {"mesh": mesh_obj.name, "verts": source_verts, "vertex_groups": vertex_groups},
        "placement": {
            "shared_bones": len(used),
            "translation": [round(float(v), 5) for v in translation],
            "rotation": [[round(float(v), 4) for v in row] for row in rotation],
            "residual_median_m": round(stats["median_m"], 5),
            "residual_worst_m": round(stats["worst_m"], 5),
            "implied_scale": round(stats["implied_scale"], 5),
            "mesh_centre_before": [round(v, 4) for v in ((pre_low[i] + pre_high[i]) / 2 for i in range(3))],
            "mesh_centre_after": [round(v, 4) for v in ((post_low[i] + post_high[i]) / 2 for i in range(3))],
            "mesh_bounds_after_yaw_min": [round(v, 4) for v in yawed_low],
            "mesh_bounds_after_yaw_max": [round(v, 4) for v in yawed_high],
        },
        "skeleton": skeleton,
        "clearance": clearance_result,
        "verification": verify_fbx(out, rest, source_verts, vertex_groups),
        "log": log_lines,
    }
    with open(REPORT, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)

    verification = report["verification"]
    print("\n===== EXPORT VERIFICATION =====")
    for key in ("mesh_verts", "mesh_polys", "uv_layers", "weighted_verts", "weight_fraction",
                "max_influences", "bones", "required_present", "required_missing",
                "bounds_min", "bounds_max", "size", "bone_placement", "file_bytes", "problems", "ok"):
        print("  %-20s %s" % (key, verification.get(key)))
    print("\nwrote %s" % REPORT)
    if not verification["ok"]:
        raise RuntimeError("export verification failed: %s" % verification["problems"])


try:
    main()
except Exception:
    traceback.print_exc()
    raise
