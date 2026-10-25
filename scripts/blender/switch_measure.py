"""Read-only measurement for the per-row registry switches: one garment, one JSON line.

This is the probe `scripts/complete-asset/switch_table.py` runs when no existing measurement
covers a row. It imports the same boundary-loop walk and classifier the clean/cut stages use
(`garment_openings.py`), so a loop called `rip` here is the loop the clean step fills.

What it measures, all without fitting or remeshing:

  * source boundary loops - equivalent radius, z fraction, lateral fraction, span - classified
    under every kind (shirt / singlet / legwear / jacket / gloves / footwear), plus island count
    and mirror-pair islands;
  * sleeve - each lateral cuff-sized loop, the ring walk outboard of it, the surface length to the
    first width/radius jump, cuff radius and cuff-to-hem height;
  * remesh target (when the blend carries `<Item>_source`) - island count, and the fin gate
    (altitude / aspect / UV area) with the boundary-touching count;
  * optional basecolor bad-hit share (`--basecolor`), using `basecolor_guard.py`'s own mask.

Run, one garment:

    blender -b <file.blend> --factory-startup --python scripts/blender/switch_measure.py -- \
        --blend <file.blend> --object Surgical_Gloves --out <json>

The blend is opened by path and never saved.
"""
import argparse
import json
import os
import sys

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)
import garment_openings as openings  # noqa: E402

# --- constants copied from the modules that consume them, so the probe gates agree -------------
FIN_ALT_M = 0.0015          # strip_fins.ALT_M
FIN_ASPECT = 8.0            # strip_fins.ASPECT
FIN_UV_AREA = 1e-5          # strip_fins.UV_AREA
CUFF_MIN_RADIUS = 0.010     # garment_long_sleeve.CUFF_MIN_RADIUS
CUFF_MAX_RADIUS = 0.090     # garment_long_sleeve.CUFF_MAX_RADIUS
CUFF_OUTBOARD = 0.25        # garment_long_sleeve.CUFF_OUTBOARD
RING_WIDTH_GAIN = 1.7       # garment_long_sleeve.RING_WIDTH_GAIN
RADIUS_GAIN = 3.2           # garment_long_sleeve.RADIUS_GAIN
MAX_BANDS = 80              # garment_long_sleeve.MAX_BANDS
CAGE_FRACTION = 0.02        # basecolor_guard.CAGE_FRACTION
BASECOLOR_TOL_M = 0.003     # basecolor_guard.TOL_M
BASECOLOR_STEP = 4          # basecolor_guard.SAMPLE_STEP
KINDS = ("shirt", "singlet", "legwear", "jacket", "gloves", "footwear", "none")


def _args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(description="Measure one garment for the switch table.")
    parser.add_argument("--blend", default="")
    parser.add_argument("--object", required=True)
    parser.add_argument("--out", default="")
    parser.add_argument("--basecolor", action="store_true")
    parser.add_argument("--waist", action="store_true",
                        help="measure the garment's top z against the body waist instead")
    parser.add_argument("--body", default="UMA_Human_Male")
    return parser.parse_args(argv)


def _waist(opts):
    """Top of the garment vs the body's waist bone, in world z (place_lift_m's measurement)."""
    objs = bpy.data.objects
    obj = objs.get(opts.object + "_M") or objs.get(opts.object)
    body = objs.get(opts.body + "_M") or objs.get(opts.body)
    if obj is None or obj.type != "MESH":
        raise SystemExit("no mesh %r in %s" % (opts.object, opts.blend))
    rig = None
    for candidate in objs:
        if candidate.type == "ARMATURE" and (
                candidate.name == "Hips" or candidate.name.startswith("Hips")):
            rig = candidate
            break
    waist_z, bone = None, None
    if rig is not None:
        for name in ("lower_back", "LowerBack", "Lower_Back", "Hips"):
            if name in rig.data.bones:
                waist_z = (rig.matrix_world @ rig.data.bones[name].head_local).z
                bone = name
                break
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    verts = [obj.matrix_world @ v.co for v in mesh.vertices]
    top = max(v.z for v in verts)
    evaluated.to_mesh_clear()
    out = {"item": opts.object, "blend": opts.blend, "body": body.name if body else None,
           "top_z": round(top, 4), "waist_z": round(waist_z, 4) if waist_z is not None else None,
           "bone": bone}
    if waist_z is not None:
        out["drop_m"] = round(waist_z - top, 4)
    print("WAIST|" + json.dumps(out, sort_keys=True))
    if opts.out:
        with open(opts.out, "w", encoding="utf-8") as handle:
            json.dump(out, handle, indent=1)
    return out


