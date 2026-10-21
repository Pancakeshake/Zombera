"""Diff several garments between two blends in ONE pass and write one displacement field per object.

Two file opens total, however many objects are compared. A field is `edited[i] - reference[i]` in world
metres; it is index-based, so a change of vertex count is refused rather than baked wrongly. Any rigid
offset common to every vertex is reported on its own, because that is an OBJECT move and reading it as a
shape edit would bake a translation into the geometry.

  blender --background --factory-startup --python AgentScripts/MakeEditFields.py -- \
      --reference <unedited.blend> --edited <edited.blend> --objects Camo_boots_M,Camo_Pants_M \
      --out-dir <dir> --prefix boot-pants
"""

import argparse
import json
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--reference", required=True)
p.add_argument("--edited", required=True)
p.add_argument("--objects", required=True)
p.add_argument("--out-dir", required=True)
p.add_argument("--prefix", default="field")
p.add_argument("--threshold", type=float, default=1e-5)
opts = p.parse_args(args)

names = [n.strip() for n in opts.objects.split(",") if n.strip()]


def snapshot(path):
    bpy.ops.wm.open_mainfile(filepath=path)
    out = {}
    for name in names:
        obj = bpy.data.objects.get(name)
        if obj is None or obj.type != "MESH":
            out[name] = None
            continue
        mw = obj.matrix_world
        out[name] = {"points": [mw @ v.co for v in obj.data.vertices],
                     "verts": len(obj.data.vertices), "polys": len(obj.data.polygons),
                     "world": tuple(mw.translation), "name": name}
    return out


ref = snapshot(opts.reference)
edt = snapshot(opts.edited)
os.makedirs(opts.out_dir, exist_ok=True)
summary = {}

for name in names:
    a, b = ref.get(name), edt.get(name)
    if a is None or b is None:
        print("SKIP %s: missing in %s" % (name, "reference" if a is None else "edited"))
        continue
    if a["verts"] != b["verts"] or a["polys"] != b["polys"]:
        print("SKIP %s: TOPOLOGY CHANGED (%d/%d -> %d/%d); a per-vertex field cannot describe that"
              % (name, a["verts"], a["polys"], b["verts"], b["polys"]))
        continue
    deltas = [b["points"][i] - a["points"][i] for i in range(a["verts"])]
    lengths = [d.length for d in deltas]
    moved = [(i, deltas[i], lengths[i]) for i in range(a["verts"]) if lengths[i] > opts.threshold]
    moved.sort(key=lambda t: -t[2])
    mean = sum(deltas, Vector()) / max(1, len(deltas))
    res = sorted((deltas[i] - mean).length for i in range(len(deltas)))
    s = sorted(lengths)
    print("DIFF %-16s %3d of %3d moved  median %.5f  p95 %.5f  max %.5f  offset %.5f"
          % (name, len(moved), a["verts"], s[len(s) // 2], s[int(len(s) * 0.95)], s[-1], mean.length))
    if res and res[-1] > 1e-4:
        print("DIFF %-16s after removing the common offset: median %.5f max %.5f m"
              % ("", res[len(res) // 2], res[-1]))
    if moved:
        pts = [a["points"][i] for i, _d, _l in moved]
        left = sum(1 for q in pts if q.x >= 0.0)
        print("DIFF %-16s region x %.3f..%.3f y %.3f..%.3f z %.3f..%.3f, %d on +X / %d on -X"
              % ("", min(q.x for q in pts), max(q.x for q in pts),
                 min(q.y for q in pts), max(q.y for q in pts),
                 min(q.z for q in pts), max(q.z for q in pts), left, len(pts) - left))
        for i, d, l in moved[:6]:
            q = a["points"][i]
            print("DIFF   vertex %4d (%+.4f, %+.4f, %+.4f) -> (%+.4f, %+.4f, %+.4f) = %.4f m"
                  % (i, q.x, q.y, q.z, d.x, d.y, d.z, l))
    path = os.path.join(opts.out_dir, "%s-%s.json" % (opts.prefix, name))
    with open(path, "w", encoding="utf-8") as fh:
        json.dump({str(i): [round(d.x, 6), round(d.y, 6), round(d.z, 6)] for i, d, _l in moved}, fh)
    print("WROTE %s (%d vertices)" % (path, len(moved)))
    summary[name] = {"moved": len(moved), "verts": a["verts"], "max": round(s[-1], 6),
                     "file": path}

print("SUMMARY " + json.dumps(summary))
