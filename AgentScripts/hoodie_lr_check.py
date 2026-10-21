"""Check left/right weight separation per vertex group, in the source .blend and in the exported FBX.

    blender --background --factory-startup --python AgentScripts/hoodie_lr_check.py

A hoodie's `LeftArmAdjust` weights belong on one side of the mesh only. UMA's own slot separates cleanly
(LeftArmAdjust over authored x +0.200..+0.447, RightArmAdjust over -0.437..-0.196). The produced item does
not (both bones cover +-0.436), which pulls both sleeves to a mirrored, pinched position. This script says
WHERE that happens: already in Hoodie_rigged.blend, or introduced by the export.
"""

import json
import os
import traceback

import bpy

BLEND = r"A:\Zombera\hoodie-roundtrip\Hoodie_rigged.blend"
FBX = r"A:\Zombera\hoodie-roundtrip\MaleHoodie_RT.fbx"
REST = r"A:\Zombera\hoodie-roundtrip\uma-hoodie-restpose.json"

SIDED = ["LeftArmAdjust", "RightArmAdjust", "LeftForeArmAdjust", "RightForeArmAdjust",
         "LeftForeArmTwistAdjust", "RightForeArmTwistAdjust", "LeftShoulderAdjust",
         "RightShoulderAdjust", "LeftHand", "RightHand", "LeftUpLegAdjust", "RightUpLegAdjust"]

# In the .blend the garment sits in its own space; the exported/inbox file is in UMA space where, per the
# slot data, authored +x is the body's LEFT. Report raw ranges for both, since the point is separation,
# not which absolute side.
THRESHOLD = 0.5


def report(mesh_obj, label):
    mesh = mesh_obj.data
    groups = {g.index: g.name for g in mesh_obj.vertex_groups}
    stats = {}

    for vertex in mesh.vertices:
        for assignment in vertex.groups:
            if assignment.weight <= THRESHOLD:
                continue
            name = groups.get(assignment.group)
            if name not in SIDED:
                continue
            entry = stats.setdefault(name, {"n": 0, "min": 1e9, "max": -1e9})
            entry["n"] += 1
            x = vertex.co.x
            entry["min"] = min(entry["min"], x)
            entry["max"] = max(entry["max"], x)

    print("\n===== %s =====" % label)
    print("%-26s %6s %10s %10s  %s" % ("group", "n", "x min", "x max", "verdict"))
    for name in SIDED:
        entry = stats.get(name)
        if entry is None:
            print("%-26s %6d %10s %10s  ABSENT" % (name, 0, "-", "-"))
            continue
        spans_both = entry["min"] < -0.15 and entry["max"] > 0.15
        print("%-26s %6d %10.3f %10.3f  %s"
              % (name, entry["n"], entry["min"], entry["max"],
                 "CROSSED (both sides)" if spans_both else "clean"))
    return stats


def main():
    bpy.ops.wm.open_mainfile(filepath=BLEND)
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    source = report(meshes[0], "SOURCE Hoodie_rigged.blend / " + meshes[0].name)

    bpy.ops.wm.read_homefile(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=FBX, automatic_bone_orientation=True)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    exported = report(max(meshes, key=lambda o: len(o.data.vertices)), "EXPORTED " + os.path.basename(FBX))

    with open(REST, "r", encoding="utf-8") as handle:
        json.load(handle)

    crossed_source = [n for n, e in source.items() if e["min"] < -0.15 and e["max"] > 0.15]
    crossed_export = [n for n, e in exported.items() if e["min"] < -0.15 and e["max"] > 0.15]
    print("\nsource crossed groups : %s" % crossed_source)
    print("export crossed groups : %s" % crossed_export)


try:
    main()
except Exception:
    traceback.print_exc()
    raise
