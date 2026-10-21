"""Measure per-edge stretch in a fitted garment against its source mesh, and locate the worst.

The crotch artefact is a geometric stretch, so measure geometry: every fitted edge is compared with the same edge
index in the source mesh it was copied from. Edge order is inherited from the source copy, so index i in the
fitted mesh is index i in the source. Reports the worst ratios and where they are, so a fix can be judged rather
than eyeballed from a render.

Run:
  blender --background <build.blend> --python AgentScripts/probe_edge_stretch.py -- Camo_Pants_M Camo_Pants
"""

import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else ["Camo_Pants_M", "Camo_Pants"]
fitted_name = args[0]
source_name = args[1] if len(args) > 1 else "Camo_Pants"


def evaluated(name):
    obj = bpy.data.objects.get(name)
    if obj is None:
        raise SystemExit("%s missing" % name)
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    edges = [tuple(e.vertices) for e in me.edges]
    ev.to_mesh_clear()
    return verts, edges


fit_v, fit_e = evaluated(fitted_name)
src_v, src_e = evaluated(source_name)
if len(fit_v) != len(src_v) or len(fit_e) != len(src_e):
    print("topology differs: fitted %d verts/%d edges, source %d/%d" % (len(fit_v), len(fit_e), len(src_v), len(src_e)))

ratios = []
for i, (a, b) in enumerate(fit_e):
    src_len = (src_v[a] - src_v[b]).length
    if src_len < 1e-5:
        continue
    fit_len = (fit_v[a] - fit_v[b]).length
    ratios.append((fit_len / src_len, i, a, b, src_len, fit_len))

ratios.sort(reverse=True)
values = sorted(r[0] for r in ratios)
median = values[len(values) // 2]
p95 = values[int(0.95 * (len(values) - 1))]
worst = values[-1]
over2 = sum(1 for v in values if v > 2.0)
over3 = sum(1 for v in values if v > 3.0)

print("=" * 96)
print("%s vs %s : %d edges" % (fitted_name, source_name, len(ratios)))
print("=" * 96)
print("  stretch ratio  median %.2fx   p95 %.2fx   max %.2fx" % (median, p95, worst))
print("  edges over 2x: %d    over 3x: %d" % (over2, over3))
print()
print("  worst edges:")
for ratio, i, a, b, src_len, fit_len in ratios[:12]:
    mid = (fit_v[a] + fit_v[b]) * 0.5
    print("    edge %-4d %5.2fx  (%d-%d)  source %.4f m -> fitted %.4f m  at (%+.3f, %+.3f, %+.3f)"
          % (i, ratio, a, b, src_len, fit_len, mid.x, mid.y, mid.z))
print()
# how much of the damage is near the crotch: the centreline between the legs
if ratios:
    xs = sorted((fit_v[a].x + fit_v[b].x) * 0.5 for _r, _i, a, b, _s, _f in ratios[:40])
    crotch = sum(1 for _r, _i, a, b, _s, _f in ratios[:40]
                 if abs((fit_v[a].x + fit_v[b].x) * 0.5) < 0.12)
    print("  of the 40 worst edges, %d lie within 12 cm of the centreline" % crotch)
print("PROBE_DONE")
