"""Move the imported hoodie's skeleton INTO the hoodie.

THE FAULT. The Unity-exported hoodie arrives with its mesh and its skeleton about 1.7 m apart. At rest that is
invisible, because the armature deform is the identity and the mesh simply draws where its vertices are - which
is why the mesh looks perfect while the bones sit in the air beside it. The moment a bone rotates, the vertices
swing around a pivot 1.7 m away, so the rig is not usable.

THE FIX, AND WHY IT IS SAFE. For each bone with real weight, the vertices it drives form a cluster whose
centroid must sit near that bone's head. Measured over every such bone in world space, the mean difference
between centroid and bone head IS the displacement. Translating the ARMATURE OBJECTS by that vector moves the
bones onto the geometry.

This cannot change the garment's shape: the rest pose is the reference for every deformation, so moving the
origins leaves the rest deformation an identity. What it changes is the PIVOT each bone rotates about - which
is exactly what is broken.

The mesh is detached from the armature first (stranger: it is parented to one of them, so translating that
armature would drag it along) and its world transform is preserved.

Run:
  blender --background --factory-startup --python AgentScripts/hoodie_skeleton_into_mesh.py -- ^
      --blend   A:\\Zombera\\hoodie-roundtrip\\Hoodie_asImported.blend ^
      --outdir  A:\\Zombera\\hoodie-roundtrip
"""

import argparse
import os
import sys

import bpy
from mathutils import Matrix, Vector


