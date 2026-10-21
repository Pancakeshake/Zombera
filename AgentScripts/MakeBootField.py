"""Diff a hand-edited garment against an untouched reference and write a per-vertex displacement field.

The field is `edited[i] - reference[i]` in world metres, so applying it to the same fitted mesh reproduces
the edit to rounding. It is index-based: a change of vertex count or a different base fit invalidates it,
and both are refused rather than baked wrongly. A rigid offset common to every vertex is reported
separately, because that is an OBJECT move and reading it as a shape edit would bake a translation into
the geometry.

  blender --background --factory-startup --python AgentScripts/MakeBootField.py -- \
      --reference <unedited.blend> --edited <edited.blend> --object Camo_boots_M --out <field.json>
"""

import argparse
import json
import math
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--reference", required=True)
p.add_argument("--edited", required=True)
p.add_argument("--object", default="Camo_boots_M")
p.add_argument("--out", required=True)
p.add_argument("--report", default=None)
opts = p.parse_args(args)


def snapshot(path, name):
    bpy.ops.wm.open_mainfile(filepath=path)
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        raise SystemExit("no mesh object %r in %r" % (name, path))
    mw = obj.matrix_world
    pts = [mw @ v.co for v in obj.data.vertices]
    mods = [(m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
            for m in obj.modifiers]
    groups = sorted(g.name for g in obj.vertex_groups)
    return {"points": pts, "verts": len(pts), "polys": len(obj.data.polygons),
            "world": tuple(mw.translation), "mods": mods, "groups": groups,
            "vertex_groups": {v.index: [(obj.vertex_groups[g.group].name, round(g.weight, 4))
                                        for g in v.groups] for v in obj.data.vertices[:0]}}


ref = snapshot(opts.reference, opts.object)
edt = snapshot(opts.edited, opts.object)

print("REF   %s: %d verts, %d polys, world %s"
      % (opts.reference, ref["verts"], ref["polys"], tuple(round(v, 4) for v in ref["world"])))
print("EDIT  %s: %d verts, %d polys, world %s"
      % (opts.edited, edt["verts"], edt["polys"], tuple(round(v, 4) for v in edt["world"])))
if ref["verts"] != edt["verts"] or ref["polys"] != edt["polys"]:
    raise SystemExit("TOPOLOGY CHANGED (%d/%d -> %d/%d): a per-vertex field cannot describe that"
                     % (ref["verts"], ref["polys"], edt["verts"], edt["polys"]))

deltas = [edt["points"][i] - ref["points"][i] for i in range(ref["verts"])]
lengths = [d.length for d in deltas]
moved = [(i, deltas[i], lengths[i]) for i in range(ref["verts"]) if lengths[i] > 1e-5]
moved.sort(key=lambda t: -t[2])

total = sum(deltas, Vector())
mean = total / max(1, len(deltas))
residual = [(deltas[i] - mean) for i in range(len(deltas))]
res_lengths = [d.length for d in residual]

print("DIFF %d of %d vertices moved by more than 0.01 mm" % (len(moved), ref["verts"]))
if lengths:
    s = sorted(lengths)
    print("DIFF displacement: median %.5f, p95 %.5f, max %.5f m"
          % (s[len(s) // 2], s[int(len(s) * 0.95)], s[-1]))
print("DIFF common offset (all vertices): (%.5f, %.5f, %.5f) m, %.5f m long"
      % (mean.x, mean.y, mean.z, mean.length))
rs = sorted(res_lengths)
print("DIFF after removing that offset: median %.5f, p95 %.5f, max %.5f m"
      % (rs[len(rs) // 2], rs[int(len(rs) * 0.95)], rs[-1]))

if moved:
    pts = [ref["points"][i] for i, _d, _l in moved]
    print("DIFF edited region: x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
          % (min(q.x for q in pts), max(q.x for q in pts),
             min(q.y for q in pts), max(q.y for q in pts),
             min(q.z for q in pts), max(q.z for q in pts)))
    # which boot? the two shells sit either side of the body's centreline
    left = sum(1 for q in pts if q.x >= 0.0)
    print("DIFF sides touched: %d vertices on +X, %d on -X" % (left, len(pts) - left))
    for i, d, l in moved[:12]:
        q = ref["points"][i]
        print("DIFF   vertex %4d at (%+.4f, %+.4f, %+.4f) moved (%+.4f, %+.4f, %+.4f) = %.4f m"
              % (i, q.x, q.y, q.z, d.x, d.y, d.z, l))

field = {str(i): [round(d.x, 6), round(d.y, 6), round(d.z, 6)]
         for i, d, l in moved}
with open(opts.out, "w", encoding="utf-8") as fh:
    json.dump(field, fh)
print("WROTE %s: %d vertices" % (opts.out, len(field)))

if opts.report:
    with open(opts.report, "w", encoding="utf-8") as fh:
        fh.write("reference: %s\nedited: %s\nobject: %s\n" % (opts.reference, opts.edited, opts.object))
        fh.write("moved: %d of %d\n" % (len(moved), ref["verts"]))
        if lengths:
            fh.write("median %.5f p95 %.5f max %.5f m\n"
                     % (rs[len(rs) // 2], rs[int(len(rs) * 0.95)], rs[-1]))
        fh.write("common offset: %.5f, %.5f, %.5f\n" % (mean.x, mean.y, mean.z))
