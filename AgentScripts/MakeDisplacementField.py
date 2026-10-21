"""Turn a hand edit into a per-vertex displacement field, in the build's own coordinate frame.

Reads the aligned edited-reference JSON and compares it with the untouched BUILD (not with the edit-pair), so the
resulting vectors can be applied inside the pipeline where the garment lives in world space. The frames differ:
the edit-pair places its copies side by side, so comparing directly would bake a ~0.66 m placement error into the
field.

Writes {vertex_index: [dx, dy, dz]} for every vertex that actually moved.

Run:
  blender --background <untouched build.blend> --python AgentScripts/MakeDisplacementField.py -- `
      <edited-reference.json> <out.json> White_Shirt_M
"""

import json
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
ref_path, out_path = args[0], args[1]
name = args[2] if len(args) > 2 else "White_Shirt_M"

obj = bpy.data.objects.get(name)
if obj is None:
    raise SystemExit("%s missing" % name)
dg = bpy.context.evaluated_depsgraph_get()
ev = obj.evaluated_get(dg)
me = ev.to_mesh()
mw = obj.matrix_world
build = [mw @ v.co for v in me.vertices]
ev.to_mesh_clear()

with open(ref_path, "r", encoding="utf-8") as fh:
    ref = json.load(fh)
ref_pts = ref[name] if name in ref else list(ref.values())[0]
if len(ref_pts) != len(build):
    raise SystemExit("topology differs %d vs %d" % (len(ref_pts), len(build)))


def med(values):
    ordered = sorted(values)
    return ordered[len(ordered) // 2]


raw = [(ref_pts[i][0] - build[i].x, ref_pts[i][1] - build[i].y, ref_pts[i][2] - build[i].z)
       for i in range(len(build))]
off = (med([d[0] for d in raw]), med([d[1] for d in raw]), med([d[2] for d in raw]))
print("frame offset (build - reference): (%+.4f, %+.4f, %+.4f)" % off)

field = {}
for i, d in enumerate(raw):
    dx = d[0] - off[0]
    dy = d[1] - off[1]
    dz = d[2] - off[2]
    if (dx * dx + dy * dy + dz * dz) ** 0.5 > 0.001:
        field[str(i)] = [round(dx, 6), round(dy, 6), round(dz, 6)]

mags = [sum(v * v for v in d) ** 0.5 for d in field.values()]
print("baked %d vertices, mean %.4f m, max %.4f m" % (len(field), sum(mags) / max(1, len(mags)), max(mags) if mags else 0.0))
with open(out_path, "w", encoding="utf-8") as fh:
    json.dump(field, fh, indent=1)
print("WROTE %s" % out_path)
print("PROBE_DONE")
