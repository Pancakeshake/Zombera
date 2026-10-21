"""Open the Unity-exported hoodie properly in Blender: one armature, fully skinned, posed and rendered.

WHY THE BODY IS NOT IN THIS SCENE
---------------------------------
Rebinding the garment onto the race body's skeleton by NAME looked like it worked - 31/31 vertex groups
matched, every vertex weighted, and the deform test reported movement - but the render showed the hoodie as
a tangled mass beside the head. Name-matching transfers WHICH bone drives a vertex; it does not transfer the
SPACE. The two FBXs arrived with different orientations and different armature rest transforms, so the
garment's vertices were being deformed against a skeleton authored somewhere else.

A garment is only correct when its mesh, its weights and its bone rest positions all describe ONE space.
The hoodie's own armature does exactly that, and it survives the Unity export intact - the only damage is
that the deforming-only bone set splits it into THREE armatures on import. So this joins those three back
into one and binds the mesh to it, and invents nothing.

WHAT IS STILL MISSING, AND WHY IT DOES NOT MATTER HERE
------------------------------------------------------
`Hips`, `LowerBack`, `LeftUpLeg`, `RightUpLeg` are absent, because Unity's FBX exporter writes only the
bones in `SkinnedMeshRenderer.bones` and those are non-deforming (they become armature OBJECT names, not
bones). That matters for UmaValidateRigStage and not at all for looking at the garment: nothing is weighted
to them, so the hoodie deforms fully without them. They would have to be synthesised to make this file
item-pipeline-ready - a separate job from seeing it.

Run:
  blender --background --factory-startup --python AgentScripts/hoodie_view_in_blender.py -- ^
      --garment A:\\Zombera\\hoodie-roundtrip\\MaleHoodie_Unity.fbx ^
      --outdir  A:\\Zombera\\hoodie-roundtrip
"""

import argparse
import os
import sys

import bpy
from mathutils import Matrix, Vector

#: UmaValidateRigStage.RequiredBones - reported so the gap is explicit, not hidden.
REQUIRED = ["Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
            "LeftShoulder", "LeftArm", "RightShoulder", "RightArm",
            "LeftUpLeg", "RightUpLeg"]


def log(message):
    print("[hoodie-view] %s" % message, flush=True)


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="hoodie_view_in_blender")
    parser.add_argument("--garment", required=True)
    parser.add_argument("--outdir", required=True)
    parser.add_argument("--stem", default="Hoodie")
    return parser.parse_args(args)


def pick_engine(scene):
    available = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES", "BLENDER_WORKBENCH"):
        if candidate in available:
            scene.render.engine = candidate
            return candidate
    return scene.render.engine


def render_views(prefix, points, width=760, height=980):
    scene = bpy.context.scene
    engine = pick_engine(scene)
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.film_transparent = False

    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    reach = max(high[i] - low[i] for i in range(3))

    world = bpy.data.worlds.new("bg")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    scene.world = world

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

    os.makedirs(os.path.dirname(prefix), exist_ok=True)
    written = []
    for name, direction in (("front", Vector((0.0, -1.0, 0.0))),
                            ("side", Vector((-1.0, 0.0, 0.0))),
                            ("three_quarter", Vector((-0.85, -0.85, 0.22)))):
        cam.location = centre + direction.normalized() * reach * 1.8
        # UP IS WORLD Z. Blender is Z-up; passing "Y" here made the image's up axis world Y, so a garment
        # standing correctly along Z rendered lying on its side and looked like a broken export.
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Z").to_euler()
        scene.render.filepath = "%s-%s.png" % (prefix, name)
        bpy.ops.render.render(write_still=True)
        written.append(scene.render.filepath)
        log("rendered %s" % scene.render.filepath)
    return engine, written


