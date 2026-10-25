"""Put ONE STAGE of a fit into a blend you can open and move, so a placement can be SHOWN instead of described.

The stage dumps are points and faces in world space, and the blend it came from still has the same mesh with its
UVs, materials and object transform. So the stage geometry is written straight back into that object's vertices -
no rebuild, no lost texture - and the result is saved beside the build for a human to drag around.

WHY THE ASSEMBLED BLEND AND NOT THE FITTED ONE. The placer only MOVES vertices, so the cut garment and the placer
output have the same vertex count and the same face order. The fitted blend does not: the pads, the chest band and
the pit band all add vertices, so writing stage points into it would scramble the mesh.

    blender -b clothes-fit/build101/steps/03-assemble/assembled.blend \
        --python AgentScripts\\make_stage_blend.py -- \
        --stage clothes-fit/build101/stages/01-Swat Armour_M-placer.json \
        --object "Swat Armour_M" --out clothes-fit/placer-check.blend

The object is left SELECTED and ACTIVE at the origin of its own transform, so `G` / `R` / `S` move it directly.
After the file is saved, `AgentScripts/report_stage_move.py` reads the object's transform back.
"""

import json
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []

stage_path, object_name, out = "", "", ""
rename = ""
i = 0
while i < len(tail):
    if tail[i] == "--stage" and i + 1 < len(tail):
        stage_path = tail[i + 1]
        i += 2
    elif tail[i] == "--object" and i + 1 < len(tail):
        object_name = tail[i + 1]
        i += 2
    elif tail[i] == "--out" and i + 1 < len(tail):
        out = tail[i + 1]
        i += 2
    elif tail[i] == "--rename" and i + 1 < len(tail):
        rename = tail[i + 1]
        i += 2
    else:
        i += 1

if not stage_path or not object_name or not out:
    raise SystemExit("--stage <json> --object <name> --out <blend> are required")

with open(stage_path, "r", encoding="utf-8") as handle:
    stage = json.load(handle)
points = [Vector(p) for p in stage["points"]]

obj = bpy.data.objects.get(object_name)
if obj is None or obj.type != "MESH":
    meshes = [o.name for o in bpy.data.objects if o.type == "MESH"]
    raise SystemExit("no mesh %r in this file; meshes are: %s" % (object_name, ", ".join(sorted(meshes))))
mesh = obj.data
if len(mesh.vertices) != len(points):
    raise SystemExit("%r has %d vertices but the stage has %d - this stage does not share the mesh's topology, "
                     "so its points cannot be written into it" % (object_name, len(mesh.vertices), len(points)))

# world -> local, because the fit works in world space and the object may carry a baked transform
inverse = obj.matrix_world.inverted()
for index, point in enumerate(points):
    mesh.vertices[index].co = inverse @ point
mesh.update()
bpy.context.view_layer.update()

if rename:
    obj.name = rename
    mesh.name = rename

# leave it selected and active so G / R / S act on it the moment the window opens
for other in bpy.data.objects:
    other.select_set(False)
obj.select_set(True)
bpy.context.view_layer.objects.active = obj

# a visible note in the file itself, so the instructions survive the handover
text = bpy.data.texts.get("MOVE ME") or bpy.data.texts.new("MOVE ME")
text.clear()
text.write(
    "This file is the FIT at the '%s' step.\n\n"
    "The selected object (%s) is the garment exactly as the %s pass left it.\n"
    "Move it with G / R / S (or the N-panel's Item tab for exact numbers) to where it SHOULD go.\n\n"
    "When it looks right: File > Save (Ctrl+S).\n"
    "Then tell the agent, and it will read this object's transform back and turn the offset into a\n"
    "placement correction - the number the placer should have used.\n\n"
    "Nothing else in this file matters and it is a throwaway copy.\n"
    % (stage.get("name", "?"), object_name, stage.get("name", "?")))

os.makedirs(os.path.dirname(os.path.abspath(out)) or ".", exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out))
print("STAGE_BLEND %s object=%s verts=%d stage=%s"
      % (os.path.abspath(out), obj.name, len(points), stage.get("name")), flush=True)
