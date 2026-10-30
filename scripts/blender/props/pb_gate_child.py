"""Run the visible gate in a separate Blender so a gate crash cannot kill the bake.

Usage: blender --background <scene.blend> --python pb_gate_child.py -- <job.json>
The job is written by prop_bake.py after the beauty renders and the normal maps
have been unlinked (the gate only needs geometry IDs for its ID passes).
"""
import json
import os
import sys

import bpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

args = sys.argv[sys.argv.index("--") + 1:]
job = json.load(open(args[0], encoding="utf-8"))
bpy.ops.wm.open_mainfile(filepath=job["scene"])
scene = bpy.context.scene
high = [bpy.data.objects[n] for n in job["high"]]
sources = [bpy.data.objects[n] for n in job["sources"]]
low = bpy.data.objects[job["low"]]
glass = bpy.data.objects[job["glass"]] if job.get("glass") else None
cam = bpy.data.objects[job["cam"]]

import pb_visible_gate  # noqa: E402

print("GATE_CHILD_START", job["stem"], flush=True)
gate = pb_visible_gate.measure(
    scene, cam, high, sources, low, glass, job["box"], job["out"], job["prov"],
    assign=job["assign"], render_beauty=False,
    beauty_ref="reference", beauty_baked="baked")
with open(job["result"], "w", encoding="utf-8") as f:
    json.dump(gate, f, indent=2)
print("GATE_CHILD_DONE", job["stem"], flush=True)
