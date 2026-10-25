"""FIT A GARMENT'S SLEEVES ONTO ITS ARMS FROM ITS OWN NATURAL POINTS.

WHY THIS EXISTS.  `place_shirt` drops a sleeve by `arm_angle_deg` - the body's own arm angle, 41.63 deg on
the male - which is the right move for a T-POSED source and the wrong one for this garment.  Measured on the
SWAT armour's cut blend, its sleeves already hang **62.4 deg** below horizontal (cuff centres 0.80 m below
the collar and 0.42 m outboard; left and right agree to 0.3 deg), so the drop takes them to **104 deg** -
past vertical and across the torso.  Its weight is also a proximity band (full 0.0898 m, zero beyond
0.2694 m) and only **53 of 981** shell vertices sit inside it, so most of the sleeve never rotated at all.
The measured result is a flat cape from shoulder to hip with the arms bare.

Rotating cannot fix cloth that is the wrong LENGTH as well as the wrong pose: the selected sleeve measures
**0.632 m of surface** on the male, over an armhole-to-wrist span of roughly 0.35 m.
Reparameterising the sleeve along its own length onto the arm's own stations fixes pose and length together,
and it does not turn the torso into a sheet, because selection starts from the CUFF BOUNDARY LOOP rather than
from a proximity or `|x|` test.

MEASURED RESULT on the male (build 28, --only fit, --sleeve-wrap 0.7): 17 rings each side, k1 0.774 / k2 0.888,
armhole ring 0.196 m to a cuff 0.054 m against a 0.035 m wrist section, all 9 fit checks PASS, and the shell's
share within 6 cm of an arm bone rose from **2% (19/981) to 20% (199/981)** while self-intersections FELL
(placed 399 -> 260, shell 608 -> 467). Sharp edges on the shell rose 297 -> 408.

NOT SOLVED YET, and recorded so it is not mistaken for finished: the BFS wavefront escapes through the armhole
into the torso, so the SHOULDER CAP falls outside the selection - measured at ring 16, 0.176 m from the arm
axis against 0.177 m from the spine, which is the crossover.  The side render shows a bare shoulder.

WHERE THE TEAR ACTUALLY IS, corrected by measuring the pass's own per-vertex dump (`--sleeve-dump`, read by
`analyse_sleeve_dump.py`) rather than by reading the armhole band table, because the first answer here was
wrong.  The worst stretch was recorded as sitting at the armhole seam.  It does not: all **80** edges that
cross the selection boundary measure **x1.00**, because the armhole ring is at weight 0 and never moves.  The
tears are at bands 13-15, at intermediate ramp weights (0.13 to 0.77), on source edges of only 6.6-25 mm
that the map opens to 46-111 mm - the retopo's rows are far denser around the armhole than down the sleeve.

The `wrap` term was also taking the sleeve INSIDE the arm, and that is the visible "collapsed sleeve" in the
render, where the black sleeve disappears and a bare forearm shows through.  `arm_section` averaged only the
rays that hit, so a station lying ON the skin of this very coarse body (3,328 verts for the whole body)
scored the same as a thin arm.  Measured, bands 3 and 4 got target radii of 11.6 and 10.6 mm with 10 of 24
rays hitting, and `wrap` 0.7 duly took band 3's ring from a faithful 58.6 mm to 25.7 mm - inside the 34.8 mm
wrist it is supposed to sit outside of.  `wrap_section` now requires every ray to hit and the section to be
bounded, and a band that fails keeps its faithful radius; bands 14-16 also failed, at 83-144 mm against a
192 mm faithful radius, which was the TORSO being measured as an arm.

THE COLLAPSED ELBOW, and it was NOT the authored mesh. The user read the render as "the elbow part of the sleeve
is not authored correctly, see it is collapsing". Measured, the authored sleeve is a clean cone there - source
band radii 0.0819 / 0.0827 / 0.0867 / 0.0926 / 0.0989 m marching smoothly, and a smooth centroid spacing
(0.0496 / 0.0489 / 0.0443 / 0.0443 / 0.0419 m), so nothing is pinched in the source. The pinch was created by
this pass, and the dump said exactly where: `grown` (the radius the destination was BUILT at) and the radius the
band actually came out at agreed to 1% on every band at w=0 and w=1 - 0.0640/0.0646 and 0.1904/0.1947 - and
diverged only at intermediate w, worst at band 10 of the right sleeve: **built 0.0747 m, measured 0.0288 m**
(x0.39), with bands 8-13 all between x0.36 and x0.72. That signature - exact at both ends of a blend, worst in
the middle - is a rotated copy of a band being blended back onto itself.

The cause was the destination FRAME. `up_t`/`side_t` were built from a WORLD hint (+Z, or +X near-vertical),
while the source band's frame is parallel-transported from the authored sleeve. On a circular ring a roll
matters not at all, so nothing looked wrong; but a band here is a 17-60 deg ARC carrying a 20-45 mm radial
spread, so the roll decides which side of the arm that arc of cloth lands on, and the world hint was about
140 deg out on the RIGHT sleeve against about 0 deg on the LEFT - which is why the fault was grossly asymmetric
(right worst stretch x4.24 against left x3.24) and why two sides of one mirrored garment behaved differently.
The destination frame now inherits the band's own roll, transported by the MINIMAL rotation from `src_axis` to
the arm axis, so the destination is a rotated+scaled copy of the band and the blend mixes it only with itself.
Measured after: **every band survives the blend within 15% on both sides**, worst stretch x4.24 -> x3.08 with
edges over x3 4 -> 2, left against right x2.96/x3.08, stand-off median 0.0293 -> 0.0283 m, 9/9 checks.
`fit` now prints that check every run (`map fidelity`), because it is the one number that separates "the sleeve
is not on the arm" from "the sleeve is on the arm but folded".

THE SHOULDER CAP, and four measured ways of NOT getting it (all male, build 28; "coverage" is the share of
the 1,564 garment vertices within 6 / 10 cm of an arm bone):

  * `anchor="shoulder"` - start the destination at the shoulder joint instead of at the armhole ring. Real
    but small: 16.8/29.7% -> 18.0/32.5%, at x4.82 -> x5.85. It removes the elbow step entirely (k1/k2 go from
    x1.15 to x1.01), which is the cleanest evidence the anchor is right, but it cannot cover the deltoid:
    the ring that must travel the 20.5 cm is the one weighted to zero, so the destination and the weight
    fight each other.
  * `blend="relaxed"` - relax the target displacement over the whole mesh so the transition is smooth in
    space instead of a jump between rows. Best coverage of anything tried, 40.2% with the shoulder anchor,
    but x6.92 with 32 edges over x3 against x5.85 / 10.
  * extending the walk (`--sleeve-tube-gain` 3.2 / 3.6 / 4.0) - COUNTERPRODUCTIVE. Past the armhole the
    wavefront crawls across the CHEST, so the "armhole end" moves AWAY from the joint: 0.229 -> 0.281 ->
    0.330 m, and the right sleeve refuses outright at a 44.1 deg axis kink. More rings is not more shoulder.
  * `shoulder_cap` with `shape=1.0`, i.e. radial projection onto the body - DESTROYS the mesh: worst edge
    stretch x50.48 with 158 edges over x3, against x5.02 for the same cap resized uniformly, because
    neighbouring vertices at different angular positions are projected to unrelated places.

`shape=0.0` (one similarity about the joint) is the only cap that does not tear, and it still is not coverage:
it took the 24 vertices within 0.26 m of the joint and EXPANDED them - median scale 1.375 and 1.888 - because
that cloth already sits inside the body radius, so it bulges instead of draping. The SELECTION is the finding:
the whole shoulder neighbourhood holds 24 vertices at 0.26 m, 100-123 at 0.32 m and 164 at 0.40 m, out of
1,564. There is no shoulder pad in this garment to map onto the deltoid, which makes covering it a modelling
change rather than a fitting one.

TWO MODES, AND ONLY ONE OF THEM REBUILDS THE TUBE.  `mode="map"` reparameterises the sleeve; `mode="rigid"` moves
it.  The choice is a property of the SOURCE, not a tuning preference: a sleeve that has to be RE-SHAPED needs the
map, and a sleeve that is already the tube that should ship needs the move.  Getting it the wrong way round is what
produced the flared cone on the authored armour - the map faithfully re-created the walk's 0.196 m shoulder ring at
the top of a 0.054 m cuff, because it was asked to re-derive a shape that did not need re-deriving.  Measured in
`rigid` mode on the authored armour (build 91, male): turned 47.5 / 48.2 deg, axial x0.870 / x0.867 over 0.559 /
0.555 m, 341 / 339 verts, cuff -> wrist **0.0000 m** on both sides, worst edge stretch x3.48 against the map's
x4.24 / x3.08.  The axial factor is not a fit - it is the statement "the tube ends at the wrist", and pinning the
sleeve's own two ends is what makes it true.

THE MAP, and why each part is the way it is:

  t = 0 at the armhole, t = 1 at the cuff, from geodesic distance along the surface.
  t = 0.5 lands on the ELBOW and t = 1 on the WRIST - the user's own words: "half length of the arm can be
  elbows and the full length ends at the wrists".  The collar and the hem are never touched, and they are
  already right.

  THE RADIUS IS SCALED BY THE LOCAL AXIAL JACOBIAN k(t), not pulled toward the arm by a knob.  That is not
  taste: a garment authored uniformly oversized shrinks uniformly, so the map is locally a SIMILARITY and
  cannot shear the cloth inside a segment.  Measured, the cuff comes out at 0.054 m against a 0.035 m wrist
  section - 19 mm of clearance, i.e. a loose tactical cuff rather than a fitted one.  `wrap` exists as an
  OPTIONAL extra pull-in (default 0.0) for a garment that should read as skin-tight.

  THE WEIGHT w(t) IS 0 AT THE ARMBHOLE AND 1 FROM `ramp_m` INWARD, and it blends BOTH the displacement and
  the radius.  That is what keeps the armhole sewn to the torso: at w = 0 a vertex does not move at all.
  `residual` subtracts the armhole's own offset from the shoulder joint before that blend, so the large
  displacement happens out on the sleeve, where it is a rotation plus a scale, instead of being concentrated
  in the seam as shear.

  THE FRAME IS PARALLEL-TRANSPORTED inward from the cuff, so the garment's own twist is carried across and
  no roll constant has to be guessed by eye.  `roll_deg` overrides it if a fabric seam reads wrong.

  THE BAND TABLE IS ALWAYS PRINTED, because the two failure modes of this pass are both at the armhole and
  both invisible in the result: stopping too far out leaves a stub of sleeve unmapped, and stopping too far
  in drags chest onto the arm.  `kink` (degrees between consecutive band axes) and `radius` (against the
  body's own measured arm radius) are the two independent stop tests, and the band that stopped the walk is
  printed with both numbers.

Everything here moves EXISTING vertices only.  Vertex count and order are unchanged, so UVs survive and the
weights the caller transfers afterwards are still correct.

`dump_path` writes every mapped vertex - side, band, `t`, `w`, `k`, position before, position after - as JSON.
It exists because the one number this pass reports (`worst_stretch`) says a sleeve tore but not where, and the
placement the placer applies before the map makes a two-file diff meaningless: measured, the same garment in
`03-assemble/assembled.blend` and `04-fit/fitted.blend` is 1.38 m apart, so comparing those two files measures
the placement and reports it as stretch.  The dump is taken INSIDE the map, so the numbers cannot drift from
the code that produced them.
"""

