"""Step 2 of the round-trip control: pass the known-good hoodie through the SAME Blender export our own
garments use.

WHY. Every master garment fails and the stock hoodie does not, yet every structural measurement on our
garments is clean. If the Blender export step mangles a garment that is already correct, the hoodie will
break too - and then the fault is the path, not the master's mesh data.

The export settings are copied from scripts/blender/ExportShirtShellToBody.py deliberately: same axis
convention, same scale options, same deform-only flag, same no-animation, so the hoodie is subjected to
exactly what our shirt went through.

Run:
  blender --background --factory-startup --python AgentScripts/roundtrip_hoodie_blender.py -- ^
      --in  A:\\Zombera\\hoodie-roundtrip\\MaleHoodie_Unity.fbx ^
      --out A:\\Zombera\\hoodie-roundtrip\\MaleHoodie_Blender.fbx
"""

import argparse
import os
import sys

import bpy


def log(message):
    print("[hoodie-rt] %s" % message, flush=True)


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="roundtrip_hoodie_blender")
    parser.add_argument("--in", dest="source", required=True)
    parser.add_argument("--out", dest="target", required=True)
    return parser.parse_args(args)


def describe(meshes, armatures):
    for armature in armatures:
        log("armature %r bones=%d" % (armature.name, len(armature.data.bones)))
    for mesh_obj in meshes:
        mesh = mesh_obj.data
        weighted = sum(1 for v in mesh.vertices if any(g.weight > 0.0 for g in v.groups))
        world = [mesh_obj.matrix_world @ v.co for v in mesh.vertices]
        if world:
            low = [min(p[i] for p in world) for i in range(3)]
            high = [max(p[i] for p in world) for i in range(3)]
            size = [round(high[i] - low[i], 4) for i in range(3)]
        else:
            size = None
        log("mesh %r verts=%d polys=%d uv=%s groups=%d weighted=%d/%d size=%s scale=%s"
            % (mesh_obj.name, len(mesh.vertices), len(mesh.polygons),
               [layer.name for layer in mesh.uv_layers], len(mesh_obj.vertex_groups),
               weighted, len(mesh.vertices), size,
               tuple(round(v, 5) for v in mesh_obj.matrix_world.to_scale())))


def main():
    opts = parse_opts()
    if not os.path.exists(opts.source):
        raise SystemExit("input not found: %s" % opts.source)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.source, automatic_bone_orientation=True)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    log("imported %s" % opts.source)
    describe(meshes, armatures)

    if not meshes or not armatures:
        raise SystemExit("expected a mesh and an armature; got %d mesh, %d armature"
                         % (len(meshes), len(armatures)))

    # JOIN THE SPLIT ARMATURES BACK INTO ONE, and this is what makes the round trip meaningful.
    # Unity's FBX export writes only the DEFORMING bones, so the non-deforming spine above the hips is
    # absent and Blender promotes each orphaned root to its own armature - measured here as three:
    # LowerBack (42 bones), LeftUpLeg (2), RightUpLeg (2). Re-exporting that produces a garment whose
    # SkinnedMeshRenderer binds to a 2-bone armature, and UmaValidateRigStage then rejects it for
    # "missing 12 required UMA bones" before any garment question is asked. The docs record the same
    # three-armature condition, and UmaRaceBodyExporter.EnsureSingleSkeletonRoot fixes it there - but it
    # is private to that exporter, so it is replicated here.
    if len(armatures) > 1:
        base = max(armatures, key=lambda o: len(o.data.bones))
        log("joining %d armatures into %r (%d bones)"
            % (len(armatures), base.name, len(base.data.bones)))
        for obj in bpy.context.view_layer.objects:
            obj.select_set(False)
        for armature in armatures:
            armature.hide_viewport = False
            armature.hide_set(False)
            armature.select_set(True)
        base.select_set(True)
        bpy.context.view_layer.objects.active = base
        bpy.ops.object.join()

        # Point every armature modifier at the survivor; the joined bones keep their names, so the
        # mesh's vertex groups still resolve.
        for mesh_obj in meshes:
            for modifier in mesh_obj.modifiers:
                if modifier.type == "ARMATURE":
                    modifier.object = base
        armatures = [base]
        log("armature after join: %r bones=%d" % (base.name, len(base.data.bones)))

    # Select exactly what the garment export selects, so nothing else can leak into the file.
    for obj in bpy.context.view_layer.objects:
        obj.select_set(False)
    for obj in meshes + armatures:
        obj.hide_viewport = False
        obj.hide_set(False)
        obj.hide_select = False
        obj.select_set(True)
    bpy.context.view_layer.objects.active = armatures[0]

    bpy.ops.export_scene.fbx(
        filepath=opts.target,
        use_selection=True,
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
    log("wrote %s (%d bytes)" % (opts.target, os.path.getsize(opts.target)))

    # Cold re-import, so the report describes the FILE rather than the in-memory scene.
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.target, automatic_bone_orientation=True)
    log("--- re-imported output ---")
    describe([o for o in bpy.data.objects if o.type == "MESH"],
             [o for o in bpy.data.objects if o.type == "ARMATURE"])


main()
