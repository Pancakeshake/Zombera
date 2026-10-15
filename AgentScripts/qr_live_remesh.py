"""Step 2 - run Quad Remesher on the Nurse.

Runs bpy.ops.qremesher.remesh() on the currently selected mesh and reports the resulting topology.

NOTE: this deliberately does NOT save. Saving this 162 MB file took ~10 minutes and overran the MCP
client timeout, which looks like a hang; saving is kept as its own explicit step.

Writes artifacts/arp-rig/qr-remesh.json.
"""
import json
import os
import time

import bpy

OUT = r"A:\Zombera\artifacts\arp-rig\qr-remesh.json"
TARGET_COUNT = 8000

report = {}
scn = bpy.context.scene


def say(text):
    print(text, flush=True)


obj = bpy.context.active_object
if obj is None or obj.type != "MESH":
    say("NO_MESH_ACTIVE active=%r" % (obj.name if obj else None))
    raise SystemExit(1)

sel = list(bpy.context.selected_objects)
if len(sel) != 1:
    say("BAD_SELECTION %s" % [o.name for o in sel])
    raise SystemExit(1)

before = {"name": obj.name, "verts": len(obj.data.vertices), "polys": len(obj.data.polygons),
          "uv_layers": [uv.name for uv in obj.data.uv_layers]}
say("REMESHING %r verts=%d polys=%d" % (obj.name, before["verts"], before["polys"]))

# Settings: target a game-appropriate quad count, let the engine adapt local density, respect the
# material and normal boundaries so seams land sensibly, and keep the input visible rather than
# auto-hiding it (so the result can be compared side by side).
scn.qremesher.target_count = TARGET_COUNT
scn.qremesher.adapt_quad_count = True
scn.qremesher.use_materials = True
scn.qremesher.use_normals = True
scn.qremesher.autodetect_hard_edges = True
scn.qremesher.symmetry_x = True
scn.qremesher.hide_input = False
say("target_count=%d symmetry_x=%s use_materials=%s use_normals=%s"
    % (scn.qremesher.target_count, scn.qremesher.symmetry_x,
       scn.qremesher.use_materials, scn.qremesher.use_normals))

started = time.time()
result = None
error = None
try:
    result = bpy.ops.qremesher.remesh()
except Exception as exc:  # noqa: BLE001
    error = "%s: %s" % (type(exc).__name__, exc)
    say("REMESH_EXCEPTION %s" % error)
elapsed = time.time() - started
say("remesh returned %r after %.1f s" % (result, elapsed))

# The operator may create a NEW object (remeshed result) rather than editing in place.
after_names = sorted(o.name for o in bpy.data.objects)
new_objects = [n for n in after_names if n not in
               ("50_Cal_Sniper_Rifle", "Crossbow", "Fire_Axe", "Frying_Pan", "Hunting_Knife",
                "Katana", "Kitchen_Knife", "LMG", "M14", "Nurse", "Nurse_original", "Pistol",
                "Pool_Cue", "RPG", "Revolver", "Sedan", "Shotgun", "Sledge_Hammer", "Uzi")]

report["before"] = before
report["result"] = str(result)
report["error"] = error
report["elapsed_s"] = round(elapsed, 2)
report["new_objects"] = new_objects
report["object_count"] = len(bpy.data.objects)

meshes = [o for o in bpy.data.objects if o.type == "MESH"]
report["meshes"] = [
    {"name": o.name, "verts": len(o.data.vertices), "polys": len(o.data.polygons),
     "uv_layers": [uv.name for uv in o.data.uv_layers],
     "materials": [m.name if m else None for m in o.data.materials]}
    for o in meshes
]

say("MESHES NOW:")
for entry in report["meshes"]:
    say("   %-22r verts=%-6d polys=%-6d uv=%s"
        % (entry["name"], entry["verts"], entry["polys"], entry["uv_layers"]))

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)

print("REMESH_DONE result=%s elapsed=%.1fs new_objects=%s" % (result, elapsed, new_objects))
print("REMESH_ERROR=%s" % error)
print("REMESH_REPORT=%s" % OUT)
