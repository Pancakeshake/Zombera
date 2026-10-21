"""Put the Unity-exported hoodie onto the FULL UMA race skeleton in Blender, and save a .blend to look at.

WHY THIS RATHER THAN MORE FBX ROUND-TRIPPING
--------------------------------------------
Unity's FBX exporter writes only the DEFORMING bones (SkinnedMeshRenderer.bones). For the hoodie that is 31
bones, so `Hips` is absent entirely (it is non-deforming), and the three orphaned roots - `LowerBack`,
`LeftUpLeg`, `RightUpLeg` - come back from Blender as ARMATURE OBJECT NAMES rather than bones. Joining the
armatures recovers 46 bones but still not those four, and the item pipeline then refuses the rig for
"missing 4 required UMA bones". Rebuilding them inside a round-trip is work we do not need to do:

`artifacts/uma-export/HumanMale.fbx` was exported by `UmaRaceBodyExporter`, which runs
`EnsureSingleSkeletonRoot` and therefore carries the complete 158-bone UMA skeleton in UMA slot space. So
the hoodie is imported and RE-BOUND onto that skeleton by bone name - which is exactly what
`AddGarmentToBody.py` does for a garment FBX, and works because the garment's vertex groups are already
named for the same bones.

Nothing is invented: bones only ever come from the race skeleton, and the garment keeps its own mesh,
weights and UVs.

Outputs, for looking at:
  * a saved .blend with the hoodie rigged on the body
  * front / side / three-quarter renders
  * a printed check of vertex-group vs bone coverage, and a deform test proving the garment follows the rig

Run:
  blender --background --factory-startup --python AgentScripts/hoodie_onto_uma_body.py -- ^
      --body   A:\\Zombera\\artifacts\\uma-export\\HumanMale.fbx ^
      --garment A:\\Zombera\\hoodie-roundtrip\\MaleHoodie_Unity.fbx ^
      --outdir A:\\Zombera\\hoodie-roundtrip
"""

import argparse
import os
import sys

import bpy
from mathutils import Matrix, Vector


def log(message):
    print("[hoodie-body] %s" % message, flush=True)


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="hoodie_onto_uma_body")
    parser.add_argument("--body", required=True)
    parser.add_argument("--garment", required=True)
    parser.add_argument("--outdir", required=True)
    parser.add_argument("--stem", default="Hoodie_on_UmaBody")
    return parser.parse_args(args)


def world_bounds(obj):
    points = [obj.matrix_world @ v.co for v in obj.data.vertices]
    if not points:
        return None
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    return low, high


def describe(label, obj):
    bounds = world_bounds(obj)
    if bounds:
        low, high = bounds
        log("%s %r: verts=%d bounds x %.3f..%.3f y %.3f..%.3f z %.3f..%.3f scale=%s"
            % (label, obj.name, len(obj.data.vertices),
               low[0], high[0], low[1], high[1], low[2], high[2],
               tuple(round(v, 4) for v in obj.matrix_world.to_scale())))
    else:
        log("%s %r: no vertices" % (label, obj.name))


def pick_engine(scene):
    available = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES", "BLENDER_WORKBENCH"):
        if candidate in available:
            scene.render.engine = candidate
            return candidate
    return scene.render.engine


def render_views(prefix, focus_points, width=760, height=980):
    scene = bpy.context.scene
    engine = pick_engine(scene)
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.film_transparent = False

    low = [min(p[i] for p in focus_points) for i in range(3)]
    high = [max(p[i] for p in focus_points) for i in range(3)]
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
    for name, direction in (("front", Vector((0.0, -1.0, 0.05))),
                            ("side", Vector((-1.0, 0.0, 0.05))),
                            ("three_quarter", Vector((-0.85, -0.85, 0.22)))):
        cam.location = centre + direction.normalized() * reach * 1.7
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = "%s-%s.png" % (prefix, name)
        bpy.ops.render.render(write_still=True)
        written.append(scene.render.filepath)
        log("rendered %s" % scene.render.filepath)
    return engine, written


