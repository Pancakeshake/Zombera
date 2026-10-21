"""Fit-quality metrics for a garment, as pure functions.

Kept separate from the CLI and from the fitter so a parameter sweep can score many candidates in one
Blender session without loading the file again.

Every metric maps to something visible:

  coverage   - rays cast outward from the body's own vertices; a miss is skin showing through. A
               nearest-point test is used elsewhere in this repo and fails in concavities, so this
               ray-casts instead, and only over body points inside the garment's box.
  stand_off  - signed distance from each cloth vertex to the body surface: the median is how it sits,
               the SPREAD is whether it is smooth (a large spread on a smooth body = lumpy).
  chords     - triangles with all corners outside but the middle inside. Invisible to any per-vertex
               test, and the actual cause of "the chest shows through".
  folds      - triangles facing INTO the body, measured against the BODY's normal at that point (a
               folded cloth agrees with its own normal, so it cannot be its own reference).
  stretch    - edge length now vs the same edge in the source. Same topology, so index-for-index.
  lumpiness  - how far each vertex's stand-off deviates from its neighbours' average.
"""

from mathutils import Vector
from mathutils.bvhtree import BVHTree


def bbox(pts):
    if not pts:
        return None
    return (min(p.x for p in pts), max(p.x for p in pts),
            min(p.y for p in pts), max(p.y for p in pts),
            min(p.z for p in pts), max(p.z for p in pts))


def inside_box(e, p, pad=0.0):
    return (e[0] - pad <= p.x <= e[1] + pad and e[2] - pad <= p.y <= e[3] + pad
            and e[4] - pad <= p.z <= e[5] + pad)


def self_intersections(verts, tris, bvh=None):
    """Count face pairs that intersect each other while sharing no vertex.

    This is what a crumple literally is, and it is the defect that survived every projection-and-relax
    stage: the female shirt's crease is a self-intersecting cluster modelled into the source mesh, and no
    amount of moving vertices onto the body removes geometry that already passes through itself. Pairs
    that share a vertex are skipped - neighbouring faces legitimately meet at an edge.
    """
    if bvh is None:
        bvh = BVHTree.FromPolygons(verts, tris, all_triangles=False)
    pairs = bvh.overlap(bvh)
    hits = 0
    worst = None
    for a, b in pairs:
        if a >= b:
            continue
        if set(tris[a]) & set(tris[b]):
            continue
        hits += 1
        if worst is None:
            worst = a
    return hits, worst


