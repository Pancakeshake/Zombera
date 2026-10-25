"""Garment openings versus import rips: measure a mesh's boundary loops, name them, keep the real ones.

WHY THIS MODULE EXISTS. `AgentScripts/clean_source_mesh.py` used to close EVERY boundary loop with
`bmesh.ops.holes_fill(sides=0)` and then cap whatever was left, on the assumption that a garment's own
openings do not exist in these imports. That assumption held for the police shirt (an 804-vertex import whose
209 boundary edges are 17-19 ragged panel slits) and is false for the 2026-10-25 sources: each is one clean
island with its openings modelled. Measured from build 220's clean logs, the fill changed every one:
Long_shirt boundary_edges 76 -> 0, faces 1506 -> 1510; Singlet 135 -> 0; Gym 91 -> 0; Button_Up capped=1;
Denim capped=6; Leather capped=2. The openings were FILLED, not welded (`welded_to` equals the vertex count
in every run), and the later `cut` could only re-open the few it could recognise.

THE RIP TEST IS AN AREA, NOT A LENGTH. `mean_radius_m` from a best-fit plane (what
`AgentScripts/analyse_garment.py` reports) cannot tell a rip from an opening: a long thin slit has a large
planar radius while enclosing almost no area. This module measures the area the loop encloses and reports the
EQUIVALENT radius, `sqrt(area / pi)`. A round opening of radius r measures r; a 1 mm x 60 mm slit measures
4.4 mm. On the eight sources that is the separation the threshold uses.

THRESHOLD. `RIP_EQ_RADIUS_M` below is set from the measured table in `artifacts/openings-gate/REPORT.md`,
which prints every loop of the six new sources plus the police shirt and trousers. Every real opening on the
new six is an order of magnitude above it; every police slit is below it.

USED FROM TWO PLACES, BOTH READ-ONLY HERE: `AgentScripts/clean_source_mesh.py` (which fills only loops this
module calls `rip`) and `scripts/complete-asset/openings_probe.py` (which reports a CUT blend's loops).
"""

import math

# Equivalent radius at or below which a loop is an import rip rather than a garment opening, in metres.
# Measured margin: see `artifacts/openings-gate/REPORT.md` section 1.
RIP_EQ_RADIUS_M = 0.010

# A `leg` must sit near the BOTTOM of the garment. Measured on the six new sources (build 221): the real leg
# ends are z_frac 0.023 (Leather_Pants), 0.036 (Denim_Shorts) and 0.048 (Gym_Shorts). The loop this rule exists
# to reject is the 74 mm hip/thigh rim at z_frac 0.313 that the old rule called a leg on Police_Pants (build
# 226 loop table). 0.15 is 3.1x above the highest real leg and 2.1x below the false one, so neither sits near
# the line. A loop above it stays `other` and is kept, never deleted.
LEG_MAX_Z_FRAC = 0.15

# Labels a loop can receive. `other` is a rim we do not understand (a pocket, a flap, a belt loop): KEPT.
LABELS = ("hem", "collar", "neck", "cuff", "armhole", "waist", "leg", "rip", "other")

# What each garment kind must have after the cut. Counted as a multiset by `compare_openings`.
EXPECTED = {
    "shirt": ("hem", "collar", "cuff", "cuff"),
    "singlet": ("hem", "neck", "armhole", "armhole"),
    "legwear": ("waist", "leg", "leg"),
    "none": (),
}

# Sort order for a `keep=` log list, so `hem,collar,cuff,cuff` reads in a stable order whatever the walk order.
_ORDER = {label: i for i, label in enumerate(("hem", "collar", "neck", "cuff", "armhole", "waist", "leg",
                                             "other", "rip"))}


def boundary_edges_from_polys(polys):
    """Edges used by exactly one polygon, as (min, max) vertex-index pairs."""
    use = {}
    for poly in polys:
        count = len(poly)
        for i in range(count):
            a, b = poly[i], poly[(i + 1) % count]
            key = (a, b) if a < b else (b, a)
            use[key] = use.get(key, 0) + 1
    return [edge for edge, n in use.items() if n == 1]


def boundary_edges_from_bmesh(bm):
    """Edges with exactly one linked face, as BMEdge objects."""
    return [e for e in bm.edges if len(e.link_faces) == 1]


