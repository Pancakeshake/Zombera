"""Apply a mesh's modifiers and transforms so it becomes a static, world-space mesh.

WHY. The retopo pipeline's weight transfer expects a plain mesh in world units; its weight source is an FBX
whose armature sits at scale 0.01. A mesh that is still parented to an armature carries a parent-inverse
matrix that cancels that 0.01, so the two agree - but anything that drops the parenting (a decimate pass,
in this case) leaves the mesh 100x away from the armature, and the bind then lands 79.7 m off, which is the
error the pipeline's own fit check caught.

Applying the armature deformation here removes the ambiguity: the result is one static mesh with no parent,
no modifiers, and vertices already in world coordinates, which is the shape everything downstream expects.

Usage:
    blender -b --factory-startup --python scripts/blender/bake_to_static_mesh.py -- ^
        --blend <in.blend> --output <out.blend> [--mesh char1]
"""
import argparse
import sys

import bpy
from mathutils import Vector


def log(m):
    print("[static] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="bake_to_static_mesh")
    p.add_argument("--blend", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--mesh", default=None)
    p.add_argument("--keep-armature", action="store_true",
                   help="leave the armature in the file instead of removing it")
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

    lo, hi = world_bounds(obj)
    log("'%s' before: parent=%s scale=%s modifiers=%s  world Z[%.4f..%.4f]"
        % (obj.name, obj.parent.name if obj.parent else "-",
           tuple(round(v, 5) for v in obj.scale),
           [(m.type, m.name) for m in obj.modifiers] or "none", lo.z, hi.z))

    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

    # Apply modifiers first: this bakes the armature deformation into the vertices, so the mesh no longer
    # depends on a rig to hold its shape.
    for mod in list(obj.modifiers):
        name = mod.name
        try:
            bpy.ops.object.modifier_apply(modifier=name)
            log("  applied modifier '%s'" % name)
        except Exception as exc:  # noqa: BLE001
            log("  modifier '%s' could not be applied (%s); removing it" % (name, type(exc).__name__))
            obj.modifiers.remove(mod)

    # Apply the object transform too, so mesh-local coordinates ARE world coordinates.
    #
    # Order is load-bearing. The mesh's world matrix is PARENT MATRIX x PARENT-INVERSE x LOCAL, and this
    # rig's parent-inverse is what cancels the armature's 0.01 scale. Clearing the parent first throws that
    # cancellation away and leaves the vertices in armature space - measured: world Z went 0.0000..1.6129
    # to 0.0000..161.2872, a clean 100x. So the world matrix is captured while the parenting is intact,
    # re-applied afterwards, and only then baked into the data.
    world = obj.matrix_world.copy()
    parent = obj.parent
    if parent is not None:
        obj.parent = None
        log("  cleared parent (was '%s')" % parent.name)
    obj.matrix_world = world
    bpy.context.view_layer.update()
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    lo2, hi2 = world_bounds(obj)
    log("'%s' after : parent=%s modifiers=%s  world Z[%.4f..%.4f]  (Z must be unchanged)"
        % (obj.name, obj.parent.name if obj.parent else "-",
           [(m.type, m.name) for m in obj.modifiers] or "none", lo2.z, hi2.z))

    if not opts.keep_armature:
        for other in [o for o in bpy.data.objects if o.type == "ARMATURE"]:
            log("  removing armature '%s'" % other.name)
            bpy.data.objects.remove(other, do_unlink=True)

    log("remaining objects: %s" % sorted(o.name for o in bpy.data.objects))
    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("saved %s" % opts.output)
    log("DONE_STATIC")


main()