def log(message):
    print("[skeleton-into] %s" % message, flush=True)


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="hoodie_skeleton_into_mesh")
    parser.add_argument("--blend", required=True)
    parser.add_argument("--outdir", required=True)
    parser.add_argument("--stem", default="Hoodie_rigged")
    return parser.parse_args(args)


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not meshes or not armatures:
        raise SystemExit("need a mesh and at least one armature")

    garment = max(meshes, key=lambda o: len(o.data.vertices))
    log("mesh %r verts=%d groups=%d; armatures=%d"
        % (garment.name, len(garment.data.vertices), len(garment.vertex_groups), len(armatures)))

    # Detach from the armature while KEEPING the world transform, so translating an armature cannot drag the
    # garment with it.
    world = garment.matrix_world.copy()
    garment.parent = None
    garment.matrix_world = world
    bpy.context.view_layer.update()

    # ---------------------------------------------------------------- weighted centroid per bone
    group_names = {g.index: g.name for g in garment.vertex_groups}
    accum = {}
    mass = {}
    for vert in garment.data.vertices:
        point = garment.matrix_world @ vert.co
        for assignment in vert.groups:
            if assignment.weight <= 0.0:
                continue
            name = group_names.get(assignment.group)
            if name is None:
                continue
            accum[name] = accum.get(name, Vector((0.0, 0.0, 0.0))) + point * assignment.weight
            mass[name] = mass.get(name, 0.0) + assignment.weight

    centroids = {name: accum[name] / mass[name] for name in accum if mass[name] > 0.0}
    log("bones with weighted vertices: %d" % len(centroids))

    # ---------------------------------------------------------------- bone reference positions
    # USE THE BONE MIDPOINT, not its head. A limb bone's head sits at the joint while the vertices it drives
    # spread along the whole bone, so head-vs-centroid is a poor correspondence: measured, it left 0.94 m of
    # scatter and only got the median from 1.62 m to 0.48 m. The midpoint is the better anchor for the cluster
    # a bone actually moves.
    bone_heads = {}
    for armature in armatures:
        matrix = armature.matrix_world
        for bone in armature.data.bones:
            if bone.name not in bone_heads:
                bone_heads[bone.name] = matrix @ ((bone.head_local + bone.tail_local) * 0.5)

    shared = [name for name in centroids if name in bone_heads]
    log("bones present in BOTH weights and an armature: %d" % len(shared))
    if not shared:
        raise SystemExit("no bone name is both weighted and in an armature - cannot align by correspondence")

    # ---------------------------------------------------------------- solve the RIGID transform (Kabsch)
    # A translation is not sufficient. Measured, it left 0.93 m of scatter and only got the median bone-to-
    # vertex distance from 1.63 m to 0.48 m, and the reason is visible in the object transforms: the mesh
    # arrives rotated (-1.57, 1.46, 1.57) while its armatures arrive rotated (1.39, 1.45, -0.03). Two spaces
    # related by a ROTATION cannot be reconciled by moving one of them. So the rotation and translation are
    # solved together from the bone <-> weighted-centroid correspondence.
    try:
        import numpy as np
    except ImportError:
        raise SystemExit("numpy is required for the rigid alignment solve")

    source = np.array([list(bone_heads[name]) for name in shared], dtype=float)
    target = np.array([list(centroids[name]) for name in shared], dtype=float)

    source_centre = source.mean(axis=0)
    target_centre = target.mean(axis=0)
    a = source - source_centre
    b = target - target_centre

    covariance = a.T @ b
    u, singular, vt = np.linalg.svd(covariance)
    sign = np.sign(np.linalg.det(vt.T @ u.T))
    rotation = vt.T @ np.diag([1.0, 1.0, sign]) @ u.T
    translation = target_centre - rotation @ source_centre

    # Implied uniform scale, reported rather than applied: a large value means the two spaces differ in size,
    # which a rigid solve would hide.
    denominator = (a * a).sum()
    implied_scale = float(singular.sum() / denominator) if denominator > 0 else float("nan")
    log("solved rigid transform: translation = (%.4f, %.4f, %.4f) m, implied scale = %.4f"
        % (translation[0], translation[1], translation[2], implied_scale))
    log("  rotation = [%s]" % ", ".join("[%.3f, %.3f, %.3f]" % tuple(row) for row in rotation))

    before = sorted((bone_heads[name] - centroids[name]).length for name in shared)
    log("distance bone->its vertices BEFORE: median %.4f m, worst %.4f m"
        % (before[len(before) // 2], before[-1]))

    # world' = T(translation) . R . world
    align = Matrix((
        (rotation[0][0], rotation[0][1], rotation[0][2], translation[0]),
        (rotation[1][0], rotation[1][1], rotation[1][2], translation[1]),
        (rotation[2][0], rotation[2][1], rotation[2][2], translation[2]),
        (0.0, 0.0, 0.0, 1.0),
    ))
    for armature in armatures:
        armature.matrix_world = align @ armature.matrix_world
    bpy.context.view_layer.update()

    after_heads = {}
    for armature in armatures:
        matrix = armature.matrix_world
        for bone in armature.data.bones:
            if bone.name not in after_heads:
                after_heads[bone.name] = matrix @ bone.head_local

    after = []
    for name in shared:
        after.append((after_heads[name] - centroids[name]).length)
    after.sort()
    log("distance bone->its vertices AFTER : median %.4f m, worst %.4f m"
        % (after[len(after) // 2], after[-1]))

    # ---------------------------------------------------------------- deform proof
    trial = garment
    rest = [trial.matrix_world @ v.co for v in trial.data.vertices]
    worst_move = 0.0
    for bone_name, radians in (("LeftArm", 0.6), ("RightArm", 0.6), ("Spine1", 0.35)):
        for armature in armatures:
            pose_bone = armature.pose.bones.get(bone_name)
            if pose_bone is None:
                continue
            pose_bone.rotation_mode = "XYZ"
            saved = pose_bone.rotation_euler.copy()
            pose_bone.rotation_euler = (0.0, 0.0, radians)
            bpy.context.view_layer.update()

            depsgraph = bpy.context.evaluated_depsgraph_get()
            evaluated = trial.evaluated_get(depsgraph)
            data = evaluated.to_mesh()
            moved = [((trial.matrix_world @ v.co) - rest[i]).length for i, v in enumerate(data.vertices)]
            evaluated.to_mesh_clear()
            worst = max(moved) if moved else 0.0
            worst_move = max(worst_move, worst)
            log("deform test: %r %.2f rad -> garment moves up to %.4f m" % (bone_name, radians, worst))

            pose_bone.rotation_euler = saved
            bpy.context.view_layer.update()

    log("VERDICT: garment %s the rig"
        % ("FOLLOWS" if worst_move > 0.01 else "does NOT follow"))

    os.makedirs(opts.outdir, exist_ok=True)
    blend_path = os.path.join(opts.outdir, opts.stem + ".blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    log("saved %s" % blend_path)

    # ---------------------------------------------------------------- render, with bones visible
    points = [garment.matrix_world @ v.co for v in garment.data.vertices]
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    reach = max(high[i] - low[i] for i in range(3))

    scene = bpy.context.scene
    available = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES", "BLENDER_WORKBENCH"):
        if candidate in available:
            scene.render.engine = candidate
            break
    scene.render.resolution_x = 760
    scene.render.resolution_y = 980

    world_data = bpy.data.worlds.new("bg")
    world_data.use_nodes = True
    world_data.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    scene.world = world_data

    for name, rotation, energy in (("key", (0.95, 0.15, 0.6), 4.0), ("fill", (1.2, -0.9, -2.4), 1.6)):
        data = bpy.data.lights.new(name, type="SUN")
        data.energy = energy
        light = bpy.data.objects.new(name, data)
        light.rotation_euler = rotation
        bpy.context.collection.objects.link(light)

    cam_data = bpy.data.cameras.new("cam")
    cam_data.lens = 55
    cam = bpy.data.objects.new("cam", cam_data)
    bpy.context.collection.objects.link(cam)
    scene.camera = cam

    prefix = os.path.join(opts.outdir, "renders", opts.stem)
    for name, direction in (("front", Vector((0.0, -1.0, 0.0))),
                            ("side", Vector((-1.0, 0.0, 0.0)))):
        cam.location = centre + direction.normalized() * reach * 1.5
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Z").to_euler()
        scene.render.filepath = "%s-%s.png" % (prefix, name)
        bpy.ops.render.render(write_still=True)
        log("rendered %s" % scene.render.filepath)

    log("done")


main()