def main():
    opts = parse_opts()
    bpy.ops.wm.read_factory_settings(use_empty=True)

    # ---------------------------------------------------------------- body + its full skeleton
    bpy.ops.import_scene.fbx(filepath=opts.body, automatic_bone_orientation=True)
    body_armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not body_armatures:
        raise SystemExit("no armature in body FBX %s" % opts.body)
    body = max(body_armatures, key=lambda o: len(o.data.bones))
    log("body skeleton %r: %d bones" % (body.name, len(body.data.bones)))
    body_bones = {b.name for b in body.data.bones}

    body_meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    for mesh_obj in body_meshes:
        describe("body mesh", mesh_obj)

    required = ["Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
                "LeftShoulder", "LeftArm", "RightShoulder", "RightArm",
                "LeftUpLeg", "RightUpLeg"]
    missing_required = [b for b in required if b not in body_bones]
    log("required UMA bones present in the body skeleton: %d/%d  missing=%s"
        % (len(required) - len(missing_required), len(required), missing_required or "none"))

    # ---------------------------------------------------------------- garment
    before = {o.name for o in bpy.data.objects}
    bpy.ops.import_scene.fbx(filepath=opts.garment, automatic_bone_orientation=True)
    added = [o for o in bpy.data.objects if o.name not in before]
    garment_meshes = [o for o in added if o.type == "MESH"]
    garment_armatures = [o for o in added if o.type == "ARMATURE"]
    if not garment_meshes:
        raise SystemExit("no mesh in garment FBX %s" % opts.garment)

    log("garment imported: %d mesh, %d armature" % (len(garment_meshes), len(garment_armatures)))
    for mesh_obj in garment_meshes:
        describe("garment mesh", mesh_obj)

    # ---------------------------------------------------------------- rebind by NAME
    # The garment's vertex groups are already named for UMA's bones, so the skinning transfers intact;
    # only the armature the modifier points at has to change.
    for mesh_obj in garment_meshes:
        retargeted = 0
        for modifier in mesh_obj.modifiers:
            if modifier.type == "ARMATURE":
                modifier.object = body
                retargeted += 1
        if retargeted == 0:
            modifier = mesh_obj.modifiers.new(name="Armature", type="ARMATURE")
            modifier.object = body
            retargeted = 1

        # Parent without moving: capture world first, restore after.
        world = mesh_obj.matrix_world.copy()
        mesh_obj.parent = body
        mesh_obj.parent_type = "OBJECT"
        mesh_obj.matrix_parent_inverse = Matrix.Identity(4)
        mesh_obj.matrix_world = world
        log("rebound %r to %r (%d modifier(s))" % (mesh_obj.name, body.name, retargeted))

        groups = [g.name for g in mesh_obj.vertex_groups]
        unmatched = [g for g in groups if g not in body_bones]
        weighted = sum(1 for v in mesh_obj.data.vertices if any(g.weight > 0.0 for g in v.groups))
        log("  vertex groups=%d on the body skeleton=%d unmatched=%d%s  weighted=%d/%d"
            % (len(groups), len(groups) - len(unmatched), len(unmatched),
               (" " + ", ".join(unmatched[:6])) if unmatched else "",
               weighted, len(mesh_obj.data.vertices)))
        if unmatched:
            log("  NOTE unmatched groups simply have no bone of that name; any vertex weighted ONLY to"
                " those would not deform")

    # The garment's own armatures are now unused, and leaving them invites a pose that diverges.
    for armature in garment_armatures:
        bpy.data.objects.remove(armature, do_unlink=True)
    for collection in (bpy.data.meshes, bpy.data.armatures):
        for block in list(collection):
            if block.users == 0:
                collection.remove(block)

    # ---------------------------------------------------------------- does it actually deform?
    bpy.context.view_layer.update()
    trial = garment_meshes[0]
    rest = [trial.matrix_world @ v.co for v in trial.data.vertices]

    moved_max = 0.0
    for bone_name in ("LeftArm", "RightArm", "Spine1"):
        pose_bone = body.pose.bones.get(bone_name)
        if pose_bone is None:
            continue
        original = pose_bone.rotation_quaternion.copy() if pose_bone.rotation_mode == "QUATERNION" else None
        pose_bone.rotation_mode = "XYZ"
        before_rotation = pose_bone.rotation_euler.copy()
        pose_bone.rotation_euler = (0.0, 0.0, 0.5)
        bpy.context.view_layer.update()

        depsgraph = bpy.context.evaluated_depsgraph_get()
        evaluated = trial.evaluated_get(depsgraph)
        data = evaluated.to_mesh()
        moved = [((trial.matrix_world @ v.co) - rest[i]).length for i, v in enumerate(data.vertices)]
        evaluated.to_mesh_clear()
        worst = max(moved) if moved else 0.0
        moved_max = max(moved_max, worst)
        log("deform test: rotating %r 0.5 rad moved the garment by up to %.4f m" % (bone_name, worst))

        pose_bone.rotation_euler = before_rotation
        if original is not None:
            pose_bone.rotation_quaternion = original
        bpy.context.view_layer.update()

    log("VERDICT: garment %s the skeleton"
        % ("FOLLOWS" if moved_max > 0.01 else "does NOT follow - the rebind failed"))

    # ---------------------------------------------------------------- save + render
    os.makedirs(opts.outdir, exist_ok=True)
    blend_path = os.path.join(opts.outdir, opts.stem + ".blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    log("saved %s" % blend_path)

    focus = []
    for mesh_obj in garment_meshes + body_meshes:
        focus.extend([mesh_obj.matrix_world @ v.co for v in mesh_obj.data.vertices])
    render_views(os.path.join(opts.outdir, "renders", opts.stem), focus)
    log("done")


main()