import heapq
import json
import math
import os

from mathutils import Vector

# How many rings the walk may take before it gives up. A sleeve on this mesh is ~25-30 rings.
MAX_BANDS = 60
# Below this many rings there is not enough of a tube to build a frame from, and a partial fit is worse
# than none - the caller is told to fail rather than sold a half-mapped sleeve.
MIN_BANDS = 4
# A vertex is only in the sleeve if the walk ACCEPTED its band, so this is the hard ceiling on how much of
# the garment a bad stop can take.  Measured: the armour's two sleeves are well under a quarter of it.
DEFAULT_MAX_SHARE = 0.45
# Rays per arm cross-section, and how far a ray may run past the median before it is called an escape.
SECTION_RAYS = 24
SECTION_SPREAD = 2.5
# Where the destination path starts. `armhole` keeps the selected sleeve's own armhole ring exactly where it
# is - the safe choice, and the one that makes the elbow and the wrist exact. `shoulder` starts the path at the
# SHOULDER JOINT instead, which is what makes the sleeve cover the deltoid: measured, the armhole ring's
# centroid sits 0.2047 / 0.2053 m from the shoulder joint, so anchoring on it puts the top of the sleeve 20 cm
# down the arm by construction and no weight profile can bring it back up.
SLEEVE_ANCHORS = ("armhole", "shoulder")
SLEEVE_MODES = ("map", "rigid")
# How the map's weight is spread between full movement and none.
#   `ramp`    - a smoothstep over `ramp_m` of surface distance. The original, and it cannot help stepping
#               across a short edge.
#   `relaxed` - the per-vertex target displacement is relaxed over the WHOLE mesh, with the sleeve's interior
#               held at its target and the torso held still, so the transition is a harmonic field in space
#               rather than a weight jump between two rows.
SLEEVE_BLENDS = ("ramp", "relaxed", "arm")
# Metres of surface either side of the selection boundary over which `relaxed` is allowed to bend the field.
DEFAULT_DECAY_M = 0.15
DEFAULT_RELAX_ITERS = 80
# The most of the sleeve's own surface length the rigid mode's weight ramp may cover. Below 1 so the CUFF ring is
# always at full weight and therefore lands exactly on the wrist; 0.6 leaves the ramp most of the sleeve to smooth
# the armhole seam over while still pinning the end that has to be exact.
RIGID_RAMP_SHARE = 0.60
# The body arm radius the garment was AUTHORED around, measured by the fit on the male (0.0718 m, logged every run
# as "arm radius"). It is the reference the rigid mode's cross-section is sized against: the same tube on a smaller
# arm is a male-sized tube, and nothing else in the pipeline corrects girth - the only body-size correction is one
# uniform scale from the collar-to-hem height, which cannot touch circumference at all.
AUTHORED_ARM_RADIUS = 0.0718
# The smallest share of the authored cross-section the placement may shrink to. Below this the cuff closes onto the
# wrist and the fabric stops reading as cloth.
MIN_RADIAL = 0.80
def _table(message, say, label="sleeve-landmark"):
    if say is not None:
        say("%s %s" % (label, message))


def graph(tris, nverts):
    """Vertex adjacency and edge-use counts. Edge use 1 means a real opening, which is what a cuff is."""
    adjacency = [set() for _ in range(nverts)]
    edge_use = {}
    for face in tris:
        k = len(face)
        for a in range(k):
            i, j = face[a], face[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)
            key = (i, j) if i < j else (j, i)
            edge_use[key] = edge_use.get(key, 0) + 1
    return adjacency, edge_use


def boundary_loops(edge_use):
    """Ordered boundary loops.

    A boundary vertex on a welded manifold has exactly two boundary neighbours.  Where it has more the rim
    is non-manifold, and the walk takes one branch and stops rather than inventing a loop - the caller
    reports the loop count it found, so a broken rim shows up as a missing cuff instead of a wrong one.
    """
    neighbours = {}
    for (i, j), count in edge_use.items():
        if count != 1:
            continue
        neighbours.setdefault(i, set()).add(j)
        neighbours.setdefault(j, set()).add(i)
    loops, seen = [], set()
    for start in sorted(neighbours):
        if start in seen:
            continue
        loop = [start]
        seen.add(start)
        previous, current = None, start
        while True:
            options = [v for v in neighbours[current] if v != previous]
            if not options:
                break
            step = options[0]
            if step == start or step in seen:
                break
            loop.append(step)
            seen.add(step)
            previous, current = current, step
        if len(loop) >= 3:
            loops.append(loop)
    return loops


def geodesic(adjacency, points, seeds):
    """Distance along the SURFACE from a set of seed vertices, by Dijkstra over edge lengths.

    Surface distance, not BFS ring number: the retopo is 89% quads, so integer rings are ragged and a
    cross-section taken from one is not a cross-section.
    """
    inf = float("inf")
    dist = [inf] * len(points)
    heap = []
    for seed in seeds:
        dist[seed] = 0.0
        heapq.heappush(heap, (0.0, seed))
    while heap:
        here, i = heapq.heappop(heap)
        if here > dist[i] + 1e-12:
            continue
        base = points[i]
        for j in adjacency[i]:
            step = here + (points[j] - base).length
            if step < dist[j] - 1e-12:
                dist[j] = step
                heapq.heappush(heap, (step, j))
    return dist


def loop_stats(points, loop):
    centre = sum((points[i] for i in loop), Vector()) / len(loop)
    radius = sum((points[i] - centre).length for i in loop) / len(loop)
    return centre, radius


def pick_cuff(points, loops, centre, sign, x_span, say=None):
    """The cuff on one side: a small boundary loop, far out from the garment's own centre on that side.

    Falls back through progressively weaker tests rather than returning a wrong loop silently - an
    armhole-sized loop is far bigger than a cuff, so radius < 0.15 m alone removes a sleeveless opening.
    """
    near = []
    for loop in loops:
        c, r = loop_stats(points, loop)
        offset = (c.x - centre.x) * sign
        if offset <= 0.0 or r >= 0.15:
            continue
        near.append((offset, len(loop), loop, c, r))
    if not near:
        return None, "no boundary loop outboard on this side"
    # THE OUTBOARD FILTER IS NOT A PREFERENCE. On a garment whose sleeve was kept whole there is no cuff loop at
    # all, and the fallback below used to accept ANY small loop: measured, it seeded the walk on a pocket at offset
    # +0.120 m and reported a 0.16 m "sleeve" that folded on the third band. Refusing here lets the caller use the
    # closed end instead, which is always at the garment's extremity.
    far = [row for row in near if row[0] >= 0.25 * x_span]
    if not far:
        return None, "no boundary loop far enough outboard to be a cuff"
    best = max(far, key=lambda row: (row[3] - centre).length)
    _table("%s cuff: loop of %d verts, radius %.4f m, offset %+.3f m"
           % ("left" if sign > 0 else "right", best[1], best[4], best[0]), say)
    return best[2], None


