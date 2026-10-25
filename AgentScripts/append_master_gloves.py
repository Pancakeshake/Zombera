"""Carry the MASTER's fitted glove pair into a build, instead of re-fitting a source.

WHY. The master's `Swat_Gloves_M` (953 verts) sits 6.1 mm off the hand; the pipeline's current fit of
the 522-vertex source sits 15.6 mm off, because the registry carries a frozen `glove_xform` tuned for a
different glove and the conform pass only pushes cloth OUT, never pulls it in. So the pair that looks
right is an older FIT RESULT, not a source - and re-appending the source changes nothing (the build's
source and the master's are the same mesh, same UV hash).

WHAT THIS DOES, in a COPY so build169 stays intact:
  1. delete the glove SOURCE from the copy (it is unusable for this item - see above);
  2. append `Swat_Gloves_M` from the master;
  3. repoint its armature modifier at THIS file's `Hips` and remove the duplicate armature the append
     drags in (an appended object otherwise binds to `Hips.001`, which nothing poses);
  4. parent it exactly like the other fitted garments, preserving its world matrix;
  5. move it into the `Swat_M` collection;
  6. save as build174.blend.

    blender --background <build>.blend --python AgentScripts/append_master_gloves.py -- <out.blend>
"""
import os
import sys

import bpy

MASTER = r"C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend"
OBJECT = "Swat_Gloves_M"
SOURCE_TO_DROP = "Swat_Gloves"
RIG = "Hips"
COLLECTION = "Swat_M"
REFERENCE = "Swat Pants_M"      # an existing fitted garment: its parenting is the pattern to copy


def out_path():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if not args:
        raise SystemExit("pass the output .blend after --")
    return args[0]


def drop(name):
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("drop: %s already absent" % name)
        return
    mesh = obj.data
    bpy.data.objects.remove(obj, do_unlink=True)
    if mesh is not None and mesh.users == 0:
        bpy.data.meshes.remove(mesh)
    print("dropped %s" % name)


def append_object():
    directory = os.path.join(os.path.dirname(MASTER), "")
    with bpy.data.libraries.load(MASTER, link=False) as (src, dst):
        dst.objects = [OBJECT] if OBJECT in src.objects else []
    if not dst.objects:
        raise SystemExit("%s not found in the master" % OBJECT)
    obj = dst.objects[0]
    print("appended %s (%d verts)" % (obj.name, len(obj.data.vertices)))
    return obj


def main():
    out = out_path()
    drop(SOURCE_TO_DROP)

    rig = bpy.data.objects.get(RIG)
    if rig is None:
        raise SystemExit("no rig %r in this file" % RIG)

    preexisting_armatures = {o.name for o in bpy.data.objects if o.type == "ARMATURE"}
    print("armatures before append: %s" % ", ".join(sorted(preexisting_armatures)))

    obj = append_object()

    # The append pulls its own armature in as Hips.001; bind to THIS file's rig and delete ONLY the armature
    # the append created. Matching by name prefix was wrong: it also caught `Hips_Female`, the female avatar's
    # real rig, and deleting that unbinds every female garment in the file.
    for modifier in obj.modifiers:
        if modifier.type == "ARMATURE":
            modifier.object = rig
    for candidate in list(bpy.data.objects):
        if candidate.type == "ARMATURE" and candidate.name not in preexisting_armatures:
            data = candidate.data
            print("removing armature brought in by the append: %s" % candidate.name)
            bpy.data.objects.remove(candidate, do_unlink=True)
            if data.users == 0:
                bpy.data.armatures.remove(data)

    # Parent like the other fitted garments, keeping the world transform the master placed.
    #
    # THE TRANSFORM HAS TO BE READ FROM `matrix_local`, NOT `matrix_world`. Immediately after
    # `libraries.load` the appended object's `matrix_world` is still IDENTITY - the depsgraph has not evaluated
    # it - while `matrix_local` already holds the real one (0.01 scale, sitting at the body). Reading the world
    # matrix there re-parented a 100x glove at the origin: measured 17 m tall, 1,000 mm from the hand.
    world = obj.matrix_local.copy()
    obj.parent = rig
    obj.parent_type = "OBJECT"
    obj.parent_bone = ""
    obj.matrix_parent_inverse = rig.matrix_world.inverted()
    obj.matrix_world = world

    collection = bpy.data.collections.get(COLLECTION)
    if collection is None:
        raise SystemExit("no collection %r" % COLLECTION)
    for coll in list(obj.users_collection):
        coll.objects.unlink(obj)
    collection.objects.link(obj)

    bpy.context.view_layer.update()
    bpy.ops.wm.save_as_mainfile(filepath=out)
    print("SAVED %s" % out)
    print("RESULT %s verts=%d parent=%s modifiers=%s collection=%s"
          % (obj.name, len(obj.data.vertices), obj.parent.name if obj.parent else None,
             [(m.type, getattr(m.object, "name", None)) for m in obj.modifiers],
             [c.name for c in obj.users_collection]))


main()