def _world_bm(obj):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.transform(obj.matrix_world)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    return bm


def _islands(bm):
    """(island count, mirror-pair island count, {island: centroid x}) over vertices."""
    seen, centroids = set(), []
    for vert in bm.verts:
        if vert.index in seen:
            continue
        stack, members = [vert], []
        seen.add(vert.index)
        while stack:
            cur = stack.pop()
            members.append(cur)
            for edge in cur.link_edges:
                other = edge.other_vert(cur)
                if other.index not in seen:
                    seen.add(other.index)
                    stack.append(other)
        centroids.append(sum(v.co.x for v in members) / float(len(members)))
    if not centroids:
        return 0, 0, []
    width = max(centroids) - min(centroids)
    centre = 0.5 * (max(centroids) + min(centroids))
    left = sum(1 for x in centroids if x < centre - 0.05 * max(width, 1e-9))
    right = sum(1 for x in centroids if x > centre + 0.05 * max(width, 1e-9))
    return len(centroids), min(left, right), [round(x, 5) for x in centroids]


def _adjacency(bm):
    adjacency = {}
    for edge in bm.edges:
        a, b = edge.verts
        adjacency.setdefault(a.index, []).append(b.index)
        adjacency.setdefault(b.index, []).append(a.index)
    return adjacency


def _ring_walk(bm, loop_indices, adjacency):
    """Rings outward from a boundary loop until the tube jumps (garment_long_sleeve's stop tests)."""
    points = [v.co.copy() for v in bm.verts]
    cuff = sorted(loop_indices)
    seen = set(cuff)
    frontier = list(cuff)
    rings, centroids, radii = [], [], []
    b = 0
    while frontier and b < MAX_BANDS:
        centre = sum((points[i] for i in frontier), Vector()) / float(len(frontier))
        radius = sum((points[i] - centre).length for i in frontier) / float(len(frontier))
        rings.append(frontier)
        centroids.append(centre)
        radii.append(radius)
        if b >= 2:
            if len(frontier) > RING_WIDTH_GAIN * len(cuff):
                break
            if radius > RADIUS_GAIN * radii[0]:
                break
        nxt = []
        for i in frontier:
            for n in adjacency.get(i, ()):
                if n not in seen:
                    seen.add(n)
                    nxt.append(n)
        frontier = nxt
        b += 1
    length = sum((centroids[k + 1] - centroids[k]).length for k in range(len(centroids) - 1))
    return {"bands": len(rings), "surface_len_m": round(length, 4),
            "cuff_radius_m": round(radii[0], 4) if radii else None}


def _sleeves(bm, loops, bbox):
    """One cuff candidate per side (outboard, cuff-sized), with its ring walk."""
    adjacency = _adjacency(bm)
    points = [v.co.copy() for v in bm.verts]
    xs = [p.x for p in points]
    span = max(xs) - min(xs)
    centre_x = bbox["centre_x"]
    out = []
    for sign, side in ((1.0, "left"), (-1.0, "right")):
        pool = []
        for loop in loops:
            if len(loop) < 8:
                continue
            centre = sum((points[i] for i in loop), Vector()) / float(len(loop))
            radius = sum((points[i] - centre).length for i in loop) / float(len(loop))
            offset = (centre.x - centre_x) * sign
            if offset <= CUFF_OUTBOARD * span:
                continue
            if not CUFF_MIN_RADIUS <= radius <= CUFF_MAX_RADIUS:
                continue
            pool.append((offset, loop, centre, radius))
        if not pool:
            continue
        offset, loop, centre, radius = max(pool, key=lambda row: row[0])
        walk = _ring_walk(bm, loop, adjacency)
        walk.update({"side": side, "cuff_centre": [round(c, 4) for c in centre],
                     "cuff_radius_m": round(radius, 4),
                     "cuff_z_frac": round((centre.z - bbox["min_z"]) / max(bbox["height"], 1e-9), 4)})
        out.append(walk)
    return out