def pick_cap_ring(points, tris, centre, sign, say=None):
    """The ring where a CLOSED sleeve's end cap meets the tube.

    A BFS ring from the tip does NOT work: near a pole the levels are concentric circles ON the cap, not
    cross-sections of the tube (measured: an 8-vertex ring with a 0.72 m perimeter that made the walk fold on its
    third band). The cap is a FLAT PATCH, so flood-filling from the tip face while the normal stays within 35
    degrees finds exactly the cap, and its rim is the tube's first cross-section.
    """
    centroids = []
    for face in tris:
        c = Vector((0.0, 0.0, 0.0))
        for index in face:
            c += points[index]
        centroids.append(c / len(face))
    tip = max(range(len(tris)), key=lambda k: (centroids[k] - centre).x * sign)
    first = tris[tip]
    normal = (points[first[1]] - points[first[0]]).cross(points[first[2]] - points[first[0]])
    if normal.length < 1e-12:
        return None, "degenerate tip face"
    normal.normalize()

    edge_faces = {}
    for key, face in enumerate(tris):
        for slot in range(len(face)):
            a, b = face[slot], face[(slot + 1) % len(face)]
            edge_faces.setdefault((min(a, b), max(a, b)), []).append(key)

    patch = {tip}
    frontier = [tip]
    limit = math.cos(math.radians(35.0))
    while frontier:
        nxt = []
        for key in frontier:
            face = tris[key]
            for slot in range(len(face)):
                a, b = face[slot], face[(slot + 1) % len(face)]
                for other in edge_faces[(min(a, b), max(a, b))]:
                    if other in patch:
                        continue
                    g = tris[other]
                    n = (points[g[1]] - points[g[0]]).cross(points[g[2]] - points[g[0]])
                    if n.length < 1e-12:
                        continue
                    if abs(n.normalized().dot(normal)) >= limit:
                        patch.add(other)
                        nxt.append(other)
        frontier = nxt

    counts = {}
    for key in patch:
        face = tris[key]
        for slot in range(len(face)):
            a, b = face[slot], face[(slot + 1) % len(face)]
            edge = (min(a, b), max(a, b))
            counts[edge] = counts.get(edge, 0) + 1
    rim = [edge for edge, used in counts.items() if used == 1]
    if len(rim) < 6:
        return None, "cap patch has %d faces and %d rim edge(s)" % (len(patch), len(rim))

    adjacency = {}
    for a, b in rim:
        adjacency.setdefault(a, []).append(b)
        adjacency.setdefault(b, []).append(a)
    start = rim[0][0]
    loop, previous, current = [], None, start
    while True:
        loop.append(current)
        nxt = [x for x in adjacency[current] if x != previous]
        if not nxt:
            break
        previous, current = current, nxt[0]
        if current == start or len(loop) > len(rim) + 2:
            break
    if len(loop) < 6:
        return None, "cap rim did not close (%d of %d edges)" % (len(loop), len(rim))
    radius = sum((points[i] - sum((points[j] for j in loop), Vector()) / len(loop)).length
                 for i in loop) / len(loop)
    _table("cuff from the closed end: cap of %d faces, rim %d verts, radius %.4f m"
           % (len(patch), len(loop), radius), say)
    return loop, None


def distance_to_segment(p, a, b):
    ab = b - a
    denom = ab.dot(ab)
    if denom < 1e-12:
        return (p - a).length
    t = max(0.0, min(1.0, (p - a).dot(ab) / denom))
    return (p - (a + ab * t)).length


def band_table(points, adjacency, seeds, dist, arm_radius, say, side, tube_gain, kink_limit,
               shoulder=None, wrist=None, spine=None, max_bands=MAX_BANDS):
    """Walk inward from the cuff one TOPOLOGICAL RING at a time, and stop at the armhole.

    A BAND IS A BFS RING, not a slice of geodesic distance. Measured: slicing by distance put 28, 16 and 7
    vertices in adjacent 2 cm bands of a 1519-poly sleeve, because the mesh rows are ~2.5-3 cm apart and a
    fixed-width slice cuts between them. The per-band centroid then jumped and the axis kink read 73 deg on
    a straight tube, refusing the sleeve at 4 cm from the cuff. A BFS level is a complete row by
    construction, so its centroid is stable; geodesic distance is still MEASURED per ring, and it is what
    `t` and the sleeve's own length are taken from.

    Two stop tests:

    * `radius` - the ring's mean radius about its centroid, against the BODY's measured arm radius. This is
      the primary stop, and its multiple is CALIBRATED FROM MEASUREMENT. Rings ran 0.141, 0.168, 0.195 m
      straight from the armhole into the chest with no jump, so a tight cap (1.9x arm radius) cut the walk off
      mid-upper-arm and left the whole SHOULDER CAP unmapped and bare in the render, while a loose one
      overshoots into the chest. Overshoot is the safer error - the ramp weight is 0 at the far end, so extra
      rings barely move - but it is not free, because the ramp then drags chest instead of armhole.
    * `kink` - the turning angle between consecutive ring axes, as a backstop.

    A "nearer the arm segment than the spine axis" test was tried and REMOVED: measured at the cuff, the
    centroid is 0.426 m from the arm and 0.389 m from the spine, because a hanging sleeve really is nearer
    the body's centre line than a 41.6-degree arm. That test only means anything after the map.

    Coverage is deliberately NOT a test: a ring cut through the torso is a closed ring too, so "is this a
    loop" cannot tell sleeve from chest.
    """
    cap = tube_gain * arm_radius
    rings, centroids, radii = [], [], []
    band_of = {}
    # `band` is the count of ACCEPTED rings, so it must start as None: initialising it to 0 made the
    # `stop["band"] == b` break fire at b=0, which ended every walk after the cuff.
    stop = {"band": None, "reason": "reached max bands", "kink": 0.0, "radius": 0.0, "count": 0}
    level = {v: 0 for v in seeds}
    frontier = sorted(seeds)
    b = 0
    while frontier and b < max_bands:
        members = sorted(frontier)
        centre = sum((points[i] for i in members), Vector()) / len(members)
        radius = sum((points[i] - centre).length for i in members) / len(members)
        rings.append(members)
        centroids.append(centre)
        radii.append(radius)
        for i in members:
            band_of[i] = b
        # the turning angle between consecutive CENTRELINE steps, from a 2-ring baseline so one ragged row
        # cannot invent a kink on its own
        kink = 0.0
        if b >= 2:
            back = centroids[b - 1] - centroids[b - 2]
            now = centroids[b] - centroids[b - 1]
            if back.length > 1e-9 and now.length > 1e-9:
                kink = math.degrees(back.angle(now))
        to_arm = to_spine = None
        if shoulder is not None and wrist is not None:
            to_arm = distance_to_segment(centre, shoulder, wrist)
        if spine is not None:
            to_spine = math.hypot(centre.x - spine[0], centre.y - spine[1])
        mark = ""
        if radius > cap:
            stop = {"band": b, "reason": "radius %.4f m over %.2f x arm radius (%.4f m)"
                                         % (radius, tube_gain, cap), "kink": kink, "radius": radius,
                    "count": len(members)}
            mark = " <-- STOP"
        elif kink > kink_limit:
            stop = {"band": b, "reason": "axis kink %.1f deg over %.0f" % (kink, kink_limit),
                    "kink": kink, "radius": radius, "count": len(members)}
            mark = " <-- STOP"
        _table("%s band %2d  %3d verts  radius %.4f  kink %5.1f deg  dist %.3f m  arm %.3f  spine %.3f%s"
               % (side, b, len(members), radius, kink,
                  sum(dist[i] for i in members) / len(members),
                  -1.0 if to_arm is None else to_arm, -1.0 if to_spine is None else to_spine, mark), say)
        if stop["band"] is not None:
            break
        nxt = []
        for v in frontier:
            for n in adjacency[v]:
                if n not in level:
                    level[n] = b + 1
                    nxt.append(n)
        frontier = nxt
        b += 1
    if stop["band"] is None:
        stop["band"] = len(rings)
    return rings, centroids, radii, band_of, stop


