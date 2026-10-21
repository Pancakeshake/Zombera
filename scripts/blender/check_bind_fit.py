"""Compare the SWAT mesh to the SWAT skeleton, to predict whether the retopo bind will land.

The Nurse's retopo used `Nurse_Zombie.fbx` as its weight source, and that skeleton is fitted to the Nurse
body. The SWAT has its own FBX with its own identically-named 24-bone skeleton. If the SWAT mesh and the
SWAT skeleton disagree in scale or offset, the Data Transfer bind mis-assigns weight to the wrong bones -
the failure mode this project already measured on a skeleton-fit attempt (scale 1.1179 but an anchor
0.15 m high, because the two assets did not share proportions).

So: measure the mesh bounds against the bone landmark heights, and report both in the same units.

Usage:
    blender -b --factory-startup --python scripts/blender/check_bind_fit.py -- --fbx <file.fbx>
"""
import argparse
import sys

import bpy
from mathutils import Vector


def log(m):
    print("[fit] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="check_bind_fit")
    p.add_argument("--fbx", required=True)
    p.add_argument("--label", default="")
    return p.parse_args(args)


def main():
    opts = parse_opts()
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    bpy.ops.import_scene.fbx(filepath=opts.fbx)

    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    mesh = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if arm is None or mesh is None:
        log("missing armature or mesh")
        return

    label = opts.label or opts.fbx

    # World-space mesh bounds.
    pts = [mesh.matrix_world @ Vector(c) for c in mesh.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))

    log("=== %s ===" % label)
    log("mesh '%s'  verts=%d  world bounds  X[%.3f..%.3f]  Y[%.3f..%.3f]  Z[%.3f..%.3f]"
        % (mesh.name, len(mesh.data.vertices), lo.x, hi.x, lo.y, hi.y, lo.z, hi.z))
    log("    extents: X=%.3f  Y=%.3f  Z=%.3f   (Z is height before the importer's axis conversion)"
        % (hi.x - lo.x, hi.y - lo.y, hi.z - lo.z))

    # Bone landmark heights, in the same world space and the same axis convention.
    log("")
    log("bone landmarks (world space, armature '%s' scale=%s):"
        % (arm.name, tuple(round(v, 4) for v in arm.scale)))
    for name in ("Hips", "Spine02", "Spine", "neck", "Head",
                 "LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase",
                 "LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand"):
        b = arm.data.bones.get(name)
        if b is None:
            log("    %-14s <absent>" % name)
            continue
        h = arm.matrix_world @ b.head_local
        t = arm.matrix_world @ b.tail_local
        log("    %-14s head=(%7.3f,%7.3f,%7.3f)  tail=(%7.3f,%7.3f,%7.3f)  len=%.3f"
            % (name, h.x, h.y, h.z, t.x, t.y, t.z, (t - h).length))

    # The decisive ratio: how tall is the mesh versus how tall is the skeleton's foot-to-head span?
    foot = arm.data.bones.get("LeftFoot")
    head = arm.data.bones.get("Head")
    if foot is not None and head is not None:
        fh = (arm.matrix_world @ foot.head_local).z
        hh = (arm.matrix_world @ head.tail_local).z
        skel_h = hh - fh
        mesh_h = hi.z - lo.z
        log("")
        log("skeleton foot->head height = %.3f   mesh height = %.3f   ratio mesh/skeleton = %.4f"
            % (skel_h, mesh_h, mesh_h / skel_h if skel_h else 0))
        log("    ratio ~1.0 means the mesh and its own skeleton agree, so a bind will land")
        log("    a large deviation means the skeleton is NOT fitted to this mesh")
    log("DONE_FIT")


main()
