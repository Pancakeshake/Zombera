"""Read-only measurement for the per-row registry switches: one garment, one JSON line.

Imports the same boundary-loop walk/classifier the clean/cut stages use (`garment_openings.py`) and
the placer's own opening-vs-body sizing (`garment_sizing.py`), so a measurement here is the number
the pipeline would consume. Measures, without fitting or remeshing:

  * source boundary loops (radius, z/lateral fraction, span) under every kind, islands, mirror pairs;
  * sleeves: the ring walk, surface length, cuff radius, radius variability, cuff-to-body clearance;
  * body sections and the opening-derived size scale per body (male and female), via garment_sizing;
  * stand-off of the chest/shoulder surface from the body;
  * remesh fins: the strip_fins gate plus each collapsible fin's distance to the nearest opening rim;
  * optional basecolor bad-hit share (`--basecolor`).

    blender -b <file.blend> --factory-startup --python scripts/blender/switch_measure.py -- \
        --blend <file.blend> --object Surgical_Gloves --out <json>

The blend is opened by path and never saved.
"""
import argparse
import json
import math
import os
import sys

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

_HERE = os.path.dirname(os.path.abspath(__file__))
for _path in (_HERE, os.path.join(os.path.dirname(_HERE), "complete-asset")):
    if _path not in sys.path:
        sys.path.insert(0, _path)
import garment_openings as openings  # noqa: E402
import garment_sizing  # noqa: E402
import switch_rules_extra as extra  # noqa: E402

_body_pair = extra.body_pair
_rig_z = extra.rig_z
_fin_gate = extra.fin_gate
_cuff_clearance = extra.cuff_clearance
_sizes = extra.body_sizes

# --- constants copied from the modules that consume them, so the probe gates agree -------------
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
    parser.add_argument("--object", default="")
    parser.add_argument("--out", default="")
    parser.add_argument("--basecolor", action="store_true")
    parser.add_argument("--waist", action="store_true",
                        help="measure the garment's top z against the body waist instead")
    parser.add_argument("--body", default="UMA_Human_Male")
    parser.add_argument("--fit", action="store_true",
                        help="measure the FITTED object(s) against the posed body instead")
    # THE LIVE STAGE PROBE (phase 2b wiring): the source and fit stages call this ONCE over every row
    # they are about to touch, and decide `source_clean` / `size_from` from the loops it measures on the
    # mesh they already hold. Light on purpose - loops, rip count and z span, no fins, no bodies, no
    # cage rays - because it is a decision input, not a lab report.
    parser.add_argument("--batch", action="store_true",
                        help="light loop/z-span measurement of every name in --objects, JSON to --out")
    parser.add_argument("--objects", default="", help="comma list of object names for --batch")
    parser.add_argument("--suffix", default="", help="append this to each --objects name")
    return parser.parse_args(argv)


def _source_light(obj):
    """The source-stage facts a switch needs: boundary loops (classed), rip count, z span, islands."""
    bm = _world_bm(obj)
    bbox = openings.bbox_of([v.co.copy() for v in bm.verts])
    measures, loops, _loop_verts = _loop_rows(bm)
    islands, mirror, _centres = _islands(bm)
    data = {"object": obj.name, "verts": len(bm.verts), "faces": len(bm.faces),
            "islands": islands, "mirror_pair_islands": mirror,
            "z_span_m": round(bbox["height"], 4), "loops": loops, "loop_count": len(loops),
            "rips": sum(1 for measure in measures if openings.is_rip(measure))}
    bm.free()
    return data


def _batch(opts):
    names = [name.strip() for name in opts.objects.split(",") if name.strip()]
    out = {}
    for name in names:
        obj = bpy.data.objects.get(name + opts.suffix)
        if obj is None or obj.type != "MESH":
            out[name] = {"object": name + opts.suffix, "missing": True}
            print("SWITCH_MEASURE_MISSING|%s" % (name + opts.suffix), flush=True)
            continue
        out[name] = _source_light(obj)
        print("SWITCH_MEASURE|%s|verts=%d|loops=%d|rips=%d|z_span=%.4f"
              % (name, out[name]["verts"], out[name]["loop_count"], out[name]["rips"],
                 out[name]["z_span_m"]), flush=True)
    if opts.out:
        with open(opts.out, "w", encoding="utf-8") as handle:
            json.dump(out, handle, indent=1)
    print("BATCH|" + json.dumps(out, sort_keys=True), flush=True)
    return 0


