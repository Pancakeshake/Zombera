"""Put the fitted garments back into the rig's space.

WHY. The fit saves every garment with an identity object matrix while the body and rig carry the UMA scale
(0.01) and the rig's world position. Renders look right because the ARMATURE modifier re-maps the mesh onto
the bones regardless - but anything that measures `matrix_world @ vertex` is then working in the rig's LOCAL
space, where the mesh data is CENTIMETRES.

That is not cosmetic: the boot's shaft pass measured the fitted trousers this way and got x -100..6.6 m, a
41.68 m "trouser radius" and an 80.72 m axis, then pushed 243 boot vertices up to 0.87 m - the boot rendered
as flat blades off the shin.

The body is the pattern to copy: `UMA_Human_Male` is parented to `Hips` with its local mesh in centimetres
and an object matrix equal to the rig's. Setting each garment's parent inverse and basis to identity makes
`matrix_world == rig.matrix_world`, which is the same thing.

    blender --background <in.blend> --python AgentScripts/repair_garment_transforms.py -- <out.blend>
"""
import sys

import bpy
from mathutils import Matrix

SUFFIXES = ("_M", "_F")


def out_path():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if not args:
        raise SystemExit("pass the output .blend after --")
    return args[0]


def main():
    out = out_path()
    fixed, skipped = [], []
    for obj in bpy.data.objects:
        if obj.type != "MESH" or not obj.name.endswith(SUFFIXES):
            continue
        if obj.parent is None or obj.parent.type != "ARMATURE":
            skipped.append(obj.name)
            continue
        before = obj.matrix_world.to_scale().x
        # `obj.matrix_basis.identity()` DOES NOTHING: the property returns a COPY, so the call mutates a
        # temporary. Both have to be ASSIGNED. (Measured: the first version reported no change and the file
        # still loaded with world scale 1.0.)
        obj.matrix_parent_inverse = Matrix.Identity(4)
        obj.matrix_basis = Matrix.Identity(4)
        bpy.context.view_layer.update()
        fixed.append((obj.name, before, obj.matrix_world.to_scale().x, obj.parent.name))

    print("REPAIR fixed=%d skipped=%d" % (len(fixed), len(skipped)))
    for name, before, after, rig in fixed:
        print("REPAIR %-18s scale %.4f -> %.4f   rig=%s" % (name, before, after, rig))
    if skipped:
        print("REPAIR skipped (not parented to an armature): %s" % ", ".join(skipped))

    bpy.ops.wm.save_as_mainfile(filepath=out)
    print("SAVED %s" % out)


main()
