"""Read the skeleton + weights from an FBX, to establish what a retopo can bind to.

`Master.blend` carries no armature and no vertex groups, so the weights for any retopo have to come from
an FBX that already has them. This reports the skeleton's bone names, whether the mesh is actually
skinned, and whether the pose is at rest - the three things that decide whether a Data Transfer bind will
land correctly.

Usage:
    blender -b --factory-startup --python scripts/blender/inspect_rig_fbx.py -- ^
        --fbx <file.fbx> [--max-bones 40]
"""
import argparse
import sys

import bpy
from mathutils import Matrix


def log(m):
    print("[rig] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="inspect_rig_fbx")
    p.add_argument("--fbx", required=True)
    p.add_argument("--max-bones", type=int, default=40)
    return p.parse_args(args)


def main():
    opts = parse_opts()

    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)

    bpy.ops.import_scene.fbx(filepath=opts.fbx)
    log("imported %s" % opts.fbx)

    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    log("armatures=%d meshes=%d" % (len(arms), len(meshes)))

    for arm in arms:
        bones = [b.name for b in arm.data.bones]
        log("")
        log("ARMATURE '%s'  bones=%d  object_scale=%s"
            % (arm.name, len(bones), tuple(round(v, 6) for v in arm.scale)))

        worst = 0.0
        worst_bone = None
        for pb in arm.pose.bones:
            d = pb.matrix_basis - Matrix.Identity(4)
            mag = max(abs(d[i][j]) for i in range(4) for j in range(4))
            if mag > worst:
                worst, worst_bone = mag, pb.name
        log("  pose at rest: %s   worst |matrix_basis - I| = %.6f (%s)"
            % (worst < 1e-5, worst, worst_bone))

        # Parent chain depth, which is what Unity's Humanoid mapper walks.
        log("  bone names:")
        for i, b in enumerate(bones[: opts.max_bones]):
            bone = arm.data.bones[b]
            depth = 0
            p = bone.parent
            while p is not None:
                depth += 1
                p = p.parent
            log("    %-24s parent=%-24s depth=%d"
                % (b, bone.parent.name if bone.parent else "-", depth))
        if len(bones) > opts.max_bones:
            log("    ... %d more" % (len(bones) - opts.max_bones))

        for me in meshes:
            bound = any(m.type == "ARMATURE" and m.object == arm for m in me.modifiers)
            weighted = sum(1 for v in me.data.vertices
                           if any(g.weight > 0.0 for g in v.groups))
            log("")
            log("  MESH '%s'  verts=%d  vgroups=%d  weighted=%d/%d  armature_modifier=%s"
                % (me.name, len(me.data.vertices), len(me.vertex_groups),
                   weighted, len(me.data.vertices), bound))

    if not arms:
        log("")
        log("NO ARMATURE in this FBX - it cannot be a weight source")
    log("DONE_RIG")


main()