def arm_section(bvh, origin, axis, rays=24, reach=0.30, detail=False):
    """How far the body is from a point on the arm axis, in the plane perpendicular to it.

    Mean and max over rays, so a forearm that is not round is reported honestly rather than averaged into
    a circle.  Returns (mean, max) or (None, None) when the body is not hit at all - or, with `detail`, a
    third value carrying the hit count, the min, the max and the median.

    THE HIT COUNT IS WHAT MAKES THIS USABLE, and it was missing.  `mean` averages only the rays that HIT and
    silently drops the rest, so "a 3.6 mm arm" and "the station is on the skin rather than inside the limb"
    produce the same number.  Measured on the male body from the sleeve's own arm stations, bands 3 and 4
    returned means of 3.6 and 2.6 mm because only 10 of the 24 rays hit at all.
    """
    if bvh is None:
        empty = {"hits": 0, "rays": rays, "min": None, "max": None, "median": None}
        return (None, None, empty) if detail else (None, None)
    helper = Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.9 else Vector((1.0, 0.0, 0.0))
    e1 = axis.cross(helper).normalized()
    e2 = e1.cross(axis).normalized()
    hits = []
    for s in range(rays):
        ang = 2.0 * math.pi * s / float(rays)
        direction = (e1 * math.cos(ang) + e2 * math.sin(ang)).normalized()
        found = bvh.ray_cast(origin, direction, reach)
        if found[0] is not None:
            hits.append(found[3])
    if not hits:
        empty = {"hits": 0, "rays": rays, "min": None, "max": None, "median": None}
        return (None, None, empty) if detail else (None, None)
    ordered = sorted(hits)
    mean, high = sum(hits) / len(hits), ordered[-1]
    if not detail:
        return mean, high
    info = {"hits": len(hits), "rays": rays, "min": ordered[0], "max": high,
            "median": ordered[len(ordered) // 2], "mean": mean}
    return mean, high, info


def wrap_section(bvh, origin, axis, rays=SECTION_RAYS, spread=SECTION_SPREAD):
    """The RADIUS the body presents around `origin`, or None when that cannot be measured.

    Returns the raw measured radius; the caller decides what to do with it, because "how much bigger than the
    body should this garment be" is a property of the GARMENT, not of the arm (see `looseness` in `fit`).
    Measured on the SWAT armour, the sleeve is a uniform 1.65-1.71x the arm's circumference, so pulling it to
    the body's own section asks for 1.0x and makes a loose tactical sleeve skin-tight.

    Two conditions, both from measurement:

    * EVERY ray must hit.  A station inside a closed limb is inside it in all directions; misses mean the
      station is on or outside the skin, so the median of a handful of grazing hits is not a radius.
    * max <= `spread` x median.  A ray that runs far past the section has left the limb.  Measured 0.2978 m
      against a 0.0751 m mean at the armhole band, which is a ray crossing the torso, not an arm.

    A band that fails either test keeps its faithful radius.  That is the safe error: the faithful radius is
    what the map produces for a uniformly-oversized garment, so skipping `wrap` returns a looser sleeve
    rather than one inside the arm.
    """
    if bvh is None:
        return None, {"hits": 0, "rays": rays, "why": "no body surface"}
    _mean, high, info = arm_section(bvh, origin, axis, rays=rays, detail=True)
    if not info["hits"]:
        info["why"] = "no ray hit"
        return None, info
    if info["hits"] < rays:
        info["why"] = "only %d of %d rays hit" % (info["hits"], rays)
        return None, info
    if high > spread * info["median"]:
        info["why"] = ("max %.4f over %.1f x median %.4f - a ray left the limb"
                       % (high, spread, info["median"]))
        return None, info
    info["why"] = "ok"
    return info["median"], info


# The shoulder cap cannot be reached by the walk. Measured: past the armhole the wavefront crawls across the
# CHEST - raising `tube_gain` to 3.2 / 3.6 / 4.0 moved the "armhole end" from 0.229 to 0.281 to 0.330 m from
# the shoulder joint, i.e. further away each time, and the right sleeve refused outright at a 44.1 deg axis
# kink. So the cloth over the deltoid is chosen GEOMETRICALLY instead: a sphere about the shoulder joint, cut
# off before the neck, mapped as a similarity about that joint so it sits on the deltoid without losing the
# pad's volume. `cap_reach` 0 disables it.
DEFAULT_CAP_OVER = 0.5          # how far towards the neck the cap may extend, as a share of shoulder->neck
DEFAULT_CAP_CLEAR = 0.012       # metres the resized cap stands off the body
DEFAULT_CAP_REACH = 0.26        # metres from the shoulder joint


def shoulder_cap(points, shoulder, other_shoulder, neck, body_bvh, exclude,
                 reach=DEFAULT_CAP_REACH, over=DEFAULT_CAP_OVER, clear=DEFAULT_CAP_CLEAR,
                 shape=0.0, say=None):
    """Destination for the cloth over the deltoid, selected by PROXIMITY instead of by the cuff walk.

    Returns (targets, q, info).  `q` is positive inside the cap and zero at its rim, so the relaxed field
    treats the cap's own boundary the same way it treats the sleeve's.

    THE RESIZE IS A SIMILARITY ABOUT THE JOINT, by default - one scale for the whole cap, taken from the
    median of `body radius + clear` against each vertex's own radius. Projecting every vertex onto the body
    would flatten an armour pad to a shell; a single scale leaves the pad's shape intact and only resizes it.
    `shape` 0..1 mixes in the per-vertex radial projection for a cap that has to be wrapped hard.

    `exclude` is the sleeve selection: the walk's own vertices keep the sleeve map, which is the better model
    for a tube, so the cap only ADDS the cloth the walk never reached.
    """
    ids = []
    for i, p in enumerate(points):
        if i in exclude:
            continue
        offset = p - shoulder
        if offset.length > reach:
            continue
        if other_shoulder is not None and (p - other_shoulder).length < offset.length:
            continue        # nearer the other shoulder, so it belongs to that side
        if neck is not None:
            axis = neck - shoulder
            if axis.length > 1e-9 and offset.dot(axis.normalized()) > over * axis.length:
                continue    # past the cut towards the neck
        ids.append(i)
    targets, q, info = {}, {}, {"verts": len(ids), "scale": None, "radial": 0, "why": ""}
    if not ids:
        info["why"] = "no cloth within %.3f m of the shoulder joint" % reach
        return targets, q, info
    if body_bvh is None:
        info["why"] = "no body surface to resize against"
        info["verts"] = len(ids)
        return targets, q, info
    ratios = []
    for i in ids:
        offset = points[i] - shoulder
        length = offset.length
        if length < 1e-6:
            continue
        hit = body_bvh.ray_cast(shoulder, offset / length, reach * 1.6)
        if hit[0] is None:
            continue
        ratios.append((i, (hit[3] + clear) / length))
    if not ratios:
        info["why"] = "no body surface around the joint in any of %d directions" % len(ids)
        return targets, q, info
    ordered = sorted(value for _i, value in ratios)
    uniform = ordered[len(ordered) // 2]
    per_vertex = dict(ratios)
    for i in ids:
        offset = points[i] - shoulder
        scale = uniform
        if shape > 0.0 and i in per_vertex:
            scale = uniform * (1.0 - shape) + per_vertex[i] * shape
            info["radial"] += 1
        targets[i] = shoulder + offset * scale
        q[i] = reach - offset.length
    info["scale"] = uniform
    _table("cap: %d verts within %.3f m of the joint, resize x%.3f about the joint (%d radially projected), "
           "cut at %.0f%% of the way to the neck"
           % (len(ids), reach, uniform, info["radial"], 100.0 * over), say)
    del exclude
    return targets, q, info


def compress_hem(points, tris, target_z, blend_z, arm_segments=(), arm_clear=0.10,
                 spread=0.10, say=None, current=None):
    """Raise a garment's BOTTOM OPENING to `target_z`, while leaving the arm sleeves where they are.

    WHY THIS IS NOT A HEM LIFT.  Measured on the SWAT armour: the torso and BOTH sleeves are one connected
    shell of 981 vertices, and in the A-pose the cuffs hang at 1.2173 m while the lower back is at 1.2657 m -
    i.e. the target hem is 4.7 cm ABOVE the cuffs, and 145 sleeve vertices sit below it.  So a translation of
    everything below the waist (`set_hem`) drags the cuffs off the wrists, and a flat cut slices 5 cm off both
    sleeves.  Neither is what "put the bottom of the torso at the lower back" means.

    The move is a z-COMPRESSION about `blend_z`, which cannot fold because it is a scale, and the sleeve
    vertices are held still.  Between the two, over `spread` metres of shell either side of `arm_clear`, the
    displacement is interpolated by neighbour averaging, so the seam is softened instead of stepped.

    `current` IS THE TORSO HEM, AND PASSING IT IS NOT OPTIONAL ON A SLEEVED GARMENT. Left to itself this
    function takes `min z` as the bottom to move - which on a garment with sleeves is a CUFF, and the cuff is
    then HELD STILL by `arm_clear` below.  The ratio is therefore solved against a point that cannot move, and
    every vertex that can move is over-compressed by the difference.  Measured on builds 109 and 112: `min z`
    0.9911 (a held sleeve tip) gave ratio 0.819 about `spine1` 1.4447, which lifted a hem the seat had just
    placed at 1.0432 to **1.1159** - the measured hem ring was 1.116..1.132, 73 mm high, and that is exactly
    the 23 mm of bare skin between the vest hem (1.116) and the trouser waist (1.093).  Given the hem level
    1.0432 the ratio is 0.925 and the hem lands on `target_z` = 1.0732.

    Vertices far from the arms get the exact compression; vertices within `arm_clear` do not move at all.
    """
    count = len(points)
    lowest_now = min(p.z for p in points)
    current = lowest_now if current is None else current
    if target_z is None or blend_z is None:
        return list(points), {"moved": 0.0}
    if target_z <= current + 1e-4:
        _table("hem: bottom is already at %.4f m, target %.4f m - nothing to do" % (current, target_z), say)
        return list(points), {"moved": 0.0, "ratio": 1.0}
    if target_z >= blend_z - 1e-4:
        raise ValueError("cannot compress the hem to %.4f m with a blend at %.4f m: the target has to be below "
                         "the blend, or the skirt has no height left to scale" % (target_z, blend_z))
    ratio = (blend_z - target_z) / (blend_z - current)
    adjacency, _edge_use = graph(tris, count)
    want = [Vector((0.0, 0.0, (blend_z - (blend_z - p.z) * ratio) - p.z)) if p.z < blend_z else Vector()
            for p in points]
    # Three zones by distance to the arm bones: the sleeve itself holds still, the torso takes the exact
    # compression, and `spread` metres between them is relaxed so the two meet over a band instead of a seam.
    away = []
    for p in points:
        best = float("inf")
        for a, b in arm_segments:
            best = min(best, distance_to_segment(p, a, b))
        away.append(best)
    delta = list(want)
    fixed = [True] * count
    free = []
    for i in range(count):
        if away[i] < arm_clear:
            delta[i] = Vector()             # sleeve: no movement at all
        elif away[i] > arm_clear + spread:
            pass                            # torso: the exact compression
        else:
            fixed[i] = False                # the transition band
            free.append(i)
    for _ in range(120):
        for i in free:
            total = Vector()
            n = 0
            for j in adjacency[i]:
                total += delta[j]
                n += 1
            if n:
                delta[i] = total / n
    moved = sum(1 for i in range(count) if delta[i].length > 1e-4)
    lowest = min(range(count), key=lambda i: points[i].z)
    _table("hem compression: %.4f -> %.4f m (scale %.3f about the blend at %.4f m), %d of %d verts moved, "
           "%d held around the arms (within %.3f m), %d relaxed over a %.3f m band, lowest vertex now %.4f m"
           % (current, blend_z - (blend_z - current) * ratio, ratio, blend_z, moved, count,
              sum(1 for d in away if d < arm_clear), arm_clear, len(free), spread,
              points[lowest].z + delta[lowest].z), say)
    return [points[i] + delta[i] for i in range(count)], {"moved": moved, "ratio": ratio}


def relax_displacement(points, adjacency, targets, q_lists, selected, decay_m, iters, say=None):
    """Spread the selected vertices' target displacements over the whole mesh.

    WHY THIS EXISTS, and what it replaces.  The ramp blends two positions and cannot avoid a weight STEP
    between adjacent rings: measured on the armour, the retopo's rows are 5-10x denser around the armhole than
    down the sleeve, so a 0.32 change in weight between neighbouring rows opened a 9.3 mm edge to 96.7 mm.  A
    displacement FIELD relaxed over the mesh has no such step, because every interior value is the average of
    its neighbours'; the transition costs smoothness in SPACE, which cloth can absorb, instead of a jump
    between two rows.

    `q` is the signed distance from the selection boundary along the surface, positive inside the sleeve, so
    `decay_m` either side of zero is the band the field is free in.  Everything deeper inside is held at its
    target (so the cuff and the elbow stay exact), and everything further out is held still (so the torso and
    the hem are untouched).
    """
    count = len(points)
    q = [max(q_list[i] for q_list in q_lists) for i in range(count)] if q_lists else [0.0] * count
    delta = [Vector() for _ in range(count)]
    fixed = [False] * count
    for i in range(count):
        if i in selected:
            delta[i] = targets[i] - points[i]
        if i in selected and q[i] > decay_m:
            fixed[i] = True
        elif i not in selected and q[i] < -decay_m:
            fixed[i] = True
    free = [i for i in range(count) if not fixed[i]]
    held = count - len(free)
    for _ in range(iters):
        for i in free:
            total = Vector()
            neighbours = 0
            for j in adjacency[i]:
                total += delta[j]
                neighbours += 1
            if neighbours:
                delta[i] = total / neighbours
    moved = sum(1 for i in free if delta[i].length > 1e-4)
    _table("relaxed the displacement field over %d verts: %d held (%d at target, %d still), %d free, "
           "%d of them moved, %.2f m either side of the boundary"
           % (count, held, sum(1 for i in range(count) if fixed[i] and i in selected),
              sum(1 for i in range(count) if fixed[i] and i not in selected), len(free), moved, decay_m),
           say)
    return [points[i] + delta[i] for i in range(count)]


def fit(points, tris, L, body_bvh=None, wrap=0.0, clear=0.008, ramp_m=0.20, tube_gain=2.8,
        roll_deg=None, max_share=DEFAULT_MAX_SHARE, kink_limit=40.0,
        max_bands=MAX_BANDS, analyse=False, say=None, dump_path=None, anchor="armhole", looseness=None,
        blend="ramp", decay_m=DEFAULT_DECAY_M, relax_iters=DEFAULT_RELAX_ITERS,
        cap_reach=0.0, cap_over=DEFAULT_CAP_OVER, cap_clear=DEFAULT_CAP_CLEAR, cap_shape=0.0,
        arm_share=None, mode="map"):
    """Map both sleeves onto their arms.  Returns (new_points, stats).

    `mode` selects what "onto the arm" means:
      * "map"   - reparameterise the sleeve band by band onto shoulder -> elbow -> wrist (the original pass).
                  Correct for a sleeve that has to be re-shaped; it re-derives the cross-section.
      * "rigid" - swing the authored tube onto the arm and stop its cuff at the wrist. Radii are never scaled,
                  so the authored cross-section survives; only the axial spacing changes.

    `stats["sides"]` carries one row per side and `stats["ok"]` is False if either side was refused; the
    caller fails the item's fit on that, deliberately: a sleeve left where it was authored is a fault, and
    a fault that renders is only safe if it also refuses to pass.
    """
    nverts = len(points)
    if mode not in SLEEVE_MODES:
        raise ValueError("unknown sleeve mode %r; known modes are %s" % (mode, ", ".join(SLEEVE_MODES)))
    if anchor not in SLEEVE_ANCHORS:
        raise ValueError("unknown sleeve anchor %r; known anchors are %s"
                         % (anchor, ", ".join(SLEEVE_ANCHORS)))
    if blend not in SLEEVE_BLENDS:
        raise ValueError("unknown sleeve blend %r; known blends are %s"
                         % (blend, ", ".join(SLEEVE_BLENDS)))
    if blend == "arm" and (arm_share is None or len(arm_share) != len(points)):
        raise ValueError("blend='arm' needs one arm-bone share per vertex (%s given)"
                         % ("none" if arm_share is None else len(arm_share)))
    adjacency, edge_use = graph(tris, nverts)
    loops = boundary_loops(edge_use)
    centre = sum(points, Vector()) / nverts if nverts else Vector()
    xs = [p.x for p in points]
    x_span = max(xs) - min(xs) if xs else 1.0
    arm_radius = L.get("arm_radius") or 0.05

    out = list(points)
    stats = {"sides": [], "ok": True, "loops": len(loops), "arm_radius": arm_radius,
             "kink_limit": kink_limit, "tube_gain": tube_gain, "wrap": wrap, "ramp_m": ramp_m,
             "anchor": anchor, "analyse": bool(analyse)}
    dump_rows = []
    pure = {}
    q_lists = []
    selected_all = set()
    dump_payload = {"tris": len(tris), "verts": nverts,
                    "arm_radius": arm_radius, "wrap": wrap, "ramp_m": ramp_m,
                    "tube_gain": tube_gain, "kink_limit": kink_limit, "sides": []}

    for sign in (+1.0, -1.0):
        side = "left" if sign > 0 else "right"
        shoulder = L["left_arm"] if sign > 0 else L["right_arm"]
        wrist = L["left_hand"] if sign > 0 else L["right_hand"]
        elbow = L.get("left_elbow") if sign > 0 else L.get("right_elbow")
        row = {"side": side, "ok": False, "reason": "", "mapped_verts": 0}
        stats["sides"].append(row)

        cuff, why = pick_cuff(points, loops, centre, sign, x_span, say)
        if cuff is None:
            # A sleeve that was never cut has no boundary loop; fall back to the ring just inside its closed end,
            # so "do not cut the sleeve" and "place it on the arm" can both be true.
            cuff, why = pick_cap_ring(points, tris, centre, sign, say)
        if cuff is None:
            row["reason"] = why
            stats["ok"] = False
            _table("%s REFUSED: %s" % (side, why), say)
            continue

        dist = geodesic(adjacency, points, cuff)
        bands, centroids, radii, band_of, stop = band_table(
            points, adjacency, cuff, dist, arm_radius, say, side, tube_gain, kink_limit,
            shoulder=shoulder, wrist=wrist, spine=(L.get("centre_x"), L.get("y_mid")),
            max_bands=max_bands)
        accepted = stop["band"]
        row.update({"cuff_loop": len(cuff), "bands": accepted, "stop": stop,
                    "cuff_radius": radii[0] if radii else 0.0,
                    "armhole_radius": radii[accepted - 1] if accepted else 0.0})
        if accepted < MIN_BANDS:
            row["reason"] = "only %d band(s) survived the walk (%s)" % (accepted, stop["reason"])
            stats["ok"] = False
            _table("%s REFUSED: %s" % (side, row["reason"]), say)
            continue

        selected = [i for i, b in band_of.items() if b < accepted]
        sleeve_faces = [f for f in tris if all(band_of.get(i, 1 << 30) < accepted for i in f)]
        share = float(len(sleeve_faces)) / max(1, len(tris))
        row.update({"mapped_verts": len(selected), "faces": len(sleeve_faces), "share": share})
        if share > max_share:
            row["reason"] = "selection is %.0f%% of the garment (limit %.0f%%)" % (100.0 * share,
                                                                                 100.0 * max_share)
            stats["ok"] = False
            _table("%s REFUSED: %s" % (side, row["reason"]), say)
            continue

        # ---- rigid placement: the authored tube is MOVED onto the arm, never rebuilt -------------------------
        #
        # WHY THIS EXISTS. The map below reparameterises every band onto armhole -> elbow (t=0.5) -> wrist, and
        # scales each band's radius by the local axial Jacobian. That is right for a sleeve that has to be
        # RE-SHAPED, and wrong for a sleeve that is already the tube that should ship: on the authored SWAT armour
        # the walk's top ring is 0.196 m across because it wraps the shoulder, so the map faithfully re-creates a
        # 0.196 m ring at the top of a 0.054 m cuff - the flared cone. Nothing in the map is at fault; it was asked
        # to re-derive, and re-derive is exactly the operation that splits a tube that was already correct.
        #
        # A rigid placement keeps every ring's radius and every edge within a ring, so the authored cross-section
        # survives untouched. Two operations about the ARMHOLE RING, which is the seam that is sewn to the torso:
        #
        #   * rotate the sleeve's own axis onto the arm's axis - a rigid turn, so the tube is still a tube;
        #   * scale ONLY ALONG THE ARM AXIS. The radial component is never scaled, so the cross-section is
        #     invariant: at weight 0 and at weight 1 a ring has the SAME radius, which means the blend between
        #     them cannot pinch it either. That is the property the map does not have and cannot be given.
        #
        # PIVOT ON THE ARMHOLE RING, NOT THE SHOULDER JOINT, and the difference is measurable. The walk stops on a
        # ring whose centroid sits 0.20 m from the shoulder joint, and that offset is not along the arm: pivoting on
        # the joint therefore leaves its PERPENDICULAR part as a rigid translation that no axial scale can remove -
        # measured, the first version of this branch landed the cuff 0.11 m off the wrist. Anchoring on the ring's
        # own centroid and pointing at the wrist makes the destination a function of the sleeve's two ends, so the
        # cuff lands ON the wrist by construction rather than by tuning.
        #
        # The axial factor is NOT a fit. It is the statement "the tube ends at the wrist": this sleeve is authored
        # longer than armhole -> wrist, so pinning both ends is precisely what makes the requirement true. Rings
        # get closer together; they never change size.
        if mode == "rigid":
            g_armhole = sum(dist[i] for i in bands[accepted - 1]) / len(bands[accepted - 1])
            armhole_centre = centroids[accepted - 1]
            pivot = armhole_centre.copy()
            cuff_centre = centroids[0]
            src = cuff_centre - pivot
            src_len = max(src.length, 1e-6)
            src_axis = src / src_len
            to_wrist = wrist - pivot
            dst_len = max(to_wrist.length, 1e-6)
            dst_axis = to_wrist / dst_len
            turn = src_axis.rotation_difference(dst_axis)
            angle = math.degrees(turn.angle)
            k_axial = dst_len / src_len
            # THE CUFF MUST GET FULL WEIGHT, or it cannot land on the wrist. `ramp_m` is a surface distance from the
            # armhole ring and the sleeve is only a few tens of centimetres long, so a ramp longer than the sleeve
            # would hold the cuff short of 1 - measured as a residual tip error on the first real run. The cap keeps
            # the ramp's smoothing while guaranteeing w = 1 the whole way round the cuff ring.
            ramp_eff = max(1e-6, min(ramp_m, RIGID_RAMP_SHARE * g_armhole))
            moved = 0
            weights = {}
            for i in selected:
                # ZERO AT THE ARMHOLE RING, ONE `ramp_eff` UP THE SLEEVE. The graded transform does not preserve
                # edge length, and this garment's rows are 5-10x denser around the armhole than down the sleeve, so
                # the blend is what stops a weight step opening a 6.6-25 mm edge to 5-10 cm.
                gap = g_armhole - dist[i]
                w = min(1.0, max(0.0, gap / ramp_eff))
                w = w * w * (3.0 - 2.0 * w)
                weights[i] = w
                v = turn @ (points[i] - pivot)
                along = v.dot(dst_axis)
                v = (v - dst_axis * along) + dst_axis * (along * k_axial)
                target = pivot + v
                out[i] = points[i] + (target - points[i]) * w
                pure[i] = target
                moved += 1
            selected_all.update(selected)
            # ---- CROSS-SECTION SIZED TO THE BODY --------------------------------------------------------------
            # THE RIGID MODE'S ONE DELIBERATE OMISSION, and it is the reason this garment floats on the female.
            # Every ring's radius is carried through untouched, which is right ONLY when the body is the one the
            # garment was authored for: the SWAT armour is authored against a 0.0718 m male arm (the fit measures
            # it every run), so on a female arm the same tube is a male-sized tube and reads as air around the
            # limb. Nothing else here corrects girth - the only body-size correction in the whole fit is ONE
            # uniform scale taken from the collar-to-hem HEIGHT (0.9309 male, 0.8774 female), and a height scale
            # cannot touch circumference.
            #
            # Two differences from an absolute arm radius: it is aimed at `arm_radius / AUTHORED_ARM_RADIUS`, so
            # the male lands on 1.0 BY CONSTRUCTION and his approved fit cannot move; and it is clamped, so a
            # fatter body never gets fatter cloth and a very thin one never closes the cuff onto the wrist.
            radial = 1.0
            if AUTHORED_ARM_RADIUS > 0.0:
                radial = max(MIN_RADIAL, min(1.0, arm_radius / AUTHORED_ARM_RADIUS))
            if radial < 0.999:
                # THE SAME RAMP AS THE AXIAL PASS. `w` is 0 at the armhole ring, so scaling every selected
                # vertex's perpendicular offset by `radial` alone dragged that ring - the seam sewn to the
                # torso - inward by up to 20% of its own radius while the pass above held it still.
                for i in selected:
                    v = out[i] - pivot
                    axial = v.dot(dst_axis)
                    perp = v - dst_axis * axial
                    out[i] = pivot + dst_axis * axial + perp * (1.0 + (radial - 1.0) * weights[i])
                row["radial"] = radial
                _table("%s cross-section sized to the body: x%.3f about the arm axis (body arm %.4f m over the "
                       "authored %.4f m)" % (side, radial, arm_radius, AUTHORED_ARM_RADIUS), say)
            new_cuff = sum((out[i] for i in bands[0]), Vector()) / len(bands[0])
            cuff_radius_after = sum(((out[i] - new_cuff) - dst_axis * (out[i] - new_cuff).dot(dst_axis)).length
                                    for i in bands[0]) / len(bands[0])
            row.update({"mapped_verts": moved, "ok": True, "tip_err": (new_cuff - wrist).length,
                        "cuff_centre": new_cuff, "rigid_angle": angle, "rigid_axial": k_axial,
                        "ramp_eff": ramp_eff,
                        "start_offset": (armhole_centre - shoulder).length,
                        "length": src_len,
                        "cuff_radius_after": cuff_radius_after})
            _table("%s rigid: tube turned %.1f deg onto the arm, axial x%.3f over %.3f m, %d verts / %d faces "
                   "(%.0f%%), ramp %.3f m, cuff -> wrist %.4f m, cuff r %.4f -> %.4f m (unchanged: rigid)"
                   % (side, angle, k_axial, src_len, moved, len(sleeve_faces), 100.0 * share, ramp_eff,
                      row["tip_err"], row["cuff_radius"], cuff_radius_after), say)
            continue

        # ---- the map ---------------------------------------------------------------------------------
        # ANCHORED ON THE SELECTED SLEEVE'S OWN TWO ENDS, not on the shoulder joint. The walk stops where the
        # surface stops being a tube, and that ring IS the sleeve's armhole end; placing it at the shoulder
        # joint instead left the ring's offset from the joint - a hand's width, in a different direction - for
        # the ramp to absorb, which measured as x9.4 and x16.4 edge stretch on the first real run. Starting
        # the destination path at that ring's own centroid makes the armhole, the elbow and the wrist all
        # EXACT, and leaves the ramp only the re-aiming and the radial taper to carry.
        g_armhole = sum(dist[i] for i in bands[accepted - 1]) / len(bands[accepted - 1])
        if anchor == "shoulder":
            # Start the destination path AT THE SHOULDER JOINT. The ramp's own zero point does not move - the
            # armhole ring is still at weight 0 - so this deliberately asks the ramp to absorb the 20.5 cm
            # between the armhole and the joint. That is why `ramp_m` has to be wide: the same move with a
            # 0.20 m ramp measured x9.4 and x16.4 edge stretch, because a 20 cm displacement was being spread
            # over 20 cm of surface. At 0.45 m there is more than twice the distance to spread it over.
            start = shoulder.copy()
        else:
            start = centroids[accepted - 1]
        length = max(sum((centroids[b + 1] - centroids[b]).length for b in range(accepted - 1)), 1e-6)
        elbow_point = elbow if elbow is not None else (shoulder + wrist) * 0.5
        upper = elbow_point - start
        lower = wrist - elbow_point
        d_upper, d_lower = upper.length, lower.length
        fallback = (wrist - start)
        upper_dir = upper.normalized() if d_upper > 1e-9 else fallback.normalized()
        lower_dir = lower.normalized() if d_lower > 1e-9 else upper_dir
        k1 = d_upper / (0.5 * length)
        k2 = d_lower / (0.5 * length)
        row.update({"length": length, "k1": k1, "k2": k2, "d_upper": d_upper, "d_lower": d_lower,
                    "start_offset": (start - shoulder).length, "anchor": anchor})

        # ---- LOOSENESS: how much bigger than the body this garment is DESIGNED to be -------------------
        # Measured, not chosen. The cuff boundary loop's own perimeter against the body's wrist section says
        # it directly, and both halves of that ratio are unambiguous: on the SWAT armour the cuff loops sit
        # 1.9 mm and 5.4 mm from the wrist stations, and they come out 1.71x and 1.65x. Applied down the
        # sleeve it reproduces the authored radius to within 2% (band 12: 0.0627 m upper arm x 1.71 =
        # 0.1072, authored 0.1049), which is why this is a property of the garment and not a knob.
        #
        # This replaces "pull the ring toward the body's own section". That asks for 1.0x, so it made a
        # deliberately loose sleeve skin-tight: at the cuff it took 1.54x down to 1.32x, and at bands 3-4 the
        # bad measurement took it INSIDE the arm. `wrap` still decides how far to move toward the target, but
        # the target is now the right size.
        looseness_side = None
        perimeter = 0.0
        wrist_mean = None
        if looseness is not None:
            looseness_side = float(looseness)
        elif body_bvh is not None:
            perimeter = 0.0
            for step in range(len(cuff)):
                a, b = cuff[step], cuff[(step + 1) % len(cuff)]
                perimeter += (points[a] - points[b]).length
            wrist_axis = lower.normalized() if lower.length > 1e-9 else upper_dir
            wrist_mean, _wm = arm_section(body_bvh, wrist, wrist_axis)
            if wrist_mean and wrist_mean > 1e-6 and perimeter > 1e-6:
                looseness_side = perimeter / (2.0 * math.pi * wrist_mean)
        row["looseness"] = looseness_side
        if looseness_side is not None:
            # `perimeter`/`wrist_mean` are bound ONLY inside the `elif body_bvh is not None` branch, so a
            # looseness supplied by the caller (`--sleeve-looseness`) reached this line with neither name
            # defined. Print whichever path produced the number instead of reading the measured pair.
            if wrist_mean is None:
                _table("%s looseness: x%.3f the arm by design (supplied, not measured)"
                       % (side, looseness_side), say)
            else:
                _table("%s looseness: the cuff loop is %.4f m round against a %.4f m wrist section, so this "
                       "garment is x%.3f the arm by design"
                       % (side, perimeter, wrist_mean, looseness_side), say)

        def station(t):
            """Destination point for sleeve parameter t.

            Piecewise linear from the selected sleeve's armhole end, through the ELBOW at half its length, to
            the WRIST at all of it - so all three anchors are exact and the elbow is honoured as the joint it
            is rather than being interpolated past.
            """
            if t <= 0.5:
                return start + upper * (t / 0.5)
            return elbow_point + lower * ((t - 0.5) / 0.5)

        def station_axis(t):
            return upper_dir if t <= 0.5 else lower_dir

        def compress(t):
            """Local axial Jacobian. Applying it to the radius is what makes the map a similarity.

            INTERPOLATED ACROSS THE ELBOW, not switched at it. The two segments compress by different amounts
            (measured 0.577 against 1.086, a 1.86x step on this garment) because the elbow is a fixed distance
            from the shoulder joint while it is half the SLEEVE's length; switching exactly at t=0.5 puts that
            whole step on ONE ring boundary and measured x3.7 edge stretch. Blending over t 0.4-0.6 spreads it
            across the joint, which is also where a real sleeve gathers.
            """
            if t <= 0.4:
                return k1
            if t >= 0.6:
                return k2
            u = (t - 0.4) / 0.2
            u = u * u * (3.0 - 2.0 * u)
            return k1 + (k2 - k1) * u

        # Parallel transport inward from the cuff. `src_axis` points OUTWARD (towards the cuff) at every
        # band, matching the direction in which t increases, so the frame maps straight onto the arm's.
        src_axis = []
        for b in range(accepted):
            if b == 0:
                outward = centroids[0] - centroids[1]
            elif b == accepted - 1:
                outward = centroids[b - 1] - centroids[b]
            else:
                outward = centroids[b - 1] - centroids[b + 1]
            src_axis.append(outward.normalized() if outward.length > 1e-9 else None)

        # A DEGENERATE BAND HAS NO AXIS OF ITS OWN, and the frame below reads one three times per band: the
        # transport, `src_side_b`, and the axial component of every vertex offset. Substituting the nearest
        # measured band (the arm's own direction if there is none) is what makes a fallback frame reachable -
        # until this, `src_up` evaluated `abs(axis_b.z)` on the None first and the build died with
        # `AttributeError`, and the world-hint branch written for that case could never run.
        fallback_axis = lower.normalized() if lower.length > 1e-9 else upper_dir
        for b in range(accepted):
            if src_axis[b] is not None:
                continue
            near = next((src_axis[j] for j in range(b - 1, -1, -1) if src_axis[j] is not None), None)
            if near is None:
                near = next((src_axis[j] for j in range(b + 1, accepted) if src_axis[j] is not None), None)
            src_axis[b] = near if near is not None else fallback_axis

        src_up = []
        for b in range(accepted):
            axis_b = src_axis[b]
            hint = Vector((0.0, 0.0, 1.0)) if abs(axis_b.z) < 0.9 else Vector((1.0, 0.0, 0.0))
            up = (hint - axis_b * hint.dot(axis_b)).normalized()
            if b > 0:
                turn = src_axis[b - 1].rotation_difference(axis_b)
                carried = src_up[b - 1].copy()
                carried.rotate(turn)
                up = (carried - axis_b * carried.dot(axis_b)).normalized()
            src_up.append(up)

        roll = math.radians(roll_deg) if roll_deg else 0.0
        mapped = {}
        band_t, band_w = [], []
        band_target, band_grown = [], []
        wrapped = untrusted = 0
        for b in range(accepted):
            # `t` from SURFACE ARC, not from the ring index: "half length of the arm" has to mean half the
            # sleeve's measured length, and rows are not evenly spaced on a retopo.
            ring_dist = sum(dist[i] for i in bands[b]) / len(bands[b])
            t = min(1.0, max(0.0, (g_armhole - ring_dist) / max(1e-6, g_armhole)))
            weight = min(1.0, max(0.0, (g_armhole - ring_dist) / max(1e-6, ramp_m)))
            weight = weight * weight * (3.0 - 2.0 * weight)
            band_t.append(t)
            band_w.append(weight)
            axis_t = station_axis(t)
            base = station(t)
            # THE DESTINATION FRAME INHERITS THE BAND'S OWN ROLL. It used to be built from a WORLD hint (+Z,
            # or +X when the arm is near-vertical), which fixes the roll by the world axis instead of by the
            # garment. That is invisible on a circular ring - rotating a circle gives the same circle - but a
            # band here is a 17-60 deg ARC carrying a 20-45 mm radial spread, not a ring, so the roll decides
            # WHICH SIDE of the arm that arc of cloth is placed on. Measured on the SWAT armour, the world
            # hint was ~140 deg out on the right sleeve and ~0 deg on the left: the right bands were built on
            # the far side of the arm and the w-blend then folded them back across themselves. The tell was
            # that the built radius and the measured radius agreed exactly at w=0 and w=1 (0.0640 -> 0.0646,
            # 0.1904 -> 0.1947) and diverged only in between (band 10: built 0.0747, measured 0.0288).
            # Transporting the source frame with the MINIMAL rotation from src_axis to axis_t removes the
            # twist by construction, so the destination is a rotated, scaled copy of the band and the blend
            # mixes it only with itself. A degenerate band inherits its neighbour's axis above, so it is
            # transported the same way instead of falling back to the WORLD hint this comment measures as
            # ~140 deg out on the right sleeve.
            up_t = src_up[b].copy()
            up_t.rotate(src_axis[b].rotation_difference(axis_t))
            up_t = (up_t - axis_t * up_t.dot(axis_t))
            up_t = up_t.normalized() if up_t.length > 1e-9 else axis_t.orthogonal().normalized()
            side_t = axis_t.cross(up_t)
            k = compress(t)
            target = None
            if wrap > 0.0:
                section, section_info = wrap_section(body_bvh, base, axis_t)
                if section is None:
                    untrusted += 1
                    _table("%s band %2d: no body section (%s), keeping the faithful %.4f m"
                           % (side, b, section_info.get("why"), radius * k), say)
                else:
                    wrapped += 1
                    # the DESIGNED size, not the body's own: loose tactical cuff, not a second skin
                    target = (section * looseness_side) if looseness_side else (section + clear)
                    if not looseness_side:
                        # No measured looseness (a missed wrist station, no body, or a supplied value of 0)
                        # silently swapped the designed size for a fixed clearance. Say so, with the number.
                        _table("%s band %2d: no measured looseness, so the target is body %.4f m + %.1f mm "
                               "clearance = %.4f m, not the garment's designed size"
                               % (side, b, section, clear * 1000.0, target), say)
            band_target.append(target)
            src_side_b = src_axis[b].cross(src_up[b])
            grown_band = []
            for i in bands[b]:
                offset = points[i] - centroids[b]
                x = offset.dot(src_up[b])
                y = offset.dot(src_side_b)
                along = offset.dot(src_axis[b])
                radius = math.hypot(x, y)
                angle = math.atan2(y, x) + roll
                # `wk` is how far the RADIAL and AXIAL compression is applied while building the destination.
                # Under `relaxed` the destination is the full-movement one and the blending happens
                # afterwards, in the displacement field. Under `arm` the blend factor is the vertex's share of
                # the BODY's arm-bone weights, so the seam lands on the deltoid instead of at a geodesic
                # distance up the sleeve - see the module docstring.
                if blend == "relaxed":
                    wk = 1.0
                elif blend == "arm":
                    wk = min(1.0, max(0.0, arm_share[i]))
                else:
                    wk = weight
                grown = radius * (1.0 + (k - 1.0) * wk)
                if target is not None:
                    grown = grown + (target - grown) * wrap
                place = (base + (up_t * math.cos(angle) + side_t * math.sin(angle)) * grown
                         + axis_t * (along * (1.0 + (k - 1.0) * wk)))
                blend_factor = 1.0 if blend == "relaxed" else wk
                grown_band.append(grown)
                mapped[i] = (place, blend_factor,
                             (radius, grown, target) if dump_path else None)
            band_grown.append(sum(grown_band) / max(1, len(grown_band)))

        for i, (place, blend_factor, _extra) in mapped.items():
            out[i] = points[i] + (place - points[i]) * blend_factor
            pure[i] = place
        # MAP FIDELITY: did the band that the map BUILT survive the blend? `grown` is the radius the
        # destination was built at; the band's own spread about its own centre is the same number for a
        # coherent band, so the two must agree. They disagreed by up to x0.39 across bands 8-13 of the right
        # sleeve while agreeing to 1% at w=0 and w=1 - which is the signature of the w-blend folding a
        # rotated copy back onto itself, and it read as a collapsed elbow. Any band below 0.85 here is folded.
        folds = []
        for b in range(accepted):
            ids = bands[b]
            centre = sum((out[i] for i in ids), Vector()) / max(1, len(ids))
            measured = sum((out[i] - centre).length for i in ids) / max(1, len(ids))
            if band_grown[b] > 1e-6 and measured < band_grown[b] * 0.85:
                folds.append((b, band_grown[b], measured))
        row["folded_bands"] = folds
        if folds:
            _table("%s map fidelity: %d of %d bands folded - %s" %
                   (side, len(folds), accepted,
                    ", ".join("band %d built %.4f measured %.4f (x%.2f)"
                              % (b, built, meas, meas / built) for b, built, meas in folds[:6])), say)
        else:
            _table("%s map fidelity: every band survived the blend (built against measured within 15%%)"
                   % side, say)
        if blend == "relaxed":
            q_lists.append([g_armhole - d for d in dist])
        selected_all.update(mapped)
        if dump_path:
            for b in range(accepted):
                for i in bands[b]:
                    place, weight, extra = mapped[i]
                    dump_rows.append({
                        "side": side, "i": i, "band": b, "t": band_t[b], "w": weight,
                        "k": compress(band_t[b]),
                        "radius": extra[0] if extra else None,
                        "grown": extra[1] if extra else None,
                        "target": extra[2] if extra else None})
            dump_payload["sides"].append({
                "side": side, "accepted": accepted, "stop": stop, "k1": k1, "k2": k2,
                "length": length, "g_armhole": g_armhole,
                "start": [start.x, start.y, start.z],
                "shoulder": [shoulder.x, shoulder.y, shoulder.z],
                "wrist": [wrist.x, wrist.y, wrist.z],
                "armhole_radius": row["armhole_radius"], "cuff_radius": row["cuff_radius"],
                "mapped_verts": len(mapped), "arm_radius": arm_radius,
                "band_target": band_target, "band_k": [compress(tv) for tv in band_t]})

        # worst edge stretch INSIDE the sleeve - the seam band is where a bad ramp shows up. Under `relaxed`
        # the positions are not final until the field is solved, so it is measured once for the whole garment
        # after the blend instead, and compared like for like.
        worst, over = (None, 0) if blend == "relaxed" else (1.0, 0)
        if worst is not None:
            for face in sleeve_faces:
                k = len(face)
                for a in range(k):
                    i, j = face[a], face[(a + 1) % k]
                    before = (points[i] - points[j]).length
                    if before < 1e-9:
                        continue
                    ratio = (out[i] - out[j]).length / before
                    if ratio > worst:
                        worst = ratio
                    if ratio > 3.0:
                        over += 1
        cuff_centre = sum((out[i] for i in bands[0]), Vector()) / len(bands[0])
        row.update({"tip_err": (cuff_centre - wrist).length, "worst_stretch": worst,
                    "over_cap": over, "cuff_centre": cuff_centre})
        if body_bvh is not None:
            mean, high = arm_section(body_bvh, wrist, lower_dir)
            if mean is not None:
                # THE MAPPED cuff radius, measured about the arm's own axis, NOT the predicted one. Reporting
                # `cuff_radius * k2` understated the result and hid the effect of `wrap` completely: with
                # --sleeve-wrap 0.7 the geometry visibly tightened onto the arm while the printed clearance
                # stayed at +19 mm, because it was recomputing the unwrapped prediction.
                radial = 0.0
                for i in bands[0]:
                    rel = out[i] - wrist
                    radial += (rel - lower_dir * rel.dot(lower_dir)).length
                radial /= max(1, len(bands[0]))
                row.update({"wrist_section": mean, "wrist_section_max": high,
                            "cuff_radius_mapped": radial, "cuff_clearance": radial - mean})
        row["ok"] = True
        if wrap > 0.0:
            row.update({"wrap_bands": wrapped, "wrap_skipped": untrusted})
            _table("%s wrap: %d of %d bands measured a usable arm section, %d kept the faithful radius"
                   % (side, wrapped, wrapped + untrusted, untrusted), say)
        _table("%s mapped %d verts / %d faces (%.0f%% of garment), %d bands, sleeve length %.4f m "
               "(armhole end %.4f m from the shoulder joint)"
               % (side, row["mapped_verts"], row["faces"], 100.0 * share, accepted, length,
                  row["start_offset"]), say)
        _table("%s armhole r %.4f -> cuff r %.4f m, k1 %.3f k2 %.3f (step x%.2f), tip %.4f m, %s"
               % (side, row["armhole_radius"],
                  row.get("cuff_radius_mapped", row["cuff_radius"] * k2), k1, k2,
                  (k2 / k1) if k1 > 1e-9 else 0.0, row["tip_err"],
                  ("worst stretch x%.2f" % worst) if worst is not None
                  else "stretch measured once over the whole garment below"), say)
        if "cuff_clearance" in row:
            _table("%s wrist section %.4f m (max %.4f), cuff clearance %+.4f m"
                   % (side, row["wrist_section"], row["wrist_section_max"], row["cuff_clearance"]), say)

    stats["mapped"] = sum(1 for row in stats["sides"] if row["ok"])
    stats["refused"] = len(stats["sides"]) - stats["mapped"]

    # THE SHOULDER CAP, solved before the field so the same relaxation blends it with the sleeve. It is a
    # separate pass on purpose: the walk cannot reach the cap (measured - extending the walk moves the anchor
    # AWAY from the joint), but a sphere about the joint finds the cloth that is already sitting there.
    if cap_reach > 0.0:
        if blend != "relaxed":
            _table("cap requested with blend %r; the cap needs the relaxed field to join the sleeve, so it is "
                   "skipped - pass --sleeve-blend relaxed" % blend, say)
        elif body_bvh is None:
            _table("cap requested but there is no body surface to resize against, so it is skipped", say)
        else:
            caps = 0
            for sign in (+1.0, -1.0):
                side = "left" if sign > 0 else "right"
                shoulder = L["left_arm"] if sign > 0 else L["right_arm"]
                other = L["right_arm"] if sign > 0 else L["left_arm"]
                c_targets, c_q, c_info = shoulder_cap(
                    points, shoulder, other, L.get("neck"), body_bvh, selected_all,
                    reach=cap_reach, over=cap_over, clear=cap_clear, shape=cap_shape, say=say)
                if not c_targets:
                    _table("%s cap: %s" % (side, c_info["why"]), say)
                    continue
                pure.update(c_targets)
                selected_all.update(c_targets)
                q_cap = [-1e9] * nverts
                for i, value in c_q.items():
                    q_cap[i] = value
                q_lists.append(q_cap)
                caps += len(c_targets)
            stats["cap_verts"] = caps

    if blend == "relaxed":
        out = relax_displacement(points, adjacency, pure, q_lists, selected_all,
                                 decay_m, relax_iters, say)

    # ONE measurement for the whole garment, so `ramp` and `relaxed` compare like for like. It covers every
    # face with at least one selected vertex, which INCLUDES the seam: the per-side number above deliberately
    # excluded the seam faces, and the seam is exactly what a bad blend tears.
    worst_all, over_all = 1.0, 0
    for face in tris:
        if not any(i in selected_all for i in face):
            continue
        k = len(face)
        for a in range(k):
            i, j = face[a], face[(a + 1) % k]
            before = (points[i] - points[j]).length
            if before < 1e-9:
                continue
            ratio = (out[i] - out[j]).length / before
            if ratio > worst_all:
                worst_all = ratio
            if ratio > 3.0:
                over_all += 1
    stats.update({"worst_stretch": worst_all, "over_x3": over_all, "blend": blend, "decay_m": decay_m})
    _table("worst edge stretch over every face touching the selection: x%.2f (%d over x3), blend %s"
           % (worst_all, over_all, blend), say)
    for row in stats["sides"]:
        if row.get("worst_stretch") is None:
            row["worst_stretch"] = worst_all

    if dump_path:
        # The whole mesh, not just the selection: the interesting edges are the ones between a mapped vertex
        # and an unmapped one, and those are invisible if only the selection is written out.
        dump_payload["before"] = [[p.x, p.y, p.z] for p in points]
        dump_payload["after"] = [[p.x, p.y, p.z] for p in out]
        dump_payload["edges"] = [list(key) for key in edge_use]
        dump_payload["meta"] = dump_rows
        out_path = os.path.abspath(dump_path)
        os.makedirs(os.path.dirname(out_path) or ".", exist_ok=True)
        with open(out_path, "w", encoding="utf-8") as handle:
            json.dump(dump_payload, handle)
        _table("wrote %d mapped vertices of %d, %d edges, to %s"
               % (len(dump_rows), nverts, len(edge_use), out_path), say, "sleeve-dump")
    if analyse:
        # Measure and report only. Used to read the band table on a garment whose geometry is not to be
        # touched yet, so the first run of a new item cannot damage a fit that was already approved.
        return list(points), stats
    return out, stats

