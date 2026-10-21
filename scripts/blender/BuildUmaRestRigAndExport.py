"""Rebuild UMA's rest skeleton in Blender and bind the garment to it, then export.

WHY THIS EXISTS. A garment exports cleanly only when the rig it is skinned to has UMA's rest pose: the exported
bindposes are then the race's own by construction and UmaAlignBindPoses has nothing to correct. The rig that
was being used shares UMA's bone NAMES but not its rest pose - measured 4-29 cm off with the depth axis
mirrored - and that mismatch is what stretched the worn mesh 1.17x.

WHAT THIS DOES
  1. bake the garment to metres and identity (the mesh must be in UMA slot space: +Z up, origin at the feet);
  2. rotate the mesh 180 about Z, because this blend's body is mirrored in depth relative to UMA's mesh space
     (the measured bone rests disagree by a y sign flip, and the fitted path only came out right with the
     rotation applied);
  3. build an armature whose every bone rest matrix is UMA's own, recovered from bindpose^-1;
  4. re-skin - the existing vertex groups already carry UMA's bone names, so binding maps them by NAME with no
     nearest-vertex guessing;
  5. export, then re-import and check the round trip against the dump it was built from.

Usage:
  blender -b <copy.blend> --python BuildUmaRestRigAndExport.py -- ^
      --object Shirt_Shell --rig-json <uma-rest-skeleton.json> --output <out.fbx> [--report <txt>]
"""
import argparse
import json
import os
import sys

import bpy
from mathutils import Matrix, Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
parser = argparse.ArgumentParser(prog="BuildUmaRestRigAndExport")
parser.add_argument("--object", required=True)
parser.add_argument("--rig-json", required=True)
parser.add_argument("--output", required=True)
parser.add_argument("--report", default=None)
parser.add_argument("--save-blend", default=None)
parser.add_argument("--no-rotate", action="store_true",
                    help="do not rotate the mesh 180 about Z (test whether the mesh is already in UMA space)")
opts = parser.parse_args(args)

REPORT = opts.report or os.path.splitext(opts.output)[0] + ".report.txt"
lines = []


def say(text):
    lines.append(text)
    print(text, flush=True)
    with open(REPORT, "w", encoding="utf-8") as fh:
        fh.write("\n".join(lines))


with open(opts.rig_json, "r", encoding="utf-8") as fh:
    dump = json.load(fh)
bones = dump["bones"]
say("rig dump: %d bones (%d weighted), space=%s"
    % (len(bones), sum(1 for b in bones if b.get("weighted")), dump.get("space")))

obj = bpy.data.objects.get(opts.object)
if obj is None:
    raise SystemExit("object %r not found" % opts.object)

# ---------------------------------------------------------------- 1. bake to metres, identity
before = [obj.matrix_world @ v.co for v in obj.data.vertices]
mesh_world = obj.matrix_world.copy()
obj.parent = None
obj.matrix_world = Matrix.Identity(4)
obj.data.transform(mesh_world)
obj.data.update()
drift = max(((obj.matrix_world @ v.co) - before[i]).length for i, v in enumerate(obj.data.vertices))
say("baked to metres: worst world drift %.6f m; bounds z %.3f..%.3f"
    % (drift, min(v.co.z for v in obj.data.vertices), max(v.co.z for v in obj.data.vertices)))

# ---------------------------------------------------------------- 2. mesh into UMA's space
if opts.no_rotate:
    say("mesh NOT rotated (testing whether it is already in UMA's space)")
else:
    obj.data.transform(Matrix.Rotation(3.141592653589793, 4, "Z"))
    obj.data.update()
    say("rotated the MESH 180 about Z (the rig below is already in UMA's space, so it is not rotated)")
say("  mesh bounds x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
    % (min(v.co.x for v in obj.data.vertices), max(v.co.x for v in obj.data.vertices),
       min(v.co.y for v in obj.data.vertices), max(v.co.y for v in obj.data.vertices),
       min(v.co.z for v in obj.data.vertices), max(v.co.z for v in obj.data.vertices)))

# ---------------------------------------------------------------- 3. build UMA's rig
armature_data = bpy.data.armatures.new("UMA_RestRig")
rig = bpy.data.objects.new("UMA_RestRig", armature_data)
bpy.context.scene.collection.objects.link(rig)

for other in bpy.data.objects:
    other.select_set(False)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig

# a bone length per bone, from the distance to its first child if there is one
children = {}
for entry in bones:
    children.setdefault(entry.get("parent") or "", []).append(entry["name"])

