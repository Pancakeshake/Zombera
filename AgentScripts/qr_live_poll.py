"""Poll the Quad Remesher modal operation until the mesh changes.

bpy.ops.qremesher.remesh() returns {'RUNNING_MODAL'} immediately and the addon drives an external
Exoside engine while polling from a Blender timer, so the call returning is NOT the remesh finishing.
This samples the active object's poly count and the addon's progress_value until either the topology
changes or the wait elapses.

Kept short and non-blocking per call: it sleeps in-place for at most MAX_WAIT, and the caller can run
it again. Writes artifacts/arp-rig/qr-poll.json.
"""
import json
import os
import time

import bpy

OUT = r"A:\Zombera\artifacts\arp-rig\qr-poll.json"
TARGET = "Nurse"
ORIGINAL_POLYS = 7190
ORIGINAL_VERTS = 3587
MAX_WAIT = 240.0


def say(text):
    print(text, flush=True)


report = {"samples": []}
obj = bpy.data.objects.get(TARGET)
if obj is None:
    say("TARGET_NOT_FOUND")
    raise SystemExit(1)

scn = bpy.context.scene
started = time.time()
changed = False
last = None

while time.time() - started < MAX_WAIT:
    polys = len(obj.data.polygons)
    verts = len(obj.data.vertices)
    try:
        progress = float(scn.qremesher.progress_value)
    except Exception:  # noqa: BLE001
        progress = -1.0
    sample = {"t": round(time.time() - started, 1), "verts": verts, "polys": polys,
              "progress": round(progress, 3)}
    if sample != last:
        report["samples"].append(sample)
        say("t=%5.1fs verts=%-6d polys=%-6d progress=%.3f" % (sample["t"], verts, polys, progress))
        last = sample
    if polys != ORIGINAL_POLYS or verts != ORIGINAL_VERTS:
        changed = True
        break
    time.sleep(2.0)

elapsed = time.time() - started
report["elapsed_s"] = round(elapsed, 1)
report["changed"] = changed
report["final_verts"] = len(obj.data.vertices)
report["final_polys"] = len(obj.data.polygons)
report["uv_layers"] = [uv.name for uv in obj.data.uv_layers]
report["materials"] = [m.name if m else None for m in obj.data.materials]
report["progress_value"] = scn.qremesher.progress_value

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)

print("POLL_changed=%s elapsed=%.1fs final_verts=%d final_polys=%d uv=%s progress=%.3f"
      % (changed, elapsed, report["final_verts"], report["final_polys"],
         report["uv_layers"], report["progress_value"]))
print("POLL_reason=%s" % ("TOPOLOGY_CHANGED" if changed else "STILL_ORIGINAL_OR_UNCHANGED"))
print("POLL_REPORT=%s" % OUT)