def _fin_gate(bm):
    """Fin candidates by strip_fins' joint gate; `boundary` ones must be skipped, not collapsed."""
    uv_layer = bm.loops.layers.uv.active
    candidates, boundary = 0, 0
    alts, aspects = [], []
    for face in bm.faces:
        area = face.calc_area()
        longest = max((e.calc_length() for e in face.edges), default=0.0)
        alt = 2.0 * area / longest if longest > 0 else 0.0
        aspect = longest / alt if alt > 1e-12 else float("inf")
        if not (alt < FIN_ALT_M and aspect > FIN_ASPECT):
            continue
        uv = None
        if uv_layer is not None:
            total = 0.0
            loops = face.loops
            for i in range(1, len(loops) - 1):
                a, b, c = loops[0][uv_layer].uv, loops[i][uv_layer].uv, loops[i + 1][uv_layer].uv
                total += abs((b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y)) * 0.5
            uv = total
        if uv is not None and uv >= FIN_UV_AREA:
            continue
        candidates += 1
        alts.append(alt)
        aspects.append(aspect)
        if any(len(e.link_faces) == 1 for e in face.edges):
            boundary += 1
    return {"candidates": candidates, "boundary": boundary, "collapsible": candidates - boundary,
            "uv_layer": bool(uv_layer),
            "min_alt_mm": round(1000.0 * min(alts), 3) if alts else None,
            "max_aspect": round(max(aspects), 1) if aspects else None}


def _basecolor(target_bm, source_bm):
    """Wrong-surface hit share, reusing basecolor_guard's own cage mask."""
    import basecolor_guard
    bmesh.ops.triangulate(target_bm, faces=target_bm.faces[:])
    target_bm.faces.ensure_lookup_table()
    source_bm.faces.ensure_lookup_table()
    tree = BVHTree.FromBMesh(source_bm)
    lo = Vector((min(v.co.x for v in target_bm.verts), min(v.co.y for v in target_bm.verts),
                 min(v.co.z for v in target_bm.verts)))
    hi = Vector((max(v.co.x for v in target_bm.verts), max(v.co.y for v in target_bm.verts),
                 max(v.co.z for v in target_bm.verts)))
    cage = max(hi - lo) * CAGE_FRACTION
    width, height = 2048, 2048
    covered, bad = basecolor_guard._bad_mask(target_bm, tree, width, height, cage,
                                             BASECOLOR_TOL_M, BASECOLOR_STEP)
    covered_count, bad_count = sum(covered), sum(bad)
    return {"covered": covered_count, "bad": bad_count,
            "bad_share": round(bad_count / float(covered_count), 4) if covered_count else None,
            "cage_m": round(cage, 5)}


def _loop_rows(bm):
    rows = openings.measures_from_bmesh(bm)
    measures = [measure for _loop, measure in rows]
    out = []
    for index, (loop, measure) in enumerate(rows):
        labels = {kind: openings.classify(measures, kind)[index] for kind in KINDS}
        out.append({"radius_mm": round(1000.0 * measure["radius_m"], 2),
                    "perimeter_m": round(measure["perimeter_m"], 4),
                    "z_frac": round(measure["z_frac"], 4),
                    "z_lo": round(measure["z_lo"], 4), "z_hi": round(measure["z_hi"], 4),
                    "lateral_frac": round(measure["lateral_frac"], 4),
                    "signed_x": round(measure["signed_x"], 4),
                    "island_verts": measure.get("island_verts"),
                    "on_main_island": measure.get("on_main_island"),
                    "labels": labels,
                    "loop": sorted(i.index for i in loop)})
    return measures, out, [sorted(v.index for v in loop) for loop, _measure in rows]