def _fit_side(obj, side):
    """One fitted garment vs the posed body: chest/shoulder bands + shell thickness."""
    wanted = {"M": ("UMA_Human_Male", "Hips"), "F": ("UMA_Human_Female", "Hips_Female")}[side]
    body = bpy.data.objects.get(wanted[0])
    if body is None:
        return None
    bm = extra.evaluated_world_bm(obj)
    out = {"object": obj.name, "side": side, "body": body.name,
           "bands": extra.standoff(bm, body, wanted[1]), "thickness": _thickness(obj)}
    bm.free()
    return out


def _fit(opts):
    """Chest/shoulder stand-off + shell thickness of the fitted object(s), per side.

    Prefers `<Item>_M`/`<Item>_F` (the fit's own outputs); falls back to the unsuffixed object when
    a build stored the placed mesh that way, and records which one was used.
    """
    out = {"item": opts.object, "blend": opts.blend or bpy.data.filepath, "sides": {}}
    for side in ("M", "F"):
        obj = bpy.data.objects.get("%s_%s" % (opts.object, side)) or bpy.data.objects.get(opts.object)
        if obj is None or obj.type != "MESH":
            continue
        row = _fit_side(obj, side)
        if row is not None:
            out["sides"][side] = row
    print("FIT|" + json.dumps(out, sort_keys=True))
    if opts.out:
        os.makedirs(os.path.dirname(os.path.abspath(opts.out)) or ".", exist_ok=True)
        with open(opts.out, "w", encoding="utf-8") as handle:
            json.dump(out, handle, indent=1)
    return out


def _waist(opts):
    """Top of the garment vs the body's waist bone, in world z (place_lift_m's measurement)."""
    objs = bpy.data.objects
    obj = objs.get(opts.object + "_M") or objs.get(opts.object)
    body = objs.get(opts.body + "_M") or objs.get(opts.body)
    if obj is None or obj.type != "MESH":
        raise SystemExit("no mesh %r in %s" % (opts.object, opts.blend))
    waist_z, bone = _rig_z(("lower_back", "LowerBack", "Lower_Back", "Hips")), "LowerBack"
    evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
    mesh = evaluated.to_mesh()
    top = max((obj.matrix_world @ v.co).z for v in mesh.vertices)
    evaluated.to_mesh_clear()
    out = {"item": opts.object, "blend": opts.blend, "body": body.name if body else None,
           "top_z": round(top, 4), "waist_z": round(waist_z, 4) if waist_z is not None else None,
           "bone": bone if waist_z is not None else None}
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
    mean_r = sum(radii) / float(len(radii)) if radii else 0.0
    var = sum((r - mean_r) ** 2 for r in radii) / float(len(radii)) if radii else 0.0
    return {"bands": len(rings), "surface_len_m": round(length, 4),
            "cuff_radius_m": round(radii[0], 4) if radii else None,
            "radius_cv": round(math.sqrt(var) / mean_r, 4) if mean_r else None,
            "radius_min_m": round(min(radii), 4) if radii else None,
            "radius_max_m": round(max(radii), 4) if radii else None}


def _sleeves(bm, loops, bbox, bodies=()):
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
                     "cuff_clear": _cuff_clearance(bm, loop, bodies),
                     "cuff_z_frac": round((centre.z - bbox["min_z"]) / max(bbox["height"], 1e-9), 4)})
        out.append(walk)
    return out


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


def _measure(obj, want_basecolor=False, source_bm=None, bodies=()):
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
            "sleeves": _sleeves(bm, loop_verts, bbox, bodies),
            "fins": _fin_gate(bm)}
    if bodies:
        points = [v.co.copy() for v in bm.verts]
        polys = [tuple(v.index for v in face.verts) for face in bm.faces]
        data["size"] = _sizes(points, polys, bodies)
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
    if opts.batch:
        return _batch(opts)
    if opts.waist:
        _waist(opts)
        return
    if opts.fit:
        _fit(opts)
        return
    source, target = _pick(opts.blend, opts.object)
    if source is None or source.type != "MESH":
        raise SystemExit("no mesh %r (or %r_source) in %s"
                         % (opts.object, opts.object, opts.blend or bpy.data.filepath))
    source_bm = _world_bm(source) if opts.basecolor else None
    bodies = _body_pair()
    out = {"item": opts.object, "blend": opts.blend or bpy.data.filepath,
           "bodies": [_b.name for _b in bodies if _b is not None],
           "source": _measure(source, bodies=bodies)}
    out["source"]["thickness"] = _thickness(source)
    if target is not None and target is not source:
        out["remesh"] = _measure(target, bodies=bodies)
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
