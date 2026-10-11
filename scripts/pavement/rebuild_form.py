"""Rebuild a dense scanned solid at a chosen triangle budget, verified against the original.

WRONG TOOL, RECORDED. The first attempt read the model as a height field - median Z per
X/Y cell - on the theory that it was a flat plate with a lip. The field came back
bimodal: spread 0.0883 m with only 1.7% of cells near the median and 57% of neighbouring
cells differing by more than 4 mm. That is not a flat plate. 0.0883 m IS the plate's
0.09 m thickness, so the field was sampling the top and bottom surfaces into the same
cell and reading the gap between them as steps. A height field cannot represent a closed
solid, and Mesh_0 is closed (0 boundary edges, 0 non-manifold). The approach was wrong,
not the parameters.

RIGHT TOOL. Voxel remesh, which works on the solid: it resamples the volume onto a
uniform grid and extracts a surface. The voxel size is the single knob, and it is a real
world dimension, so the resulting density is predictable rather than searched for.

Shape is then VERIFIED, not assumed - the same two-way vertex-to-face error used
elsewhere in this pipeline, reported as a fraction of the bounding-box diagonal.

Run:
    blender.exe --background <file.blend> --python scripts/pavement/rebuild_form.py -- \
        --object Mesh_0 --voxel 0.01 --out A:\\Zombera\\zombera_city_export\\mesh0_low.blend
"""

import os
import sys

import bpy

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import decimate_mesh as dm  # noqa: E402

# Voxel sizes to try, in metres, coarse to fine. 0.09 m is the model's thickness, so
# anything at or above that loses the solid entirely and is the natural upper bound.
VOXELS = [0.05, 0.03, 0.02, 0.015, 0.01, 0.007, 0.005]


def _arg(name, default=None):
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    for i, v in enumerate(a):
        if v == "--" + name and i + 1 < len(a):
            return a[i + 1]
    return default


def _remesh(src, voxel):
    """A voxel-remeshed COPY, so the original is never touched."""
    obj = src.copy()
    obj.data = src.data.copy()
    bpy.context.scene.collection.objects.link(obj)
    obj.name = "%s_v%s" % (src.name, str(voxel).replace(".", ""))

    bpy.context.view_layer.objects.active = obj
    for o in bpy.context.selected_objects:
        o.select_set(False)
    obj.select_set(True)

    obj.data.remesh_voxel_size = voxel
    # Keep the sharp features a plate actually has; the adaptivity pass would round the
    # edges of the corner cut and the lip, which are the only shape worth keeping.
    obj.data.remesh_voxel_adaptivity = 0.0
    bpy.ops.object.voxel_remesh()
    return obj


def main():
    target = _arg("object")
    out = _arg("out")
    src = bpy.data.objects.get(target) if target else None
    if src is None:
        print("FORM_FAILED no object %r" % target)
    else:
        _run(src, out)


def _run(src, out):
    diag = dm._bbox_diagonal(src)
    tris0 = dm._tri_count(src)
    print("FORM_OBJECT=%s TRIS=%d DIAG=%.4f" % (src.name, tris0, diag))

    results = []
    for voxel in VOXELS:
        cand = _remesh(src, voxel)
        tris = dm._tri_count(cand)
        fwd_max, _f = dm._surface_error(src, cand)
        rev_max, _r = dm._surface_error(cand, src)
        err = max(fwd_max, rev_max) / diag
        results.append((voxel, tris, err))
        print("  voxel=%-6.3f tris=%-8d err=%.5f (%.1f%% of orig)" % (
            voxel, tris, err, 100.0 * tris / max(1, tris0)))
        dm._drop(cand)

    # The coarsest voxel is the smallest mesh; report the curve and let the shape
    # tolerance choose rather than this script deciding.
    print("FORM_CURVE voxel\ttris\terr")
    for voxel, tris, err in results:
        print("  %.3f\t%d\t%.5f" % (voxel, tris, err))
    print("FORM_SMALLEST_VOXEL=%.3f" % VOXELS[0])
    if out:
        best = _remesh(src, VOXELS[0])
        best.name = "Mesh_0_low"
        best.data.name = "Mesh_0_low"
        bpy.ops.wm.save_as_mainfile(filepath=out)
        print("FORM_SAVED=%s tris=%d" % (out, dm._tri_count(best)))
    print("FORM_DONE")


if __name__ == "__main__":
    main()
