"""Project UVs from an existing garment onto a generated shell.

`Camo_pants_baked` is five 2048 textures whose Vector inputs are unlinked, so they read the
ACTIVE UV MAP. `Pants_Shell` has no UV layer at all, so the camo cannot display -- the
material is fine, the mapping is missing.

This projects the source garment's UV coordinates onto the shell's surface: for each target
polygon the nearest source polygon is found and the source's UVs are barycentrically
interpolated at that point. Coverage is reported because the source here (`Camo_pants_Retopo`)
is itself deformed, and a low coverage means the pattern would smear rather than map.

Usage:
  blender --background --factory-startup --python AgentScripts\project_uvs_to_shell.py \
      -- --file <file.blend> --source Camo_pants_Retopo --target Pants_Shell \
         [--save] [--json report.json]
"""

import argparse
import importlib.util
import json
import os
import sys

import bpy

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="project_uvs_to_shell")
p.add_argument("--file", required=True)
p.add_argument("--source", required=True)
p.add_argument("--target", required=True)
p.add_argument("--helpers", default=r"A:\Zombera\scripts\blender")
p.add_argument("--save", action="store_true")
p.add_argument("--json", default=None)
opts = p.parse_args(raw)

bpy.ops.wm.open_mainfile(filepath=opts.file)

source = bpy.data.objects.get(opts.source)
target = bpy.data.objects.get(opts.target)
if source is None or source.type != "MESH":
    raise SystemExit("no source mesh %r" % opts.source)
if target is None or target.type != "MESH":
    raise SystemExit("no target mesh %r" % opts.target)

report = {
    "source": {"name": source.name, "verts": len(source.data.vertices),
               "uv_layers": [uv.name for uv in source.data.uv_layers]},
    "target": {"name": target.name, "verts": len(target.data.vertices),
               "uv_layers_before": [uv.name for uv in target.data.uv_layers]},
}
if not source.data.uv_layers:
    raise SystemExit("source %r has no UV layer to project" % opts.source)

# Load the project's UV helper by path: a plain import only works when the script's own
# directory happens to be on sys.path, which is not true when launched by absolute path.
helper = os.path.join(opts.helpers, "qr_uv_project.py")
if not os.path.exists(helper):
    raise SystemExit("missing helper %s" % helper)
spec = importlib.util.spec_from_file_location("qr_uv_project", helper)
uvmod = importlib.util.module_from_spec(spec)
spec.loader.exec_module(uvmod)

lines = []


def log(text):
    print(text, flush=True)
    lines.append(text)


stats = uvmod.project_uvs(source, target, uv_name="UVMap", report=report, log=log)
report["uv_projection"] = stats

# A UV layer that exists but is degenerate would look identical to no UVs, so measure it.
uv = target.data.uv_layers.active
if uv is not None:
    us = [d.uv[0] for d in uv.data]
    vs = [d.uv[1] for d in uv.data]
    span_u = max(us) - min(us)
    span_v = max(vs) - min(vs)
    report["uv_span"] = {
        "u": [round(min(us), 5), round(max(us), 5), round(span_u, 5)],
        "v": [round(min(vs), 5), round(max(vs), 5), round(span_v, 5)],
    }
    report["uv_ok"] = span_u > 0.01 and span_v > 0.01

print("UVPROJ_JSON_BEGIN")
print(json.dumps(report, indent=2))
print("UVPROJ_JSON_END")

if opts.json:
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=2)

if opts.save:
    if not report.get("uv_ok"):
        raise SystemExit("UVPROJ refusing to save: UV span looks degenerate")
    bpy.ops.wm.save_as_mainfile(filepath=opts.file, compress=True)
    print("UVPROJ saved %s" % opts.file)