def walk_loops(edges):
    """Ordered loops from an undirected boundary edge list.

    Both clean and probe use this one walk, so a loop the clean step calls `rip` is the same loop the probe
    calls `rip`. `edges` may be index pairs or anything hashable that maps to two vertices via `_ends`.
    """
    adj = {}
    for edge in edges:
        a, b = _ends(edge)
        adj.setdefault(a, []).append(b)
        adj.setdefault(b, []).append(a)
    used, loops = set(), []
    for edge in edges:
        a, b = _ends(edge)
        key = _edge_key(a, b)
        if key in used:
            continue
        used.add(key)
        loop = [a]
        previous, current = a, b
        while current != loop[0]:
            loop.append(current)
            step = _next_step(adj, used, current, previous)
            if step is None:
                break
            previous, current = current, step
        if len(loop) >= 3:
            loops.append(loop)
    return loops


def _ends(edge):
    if isinstance(edge, tuple):
        return edge
    verts = list(edge.verts)
    return verts[0], verts[1]


def _edge_key(a, b):
    if isinstance(a, int):
        return (a, b) if a < b else (b, a)
    ia, ib = a.index, b.index
    return (ia, ib) if ia < ib else (ib, ia)


def _next_step(adj, used, current, previous):
    for candidate in adj.get(current, ()):
        if candidate is previous or candidate == previous:
            continue
        key = _edge_key(current, candidate)
        if key not in used:
            used.add(key)
            return candidate
    return None


def measure_loop(points, bbox):
    """Geometry of one ordered loop: area, perimeter, equivalent radius, z fraction, lateral fraction.

    Plain component arithmetic, not mathutils: this keeps the module importable outside Blender so the
    self-checks can pin the classifier without opening a blend.
    """
    count = len(points)
    cx = sum(p.x for p in points) / count
    cz = sum(p.z for p in points) / count
    ax = ay = az = 0.0
    perimeter = 0.0
    for i, point in enumerate(points):
        nxt = points[(i + 1) % count]
        ax += point.y * nxt.z - point.z * nxt.y
        ay += point.z * nxt.x - point.x * nxt.z
        az += point.x * nxt.y - point.y * nxt.x
        dx, dy, dz = nxt.x - point.x, nxt.y - point.y, nxt.z - point.z
        perimeter += math.sqrt(dx * dx + dy * dy + dz * dz)
    area = 0.5 * math.sqrt(ax * ax + ay * ay + az * az)
    min_x, min_z, width = bbox["min_x"], bbox["min_z"], bbox["width"]
    half = max(width * 0.5, 1e-9)
    height = max(bbox["height"], 1e-9)
    return {
        "verts": count,
        "area_m2": area,
        "perimeter_m": perimeter,
        "radius_m": math.sqrt(area / math.pi),
        "z_frac": (cz - min_z) / height,
        "lateral_frac": abs(cx - bbox["centre_x"]) / half,
        "signed_x": cx - bbox["centre_x"],
    }


def bbox_of(points):
    xs = [p.x for p in points]
    zs = [p.z for p in points]
    return {"min_x": min(xs), "centre_x": (min(xs) + max(xs)) * 0.5,
            "width": max(xs) - min(xs), "min_z": min(zs), "height": max(zs) - min(zs)}


def measures_from_bmesh(bm):
    """[(loop_vertex_indices, measures)] for every boundary loop of a bmesh."""
    bbox = bbox_of([v.co.copy() for v in bm.verts])
    out = []
    for loop in walk_loops(boundary_edges_from_bmesh(bm)):
        points = [v.co.copy() for v in loop]
        out.append((loop, measure_loop(points, bbox)))
    return out


def is_rip(measure):
    """A loop is a rip when it encloses less than a real opening's area."""
    return measure["radius_m"] <= RIP_EQ_RADIUS_M


def _central(measure, limit=0.35):
    return measure["lateral_frac"] <= limit


def _pick(measures, indices, key, highest):
    if not indices:
        return None
    return sorted(indices, key=lambda i: key(measures[i]), reverse=highest)[0]


