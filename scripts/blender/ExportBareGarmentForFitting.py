"""Export a garment as a BARE MESH for the fitted-garment pipeline (no rig at all).

WHY. UmaPrepareMeshSourceStage refuses a rigged input on purpose, and that refusal is the point: binding a
Blender-authored rig to UMA's race skeleton is what produced a non-uniform 1.17x / 0.82x deformation in the
Unity side of this work, because our rig's rest pose is not UMA's. Handing Unity the mesh alone and letting
UmaFitToBody -> UmaTransferWeights -> UmaBuildFittedSlot solve the placement AND the weights against the race
body removes the rig from the equation.

WHAT THE FITTER EXPECTS, read from the code rather than assumed:
  * mesh.vertices in UMA's mesh space - metres, +Z up, origin at the feet (UmaGarmentFit rejects a mesh whose
    height is not along Z, and UmaFitToBody sanity-checks it against the body's own bounds);
  * UV0 present (PrepMeshSource fails without it);
  * no SkinnedMeshRenderer anywhere in the imported hierarchy;
  * a face direction matching UMA's body. docs/uma-content-pipeline.md section 17 measured that a garment
    modelled facing -Y in Blender - which is what this blend is - lands backwards, and that rotating it 180
    about Z puts it right. So the rotation is ON by default here and can be disabled with --no-rotate.

Usage:
  blender -b --factory-startup --python ExportBareGarmentForFitting.py -- ^
      --blend <in.blend> --object Shirt_Shell --output <out.fbx> [--no-rotate] [--report <txt>]
"""
import argparse
import os
import sys

import bpy
from mathutils import Matrix, Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
parser = argparse.ArgumentParser(prog="ExportBareGarmentForFitting")
parser.add_argument("--blend", required=True)
parser.add_argument("--object", required=True)
parser.add_argument("--output", required=True)
parser.add_argument("--no-rotate", action="store_true")
parser.add_argument("--report", default=None)
opts = parser.parse_args(args)

REPORT = opts.report or os.path.splitext(opts.output)[0] + ".report.txt"
lines = []


def say(text):
    lines.append(text)
    print(text, flush=True)
    with open(REPORT, "w", encoding="utf-8") as fh:
        fh.write("\n".join(lines))


bpy.ops.wm.open_mainfile(filepath=opts.blend)
obj = bpy.data.objects.get(opts.object)
if obj is None:
    raise SystemExit("object %r not found" % opts.object)

say("source blend: %s" % opts.blend)
say("object=%s verts=%d polys=%d uv=%s materials=%s"
    % (obj.name, len(obj.data.vertices), len(obj.data.polygons),
       [l.name for l in obj.data.uv_layers], [m.name if m else None for m in obj.data.materials]))

if not obj.data.uv_layers:
    raise SystemExit("refusing: the margin requires UV0 and this mesh has none")

# ---- strip the rig entirely: the fitter refuses a rigged input, and the weights are recomputed in Unity
removed = []
for modifier in list(obj.modifiers):
    removed.append(modifier.type)
    obj.modifiers.remove(modifier)
say("removed modifiers: %s" % removed)

world = obj.matrix_world.copy()
obj.parent = None
obj.matrix_world = world
obj.animation_data_clear()

# ---- bake metres into the vertices, leaving an identity object transform
before_world = [obj.matrix_world @ v.co for v in obj.data.vertices]
mesh_world = obj.matrix_world.copy()
obj.matrix_world = Matrix.Identity(4)
obj.data.transform(mesh_world)
obj.data.update()

drift = max(((obj.matrix_world @ v.co) - before_world[i]).length
            for i, v in enumerate(obj.data.vertices))
say("baked the object transform into the vertices; worst world drift=%.6f m" % drift)

# ---- face UMA's body (section 17: identity is 180 degrees round for a -Y-facing Blender garment)
if not opts.no_rotate:
    obj.data.transform(Matrix.Rotation(3.141592653589793, 4, "Z"))
    obj.data.update()
    say("rotated 180 about Z so the mesh faces the same way as UMA's body")

co = [v.co for v in obj.data.vertices]
say("mesh-local bounds x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
    % (min(c.x for c in co), max(c.x for c in co),
       min(c.y for c in co), max(c.y for c in co),
       min(c.z for c in co), max(c.z for c in co)))
say("  height along Z = %.3f m  (a garment should read 0.5-1.0)" % (max(c.z for c in co) - min(c.z for c in co)))

# ---- reduce the scene to this one mesh and export with NO filter (section 13 trap 1)
for other in list(bpy.data.objects):
    if other is not obj:
        bpy.data.objects.remove(other, do_unlink=True)

# NOTE: iterate bpy.data.objects, not view_layer.objects - after removals the view layer can still hand back
# stale/None entries, and `o.select_set` then dies on None.
for other in bpy.data.objects:
    other.select_set(other is obj)
bpy.context.view_layer.objects.active = obj

os.makedirs(os.path.dirname(os.path.abspath(opts.output)), exist_ok=True)
bpy.ops.export_scene.fbx(
    filepath=opts.output,
    object_types={"MESH"},
    apply_unit_scale=False,
    apply_scale_options="FBX_SCALE_NONE",
    axis_forward="-Z",
    axis_up="Y",
    bake_space_transform=False,   # vertices stay Z-up: the fitter reads mesh.vertices and needs UMA's space
    use_mesh_modifiers=False,
    add_leaf_bones=False,
    bake_anim=False,
    mesh_smooth_type="OFF",
    path_mode="AUTO",
    embed_textures=False,
)
say("wrote %s (%d bytes)" % (opts.output, os.path.getsize(opts.output)))
say("DONE_BARE ok=True")
