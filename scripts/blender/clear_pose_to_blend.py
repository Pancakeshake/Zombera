"""Import a rigged FBX and save it as a .blend with every pose cleared, so stage 1 remeshes the REST mesh.

WHY THIS STAGE EXISTS. Quad Remesher is handed the imported mesh and returns its result in the REST pose.
If the input FBX arrives posed - and this project's rigs do, measured at `worst |matrix_basis - I|` of
1.85 on the Nurse and 3.03 on the SWAT - then the remesh is fitted to a POSED silhouette and handed back
in a different pose. Measured on the SWAT: the source measured arm-span/height 0.557 (a run cycle) and the
retopo came back at 1.057 (T-pose). Baking one against the other cannot work.

Clearing the pose first makes both sides the same shape, which is also what the existing pipeline relies
on: `rig_transfer_weights.py` clears the pose before binding (finding 3) because an armature modifier
evaluates pose MINUS rest.

The source FBX is never modified - this writes a separate, cleared .blend to work from.

Usage:
    blender -b --factory-startup --python scripts/blender/clear_pose_to_blend.py -- ^
        --fbx <rigged.fbx> --output <cleared.blend> [--object char1]
"""
import argparse
import sys

import bpy
from mathutils import Matrix, Vector


def log(m):
    print("[clear] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="clear_pose_to_blend")
    p.add_argument("--fbx", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--object", default=None, help="the skinned mesh to keep as the retopo subject")
    return p.parse_args(args)


def world_bounds(obj):
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def main():
    opts = parse_opts()

    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)

    bpy.ops.import_scene.fbx(filepath=opts.fbx)
    log("imported %s" % opts.fbx)

    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if arm is None:
        raise SystemExit("no armature in %s" % opts.fbx)

    target = None
    if opts.object:
        target = bpy.data.objects.get(opts.object)
    if target is None:
        target = next((m for m in meshes if any(
            md.type == "ARMATURE" and md.object == arm for md in m.modifiers)), None)
    if target is None:
        target = meshes[0] if meshes else None

    # Report the pose before clearing, so the change is measured rather than assumed.
    worst_before = 0.0
    worst_name = None
    for pb in arm.pose.bones:
        d = pb.matrix_basis - Matrix.Identity(4)
        mag = max(abs(d[i][j]) for i in range(4) for j in range(4))
        if mag > worst_before:
            worst_before, worst_name = mag, pb.name
    log("pose before: worst |matrix_basis - I| = %.6f (%s)" % (worst_before, worst_name))

    if target is not None:
        lo, hi = world_bounds(target)
        log("mesh '%s' bounds before: X[%.3f..%.3f] Z[%.3f..%.3f]  span/height=%.3f"
            % (target.name, lo.x, hi.x, lo.z, hi.z,
               (hi.x - lo.x) / (hi.z - lo.z) if (hi.z - lo.z) else 0))

    # Detach any animation, then clear every pose bone. Both, because a lingering action re-poses the
    # rig on the next depsgraph evaluation and the mesh would silently go back to being posed.
    if arm.animation_data is not None:
        arm.animation_data.action = None
        arm.animation_data_clear()
        log("cleared armature animation data")
    if target is not None and target.animation_data is not None:
        target.animation_data.action = None
        target.animation_data_clear()

    for pb in arm.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)

    bpy.context.view_layer.update()

    worst_after = 0.0
    worst_after_name = None
    for pb in arm.pose.bones:
        d = pb.matrix_basis - Matrix.Identity(4)
        mag = max(abs(d[i][j]) for i in range(4) for j in range(4))
        if mag > worst_after:
            worst_after, worst_after_name = mag, pb.name
    log("pose after : worst |matrix_basis - I| = %.6f (%s)" % (worst_after, worst_after_name))

    if target is not None:
        lo, hi = world_bounds(target)
        log("mesh '%s' bounds after : X[%.3f..%.3f] Z[%.3f..%.3f]  span/height=%.3f"
            % (target.name, lo.x, hi.x, lo.z, hi.z,
               (hi.x - lo.x) / (hi.z - lo.z) if (hi.z - lo.z) else 0))

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("saved %s" % opts.output)
    log("DONE_CLEAR")


main()
