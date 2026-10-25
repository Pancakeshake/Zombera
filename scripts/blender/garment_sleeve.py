"""Sleeve geometry helpers for the fitted shirt: cuff-loop classification, ring BFS and arm measurement.

Scope: the shared primitives `garment_sleeve_size.size_sleeves` (`--sleeve-size`) is built on. It finds the
shirt's open boundary loops and tells the hem, collar and two cuffs apart, walks graph rings out from a loop,
assigns a cuff to its arm and measures the arm's section at a station along it. Everything here is plain
geometry on a `points` list of `mathutils.Vector`; nothing in this module moves a vertex.

History, so the experiments are not repeated: iterations 5-7 used these helpers to move the cuffs AFTER the
conform (rim translation, a whole-sleeve swing about the shoulder, and repair passes after the swing). All three
failed - 117-800 self-intersections - because the sleeve had already been flattened onto the shoulder. The
causes were upstream: the placer lifted the whole shirt 19 cm to seat its hem (fixed by `--seat-by shoulders`)
and the female sleeve sat ~9 cm off its arm axis going into the conform (fixed by `--sleeve-size`).
"""

import math

from mathutils import Vector

# Guards. A loop that is not a cuff must never be moved, so the classification is deliberately explicit.
CUFF_MAX_RADIUS = 0.16          # m; an armhole or a hem is far wider than an opening
CUFF_MIN_OFFSET = 0.05          # m; a cuff is outboard of the torso centre line
TORSO_GUARD = 0.20              # m; a vertex this far from the arm segment is torso, never sleeve
TORSO_FADE = 0.06               # m; smooth band over which the field reaches zero at the guard
RADIUS_BAND = 0.04              # m; half-width along the arm used to measure the arm section
RADIUS_CAP = 0.15               # m; ignore torso/leg points when measuring the arm
RADIUS_PCT = 0.90               # high percentile: the ring must ENCLOSE the arm, not sit inside it


def _say(say, message):
    if say is not None:
        say(message)


def _loop_centre_radius(points, loop):
    centre = sum((points[i] for i in loop), Vector()) / float(len(loop))
    radius = sum((points[i] - centre).length for i in loop) / float(len(loop))
    return centre, radius


def _horizontal(centre, L):
    return math.hypot(centre.x - L["centre_x"], centre.y - L["y_mid"])


def classify_loops(points, loops, L, say):
    """Return (hem, collar, [cuff, cuff]) or (None, None, None).

    With the shirt's four openings the classification is: lowest centre is the hem, the near-axis loop is
    the collar, and the two remaining loops are the cuffs. Refusing on anything other than four loops is
    intentional - the caller then leaves the mesh untouched instead of moving a pocket.
    """
    if len(loops) != 4:
        _say(say, "sleeve loops SKIPPED: found %d boundary loops, expected 4" % len(loops))
        return None, None, None
    stats = [(loop, _loop_centre_radius(points, loop)) for loop in loops]
    hem_loop, (hem_c, _hem_r) = min(stats, key=lambda row: row[1][0].z)
    rest = [row for row in stats if row[0] is not hem_loop]
    collar_loop, (collar_c, _collar_r) = min(rest, key=lambda row: _horizontal(row[1][0], L))
    cuffs = [row[0] for row in rest if row[0] is not collar_loop]
    if len(cuffs) != 2:
        _say(say, "sleeve loops SKIPPED: could not isolate two cuffs (%d)" % len(cuffs))
        return None, None, None
    cuff_z = [_loop_centre_radius(points, loop)[0].z for loop in cuffs]
    _say(say, "sleeve loops: hem %.3f collar %.3f cuffs %.3f / %.3f"
         % (hem_c.z, collar_c.z, cuff_z[0], cuff_z[1]))
    return hem_loop, collar_loop, cuffs


def _arms(L):
    return [(side, L[side + "_arm"], L[side + "_elbow"], L[side + "_hand"])
            for side in ("left", "right")]


def _seg_distance(p, a, b):
    ab = b - a
    denom = ab.dot(ab)
    if denom < 1e-12:
        return (p - a).length
    t = max(0.0, min(1.0, (p - a).dot(ab) / denom))
    return (p - (a + ab * t)).length


def _nearest_arm(centre, arms):
    return min(arms, key=lambda row: _seg_distance(centre, row[1], row[2]))


def _station_radius(body_verts, shoulder, axis, station, fallback):
    """Arm section at `station` metres from the shoulder, measured off the body vertices."""
    band = []
    for p in body_verts:
        t = (p - shoulder).dot(axis)
        if abs(t - station) > RADIUS_BAND:
            continue
        d = _seg_distance(p, shoulder, shoulder + axis * station)
        if d <= RADIUS_CAP:
            band.append(d)
    if len(band) < 6:
        return max(0.02, min(0.12, fallback))
    band.sort()
    return max(0.02, min(0.12, band[int(RADIUS_PCT * (len(band) - 1))]))


def _ring_depths(adjacency, seeds, limit):
    """(depth, source seed) for every vertex within `limit` rings of the seeds, by multi-source BFS."""
    depth, source, seen = {}, {}, set(seeds)
    for seed in seeds:
        source[seed] = seed
    frontier = set(seeds)
    for level in range(1, max(0, limit) + 1):
        nxt = set()
        for i in frontier:
            for j in adjacency[i]:
                if j in seen:
                    continue
                seen.add(j)
                nxt.add(j)
                source[j] = source[i]
        if not nxt:
            break
        for j in nxt:
            depth[j] = level
        frontier = nxt
    return depth, source


def _smoothstep(t):
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def _torso_fade(distance):
    """Smoothly remove the field over the last 60 mm before the torso guard, never as a hard cut."""
    if distance <= TORSO_GUARD:
        return 1.0
    return _smoothstep((TORSO_GUARD + TORSO_FADE - distance) / TORSO_FADE)
