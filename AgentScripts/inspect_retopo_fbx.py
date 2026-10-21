"""Import an FBX and report each object's own transform and world bounds.

Used to tell apart "the engine produced the wrong shape" from "we imported it correctly
and then overwrote its transform". `quad_remesh_gui_cli.py` finishes by doing

    result.matrix_world = old_matrix

which discards whatever transform the FBX importer chose. If the engine's FBX already
carries the geometry in a corrected orientation, forcing the original matrix on top of it
rotates or skews the result -- and the symptom is a mesh that is the right SIZE but the
wrong SHAPE.

Usage:
  blender --background --factory-startup --python AgentScripts\inspect_retopo_fbx.py \
      -- --fbx <file.fbx> [--fbx more.fbx ...]
"""

import argparse
import json
import os
import sys

import bpy

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="inspect_retopo_fbx")
p.add_argument("--fbx", action="append", required=True)
opts = p.parse_args(raw)

out = {}
for path in opts.fbx:
    entry = {"exists": os.path.exists(path),
             "bytes": os.path.getsize(path) if os.path.exists(path) else None,
             "objects": []}
    if not entry["exists"]:
        out[path] = entry
        continue

    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    bpy.ops.import_scene.fbx(filepath=path)

    for obj in bpy.data.objects:
        loc, rot, scale = obj.matrix_world.decompose()
        rec = {
            "name": obj.name,
            "type": obj.type,
            "loc": [round(c, 4) for c in loc],
            "rot_euler_deg": [round(c * 57.29577951308232, 2)
                              for c in obj.matrix_world.to_euler()],
            "scale": [round(c, 5) for c in scale],
        }
        if obj.type == "MESH":
            pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
            if pts:
                rec["verts"] = len(pts)
                rec["world_bbox_min"] = [round(min(q[i] for q in pts), 4) for i in range(3)]
                rec["world_bbox_max"] = [round(max(q[i] for q in pts), 4) for i in range(3)]
                rec["world_size"] = [round(max(q[i] for q in pts) - min(q[i] for q in pts), 4)
                                     for i in range(3)]
        elif obj.type == "ARMATURE":
            rec["bones"] = len(obj.data.bones)
        entry["objects"].append(rec)
    out[path] = entry

print("FBX_JSON_BEGIN")
print(json.dumps(out, indent=2))
print("FBX_JSON_END")