def _side_loops(measures, used, minimum_lateral, minimum_z=0.0):
    """One unclaimed loop on each side (+x then -x), outermost first."""
    picked = []
    for side in (1, -1):
        pool = [i for i, m in enumerate(measures) if i not in used
                and m["lateral_frac"] >= minimum_lateral
                and m["z_frac"] >= minimum_z and m["signed_x"] * side > 0]
        hit = _pick(measures, pool, lambda m: abs(m["signed_x"]), True)
        if hit is not None:
            picked.append(hit)
    return picked


def _shirt(measures, labels, used):
    central = [i for i, m in enumerate(measures) if i not in used and _central(m)]
    low = [i for i in central if measures[i]["z_frac"] <= 0.35]
    hem = _pick(measures, low or central, lambda m: m["z_frac"], False)
    if hem is not None:
        labels[hem] = "hem"
        used.add(hem)
    high = [i for i in central if i not in used and measures[i]["z_frac"] >= 0.55]
    collar = _pick(measures, high, lambda m: m["z_frac"], True)
    if collar is not None:
        labels[collar] = "collar"
        used.add(collar)
    for i in _side_loops(measures, used, 0.45):
        labels[i] = "cuff"
        used.add(i)


def _singlet(measures, labels, used):
    _shirt(measures, labels, used)
    # `_shirt` put the two outer loops in `cuff`; for a singlet they are armholes. The neck keeps the label
    # `collar` only if no lateral armhole was found, so relabel only the two lateral picks.
    for i, label in enumerate(labels):
        if label == "cuff":
            labels[i] = "armhole"
        elif label == "collar":
            labels[i] = "neck"


def _legwear(measures, labels, used):
    central = [i for i, m in enumerate(measures) if i not in used and _central(m)]
    waist = _pick(measures, central, lambda m: m["z_frac"], True)
    if waist is not None:
        labels[waist] = "waist"
        used.add(waist)
    legs = [i for i, m in enumerate(measures) if i not in used and m["lateral_frac"] >= 0.40
            and m["z_frac"] <= LEG_MAX_Z_FRAC]
    # The lowest loop on each side: pockets and knee rims sit higher and stay `other`, and so does any rim
    # above the measured leg band - the z test is what stops a 0.31 hip rim being called an ankle.
    for side in (1, -1):
        pool = [i for i in legs if measures[i]["signed_x"] * side > 0]
        hit = _pick(measures, pool, lambda m: m["z_frac"], False)
        if hit is not None:
            labels[hit] = "leg"
            used.add(hit)


def classify(measures, kind):
    """One label per loop. `rip` always wins; every unclaimed loop stays `other` and is kept."""
    labels = ["rip" if is_rip(m) else "other" for m in measures]
    used = {i for i, label in enumerate(labels) if label == "rip"}
    if kind == "shirt":
        _shirt(measures, labels, used)
    elif kind == "singlet":
        _singlet(measures, labels, used)
    elif kind == "legwear":
        _legwear(measures, labels, used)
    return labels


def keep_list(labels):
    """The non-rip labels ordered the way a `SOURCE_OPENINGS` line reads."""
    kept = [label for label in labels if label != "rip"]
    return sorted(kept, key=lambda label: _ORDER.get(label, len(_ORDER)))


def expected_openings(kind):
    return list(EXPECTED.get(kind, ()))


def compare_openings(kind, labels):
    """(missing, extra, found) as label multisets. `found` keeps duplicates: two cuffs read `cuff,cuff`."""
    expected = {}
    for label in expected_openings(kind):
        expected[label] = expected.get(label, 0) + 1
    found = {}
    for label in labels:
        if label in ("rip", "other"):
            continue
        found[label] = found.get(label, 0) + 1
    missing = []
    for label, count in expected.items():
        missing.extend([label] * max(0, count - found.get(label, 0)))
    # `other` rims are KEPT (pockets, flaps), so they are reported as extra rather than failed.
    extra = sum(1 for label in labels if label == "other")
    extra += sum(max(0, count - expected.get(label, 0)) for label, count in found.items())
    listed = sorted((label for label in labels if label not in ("rip", "other")),
                    key=lambda label: _ORDER.get(label, len(_ORDER)))
    return missing, extra, listed

