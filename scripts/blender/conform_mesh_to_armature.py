"""Put a mesh into its armature's local space so the armature modifier deforms it 1:1.

THE PROBLEM THIS FIXES. A mesh imported from FBX and parented to an armature carries a parent-inverse
matrix that cancels the armature's object scale. This project's rigs import at scale 0.01, so the inverse
contributes a 100x factor - and the modifier evaluates bone matrices in ARMATURE space while the mesh
vertices sit in their own. Anything that breaks the parenting (a decimate pass, an unwrap, a re-bake)
drops that cancellation, and the bind then lands about 100x off. Measured: `still 79.736 apart after
fitting`, from a mesh that had been correct before decimation.

The fix is to make the two spaces the same by scaling the MESH DATA by the armature's scale, then clearing
the parenting and binding directly. The object transform is applied too, so world position is unchanged -
only the space the vertices are expressed in.

Usage:
    blender -b --factory-startup --python scripts/blender/conform_mesh_to_armature.py -- ^
        --blend <in.blend> --output <out.blend> [--mesh char1] [--armature <name>]
"""
import argparse
import sys

import bpy
from mathutils import Matrix, Vector


def log(m):
    print("[conform] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="conform_mesh_to_armature")
    p.add_argument("--blend", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--mesh", default=None)
    p.add_argument("--armature", default=None)
    p.add_argument("--bind", action="store_true",
                   help="also add the armature modifier and parent, replacing any existing binding")
    return p.parse_args(args)


def world_bounds(obj):
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    obj = bpy.data.objects.get(opts.mesh) if opts.mesh else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh")

    arm = bpy.data.objects.get(opts.armature) if opts.armature else None
    if arm is None:
        arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if arm is None:
        raise SystemExit("no armature")

    lo0, hi0 = world_bounds(obj)
    log("mesh '%s' obj.scale=%s parent=%s  world Z[%.4f..%.4f]"
        % (obj.name, tuple(round(v, 5) for v in obj.scale),
           obj.parent.name if obj.parent else "-", lo0.z, hi0.z))
    log("armature '%s' obj.scale=%s" % (arm.name, tuple(round(v, 5) for v in arm.scale)))

    # What the armature's scale is, as a matrix, in the mesh's own frame.
    arm_scale = Matrix.Diagonal(arm.matrix_world.to_scale().to_4d())
    log("armature scale matrix diag=%s" % (tuple(round(arm_scale[i][i], 5) for i in range(3)),))

    # Bake object + parent transforms into the mesh data, so the vertices are in world units.
    mw = obj.matrix_world.copy()
    obj.data.transform(mw)
    if obj.parent is not None:
        obj.parent = None
    obj.matrix_world = Matrix.Identity(4)
    obj.data.update()
    lo1, hi1 = world_bounds(obj)
    log("after applying object transform: world Z[%.4f..%.4f]  (unchanged means the bake was clean)"
        % (lo1.z, hi1.z))

    # Now express the vertices in ARMATURE space: divide out the armature's world scale.
    inv = Matrix.Diagonal(Vector((1.0 / arm_scale[0][0], 1.0 / arm_scale[1][1],
                                  1.0 / arm_scale[2][2])).to_4d())
    obj.data.transform(inv)
    obj.data.update()
    log("after dividing out armature scale: local bounds Z[%.4f..%.4f]"
        % (min(v.co.z for v in obj.data.vertices), max(v.co.z for v in obj.data.vertices)))

    if opts.bind:
        for m in list(obj.modifiers):
            if m.type == "ARMATURE":
                obj.modifiers.remove(m)
        obj.parent = arm
        obj.matrix_parent_inverse = arm.matrix_world.inverted()
        mod = obj.modifiers.new("Armature", "ARMATURE")
        mod.object = arm
        # Force the bind to be evaluated rather than trusting the assignments above.
        bpy.context.view_layer.update()
        lo2, hi2 = world_bounds(obj)
        log("bound: modifier=%s parent=%s  world Z[%.4f..%.4f]"
            % (mod.object.name if mod.object else "-",
               obj.parent.name if obj.parent else "-", lo2.z, hi2.z))

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("saved %s" % opts.output)
    log("DONE_CONFORM")


main()
