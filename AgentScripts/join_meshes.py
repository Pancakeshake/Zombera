"""Join one or more meshes into a target mesh object.

Uses an explicit context override because `bpy.ops.object.join()` reads the selection from the
window context, which does not exist in `--background`. Without the override it either raises
or silently joins nothing.

Usage:
  blender --background --factory-startup --python AgentScripts\join_meshes.py \
      -- <file.blend> --into Boots --others Boots.001 [--save]
"""

import argparse
import json
import sys

import bpy

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="join_meshes")
p.add_argument("file")
p.add_argument("--into", required=True, help="object that survives the join")
p.add_argument("--others", required=True, help="comma-separated objects to merge in")
p.add_argument("--save", action="store_true")
p.add_argument("--json", default=None)
opts = p.parse_args(raw)

bpy.ops.wm.open_mainfile(filepath=opts.file)

target = bpy.data.objects.get(opts.into)
if target is None or target.type != "MESH":
    raise SystemExit("no target mesh %r" % opts.into)

others = []
for name in [n.strip() for n in opts.others.split(",") if n.strip()]:
    o = bpy.data.objects.get(name)
    if o is None or o.type != "MESH":
        raise SystemExit("no mesh %r" % name)
    others.append(o)

report = {"into": target.name,
          "verts_before": len(target.data.vertices),
          "others": [{"name": o.name, "verts": len(o.data.vertices)} for o in others]}
expected = report["verts_before"] + sum(o["verts"] for o in report["others"])

for o in (target, *others):
    if o.hide_viewport:
        o.hide_viewport = False

with bpy.context.temp_override(active_object=target, object=target,
                               selected_objects=[target, *others],
                               selected_editable_objects=[target, *others]):
    bpy.ops.object.join()

report["verts_after"] = len(target.data.vertices)
report["expected"] = expected
report["vertex_groups"] = len(target.vertex_groups)
report["materials"] = [m.name if m else None for m in target.data.materials]
report["modifiers"] = [(m.type, m.object.name if getattr(m, "object", None) else None)
                       for m in target.modifiers]
report["parent"] = target.parent.name if target.parent else None
report["objects_left"] = sorted(o.name for o in bpy.data.objects if o.type == "MESH"
                                and any(o.name == x["name"] for x in report["others"]))

failures = []
if report["verts_after"] != expected:
    failures.append("join produced %d verts, expected %d" % (report["verts_after"], expected))
report["failures"] = failures

print("JOIN_JSON_BEGIN")
print(json.dumps(report, indent=1))
print("JOIN_JSON_END")

if failures:
    raise SystemExit("JOIN FAILED: %s" % "; ".join(failures))

if opts.save:
    bpy.ops.wm.save_as_mainfile(filepath=opts.file, compress=True)
    print("JOIN saved %s" % opts.file)

if opts.json:
    import os
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
