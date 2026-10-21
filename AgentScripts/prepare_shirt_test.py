"""Set up a .blend for hands-on testing of the generated shirt.

Assigns the shirt material, hides the duplicate source body, and -- the part worth having --
POSES THE RIG AND MEASURES whether the body and the garment actually move. A test file whose
garment does not follow the rig would waste the user's time, so that is checked here and
reported rather than assumed.

Usage:
  blender --background --factory-startup --python AgentScripts\prepare_shirt_test.py \
      -- <file.blend> [--material Shirt_White] [--hide UMA_Human_Male_source]
"""

import argparse
import json
import sys

import bpy
from mathutils import Quaternion

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="prepare_shirt_test")
p.add_argument("file")
p.add_argument("--material", default="Shirt_White")
p.add_argument("--hide", default="UMA_Human_Male_source")
p.add_argument("--rig", default="Hips")
p.add_argument("--garment", default="Shirt_Shell")
p.add_argument("--body", default="UMA_Human_Male")
opts = p.parse_args(raw)

bpy.ops.wm.open_mainfile(filepath=opts.file)
report = {}

garment = bpy.data.objects.get(opts.garment)
if garment is None:
    raise SystemExit("no garment %r" % opts.garment)

mat = bpy.data.materials.get(opts.material)
if mat is not None and not garment.data.materials:
    garment.data.materials.append(mat)
    report["assigned_material"] = mat.name

for name in [n.strip() for n in opts.hide.split(",") if n.strip()]:
    obj = bpy.data.objects.get(name)
    if obj is not None:
        obj.hide_set(True)
        obj.hide_viewport = True
        obj.hide_render = True
        report.setdefault("hidden", []).append(name)


def local_max_move(obj):
    """Largest per-vertex move the modifiers currently produce, in metres."""
    dg = bpy.context.evaluated_depsgraph_get()
    dg.update()
    baked = bpy.data.meshes.new_from_object(obj.evaluated_get(dg))
    n = min(len(baked.vertices), len(obj.data.vertices))
    if n == 0:
        bpy.data.meshes.remove(baked)
        return 0.0
    scale = obj.matrix_world.to_scale().x
    worst = max((baked.vertices[i].co - obj.data.vertices[i].co).length for i in range(n))
    bpy.data.meshes.remove(baked)
    return worst * scale


# Prove the bind works before handing the file over.
rig = bpy.data.objects.get(opts.rig)
if rig is not None:
    pb = rig.pose.bones.get("LeftArm")
    if pb is not None:
        report["rest"] = {name: round(local_max_move(bpy.data.objects[name]), 4)
                          for name in (opts.body, opts.garment)
                          if bpy.data.objects.get(name)}
        saved_mode = pb.rotation_mode
        pb.rotation_mode = "QUATERNION"
        saved_quat = pb.rotation_quaternion.copy()
        pb.rotation_quaternion = Quaternion((0.0, 0.0, 1.0), 0.35)
        bpy.context.view_layer.update()
        report["left_arm_rotated_20deg"] = {
            name: round(local_max_move(bpy.data.objects[name]), 4)
            for name in (opts.body, opts.garment) if bpy.data.objects.get(name)}
        pb.rotation_quaternion = saved_quat
        pb.rotation_mode = saved_mode
        bpy.context.view_layer.update()

report["counts"] = {}
for name in (opts.body, opts.garment):
    obj = bpy.data.objects.get(name)
    if obj is None:
        continue
    report["counts"][name] = {
        "verts": len(obj.data.vertices),
        "polys": len(obj.data.polygons),
        "groups": len(obj.vertex_groups),
        "armature_modifier": any(m.type == "ARMATURE" for m in obj.modifiers),
        "materials": [m.name if m else None for m in obj.data.materials],
    }

report["objects"] = sorted(o.name for o in bpy.data.objects)
bpy.ops.wm.save_as_mainfile(filepath=opts.file, compress=True)
print("TESTPREP_JSON_BEGIN")
print(json.dumps(report, indent=2))
print("TESTPREP_JSON_END")
print("TESTPREP saved %s" % opts.file)
