"""Pre-conform sleeve sizing for the fitted shirt (iteration 18).

Scope: the female cuff rings collapsed during `garment_fit.conform` (radius 0.031 m against a 0.063 m arm).
Measured going into the conform, the sleeve is NOT too narrow - its rim is 0.137 m about its own centre - but
that centre sits 0.089 m off the arm axis (male 0.065 m), so the projection pushes the whole ring to one
side and bunches it; circularising afterwards opens it but leaves 69-96 folds. This module fixes the sleeve
BEFORE conform: for each cuff loop it finds the surrounding sleeve rings by graph distance, recentres every
ring onto its arm axis with a weight that is 1 on the opening and fades to 0 `rings` rings up the sleeve,
and grows any ring narrower than the arm section + standoff + clear - never shrinking. On the male it
measured worse (folds 14 -> 63), which is why the shirt build passes `--sleeve-size-bodies F`.

It reuses `garment_sleeve`'s loop classification, ring BFS, arm assignment and station radius rather than
copying them, so both passes agree on which loop is which. Gated by `--sleeve-size` (default OFF): a default
build never imports or runs this, and the fit is byte-identical. Point moves only - vertex count, faces and
UVs are untouched.
"""

import math

from mathutils import Vector

import garment_sleeve as gs

try:
    import sleeve_landmark
except ImportError:                             # pragma: no cover - caller import is guarded too
    sleeve_landmark = None


def _say(say, message):
    if say is not None:
        say(message)


def _sleeve_region(points, adjacency, loop, arm, rings):
    """(axis, {vertex: (depth, s, radial, torso_fade)}) for the sleeve around one cuff loop."""
    shoulder, elbow, hand = arm[1], arm[2], arm[3]
    axis = elbow - shoulder
    length = axis.length
    if length < 1e-6:
        return None, None
    axis = axis / length
    depths, _sources = gs._ring_depths(adjacency, loop, rings)
    entries = [(i, 0) for i in loop] + list(depths.items())
    region = {}
    for i, depth in entries:
        p = points[i]
        fade = gs._torso_fade(gs._seg_distance(p, shoulder, hand))
        if fade <= 0.0:
            continue
        rel = p - shoulder
        s = rel.dot(axis)
        region[i] = (depth, s, rel - axis * s, fade)
    return axis, region


def _rings(region):
    rows = {}
    for i, (depth, s, q, fade) in region.items():
        rows.setdefault(depth, []).append((i, s, q, fade))
    return rows


def _size_ring(out, points, shoulder, axis, depth, verts, target, span):
    """Recentre one ring by w*centre and grow it to `target` with the same w. Returns ring measurements."""
    centre = sum((row[2] for row in verts), Vector()) / float(len(verts))
    before = sum((row[2].length for row in verts), 0.0) / float(len(verts))
    w = gs._smoothstep(1.0 - float(depth) / span)
    mean_r = sum(((row[2] - centre * w).length for row in verts), 0.0) / float(len(verts))
    ratio = 1.0
    if mean_r > 1e-9 and target > mean_r:
        ratio = target / mean_r
    after = 0.0
    for i, s, q, fade in verts:
        weight = w * fade
        radial = (q - centre * weight) * (1.0 + (ratio - 1.0) * weight)
        out[i] = shoulder + axis * s + radial
        after += radial.length
    return {"centre": centre, "before": before, "after": after / float(len(verts)),
            "w": w, "mean_s": sum(row[1] for row in verts) / float(len(verts))}


def _size_one_cuff(out, points, loop, arm, adjacency, body_verts, standoff, clear, rings, say):
    axis, region = _sleeve_region(points, adjacency, loop, arm, rings)
    if not region:
        _say(say, "sleeve size SKIPPED (%s): no sleeve vertices near the arm" % arm[0])
        return None
    rows = _rings(region)
    span = float(max(1, rings))
    cuff = None
    arm_section = 0.0
    for depth in sorted(rows):
        verts = rows[depth]
        mean_s = sum(row[1] for row in verts) / float(len(verts))
        section = gs._station_radius(body_verts, arm[1], axis, mean_s, 0.05)
        row = _size_ring(out, points, arm[1], axis, depth, verts,
                         section + standoff + clear, span)
        if depth == 0:
            cuff, arm_section = row, section
    if cuff is None:
        return None
    return {"side": arm[0], "offset_before": cuff["centre"].length,
            "offset_after": (cuff["centre"] * (1.0 - cuff["w"])).length,
            "radius_before": cuff["before"], "radius_after": cuff["after"],
            "arm_section": arm_section, "verts": len(region)}


def size_sleeves(points, tris, L, body_verts, standoff, clear, rings, say):
    """Recentre and grow each sleeve around its cuff before conform; returns (new points, stats).

    `points` is the placed garment, `tris` its faces, `L` the measured-body landmarks and `body_verts` the
    body point list used by `garment_sleeve._station_radius`. The input list is not mutated. Nothing is
    moved when the loop classification refuses, so the caller can use the result unconditionally.
    """
    if sleeve_landmark is None:
        _say(say, "sleeve size SKIPPED: sleeve_landmark not importable")
        return points, {"sides": []}
    adjacency, edge_use = sleeve_landmark.graph(tris, len(points))
    loops = sleeve_landmark.boundary_loops(edge_use)
    _hem, _collar, cuffs = gs.classify_loops(points, loops, L, say)
    if cuffs is None:
        return points, {"sides": []}
    arms = gs._arms(L)
    out = [p.copy() for p in points]
    sides = []
    for loop in cuffs:
        centre, radius = gs._loop_centre_radius(points, loop)
        if radius > gs.CUFF_MAX_RADIUS:
            _say(say, "sleeve size SKIPPED: loop radius %.3f m is too wide to be a cuff" % radius)
            continue
        if abs(centre.x - L["centre_x"]) < gs.CUFF_MIN_OFFSET:
            _say(say, "sleeve size SKIPPED: loop centre is on the torso centre line")
            continue
        arm = gs._nearest_arm(centre, arms)
        row = _size_one_cuff(out, points, loop, arm, adjacency, body_verts,
                             standoff, clear, rings, say)
        if row is None:
            continue
        sides.append(row)
        _say(say, "sleeve size: %s cuff ring centre offset %.4f -> %.4f m, radius %.4f -> %.4f m "
                  "(arm section %.4f), %d verts"
             % (row["side"], row["offset_before"], row["offset_after"], row["radius_before"],
                row["radius_after"], row["arm_section"], row["verts"]))
    if not sides:
        _say(say, "sleeve size: no cuff sized")
        return points, {"sides": []}
    return out, {"sides": sides}
