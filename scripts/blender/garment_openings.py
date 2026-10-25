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
# `front` is an open-front jacket's single loop that spans hem to collar; `wrist`/`ankle` are the paired
# openings of a glove/footwear source (one per hand/foot).
LABELS = ("hem", "collar", "neck", "cuff", "armhole", "waist", "leg", "front", "wrist", "ankle", "rip", "other")

# What each garment kind must have after the cut. Counted as a multiset by `compare_openings`. For a kind with
# more than one acceptable shape, `EXPECTED` is the first option and `EXPECTED_ALTERNATIVES` holds them all.
EXPECTED = {
    "shirt": ("hem", "collar", "cuff", "cuff"),
    "singlet": ("hem", "neck", "armhole", "armhole"),
    "legwear": ("waist", "leg", "leg"),
    # An open-front jacket's hem + front edge + collar are ONE loop: a single boundary that starts at the hem,
    # runs up both front edges and closes across the collar. `artifacts/new-sources-18` measured it on Plaid_Jacket
    # (zlo 0.033, zhi 0.923) and Denim_Jacket (0.046, 0.905), while every closed jacket (Hi_Vis, High_Collared)
    # keeps the ordinary hem + collar. Both shapes are accepted.
    "jacket": ("front", "cuff", "cuff"),
    "gloves": ("wrist", "wrist"),
    "footwear": ("ankle", "ankle"),
    "none": (),
}
EXPECTED_ALTERNATIVES = {
    "jacket": (("hem", "collar", "cuff", "cuff"), ("front", "cuff", "cuff")),
}

# A `front` loop must reach from the hem band to the collar band of the garment. Measured: Plaid zlo 0.033 /
# zhi 0.923, Denim 0.046 / 0.905; the highest non-front central loop on the closed jackets starts at zlo 0.585.
# 0.20 / 0.80 is 4.3x above the highest real hem start and 0.12 below the lowest real collar top.
FRONT_SPAN_LO = 0.20
FRONT_SPAN_HI = 0.80
# A wrist/ankle aperture is a real opening, not a decorative rim. Measured real ones: ankle 47.59-159.30 mm,
# the smallest real glove/boot aperture on the existing Camo_boots pair 19.77 mm. The rims below are 21-39 mm
# but fail the island test below; 15 mm is 2.1x under the smallest real wrist/ankle.
PAIR_MIN_RADIUS_M = 0.015
# A shoe's ankle opening reaches the top of its own shell. Measured z_hi: canvas 1.000, dress 1.000, cowboy
# 0.984/0.989, joggers 0.565. The 253 mm sole rims on Black_Dress_Shoes reach only 0.304 and are excluded here;
# 0.35 is 0.046 above them and 0.215 below the lowest real ankle.
FOOTWEAR_MIN_ZHI = 0.35

# Sort order for a `keep=` log list, so `hem,collar,cuff,cuff` reads in a stable order whatever the walk order.
_ORDER = {label: i for i, label in enumerate(("hem", "collar", "neck", "cuff", "armhole", "waist", "leg",
                                             "front", "wrist", "ankle", "other", "rip"))}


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
    z_lo_point = min(p.z for p in points)
    z_hi_point = max(p.z for p in points)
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
        # The loop's OWN extent, which is what tells an open-front jacket's hem-to-collar loop from a hem.
        "z_lo": (z_lo_point - min_z) / height,
        "z_hi": (z_hi_point - min_z) / height,
        "lateral_frac": abs(cx - bbox["centre_x"]) / half,
        "signed_x": cx - bbox["centre_x"],
    }


def bbox_of(points):
    xs = [p.x for p in points]
    zs = [p.z for p in points]
    return {"min_x": min(xs), "centre_x": (min(xs) + max(xs)) * 0.5,
            "width": max(xs) - min(xs), "min_z": min(zs), "height": max(zs) - min(zs)}


def _components(bm):
    """(vert_index -> component id, {id: vert count}, {id: centroid x}) over the mesh's connected islands."""
    comp, sizes, centre_x = {}, {}, {}
    for vert in bm.verts:
        if vert.index in comp:
            continue
        cid = len(sizes)
        stack = [vert]
        comp[vert.index] = cid
        members = []
        while stack:
            current = stack.pop()
            members.append(current)
            for edge in current.link_edges:
                other = edge.other_vert(current)
                if other.index not in comp:
                    comp[other.index] = cid
                    stack.append(other)
        sizes[cid] = len(members)
        centre_x[cid] = sum(v.co.x for v in members) / len(members)
    return comp, sizes, centre_x


def measures_from_bmesh(bm):
    """[(loop_vertex_objects, measures)] for every boundary loop of a bmesh.

    Each measure also carries `on_main_island`: whether its loop is on the biggest island on its side of centre.
    A glove/footwear pair splits into one hand/foot per side, and a detached thumb tube or a decorative patch is
    NOT the shell whose aperture is the wrist/ankle - measured on Boxing_Gloves, all four of its loops are two
    ends of the two thumb tubes, and the hand shells are closed.
    """
    bbox = bbox_of([v.co.copy() for v in bm.verts])
    comp, sizes, centre_x = _components(bm)
    out = []
    for loop in walk_loops(boundary_edges_from_bmesh(bm)):
        points = [v.co.copy() for v in loop]
        measure = measure_loop(points, bbox)
        cid = comp[loop[0].index]
        side = 1 if measure["signed_x"] >= 0 else -1
        same_side = [sizes[other] for other in sizes if centre_x[other] * side >= 0]
        measure["island_verts"] = sizes[cid]
        measure["on_main_island"] = sizes[cid] >= max(same_side or [0])
        out.append((loop, measure))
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


