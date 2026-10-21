"""Print the fit quality of one or more equipped garments.

Thin CLI over `garment_metrics.analyse` - the metric implementation lives there and nowhere else, so a
number printed here is the same number the sweep ranks candidates by.

Run:
  blender --background <master.blend> --python scripts/blender/MeasureGarmentFit.py -- \
      --garments White_Shirt_M,White_Shirt_F --source White_Shirt
"""

import argparse
import os
import sys

import bpy
from mathutils.bvhtree import BVHTree

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, _HERE)
import garment_metrics                      # noqa: E402


class _Body:
    """Minimal stand-in for garment_fit.BodySurface: nearest + signed distance from a BVH."""

    def __init__(self, verts, tris, bvh):
        self.verts = verts
        self.tris = tris
        self.bvh = bvh

    def signed(self, p, radius=1.0):
        loc, nor, index, dist = self.bvh.find_nearest(p, radius)
        if loc is None:
            return None
        return (p - loc).dot(nor), loc, nor


argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser(prog="MeasureGarmentFit")
_p.add_argument("--garments", required=True)
_p.add_argument("--source", default=None, help="source object whose topology the garments share")
_p.add_argument("--coverage-radius", type=float, default=0.15)
opts = _p.parse_args(argv[_sep + 1:] if _sep < len(argv) else [])


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    tris = [tuple(ply.vertices) for ply in me.polygons]
    ev.to_mesh_clear()
    return verts, tris


def body_of(garment):
    rig = next((m.object for m in garment.modifiers if m.type == "ARMATURE" and m.object), None)
    for cand in bpy.data.objects:
        if cand.type == "MESH" and cand.parent is rig and cand.name.startswith("UMA_Human"):
            verts, tris = evaluated(cand)
            return cand, _Body(verts, tris, BVHTree.FromPolygons(verts, tris, all_triangles=False))
    return None, None


def source_lengths(name):
    src = bpy.data.objects.get(name)
    if src is None:
        return None
    return [((e.vertices[0], e.vertices[1]),
             (src.data.vertices[e.vertices[0]].co - src.data.vertices[e.vertices[1]].co).length)
            for e in src.data.edges]


print("=" * 100)
print("GARMENT FIT QUALITY")
print("=" * 100)
print("file: %s" % bpy.data.filepath)
print()

lengths = source_lengths(opts.source) if opts.source else None
for name in [n.strip() for n in opts.garments.split(",") if n.strip()]:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("  %s: MISSING" % name)
        continue
    body, surface = body_of(obj)
    if surface is None:
        print("  %s: cannot find its body" % name)
        continue
    verts, tris = evaluated(obj)
    gbvh = BVHTree.FromPolygons(verts, tris, all_triangles=False)
    m = garment_metrics.analyse(verts, tris, surface, garment_bvh=gbvh,
                                source_lengths=lengths,
                                coverage_radius=opts.coverage_radius)
    print("  %s  on %s   (%d verts, %d tris)   score %.2f"
          % (name, body.name, len(verts), len(tris), garment_metrics.score(m)))
    print("    stand-off   median %.4f  p05 %.4f  p95 %.4f  max %.4f   spread %.4f"
          % (m["median"], m["p05"], m["p95"], m["max"], m["spread"]))
    print("    inside body %d vertices" % m["inside"])
    print("    chords      %d (%.2f%% of tris), deepest %.4f m"
          % (m["chords"], m["chord_pct"], m["deepest_chord"]))
    print("    folds       %d (%.2f%%)" % (m["folds"], m["fold_pct"]))
    print("    stretch     worst edge x%.2f of source" % m["stretch"])
    print("    lumpiness   %d of %d vertices differ >5mm from neighbours (%.1f%%)"
          % (m["lumpy"], len(verts), m["lumpy_pct"]))
    print("    bunching    %.1f%% of vertices share a 2 cm body cell with >3 others (peak %d in one cell,"
          " %d cells)" % (m["bunched_pct"], m["peak_cell"], m["cells"]))
    print("    coverage    %.1f%% of %d body points in the garment's box hit cloth (%d miss)"
          % (100.0 * m["coverage"], m["tested"], m["misses"]))
    if m["miss_box"]:
        b = m["miss_box"]
        print("                misses span x %+.2f..%+.2f  y %+.2f..%+.2f  z %+.2f..%+.2f"
              % (b[0], b[1], b[2], b[3], b[4], b[5]))
    print()

print("MEASURE_DONE")
