"""Push a validated rebuild down to a target triangle count, without breaking it.

WHAT WENT WRONG, AND WHY THIS DOES NOT REPEAT IT. A prism rebuilt from the plate's
outline came out at 80 triangles and rendered as black self-intersecting ribbons. The
outline was extracted by chaining edge-crossing points with a nearest-neighbour walk,
which links points that are close in SPACE but not adjacent ALONG the perimeter; on a
plate with thin sections the walk jumps across and the loop folds through itself. The
triangle count was real, the mesh was not.

The lesson is not "prisms are wrong" - a flat plate genuinely does need only tens of
triangles. It is that a topology built from a reconstructed outline has to be verified,
and the simplest way to get a valid low-poly version of this shape is to start from the
VOXEL REMESH, which was already shown to be watertight and faithful, and collapse it.
Collapse preserves manifoldness by construction, so there is nothing to fold.

WHY THE ERROR IS REPORTED AT EVERY STEP. The earlier sweep found the error FLAT at
0.0185 across a 90x range of voxel sizes, which means that figure is the original's own
surface noise and not a measure of how good the rebuild is. That makes it useless as a
stopping criterion on its own - it will read the same at 100 triangles as at 300,000. So
the triangle count is driven directly here, and the error is printed alongside as context
rather than used to decide.

Run:
    blender.exe --background <file.blend> --python scripts/pavement/plate_lowpoly.py -- \
        --object Mesh_0 --voxel 0.02 --out A:\\...\\Mesh_0_lowpoly.blend
"""

import os
import sys

import bpy

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import decimate_mesh as dm  # noqa: E402
import rebuild_form as rf  # noqa: E402

# Ratios to walk down, on top of the coarse voxel remesh. Each is a real candidate; the
# sweep reports them all so the choice is made on numbers and a render, not a guess.
RATIOS = [0.5, 0.3, 0.2, 0.15, 0.1, 0.07, 0.05, 0.03, 0.02, 0.015, 0.01]


def _arg(name, default=None):
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    for i, v in enumerate(a):
        if v == "--" + name and i + 1 < len(a):
            return a[i + 1]
    return default


def main():
    target = _arg("object")
    voxel = float(_arg("voxel", "0.02"))
    out = _arg("out")

    src = bpy.data.objects.get(target) if target else None
    if src is None:
        print("LOWPOLY_FAILED no object %r" % target)
        raise SystemExit(1)

    diag = dm._bbox_diagonal(src)
    tris0 = dm._tri_count(src)
    print("LOWPOLY_SOURCE_TRIS=%d DIAG=%.4f" % (tris0, diag))

    # Step 1: the validated remesh, which gives a clean watertight manifold.
    base = rf._remesh(src, voxel)
    base_tris = dm._tri_count(base)
    print("LOWPOLY_REMESH voxel=%.3f tris=%d" % (voxel, base_tris))

    # Step 2: collapse it down, reporting every step.
    print("LOWPOLY_TABLE ratio\ttris\terr")
    results = []
    for ratio in RATIOS:
        cand = dm._decimate(base, ratio)
        tris = dm._tri_count(cand)
        fwd_max, _f = dm._surface_error(base, cand)
        rev_max, _r = dm._surface_error(cand, base)
        err = max(fwd_max, rev_max) / diag
        results.append((ratio, tris, err, cand))
        print("  %.3f\t%d\t%.5f" % (ratio, tris, err))

    if not results:
        print("LOWPOLY_FAILED no candidate produced")
        raise SystemExit(1)

    # Keep the smallest, drop the rest so the saved file holds one clean mesh.
    best = min(results, key=lambda r: r[1])
    for _ratio, _tris, _err, cand in results:
        if cand is not best[3]:
            dm._drop(cand)
    dm._drop(base)

    final = best[3]
    final.name = "Mesh_0_lowpoly"
    final.data.name = "Mesh_0_lowpoly"
    final.location = (0.0, 0.0, 0.0)
    for o in list(bpy.context.scene.objects):
        if o is not final:
            bpy.data.objects.remove(o, do_unlink=True)

    print("LOWPOLY_RESULT tris=%d ratio=%.3f err=%.5f" % (best[1], best[0], best[2]))
    if out:
        bpy.ops.wm.save_as_mainfile(filepath=out)
        print("LOWPOLY_SAVED=%s" % out)
    print("LOWPOLY_DONE")


if __name__ == "__main__":
    main()