def analyse(verts, tris, body, garment_bvh=None, source_lengths=None,
            coverage_radius=0.15, bbox_pad=0.03, gate_on_coverage=True):
    """verts/tris: the garment in world space. body: a garment_fit.BodySurface."""
    out = {}
    n = len(verts)

    signed = []
    for p in verts:
        s = body.signed(p, 1.0)
        signed.append(s[0] if s is not None else 0.0)
    ordered = sorted(signed)
    median = ordered[n // 2]
    out["median"] = median
    out["p05"] = ordered[int(0.05 * (n - 1))]
    out["p95"] = ordered[int(0.95 * (n - 1))]
    out["max"] = ordered[-1]
    out["min"] = ordered[0]
    out["spread"] = (sum((d - median) ** 2 for d in signed) / max(1, n)) ** 0.5
    out["inside"] = sum(1 for d in signed if d < -0.002)

    chords = 0
    deepest = 0.0
    folds = 0
    for tri in tris:
        corner = [verts[i] for i in tri]
        centre = sum(corner, Vector((0.0, 0.0, 0.0))) / len(corner)
        s = body.signed(centre, 1.0)
        if s is None:
            continue
        signed_d, loc, nor = s
        if signed_d < -0.002:
            chords += 1
            deepest = max(deepest, -signed_d)
        a, b, c = corner[0], corner[1], corner[2]
        tn = (b - a).cross(c - a)
        if tn.length > 1e-9 and tn.normalized().dot(nor) < 0.0:
            folds += 1
    out["chords"] = chords
    out["chord_pct"] = 100.0 * chords / max(1, len(tris))
    out["deepest_chord"] = deepest
    out["folds"] = folds
    out["fold_pct"] = 100.0 * folds / max(1, len(tris))

    if source_lengths:
        ratios = []
        degenerate = 0
        for (i, j), src_len in source_lengths:
            if i >= n or j >= n:
                continue
            # A near-zero authored edge turns any fit into an enormous ratio: measured on the trousers,
            # x2094 and x2592, which made the best-fitting garments in the set look catastrophic. Skip
            # edges shorter than 2 mm - they carry no shape - and judge on the 99th percentile as well as
            # the max, because the max over a thousand edges is dominated by whatever is smallest.
            if src_len < 0.002:
                degenerate += 1
                continue
            ratios.append((verts[i] - verts[j]).length / src_len)
        ratios.sort()
        out["stretch"] = ratios[-1] if ratios else 0.0
        out["stretch_p99"] = ratios[int(0.99 * (len(ratios) - 1))] if ratios else 0.0
        out["degenerate_edges"] = degenerate
    else:
        out["stretch"] = 0.0
        out["stretch_p99"] = 0.0
        out["degenerate_edges"] = 0

    adjacency = {}
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency.setdefault(i, set()).add(j)
            adjacency.setdefault(j, set()).add(i)
    lumpy = 0
    for i, d in enumerate(signed):
        nb = [signed[j] for j in adjacency.get(i, ()) if j < len(signed)]
        if not nb:
            continue
        if abs(d - sum(nb) / len(nb)) > 0.005:
            lumpy += 1
    out["lumpy"] = lumpy
    out["lumpy_pct"] = 100.0 * lumpy / max(1, n)

    ge = bbox(verts)
    tested = 0
    misses = []
    if garment_bvh is not None and ge is not None:
        bverts = body.verts
        for p in bverts:
            # Which body points is this garment even responsible for? Points near the CLOTH - and the
            # distance must be measured to the GARMENT, not to the body, or every body vertex qualifies
            # (it is at distance zero from its own surface) and the ratio collapses to ~9%.
            near_cloth = garment_bvh.find_nearest(p, coverage_radius)
            if near_cloth[0] is None:
                continue
            s = body.signed(p, 0.30)
            if s is None:
                continue
            nor = s[2]
            tested += 1
            hit = garment_bvh.ray_cast(p + nor * 0.001, nor, coverage_radius)
            if hit[0] is None:
                misses.append(p)
    out["coverage"] = 1.0 - (len(misses) / tested if tested else 0.0)
    out["tested"] = tested
    out["misses"] = len(misses)
    out["miss_box"] = bbox(misses) if misses else None

    # ---------------------------------------------------------------- bunching
    # Where does the cloth pile up? If a garment carries more material than the body region needs,
    # several of its vertices land on nearly the same body location, and that pile-up is what a crease
    # looks like. Every other metric here scored the female shirt as acceptable while the render showed a
    # deep crumple, so this measures the thing those metrics missed: how many cloth vertices share one
    # 2 cm cell of BODY surface.
    CELL = 0.02
    cells = {}
    for p in verts:
        s = body.signed(p, 1.0)
        if s is None:
            continue
        loc = s[1]
        key = (int(round(loc.x / CELL)), int(round(loc.y / CELL)), int(round(loc.z / CELL)))
        cells[key] = cells.get(key, 0) + 1
    counts = sorted(cells.values(), reverse=True)
    out["cells"] = len(cells)
    out["peak_cell"] = counts[0] if counts else 0
    crowded = sum(c for c in counts if c > 3)
    out["bunched"] = crowded
    out["bunched_pct"] = 100.0 * crowded / max(1, n)

    self_hits, _ = self_intersections(verts, tris, garment_bvh)
    out["self_hits"] = self_hits
    return out


def score(m):
    """One number to rank candidates. Lower is better.

    Weighted by what is actually visible: poke-through and chords first, then folds, then the
    smoothness of the surface, then stretch spikes. Coverage is deliberately NOT a free pass - an
    uncovered patch of chest is the thing being fixed.
    """
    return (
        m["chord_pct"] * 3.0
        + m["fold_pct"] * 1.0
        + m["lumpy_pct"] * 0.15
        + m.get("bunched_pct", 0.0) * 0.8
        + max(0, m.get("peak_cell", 0) - 4) * 0.6
        + m["spread"] * 400.0
        + max(0.0, m.get("stretch_p99", m["stretch"]) - 2.0) * 1.5
        + (1.0 - m["coverage"]) * 12.0
        + max(0.0, -m["min"]) * 600.0
    )


def line(label, m):
    return ("%-22s score %6.2f | chords %5.2f%% (deep %.4f) | folds %5.1f%% | standoff %.4f spread %.4f"
            " | lumpy %4.1f%% | selfint %3d | bunch %4.1f%% peak %d | stretch p99 x%.2f | cover %5.1f%%"
            % (label, score(m), m["chord_pct"], m["deepest_chord"], m["fold_pct"],
               m["median"], m["spread"], m["lumpy_pct"], m.get("self_hits", 0), m.get("bunched_pct", 0.0),
               m.get("peak_cell", 0), m.get("stretch_p99", m["stretch"]), 100.0 * m["coverage"]))