def main():
    opts = parse_opts()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.garment, automatic_bone_orientation=True)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not meshes or not armatures:
        raise SystemExit("expected mesh + armature; got %d / %d" % (len(meshes), len(armatures)))

    log("imported %s" % opts.garment)
    log("  meshes=%d armatures=%d" % (len(meshes), len(armatures)))
    for armature in armatures:
        log("  armature %r bones=%d" % (armature.name, len(armature.data.bones)))

    # ------------------------------------------------------------------ STAND IT UP
    # The garment's OWN up-axis is its local +Z (its local bounds are z 100.099..178.368 at 0.01 scale,
    # i.e. 0.783 m of hoodie standing along local Z). But its object transform rotates that axis into
    # world, so in world space the hoodie lies over and reads as a broken export when it is not one.
    #
    # Rather than guess a correction, take the garment's actual up axis into world and rotate the whole
    # hierarchy to meet it. Rotating every parentless root by the SAME rotation cannot change the
    # relationship between the mesh and its bones, so the skinning is untouched.
    garment = meshes[0]
    up_world = (garment.matrix_world.to_3x3() @ Vector((0.0, 0.0, 1.0))).normalized()
    log("garment local +Z in world = (%.3f, %.3f, %.3f)" % (up_world.x, up_world.y, up_world.z))
    if (up_world - Vector((0.0, 0.0, 1.0))).length > 1e-3:
        upright = up_world.rotation_difference(Vector((0.0, 0.0, 1.0))).to_matrix().to_4x4()
        for obj in list(bpy.data.objects):
            if obj.parent is None:
                obj.matrix_world = upright @ obj.matrix_world
        bpy.context.view_layer.update()
        log("rotated all parentless roots so the garment stands along world +Z")

    # JOIN the split armatures. Unity writes only deforming bones, so the non-deforming spine above the
    # hips is absent and each orphaned root is promoted to its own armature. Joining restores one rig and
    # PRESERVES every bone's rest transform, which is what keeps the skinning valid.
    if len(armatures) > 1:
        base = max(armatures, key=lambda o: len(o.data.bones))
        for obj in bpy.context.view_layer.objects:
            obj.select_set(False)
        for armature in armatures:
            armature.hide_viewport = False
            armature.hide_set(False)
            armature.select_set(True)
        base.select_set(True)
        bpy.context.view_layer.objects.active = base
        bpy.ops.object.join()
        log("joined %d armatures -> %r (%d bones)"
            % (len(armatures), base.name, len(base.data.bones)))
        armatures = [base]

    # KEEP EXACTLY ONE ARMATURE MODIFIER. The import creates one per split armature (three here), and
    # pointing all of them at the merged armature applies the deformation THREE TIMES OVER. Measured: the
    # deform test reported the garment moving 2.21 m for a 0.6 rad arm rotation, and it rendered as a
    # mangled mass - which I first blamed on the export.
    if len(armatures) == 1:
        for mesh_obj in meshes:
            modifiers = [m for m in mesh_obj.modifiers if m.type == "ARMATURE"]
            for extra in modifiers[1:]:
                mesh_obj.modifiers.remove(extra)
            if modifiers:
                modifiers[0].object = armatures[0]
            if len(modifiers) > 1:
                log("%r: removed %d duplicate armature modifier(s), kept 1"
                    % (mesh_obj.name, len(modifiers) - 1))

    armature = armatures[0]
    bones = {b.name for b in armature.data.bones}

    for mesh_obj in meshes:
        retargeted = 0
        for modifier in mesh_obj.modifiers:
            if modifier.type == "ARMATURE":
                modifier.object = armature
                retargeted += 1
        if retargeted == 0:
            modifier = mesh_obj.modifiers.new(name="Armature", type="ARMATURE")
            modifier.object = armature
            retargeted = 1

        world = mesh_obj.matrix_world.copy()
        mesh_obj.parent = armature
        mesh_obj.parent_type = "OBJECT"
        mesh_obj.matrix_parent_inverse = Matrix.Identity(4)
        mesh_obj.matrix_world = world

        groups = [g.name for g in mesh_obj.vertex_groups]
        unmatched = [g for g in groups if g not in bones]
        weighted = sum(1 for v in mesh_obj.data.vertices if any(g.weight > 0.0 for g in v.groups))
        log("bound %r: modifier(s)=%d groups=%d unmatched=%d weighted=%d/%d uv=%s"
            % (mesh_obj.name, retargeted, len(groups), len(unmatched), weighted,
               len(mesh_obj.data.vertices), [l.name for l in mesh_obj.data.uv_layers]))

    missing = [b for b in REQUIRED if b not in bones]
    log("UMA RequiredBones present %d/%d  missing=%s"
        % (len(REQUIRED) - len(missing), len(REQUIRED), missing or "none"))
    log("  (missing ones are non-deforming, carry no weights, and do not affect how it deforms)")

    # ---------------------------------------------------------------- deform proof
    bpy.context.view_layer.update()
    trial = meshes[0]
    rest = [trial.matrix_world @ v.co for v in trial.data.vertices]
    worst_overall = 0.0
    for bone_name, radians in (("LeftArm", 0.6), ("RightArm", 0.6), ("Spine1", 0.35)):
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
        worst_overall = max(worst_overall, worst)
        log("deform test: %r %.2f rad -> garment moves up to %.4f m" % (bone_name, radians, worst))

        pose_bone.rotation_euler = saved
        bpy.context.view_layer.update()

    log("VERDICT: garment %s the rig"
        % ("FOLLOWS" if worst_overall > 0.01 else "does NOT follow - bind failed"))

    # ---------------------------------------------------------------- save + render
    os.makedirs(opts.outdir, exist_ok=True)
    blend_path = os.path.join(opts.outdir, opts.stem + ".blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    log("saved %s" % blend_path)

    points = []
    for mesh_obj in meshes:
        points.extend([mesh_obj.matrix_world @ v.co for v in mesh_obj.data.vertices])
    render_views(os.path.join(opts.outdir, "renders", opts.stem), points)
    log("done")


main()
