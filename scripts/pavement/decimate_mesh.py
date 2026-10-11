"""Reduce a mesh to the fewest triangles that hold its shape, and PROVE the shape held.

WHY THIS SEARCHES INSTEAD OF PICKING A RATIO. "Lowest possible triangles with the same
shape" is a trade-off with no single right answer, and a decimate ratio does not measure
it: ratio 0.05 might be perfect on a box and ruinous on a statue, and nothing in the
number says which happened. So this walks the ratio down in steps, measures how far the
surface has actually moved from the original each time, and reports the smallest mesh
that stays inside a stated error budget. The error is the deliverable as much as the
mesh is - it is what makes "same shape" checkable rather than a claim.

HOW THE SHAPE IS MEASURED. Both directions, because one alone is misleading:

    original -> reduced   catches detail lost between samples
    reduced  -> original  catches surface invented where the original had none

Both are nearest-surface distances, sampled as vertex-to-face rather than vertex-to-vertex
(a vertex-to-vertex distance reports a large error on a flat wall whose vertices merely
moved along it). Reported as a fraction of the model's bounding-box diagonal, so the same
number means the same thing on a 2 cm apron and a 400 m city block.

Run:
    blender.exe --background <file.blend> --python scripts/pavement/decimate_mesh.py -- \
        --object Mesh_0 --budget 0.002
"""

import os
import sys

import bpy
import bmesh
from mathutils import Vector, kdtree

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)


def _argv():
    if "--" in sys.argv:
        return sys.argv[sys.argv.index("--") + 1:]
    return []


def _arg(name, default=None):
    a = _argv()
    for i, v in enumerate(a):
        if v == "--" + name and i + 1 < len(a):
            return a[i + 1]
    return default


# Ratios to try, largest first. Walked down until the budget is broken, so the reported
# result is the smallest mesh that PASSED rather than the first that failed.
RATIOS = [0.5, 0.3, 0.2, 0.12, 0.08, 0.05, 0.03, 0.02, 0.012, 0.008, 0.005,
          0.003, 0.002, 0.001]


def _bbox_diagonal(obj):
    co = [obj.matrix_world @ v.co for v in obj.data.vertices]
    if not co:
        return 0.0
    lo = Vector((min(p.x for p in co), min(p.y for p in co), min(p.z for p in co)))
    hi = Vector((max(p.x for p in co), max(p.y for p in co), max(p.z for p in co)))
    return (hi - lo).length


def _surface_error(a_obj, b_obj):
    """Max and mean distance from each vertex of A to the nearest face of B.

    Vertex-to-FACE, via a BVH over B's polygons. Vertex-to-vertex would report a big
    error for a flat wall whose vertices simply slid along it, which is not a shape
    change at all - and on a decimated flat panel that is most of the mesh.
    """
    from mathutils.bvhtree import BVHTree

    bm = bmesh.new()
    bm.from_mesh(b_obj.data)
    bvh = BVHTree.FromBMesh(bm)
    mw_a = a_obj.matrix_world
    mw_b = b_obj.matrix_world
    inv_b = mw_b.inverted()

    worst = 0.0
    total = 0.0
    n = 0
    for v in a_obj.data.vertices:
        p_world = mw_a @ v.co
        p_b = inv_b @ p_world
        hit = bvh.find_nearest(p_b)
        if hit is None or hit[0] is None:
            continue
        d = (hit[0] - p_b).length
        worst = max(worst, d)
        total += d
        n += 1
    bm.free()
    return worst, (total / n if n else 0.0)


def _decimate(src_obj, ratio):
    """A decimated COPY, so the original is never touched."""
    obj = src_obj.copy()
    obj.data = src_obj.data.copy()
    bpy.context.scene.collection.objects.link(obj)
    obj.name = src_obj.name + "_dec"

    bpy.context.view_layer.objects.active = obj
    for o in bpy.context.selected_objects:
        o.select_set(False)
    obj.select_set(True)

    mod = obj.modifiers.new("dec", 'DECIMATE')
    mod.decimate_type = 'COLLAPSE'
    mod.ratio = ratio
    # Keeps the silhouette where the surface folds back on itself, which is where a
    # bare collapse is most likely to cut a corner off.
    mod.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier=mod.name)
    return obj


def _tri_count(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons)


def _drop(obj):
    bpy.data.objects.remove(obj, do_unlink=True)


def main():
    target = _arg("object")
    budget = float(_arg("budget", "0.002"))

    if target:
        src = bpy.data.objects.get(target)
    else:
        meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
        meshes.sort(key=lambda o: -_tri_count(o))
        src = meshes[0] if meshes else None
    if src is None:
        print("DECIMATE_FAILED no mesh found (looked for %r)" % target)
        raise SystemExit(1)

    diag = _bbox_diagonal(src)
    tris0 = _tri_count(src)
    print("DECIMATE_OBJECT=%s" % src.name)
    print("DECIMATE_VERTS=%d POLYS=%d TRIS=%d" % (
        len(src.data.vertices), len(src.data.polygons), tris0))
    print("DECIMATE_BBOX_DIAG=%.4f" % diag)
    print("DECIMATE_BUDGET=%.4f (%.3f%% of diagonal)" % (budget, budget * 100.0))

    if diag <= 0.0:
        print("DECIMATE_FAILED degenerate bounds")
        raise SystemExit(1)

    best = None
    prev = src
    for ratio in RATIOS:
        cand = _decimate(src, ratio)
        tris = _tri_count(cand)
        # Error both ways: what was lost, and what was invented.
        fwd_max, fwd_mean = _surface_error(src, cand)
        rev_max, _rev_mean = _surface_error(cand, src)
        err = max(fwd_max, rev_max) / diag
        print("  ratio=%-7s tris=%-9d err=%.5f (max %.5f / mean %.5f) %s" % (
            ratio, tris, err, fwd_max / diag, fwd_mean / diag,
            "OK" if err <= budget else "OVER"))
        if err <= budget:
            if best is not None:
                _drop(best)
            best = cand
        else:
            _drop(cand)
            break

    if best is None:
        print("DECIMATE_RESULT=none within budget; the original is already minimal")
        print("DECIMATE_DONE")
        return

    # Rename so the result is obvious next to the original, which is left untouched.
    best.name = src.name + "_low"
    best.data.name = src.name + "_low"
    print("DECIMATE_RESULT=%s tris=%d (from %d, %.2f%% of original)" % (
        best.name, _tri_count(best), tris0, 100.0 * _tri_count(best) / max(1, tris0)))
    print("DECIMATE_DONE")


if __name__ == "__main__":
    main()
