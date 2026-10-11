"""The size/shape trade-off curve for one mesh, as a set of named meshes to compare.

WHY A CURVE AND NOT ONE ANSWER. The first budget-driven run produced a striking result:

    ratio=0.5    261,392 tris   max err=0.00095   mean=0.00001
    ratio=0.2    104,556 tris   max err=0.00181   mean=0.00003

The MAX error is a hundred times the MEAN. So the deviation is not spread over the
surface - a few small areas spend the whole budget while the rest of the mesh sits at
1/100th of it. "Lowest possible triangles with the same shape" then has no single
answer: it depends entirely on whether those few areas matter, and that is a judgement
about the object, not a number. Guessing it would be pretending to a precision the
question does not have.

So this emits the whole curve as separate meshes at named budgets, and reports where the
knee is. Compare them and pick; each is one constant away from any other.

Budgets are fractions of the bounding-box diagonal, so they mean the same thing on any
model. On a 2.25 m diagonal, 0.001 is 2.2 mm.

Run:
    blender.exe --background <file.blend> --python scripts/pavement/decimate_curve.py -- \
        --object Mesh_0 --out A:\\Zombera\\zombera_city_export\\mesh0_low.blend
"""

import os
import sys

import bpy

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import decimate_mesh as dm  # noqa: E402

# Budgets, loosest first. Each becomes its own mesh so they can be compared side by side
# and the choice made by looking rather than by trusting a threshold.
BUDGETS = [0.02, 0.01, 0.005, 0.002, 0.001]


def _arg(name, default=None):
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    for i, v in enumerate(a):
        if v == "--" + name and i + 1 < len(a):
            return a[i + 1]
    return default


def main():
    target = _arg("object")
    out = _arg("out")
    src = bpy.data.objects.get(target) if target else None
    if src is None:
        print("CURVE_FAILED no object %r" % target)
        raise SystemExit(1)

    diag = dm._bbox_diagonal(src)
    tris0 = dm._tri_count(src)
    print("CURVE_OBJECT=%s TRIS=%d DIAG=%.4f" % (src.name, tris0, diag))

    # One mesh per budget, each searched down from ratio 1 by decimate_mesh's own walk.
    made = []
    for budget in BUDGETS:
        best = None
        for ratio in dm.RATIOS:
            cand = dm._decimate(src, ratio)
            fwd_max, _fm = dm._surface_error(src, cand)
            rev_max, _rm = dm._surface_error(cand, src)
            err = max(fwd_max, rev_max) / diag
            if err > budget:
                dm._drop(cand)
                break
            if best is not None:
                dm._drop(best)
            best = cand
        if best is None:
            continue
        tris = dm._tri_count(best)
        best.name = "Mesh_0_e%04d" % int(budget * 10000)
        best.data.name = best.name
        made.append((budget, tris, best.name))

    # The knee: the budget below which triangle count stops falling fast. Past it, each
    # further halving of the error costs far more triangles than it buys.
    print("CURVE_TABLE budget\ttris\treduction\ttris_per_error")
    prev = None
    for (budget, tris, name) in sorted(made):
        eff = tris / budget if budget > 0 else 0
        print("  %-8.4f %-9d %5.1f%%      %10.0f" % (
            budget, tris, 100.0 * tris / max(1, tris0), eff))

    if made:
        print("CURVE_SMALLEST=%s tris=%d budget=%.4f" % (
            made[-1][2], made[-1][1], made[-1][0]))
    if out:
        bpy.ops.wm.save_as_mainfile(filepath=out)
        print("CURVE_SAVED=%s" % out)
    print("CURVE_DONE")


if __name__ == "__main__":
    main()