def _jacket(measures, labels, used):
    """A closed jacket is a shirt; an OPEN-FRONT one has a single hem->collar loop instead of hem + collar."""
    for i, m in enumerate(measures):
        if i in used or not _central(m):
            continue
        if m["z_lo"] <= FRONT_SPAN_LO and m["z_hi"] >= FRONT_SPAN_HI:
            labels[i] = "front"
            used.add(i)
    central = [i for i, m in enumerate(measures) if i not in used and _central(m)]
    # STRICTER THAN `_shirt`: a hem must be LOW and a collar must be HIGH. `_shirt` falls back to the lowest
    # central loop even when it is high, which would call Fur_Rimmed_Jacket's 71 mm collar (z_frac 0.807) a hem.
    low = [i for i in central if measures[i]["z_frac"] <= 0.35]
    hem = _pick(measures, low, lambda m: m["z_frac"], False)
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


def _gloves(measures, labels, used):
    """One wrist aperture per hand: the widest aperture on the hand's own shell.

    NOT an end-of-axis test. Measured on Boxing_Gloves' CUT blend: the wrist loops are r 117.17/117.66 mm at
    z_frac 0.301 on the 448-vert hand shells, because the glove's closed cuff STRAP hangs 0.16 m below the wrist
    opening, so the opening is 30 % up the pair's bounding box - an end test (z_frac <= 0.20) called it `other`
    and failed the gate on a glove whose wrists are visibly open. The island test is what keeps this honest: the
    four r 142-143 mm loops on the same pair are the two ends of the detached 87-vert THUMB tubes, and without
    `on_main_island` the widest-aperture rule would call those wrists instead.
    """
    for side in (1, -1):
        pool = [i for i, m in enumerate(measures)
                if i not in used and m["signed_x"] * side > 0
                and m.get("on_main_island", True)
                and m["radius_m"] >= PAIR_MIN_RADIUS_M]
        hit = _pick(measures, pool, lambda m: m["radius_m"], True)
        if hit is not None:
            labels[hit] = "wrist"
            used.add(hit)


def _footwear(measures, labels, used):
    """One ankle/foot aperture per foot: the widest aperture on that foot's own shell that reaches its top.

    Largest radius, not highest z: on Black_Canvas_Shoes the ankle loop is 141 mm while nine decorative rims on
    the same shell are 30-39 mm, and on Black_Dress_Shoes a 159 mm ankle beats the 253 mm SOLE rim at z_hi 0.304,
    which is excluded by the top test rather than by size.
    """
    for side in (1, -1):
        pool = [i for i, m in enumerate(measures)
                if i not in used and m["signed_x"] * side > 0
                and m.get("on_main_island", True)
                and m["radius_m"] >= PAIR_MIN_RADIUS_M
                and m["z_hi"] >= FOOTWEAR_MIN_ZHI]
        hit = _pick(measures, pool, lambda m: m["radius_m"], True)
        if hit is not None:
            labels[hit] = "ankle"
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
    elif kind == "jacket":
        _jacket(measures, labels, used)
    elif kind == "gloves":
        _gloves(measures, labels, used)
    elif kind == "footwear":
        _footwear(measures, labels, used)
    return labels


def keep_list(labels):
    """The non-rip labels ordered the way a `SOURCE_OPENINGS` line reads."""
    kept = [label for label in labels if label != "rip"]
    return sorted(kept, key=lambda label: _ORDER.get(label, len(_ORDER)))


def expected_openings(kind):
    return list(EXPECTED.get(kind, ()))


def expected_alternatives(kind):
    """Every acceptable expected multiset for a kind. One option for all but `jacket`."""
    return [tuple(option) for option in EXPECTED_ALTERNATIVES.get(kind, (EXPECTED.get(kind, ()),))]


def compare_openings(kind, labels):
    """(missing, extra, found) as label multisets. `found` keeps duplicates: two cuffs read `cuff,cuff`.

    A kind with more than one acceptable shape reports the option with the FEWEST missing labels, so an
    open-front jacket that has both cuffs reads `missing=-` rather than failing its unused hem/collar half.
    """
    found = {}
    for label in labels:
        if label in ("rip", "other"):
            continue
        found[label] = found.get(label, 0) + 1
    missing = None
    for option in expected_alternatives(kind):
        expected = {}
        for label in option:
            expected[label] = expected.get(label, 0) + 1
        candidate = []
        for label, count in expected.items():
            candidate.extend([label] * max(0, count - found.get(label, 0)))
        if missing is None or len(candidate) < len(missing):
            missing = candidate
    missing = missing or []
    # `other` rims are KEPT (pockets, flaps), so they are reported as extra rather than failed.
    extra = sum(1 for label in labels if label == "other")
    extra += sum(max(0, count - expected.get(label, 0)) for label, count in found.items())
    listed = sorted((label for label in labels if label not in ("rip", "other")),
                    key=lambda label: _ORDER.get(label, len(_ORDER)))
    return missing, extra, listed