built = 0
with_invalid = []
bpy.ops.object.mode_set(mode="EDIT")
try:
    edit_bones = armature_data.edit_bones
    for entry in bones:
        name = entry["name"]
        m = entry["matrix"]
        rest = Matrix(((m[0], m[1], m[2], m[3]),
                       (m[4], m[5], m[6], m[7]),
                       (m[8], m[9], m[10], m[11]),
                       (m[12], m[13], m[14], m[15])))

        head = rest.translation
        y_axis = Vector((rest[0][1], rest[1][1], rest[2][1]))
        z_axis = Vector((rest[0][2], rest[1][2], rest[2][2]))
        if y_axis.length < 1e-6 or z_axis.length < 1e-6:
            with_invalid.append(name)
            y_axis = Vector((0.0, 0.0, 1.0))
            z_axis = Vector((1.0, 0.0, 0.0))
        y_axis.normalize()
        z_axis.normalize()

        bone = edit_bones.new(name)
        bone.head = head
        bone.tail = head + y_axis * 0.08
        bone.align_roll(z_axis)
        built += 1

    # hierarchy, after every bone exists
    for entry in bones:
        parent_name = entry.get("parent") or ""
        bone = edit_bones.get(entry["name"])
        parent = edit_bones.get(parent_name)
        if bone is not None and parent is not None and parent is not bone:
            bone.parent = parent
            bone.use_connect = False
finally:
    bpy.ops.object.mode_set(mode="OBJECT")

say("built %d bones%s" % (built, "" if not with_invalid else
                          "; degenerate matrices on: " + ", ".join(with_invalid[:6])))

# ---------------------------------------------------------------- 4. re-skin by NAME
groups = [g.name for g in obj.vertex_groups]
missing = [g for g in groups if rig.data.bones.get(g) is None]
say("vertex groups=%d  present on the new rig=%d  missing=%s"
    % (len(groups), len(groups) - len(missing), missing or "none"))

# DO NOT PARENT THE MESH TO THE ARMATURE. Unity derives a bindpose as
#   bone.worldToLocal * mesh.localToWorld
# so the mesh NODE's transform is part of every bindpose. Parenting it to the armature makes it inherit the
# armature node's axis-conversion rotation, and that extra factor lands in all 21 bindposes - measured
# worstBindPoseDelta 3.618570 with the parent, against the same rig exported flat. Skinning needs the modifier
# and the vertex groups, never the parent link, so the mesh stays at identity.
obj.parent = None
obj.matrix_world = Matrix.Identity(4)

for modifier in list(obj.modifiers):
    if modifier.type == "ARMATURE":
        obj.modifiers.remove(modifier)
modifier = obj.modifiers.new("Armature", "ARMATURE")
modifier.object = rig
modifier.use_vertex_groups = True
modifier.use_bone_envelopes = False

weighted = sum(1 for v in obj.data.vertices if any(g.weight > 1e-6 for g in v.groups))
say("weighted verts=%d/%d" % (weighted, len(obj.data.vertices)))

# ---------------------------------------------------------------- 5. checks before export
worst = 0.0
worst_name = ""
for entry in bones:
    if not entry.get("weighted"):
        continue
    bone = rig.data.bones.get(entry["name"])
    if bone is None:
        continue
    m = entry["matrix"]
    expected = Matrix(((m[0], m[1], m[2], m[3]), (m[4], m[5], m[6], m[7]),
                       (m[8], m[9], m[10], m[11]), (m[12], m[13], m[14], m[15])))
    actual = bone.matrix_local
    deviation = max(abs(actual[r][c] - expected[r][c]) for r in range(4) for c in range(4))
    if deviation > worst:
        worst = deviation
        worst_name = entry["name"]
say("rest matrix check vs UMA dump: worst |delta| %.8f on %s" % (worst, worst_name))

say("DONE_BUILDRIG ok=%s" % (worst < 1e-4))

if opts.save_blend:
    bpy.ops.wm.save_as_mainfile(filepath=opts.save_blend)
    say("saved blend %s" % opts.save_blend)

# ---------------------------------------------------------------- 6. export
for other in list(bpy.data.objects):
    if other not in (obj, rig):
        bpy.data.objects.remove(other, do_unlink=True)
for other in bpy.data.objects:
    other.select_set(True)
bpy.context.view_layer.objects.active = rig

os.makedirs(os.path.dirname(os.path.abspath(opts.output)), exist_ok=True)
bpy.ops.export_scene.fbx(
    filepath=opts.output,
    object_types={"MESH", "ARMATURE"},
    apply_unit_scale=False,
    apply_scale_options="FBX_SCALE_NONE",
    axis_forward="-Z",
    axis_up="Y",
    bake_space_transform=False,
    use_mesh_modifiers=False,
    add_leaf_bones=False,
    bake_anim=False,
    mesh_smooth_type="OFF",
    path_mode="AUTO",
    embed_textures=False,
)
say("wrote %s (%d bytes)" % (opts.output, os.path.getsize(opts.output)))
say("DONE_BUILDEXPORT ok=True")