def _measure(obj, want_basecolor=False, source_bm=None):
    bm = _world_bm(obj)
    bbox = openings.bbox_of([v.co.copy() for v in bm.verts])
    measures, loops, loop_verts = _loop_rows(bm)
    islands, mirror, centroids = _islands(bm)
    data = {"object": obj.name, "verts": len(bm.verts), "faces": len(bm.faces),
            "islands": islands, "mirror_pair_islands": mirror, "island_centres_x": centroids,
            "bbox": {key: round(value, 4) for key, value in bbox.items()},
            "z_span_m": round(bbox["height"], 4), "x_span_m": round(bbox["width"], 4),
            "loops": loops, "loop_count": len(loops),
            "rips": sum(1 for m in measures if openings.is_rip(m)),
            "sleeves": _sleeves(bm, loop_verts, bbox),
            "fins": _fin_gate(bm)}
    if want_basecolor and source_bm is not None:
        target = _world_bm(obj)
        data["basecolor"] = _basecolor(target, source_bm)
        target.free()
    bm.free()
    return data


def _thickness(obj, samples=400, reach=0.08):
    """Median inward wall distance: a double-walled shell hits its inner wall, a sheet does not."""
    bm = _world_bm(obj)
    bm.normal_update()
    tree = BVHTree.FromBMesh(bm)
    verts = [v for v in bm.verts if v.normal.length > 0.5]
    if not verts:
        bm.free()
        return None
    step = max(1, len(verts) // samples)
    hits = []
    for vert in verts[::step]:
        origin = vert.co - vert.normal * 0.0005
        hit = tree.ray_cast(origin, -vert.normal, reach)
        if hit[0] is not None:
            hits.append(hit[3])
    bm.free()
    if not hits:
        return {"samples": 0, "p50_m": None}
    hits.sort()
    return {"samples": len(hits), "p50_m": round(hits[len(hits) // 2], 4),
            "p10_m": round(hits[len(hits) // 10], 4)}


def _pick(blend, name):
    """(source object, target object). `<Item>_source` is the authored mesh, `<Item>` the remesh."""
    objs = bpy.data.objects
    source = objs.get("%s_source" % name)
    target = objs.get(name)
    if target is None:
        for suffix in ("_2000", "_1500", "_1000", "_750", "_500"):
            target = objs.get(name + suffix)
            if target is not None:
                break
    if source is None:
        source = target
        target = None
    return source, target


def main():
    opts = _args()
    if opts.blend:
        bpy.ops.wm.open_mainfile(filepath=opts.blend)
    if opts.waist:
        _waist(opts)
        return
    source, target = _pick(opts.blend, opts.object)
    if source is None or source.type != "MESH":
        raise SystemExit("no mesh %r (or %r_source) in %s"
                         % (opts.object, opts.object, opts.blend or bpy.data.filepath))
    source_bm = _world_bm(source) if opts.basecolor else None
    out = {"item": opts.object, "blend": opts.blend or bpy.data.filepath,
           "source": _measure(source)}
    out["source"]["thickness"] = _thickness(source)
    if target is not None and target is not source:
        out["remesh"] = _measure(target)
        out["remesh"]["thickness"] = _thickness(target)
        if opts.basecolor and source_bm is not None:
            out["remesh"]["basecolor"] = _basecolor(_world_bm(target), source_bm)
    if opts.out:
        os.makedirs(os.path.dirname(os.path.abspath(opts.out)) or ".", exist_ok=True)
        with open(opts.out, "w", encoding="utf-8") as handle:
            json.dump(out, handle, indent=1)
    print("MEASURE|" + json.dumps(out, sort_keys=True))
    if source_bm is not None:
        source_bm.free()


if __name__ == "__main__":
    main()
