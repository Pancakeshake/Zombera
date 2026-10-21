"""Isolate one mesh into a clean .blend with no rig relationship, for remeshing.

WHY. Quad Remesher returned rc=0 in 0.2 s and produced no output when pointed at the body, while it works
on the plain garment meshes. The difference the export log shows is the rig: the body is armature-parented
and exports with a pose (`(bpy.data.armatures['Hips'], 'POSE')`). This strips that relationship ON A COPY so
the engine sees plain geometry and nothing else.

WHAT IT REMOVES, and why each one could matter to the engine:
    * the parent armature relationship - the mesh was exported as a skinned, posed object
    * Armature modifiers             - they deform the exported shape
    * vertex groups                 - 102 of them; irrelevant to topology, noise to the exporter
    * shape keys                    - a remesher cannot express them, and they pin the base mesh

The source file is only ever READ. Everything is written to a new blend.
"""
import os
import sys

import bpy
from mathutils import Matrix

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 3:
    raise SystemExit("usage: ... -- <src.blend> <obj> <out.blend>")

src, obj_name, out = args[0], args[1], args[2]

bpy.ops.wm.open_mainfile(filepath=src)

obj = bpy.data.objects.get(obj_name)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh %r in %s" % (obj_name, src))

print("CLEAN in  verts=%d polys=%d parent=%s groups=%d modifiers=%d shapekeys=%s"
      % (len(obj.data.vertices), len(obj.data.polygons),
         obj.parent.name if obj.parent else "none",
         len(obj.vertex_groups), len(obj.modifiers),
         len(obj.data.shape_keys.key_blocks) if obj.data.shape_keys else 0))

# Keep the world transform before detaching, or the mesh moves when the parent goes.
world = obj.matrix_world.copy()

# BAKE THE MODIFIER STACK BY EVALUATION, NOT BY modifier_apply.
#
# The arm pose lives in the ARMATURE and the armature modifier is what carries it into the mesh. Two ways to
# bake it both failed here, so this records why:
#   * clearing the stack           - silently reverts to the rest A-pose (44.47 deg)
#   * bpy.ops.object.modifier_apply - silently does NOTHING. The operator returns {'CANCELLED'} rather than
#                                    raising when it cannot run, so a try/except RuntimeError around it
#                                    never fires and the run LOOKS successful. Measured: the isolated posed
#                                    body came back byte-identical to the unposed one, x span 1.560 in both.
# new_from_object on the EVALUATED object is the reliable route - it asks the dependency graph for the
# finished result, so whatever the modifier stack produces is what gets baked.
depsgraph = bpy.context.evaluated_depsgraph_get()
evaluated = obj.evaluated_get(depsgraph)
baked = bpy.data.meshes.new_from_object(evaluated)
if baked is None or len(baked.vertices) == 0:
    raise SystemExit("baking the modifier stack produced an empty mesh")

print("CLEAN baked verts=%d polys=%d (from verts=%d polys=%d)"
      % (len(baked.vertices), len(baked.polygons),
         len(obj.data.vertices), len(obj.data.polygons)))
baked.name = obj.data.name + "_baked"
obj.data = baked

obj.parent = None
obj.matrix_world = world

obj.modifiers.clear()
obj.vertex_groups.clear()
if obj.data.shape_keys:
    obj.shape_key_clear()

# Keep ONLY this object. Any other object in the file - armatures especially - is a chance for the
# exporter to include something the remesher did not ask for.
keep = obj.name
for other in list(bpy.data.objects):
    if other.name != keep:
        bpy.data.objects.remove(other, do_unlink=True)

for arm in list(bpy.data.armatures):
    bpy.data.armatures.remove(arm)

# Drop the object out of any collection whose parent chain no longer exists, then link to the scene root.
scene = bpy.context.scene
if obj.name not in scene.collection.objects:
    scene.collection.objects.link(obj)
for coll in list(obj.users_collection):
    if coll != scene.collection:
        coll.objects.unlink(obj)

bpy.context.view_layer.update()

print("CLEAN out verts=%d polys=%d parent=%s groups=%d modifiers=%d objects=%d"
      % (len(obj.data.vertices), len(obj.data.polygons),
         obj.parent.name if obj.parent else "none",
         len(obj.vertex_groups), len(obj.modifiers), len(bpy.data.objects)))

os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=out)
print("SAVED", out)
print("DONE_CLEAN")
