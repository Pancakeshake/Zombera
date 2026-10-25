"""PER-FINGER LATERAL REGISTRATION, as a fit pass.

Every glove digit is a tube around a hand digit. After the placer seats the glove, the tubes are often OFF the
hand's finger axes laterally - measured on the Fire_Mans pair, the index and middle tubes sat 11-17 mm to one
side while the ring and little were within 1.5 mm - so the skin shows between two cloth fingers and no amount
of pushing cloth outward closes a sideways gap.

This pass measures, for each digit except the thumb, how far the tube's centre sits from the hand's finger
axis and slides the tube back onto it, faded to zero at the knuckle so the palm, cuff and back of the hand do
not move. It runs on the placed points, before the conform.

    placed, stats = glove_register.register_glove(placed, rig, say=log)
"""
import math

from mathutils import Vector
from mathutils.bvhtree import BVHTree

CHAINS = ("01", "02", "03", "04", "05")
THUMB = "05"
KNUCKLE = 0.15       # the shift fades in from here (fraction of the finger length)
SAMPLE_FROM = 0.35   # the tube's offset is measured from here outward
GAIN = 1.0
GIRTH_FADE = 0.25
# How much of the flesh offset to apply when centring a digit. 1.0 overshoots: the male, whose digits were
# already covered, lost one or two vertices on 01/02 while the female barely improved beyond 0.6. Measured
# exposed skin vertices (ray from each finger's skin, male / female): 0.0 -> 4 / 13, 0.6 -> 0 / 14, 0.8 -> 2 / 14.
FLESH_GAIN = 0.6   # the girth reaches full width this far past the knuckle (fraction of the finger's length)
WIDEN_CAP = 1.45   # the most a cloth tube may be scaled radially to cover the finger
# A DIGIT MAY ALSO BE SLIMMED, and has to be: the pass used to return `max(1.0, ...)`, so a tube that was
# already fatter than its finger could only ever get fatter. With the girth and the conform both driving to a
# 6 mm standoff the digits came out clubbed - measured 15-23 mm radius against a 9-12 mm finger, i.e. up to
# twice the finger's size. The floor is how far a tube may be pulled IN, so a realistic glove size is reachable.
SHRINK_FLOOR = 0.55

# HOW FAR PAST THE FINGERTIP A CLOTH DIGIT HAS TO REACH. `slide_fingers` used to stop every digit exactly at the
# hand finger's length, which puts the closed tip of the tube level with the skin's tip - and the fingertip is a
# DOME, so the skin crosses the flat end face of the tube in the middle of the face. Measured on the female at a
# 2-3 mm stand-off (builds 214-216): the index fingertip showed as a rounded pink dome on every one of them, with
# the cloth's end ring sitting exactly at the fingertip. 3 mm of extra length is 6 % of a 50 mm finger and puts
# the tube's end past the dome without touching its radius - it cannot re-club a digit, which is the constraint
# every other knob here is fighting.
TIP_EXTEND = 1.06


def _smoothstep(t):
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def _seg_dist(p, a, b):
    ab = b - a
    den = ab.length_squared
    t = 0.0 if den < 1e-12 else max(0.0, min(1.0, (p - a).dot(ab) / den))
    return (p - (a + ab * t)).length


def _fingers(rig, side):
    """Each digit's three bone segments, its base, its axis and its length, in world space."""
    per = {}
    for chain in CHAINS:
        pb = [rig.pose.bones.get("%sHandFinger%s_%02d" % (side, chain, k)) for k in (1, 2, 3)]
        if any(p is None for p in pb):
            continue
        base = rig.matrix_world @ pb[0].head
        tip = rig.matrix_world @ pb[2].tail
        if (tip - base).length < 1e-6:
            continue
        per[chain] = {"segs": [(rig.matrix_world @ p.head, rig.matrix_world @ p.tail) for p in pb],
                      "base": base, "axis": (tip - base).normalized(), "len": (tip - base).length}
    return per


def _flesh_offset(digit, hand_pts, sample_from):
    """How far the digit's own FLESH sits off its bone axis, averaged over the span the cloth is measured on.

    This is 13-15 mm on every finger of BOTH races (3-5 mm on the thumb) - larger than the finger's own
    9-12 mm radius, which is only possible because the flesh curves away from the straight bone chain, so
    the chain is a chord across a curve rather than a centre line.
    """
    offs = []
    for p in hand_pts:
        da = (p - digit["base"]).dot(digit["axis"])
        u = da / max(1e-6, digit["len"])
        if u < sample_from or u > 1.0:
            continue
        offs.append((p - digit["base"]) - digit["axis"] * da)
    if len(offs) < 6:
        return None
    return sum(offs, Vector()) / len(offs)



def _digit_targets(body):
    """Body world points, a triangulated face list, and what belongs to each digit.

    A TRIANGLE belongs to a digit only when EVERY corner's dominant body vertex group is that digit's
    `{Side}HandFingerNN` - measured 71-91 triangles per digit against the body's 6,612, so a query from one
    digit's cloth can only reach its OWN finger: a neighbouring finger is absent from the tree, not merely
    far away. A VERTEX set is returned too, because the digit's own skin is what its centre line is built
    from (`_centre_line`).
    """
    groups = {g.index: g.name for g in body.vertex_groups}
    dominant = []
    for v in body.data.vertices:
        best, weight = None, -1.0
        for g in v.groups:
            if g.weight > weight:
                best, weight = groups.get(g.group), g.weight
        dominant.append(best or "")
    matrix = body.matrix_world
    points = [matrix @ v.co for v in body.data.vertices]
    tris = []
    for poly in body.data.polygons:
        vs = list(poly.vertices)
        for k in range(1, len(vs) - 1):
            tris.append((vs[0], vs[k], vs[k + 1]))
    per_face, per_vert = {}, {}
    for index, face in enumerate(tris):
        for side in ("Left", "Right"):
            for chain in CHAINS:
                label = "%sHandFinger%s" % (side, chain)
                if all(dominant[i].startswith(label) for i in face):
                    per_face.setdefault((side, chain), []).append(index)
    for index, label in enumerate(dominant):
        for side in ("Left", "Right"):
            for chain in CHAINS:
                if label.startswith("%sHandFinger%s" % (side, chain)):
                    per_vert.setdefault((side, chain), []).append(index)
    return points, tris, per_face, per_vert


def _centre_line(points, verts, digit, bands=6, lo=0.05, hi=1.05):
    """The digit's own flesh CENTRE, band by band along the finger.

    This is the reference the projection needs and the bone cannot provide: the bone chain lies a median
    1.98 mm from the finger's own skin (i.e. ON it, on the palm side) while the flesh centre is 13-15 mm
    away. Projecting along the direction from the FLESH centre is what keeps each side of the tube on its
    own side of the finger; projecting to the nearest surface point instead sends the far wall of the tube
    to the same skin patch as the near wall, collapsing the sleeve into a sheet.
    """
    bins = {}
    for i in verts:
        p = points[i]
        u = (p - digit["base"]).dot(digit["axis"]) / max(1e-6, digit["len"])
        if u < lo or u > hi:
            continue
        band = min(bands - 1, max(0, int((u - lo) / max(1e-9, hi - lo) * bands)))
        bins.setdefault(band, []).append((u, p))
    line = []
    for band in sorted(bins):
        pairs = bins[band]
        if len(pairs) < 6:
            continue
        centre = sum((p for _u, p in pairs), Vector()) / len(pairs)
        line.append((sum(u for u, _p in pairs) / len(pairs), centre))
    return line


def _centre_at(line, u):
    if not line:
        return None
    if len(line) == 1 or u <= line[0][0]:
        return line[0][1]
    if u >= line[-1][0]:
        return line[-1][1]
    for k in range(len(line) - 1):
        u0, c0 = line[k]
        u1, c1 = line[k + 1]
        if u0 <= u <= u1:
            t = 0.0 if u1 - u0 < 1e-9 else (u - u0) / (u1 - u0)
            return c0.lerp(c1, t)
    return line[-1][1]


def _adjacency_of(tris, count):
    adj = [set() for _ in range(count)]
    for face in tris:
        n = len(face)
        for k in range(n):
            a, b = face[k], face[(k + 1) % n]
            adj[a].add(b)
            adj[b].add(a)
    return [list(neighbours) for neighbours in adj]


def offset_digits(points, rig, tris, body, offset=0.0018, rounds=3, relax=0.5, reach=0.060,
                  knuckle=0.12, fade=0.32, include_thumb=True, say=None):
    """Put every digit's cloth at a constant `offset` from ITS OWN finger's surface - in, and out.

    WHAT THIS REPLACES. The per-digit girth pass scales a tube by one factor, so a tube already fatter than
    its finger can only get fatter: measured 15-23 mm of radius on a 9-12 mm finger (1.3-2.3x), standing
    3-13 mm off the flesh. That is the clubbing. A constant offset is what a glove actually is.

    THREE THINGS MAKE IT WORK, each measured on the Swat pair rather than assumed:
      * THE TARGET IS ONE DIGIT. A whole-hand nearest-surface query binds 111 of 820 tube vertices (13.5 %)
        to the WRONG digit and lands 30.7 % of the tube >5 mm from where it belongs (p95 26 mm, max 57 mm).
        Restricting the tree to that digit's own triangles removes the failure structurally.
      * THE PROJECTION IS RADIAL, FROM THE FLESH CENTRE. Snapping to the nearest surface point collapses a
        closed tube onto one side of the finger - measured, the cloth ended 6.3 mm from the bone axis on
        digit 04 while its skin is 19.2 mm out, because the bone sits ~2 mm under the palm-side skin. Each
        vertex is therefore cast outward from the flesh centre line at its own point along the finger, so
        the far wall lands on the far side.
      * THE OFFSET FADES ACROSS THE PALM BOUNDARY. Pinning palm vertices while snapping digits tears the
        faces that span the two: that was the pink slashes through the fingers in the textured renders of
        build 209. The movement now ramps in from `knuckle` over `fade`, so the two sides stay continuous.
    Snapping is unconditional (in as well as out), and every relax is followed by another snap: a relaxed
    mesh sits INSIDE a curved surface. Snap + relax + re-snap measured 86 flipped faces (4.6 %) against 119
    (6.4 %) for a single snap, and 37 zero-area faces against 170.

    WHY BVH AND NOT SHRINKWRAP. Blender 5.1's Shrinkwrap has no vertex-normal project axis (`PROJECT` is
    X/Y/Z only) and no target-side mask, so "only this finger" cannot be expressed; the repo's precedent
    (`conform_garment_to_body.py`, NEAREST_SURFACEPOINT + OUTSIDE_SURFACE) is exactly the configuration
    that binds to the neighbour on a five-finger target. Ten per-digit trees cost ~2,859 find_nearest calls.

    FEASIBILITY BOUND. Two tubes of radius r + c are disjoint only if 2c <= the gap between the fingers: the
    tightest adjacent gap is 4.7 mm (male little-ring) and 5.3 mm (female), so c <= 2.35 / 2.65 mm. Above
    that, adjacent digits MUST merge near the knuckle - real gloves do, below u ~0.4.
    """
    say = say or (lambda *a: None)
    if rig is None or body is None:
        return points, {"ok": False, "why": "no rig or no body"}
    out = [Vector(p) for p in points]
    wrists = {}
    for side in ("Left", "Right"):
        hb = rig.pose.bones.get(side + "Hand")
        if hb is None:
            return points, {"ok": False, "why": "no %sHand bone" % side}
        wrists[side] = rig.matrix_world @ hb.head
    side_of, island_fallback = _side_by_island(out, tris, wrists)
    if side_of is None:
        side_of = ["Left" if (p - wrists["Left"]).length <= (p - wrists["Right"]).length else "Right"
                   for p in out]
        island_fallback = len(out)

    body_points, body_tris, per_face, per_vert = _digit_targets(body)
    trees = {}
    for key, faces in per_face.items():
        if len(faces) < 10:
            continue
        trees[key] = BVHTree.FromPolygons([tuple(p) for p in body_points],
                                          [body_tris[i] for i in faces], all_triangles=True)
    if not trees:
        return points, {"ok": False, "why": "no digit triangles on the body"}

    adjacency = _adjacency_of(tris, len(out))
    stats = {"ok": True, "digits": [], "moved": 0, "no_hit": 0, "offset_mm": offset * 1000.0,
             "island_fallback": island_fallback}
    for side in ("Left", "Right"):
        digits = _fingers(rig, side)
        if not digits:
            continue
        idx = [i for i, s in enumerate(side_of) if s == side]
        if len(idx) < 20:
            continue
        hand_pb = rig.pose.bones.get(side + "Hand")
        hand_seg = ((rig.matrix_world @ hand_pb.head, rig.matrix_world @ hand_pb.tail)
                    if hand_pb is not None else None)
        for chain, d in digits.items():
            if chain == THUMB and not include_thumb:
                continue
            tree = trees.get((side, chain))
            if tree is None:
                continue
            line = _centre_line(body_points, per_vert.get((side, chain), []), d)
            if not line:
                continue
            ks = []
            for i in idx:
                p = out[i]
                best = min(_seg_dist(p, a, b) for a, b in d["segs"])
                if hand_seg is not None and _seg_dist(p, hand_seg[0], hand_seg[1]) <= best:
                    continue                      # palm and cuff are not this digit's business
                if any(_seg_dist(p, a, b) < best
                       for c, o in digits.items() if c != chain for a, b in o["segs"]):
                    continue                      # owned by a different digit
                ks.append(i)
            if len(ks) < 8:
                continue

            def weight(p):
                u = (p - d["base"]).dot(d["axis"]) / max(1e-6, d["len"])
                return _smoothstep((u - knuckle) / max(1e-6, fade))

            def snap():
                hit = 0
                for i in ks:
                    p = out[i]
                    f = weight(p)
                    if f <= 0.0:
                        continue
                    centre = _centre_at(line, (p - d["base"]).dot(d["axis"]) / max(1e-6, d["len"]))
                    if centre is None:
                        continue
                    direction = p - centre
                    if direction.length < 1e-6:
                        stats["no_hit"] += 1
                        continue
                    loc, nor, _fi, _dist = tree.ray_cast(centre, direction.normalized(), reach)
                    if loc is None or nor is None:
                        loc, nor, _fi, _dist = tree.find_nearest(p, reach)
                    if loc is None or nor is None:
                        stats["no_hit"] += 1
                        continue
                    target = loc + nor.normalized() * offset
                    out[i] = p + (target - p) * f
                    hit += 1
                return hit

            for r in range(max(1, rounds)):
                snap()
                if r < rounds - 1:
                    blended = {}
                    for i in ks:
                        if weight(out[i]) <= 0.0:
                            continue
                        neighbours = adjacency[i]
                        if not neighbours:
                            continue
                        mean_a = sum((out[j] for j in neighbours), Vector()) / len(neighbours)
                        blended[i] = out[i].lerp(mean_a, relax)
                    for i, p in blended.items():
                        out[i] = p
            stats["moved"] += len(ks)

            dists = []
            for i in ks:
                if weight(out[i]) <= 0.0:
                    continue
                loc, _nor, _fi, _dist = tree.find_nearest(out[i], reach)
                if loc is not None:
                    dists.append((out[i] - loc).length * 1000.0)
            if dists:
                dists.sort()
                at = lambda q: dists[min(len(dists) - 1, int(len(dists) * q))]
                stats["digits"].append({"hand": side, "finger": chain, "verts": len(ks),
                                        "median_mm": round(at(0.5), 3), "p05_mm": round(at(0.05), 3),
                                        "p95_mm": round(at(0.95), 3)})
                say("      glove offset: %s finger %s %d verts at %.2f mm (p05 %.2f, p95 %.2f)"
                    % (side, chain, len(ks), at(0.5), at(0.05), at(0.95)))
    say("      glove offset: %d vertex/vertices set to %.2f mm from their own finger, %d miss(es), "
        "%d in a shell under 9 verts" % (stats["moved"], offset * 1000.0, stats["no_hit"],
                                         island_fallback))
    return out, stats


def _girth(digit, points, cloth_idx, hand_pts, sample_from, standoff=0.0, cap=WIDEN_CAP):
    """How much a cloth tube must be scaled radially to wrap the finger with `standoff` to spare.

    `hand_pts` are that digit's OWN skin vertices - the fit takes them from the body's `*HandFingerNN`
    vertex groups. The previous version swept every body point within 60 mm of the bone instead, which
    drags in the palm and the neighbouring fingers, so the "hand radius" it read was not a finger's; and
    with `widen_cap` left at 1.0 by the registry it never ran at all. Measured on the Swat pair, the cloth
    digits were 0.52-0.95 of the finger's own radius, which is exactly the fraction of each finger that
    showed through the cloth: digits 03/04 at ratio 0.52-0.69 had 52-65 % of their skin outside the glove,
    while the thumb at 1.39 was the only digit fully covered.
    """

    def radius_of(pts):
        vals = []
        for p in pts:
            da = (p - digit["base"]).dot(digit["axis"])
            u = da / max(1e-6, digit["len"])
            if u < sample_from or u > 1.35:
                continue
            vals.append(((p - digit["base"]) - digit["axis"] * da).length)
        if len(vals) < 6:
            return None
        vals.sort()
        return vals[int(0.5 * (len(vals) - 1))]

    hand = radius_of(hand_pts)
    cloth = radius_of([points[i] for i in cloth_idx])
    if hand is None or cloth is None or cloth < 1e-5:
        return None
    return max(SHRINK_FLOOR, min(cap, (hand + standoff) / cloth))


def register_glove(points, rig, knuckle=KNUCKLE, sample_from=SAMPLE_FROM, gain=GAIN, say=None,
                   body_points=None, widen_cap=WIDEN_CAP, tris=None, body_digits=None, standoff=0.0,
                   girth_fade=GIRTH_FADE, include_thumb=False, flesh_centre=True, flesh_gain=FLESH_GAIN):
    """Slide each digit's cloth tube sideways onto the hand's finger axis, then widen it to the finger's girth.

    `body_digits` maps (side, chain) -> that digit's own skin points, and is what the girth should be measured
    from; `body_points` is the old whole-hand sweep and is only a fallback.

    Returns (points, stats).
    """
    say = say or (lambda *a: None)
    if rig is None:
        return points, {"ok": False, "why": "no rig"}
    wrists = {}
    for side in ("Left", "Right"):
        hb = rig.pose.bones.get(side + "Hand")
        if hb is None:
            return points, {"ok": False, "why": "no %sHand bone" % side}
        wrists[side] = rig.matrix_world @ hb.head
    digits = {"Left": _fingers(rig, "Left"), "Right": _fingers(rig, "Right")}
    if not digits["Left"] or not digits["Right"]:
        return points, {"ok": False, "why": "no finger chains"}

    out = [Vector(p) for p in points]
    # A point belongs to whichever wrist it is nearer - world X cannot answer this, because both of the
    # female's hands sit at positive X.
    side_of, island_fallback = _side_by_island(out, tris, wrists)
    if side_of is None:
        side_of = ["Left" if (p - wrists["Left"]).length <= (p - wrists["Right"]).length else "Right" for p in out]
        island_fallback = len(out)

    moved = [0.0] * len(out)
    stats = {"ok": True, "hands": [], "gain": gain, "knuckle": knuckle,
             "island_fallback": island_fallback}
    for side in ("Left", "Right"):
        idx = [i for i, s in enumerate(side_of) if s == side]
        if len(idx) < 20:
            continue
        # THE PALM WINS WHEN IT IS NEARER, exactly as the registered chain's script did. Without this every
        # palm and cuff vertex is dragged into a digit's mean offset and the tube is shifted by a figure no
        # finger produced - the chain's ssign.append(None if palm_d <= best[0] else best[1]).
        _hand_pb = rig.pose.bones.get(side + "Hand")
        hand_seg = ((rig.matrix_world @ _hand_pb.head, rig.matrix_world @ _hand_pb.tail)
                    if _hand_pb is not None else None)
        assign = {}
        for i in idx:
            p = out[i]
            best = (1e9, None)
            for chain, d in digits[side].items():
                for a, b in d["segs"]:
                    dd = _seg_dist(p, a, b)
                    if dd < best[0]:
                        best = (dd, chain)
            if hand_seg is not None and _seg_dist(p, hand_seg[0], hand_seg[1]) <= best[0]:
                assign[i] = None
            else:
                assign[i] = best[1]
        hand = {"hand": side, "verts": len(idx), "fingers": []}
        for chain, d in digits[side].items():
            if chain == THUMB and not include_thumb:
                continue
            ks = [i for i in idx if assign.get(i) == chain]
            if len(ks) < 10:
                continue
            offs = []
            for i in ks:
                p = out[i]
                da = (p - d["base"]).dot(d["axis"])
                u = da / max(1e-6, d["len"])
                if u < sample_from:
                    continue
                offs.append((p - d["base"]) - d["axis"] * da)
            if not offs:
                continue
            # CENTRE ON THE FLESH, NOT ON THE BONE. A finger's flesh does not lie along its bone chain: measured
            # per digit, its centre sits 13-15 mm off the straight chain mid-finger (3-5 mm on the thumb, which
            # is why the thumb never had this problem) - more than the finger's own 9-12 mm radius, so the chain
            # is a CHORD across a curve rather than a centre line. With only `standoff` (6 mm) of clearance that
            # is the whole difference between covering a finger and showing it, and it is what the female's
            # digits 03/04 still did: cloth 1.19-1.39x the finger's RADIUS with 21-31 % of the skin visible.
            # No girth can fix that - the tube is big enough and merely in the wrong place.
            #
            # A per-band version of this (bin both surfaces along the finger, shift band by band) was tried and
            # is WORSE: with 6 bands each holds only a handful of vertices, the deltas came out noisy (up to
            # +12 mm), and the thumbs - which had 2-5 usable bands - regressed from 0 % to 36 %. The mean is
            # what works, and `flesh_gain` is how much of it to apply.
            offset = (sum(offs, Vector()) / len(offs))
            hand_pts = (body_digits or {}).get((side, chain)) or []
            flesh = _flesh_offset(d, hand_pts, sample_from) if (flesh_centre and hand_pts) else None
            if flesh is not None:
                offset = offset - flesh * flesh_gain
            offset = offset * gain
            n = 0
            for i in ks:
                p = out[i]
                da = (p - d["base"]).dot(d["axis"])
                u = da / max(1e-6, d["len"])
                f = _smoothstep((u - knuckle) / (1.0 - knuckle))
                if f <= 0.0:
                    continue
                step = -offset * f
                out[i] = p + step
                moved[i] += step.length
                n += 1
            mean_delta = offset
            hand["fingers"].append({"finger": chain,
                                    "offset_mm": [round(v * 1000, 2) for v in mean_delta],
                                    "verts": n})
            say("      glove register: %s finger %s tube off the axis by (%+.1f, %+.1f, %+.1f) mm on %d verts, "
                "%s" % (side, chain, mean_delta.x * 1000, mean_delta.y * 1000, mean_delta.z * 1000, n,
                        ("flesh %s" % ("x%.2f" % flesh_gain)) if flesh is not None else "bone centring"))
            # GIRTH. Centring a tube that is narrower than the finger still leaves the finger showing through
            # it, which is what the fitted pair renders: the cloth tips sat 24 mm PAST the fingertips (the
            # lengthening pass reports negative reach) and the fingers came out through the sides. Measure the
            # finger's own radius - from that digit's skin vertices, and out to `standoff` - and scale the cloth
            # tube out to it, capped by `widen_cap`.
            if widen_cap > 1.001:
                hand_pts = (body_digits or {}).get((side, chain))
                if not hand_pts and body_points and len(body_points) > 50:
                    _tip = d["base"] + d["axis"] * d["len"]
                    hand_pts = [p for p in body_points if _seg_dist(p, d["base"], _tip) < 0.06]
                radius = _girth(d, out, ks, hand_pts or [], sample_from, standoff=standoff, cap=widen_cap)
                if radius is not None and abs(radius - 1.0) > 0.02:
                    scaled = 0
                    for i in ks:
                        p = out[i]
                        da = (p - d["base"]).dot(d["axis"])
                        u = da / max(1e-6, d["len"])
                        # THE GIRTH FADES IN OVER `girth_fade`, NOT OVER THE WHOLE DIGIT. Fading it from the
                        # knuckle to the TIP, as the lateral slide does, left the middle of a finger at 37 % of
                        # the widening it needed (smoothstep(0.41)) - which is why digits measured 1.03-1.28 of
                        # the finger's radius against a target of ~1.3-1.5, and why the last three skin
                        # vertices of finger 04 stayed uncovered. The tube has to be at the finger's girth for
                        # the whole digit, so this reaches full width a short way past the knuckle and holds it.
                        f = _smoothstep((u - knuckle) / max(1e-6, girth_fade))
                        if f <= 0.0:
                            continue
                        perp = (p - d["base"]) - d["axis"] * da
                        out[i] = p + perp * (radius - 1.0) * f
                        moved[i] += perp.length * (radius - 1.0) * f
                        scaled += 1
                    hand["fingers"][-1]["widen"] = round(radius, 3)
                    say("      glove register: %s finger %s tube resized x%.3f on %d verts"
                        % (side, chain, radius, scaled))
        stats["hands"].append(hand)
    stats["moved"] = sum(1 for m in moved if m > 1e-5)
    stats["max_move_mm"] = round(max(moved) * 1000, 2) if moved else 0.0
    say("      glove register: %d vertex/vertices moved, worst %.1f mm, %d in a shell under 9 verts"
        % (stats["moved"], stats["max_move_mm"], island_fallback))
    return out, stats

def slide_fingers(points, rig, fade_start=0.20, say=None, tris=None, overhang=0.55, extend=TIP_EXTEND):
    """Stretch each cloth digit ALONG its own axis until it is as long as the hand's finger.

    This is the pass the registered blend ran as step 4 (make_glove_skin_blend.py), and it is what makes the
    fingers cover: every cloth vertex is scaled about the knuckle by hand_length / cloth_length, faded in from
    ade_start so the palm and cuff never move. It measures the cloth digit as the FURTHEST axial point of the
    vertices assigned to that digit - assigned by nearest bone segment, with no radius cut - which is why it sees
    a short finger where lengthen_glove_fingers (45 mm radius, palm vertices included) reported the cloth
    already past the tip and did nothing.
    """
    say = say or (lambda *a: None)
    if rig is None:
        return points, {"ok": False, "why": "no rig"}
    wrists = {}
    for side in ("Left", "Right"):
        hb = rig.pose.bones.get(side + "Hand")
        if hb is None:
            return points, {"ok": False, "why": "no %sHand bone" % side}
        wrists[side] = rig.matrix_world @ hb.head
    out = [Vector(p) for p in points]
    side_of, island_fallback = _side_by_island(out, tris, wrists)
    if side_of is None:
        side_of = ["Left" if (p - wrists["Left"]).length <= (p - wrists["Right"]).length else "Right" for p in out]
        island_fallback = len(out)
    stats = {"ok": True, "fingers": [], "island_fallback": island_fallback}
    for side in ("Left", "Right"):
        digits = _fingers(rig, side)
        if not digits:
            continue
        idx = [i for i, s in enumerate(side_of) if s == side]
        if len(idx) < 20:
            continue
        assign = {}
        for i in idx:
            p = out[i]
            best = (1e9, None)
            for chain, d in digits.items():
                for a, b in d["segs"]:
                    dd = _seg_dist(p, a, b)
                    if dd < best[0]:
                        best = (dd, chain)
            assign[i] = best[1]
        for chain, d in digits.items():
            ks = [i for i in idx if assign.get(i) == chain]
            if len(ks) < 8:
                continue
            axial = {i: (out[i] - d["base"]).dot(d["axis"]) for i in ks}
            cloth_len = max(axial.values())
            if cloth_len < 1e-4:
                continue
            # THE TARGET IS PAST THE FINGERTIP, not level with it - see TIP_EXTEND.
            target = d["len"] * extend
            ratio = target / cloth_len
            n = 0
            if ratio < 0.98:
                # TRIM THE OVERHANG, do not rescale the digit.
                # HOW MUCH TO KEEP PAST THE FINGERTIP IS THE WHOLE POINT: the source glove's digit tips are
                # OPEN tubes, so cloth that ends level with the fingertip shows skin through the opening.
                # Measured with the fingertip counted (u to 1.12), male exposed skin vertices: keep 15 % of the
                # excess -> 56, keep 35 % -> 38, keep 55 % -> 38. 55 % also leaves the digit ending ~1.19x the
                # finger's length, i.e. past the fingertip, which is what a glove looks like. Squeezing the whole digit about the knuckle
                # (the branch below) also pulls back the part that was correctly covering the finger, and
                # measured: with the girth widened, that exposed the fingertips again - the thumb went from
                # 0 % to 12.5 % of its skin visible. Everything up to the fingertip is left exactly where it
                # is, and only the cloth that hangs PAST the tip is pulled back onto it.
                for i in ks:
                    da = axial[i]
                    if da <= target:
                        continue
                    f = _smoothstep((da / max(1e-6, target) - 1.0) / max(1e-6, (cloth_len / target - 1.0)))
                    shift = -(da - target) * f * (1.0 - overhang)
                    if abs(shift) > 1e-6:
                        out[i] = out[i] + d["axis"] * shift
                        n += 1
                stats["fingers"].append({"hand": side, "finger": chain,
                                         "cloth_len_mm": round(cloth_len * 1000, 1),
                                         "hand_len_mm": round(d["len"] * 1000, 1),
                                         "ratio": round(ratio, 3), "trimmed": n})
                say("      glove slide: %s finger %s cloth %.0f mm vs hand %.0f mm -> overhang trimmed on %d verts"
                    % (side, chain, cloth_len * 1000, d["len"] * 1000, n))
                continue
            for i in ks:
                da = axial[i]
                if da <= 0.0:
                    continue
                u = da / max(1e-6, d["len"])
                f = _smoothstep((u - fade_start) / (1.0 - fade_start))
                new_d = da * (1.0 + f * (ratio - 1.0))
                shift = new_d - da
                if abs(shift) > 1e-6:
                    out[i] = out[i] + d["axis"] * shift
                    n += 1
            stats["fingers"].append({"hand": side, "finger": chain,
                                     "cloth_len_mm": round(cloth_len * 1000, 1),
                                     "hand_len_mm": round(d["len"] * 1000, 1),
                                     "ratio": round(ratio, 3), "verts": n})
            say("      glove slide: %s finger %s cloth %.0f mm vs hand %.0f mm -> ratio %.2f on %d verts"
                % (side, chain, cloth_len * 1000, d["len"] * 1000, ratio, n))
    say("      glove slide: %d vertex/vertices sit in a shell under 9 verts (previously had no hand)"
        % island_fallback)
    return out, stats
def _island_sets(tris, count):
    """Connected vertex sets, one per shell - the pair's two gloves.

    EVERY shell is returned, including one of a handful of vertices. `_side_by_island` used to drop shells
    under 9 vertices here, which left their vertices with `None` - no hand at all; see its docstring.
    """
    parent = list(range(count))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for face in tris:
        first = face[0]
        for k in range(1, len(face)):
            ra, rb = find(first), find(face[k])
            if ra != rb:
                parent[rb] = ra
    groups = {}
    for i in range(count):
        groups.setdefault(find(i), []).append(i)
    return list(groups.values())


def _side_by_island(points, tris, wrists):
    """One side per SHELL, exactly as the registered chain had one object per glove.

    The chain ran on Glove_L and Glove_R as separate objects, so a vertex could only ever be assigned to
    its own hand's five chains. In the pipeline the pair is one object, and classifying per VERTEX let a digit's
    tube be matched against the other hand's bones - measured, the index tube was shifted 20 mm and still sat
    beside the finger. Classify the shell, not the vertex.

    Returns `(side_of, island_fallback)`. `island_fallback` counts the vertices in a shell under 9 vertices
    (or every vertex, when `tris` is empty). Those are exactly the ones the old `len(g) > 8` filter left as
    `None`, and both callers guarded the nearest-wrist rule with `if side_of is None` - a test on the LIST,
    not on its entries - so it only ran when there were no triangles at all. With triangles the partially
    filled list was accepted as final: `idx = [i for i, s in enumerate(side_of) if s == side]` skipped those
    vertices on BOTH sides, so a modelled strap, seam shell or other stray island under 9 vertices kept
    whatever position the placer gave it while the shells around it moved onto the hand - and
    `stats["moved"]` counts only what moved, so the untouched set had no number anywhere.
    """
    if not tris:
        return None, 0
    side_of = [None] * len(points)
    island_fallback = 0
    for group in _island_sets(tris, len(points)):
        centre = sum((points[i] for i in group), Vector()) / len(group)
        side = "Left" if (centre - wrists["Left"]).length <= (centre - wrists["Right"]).length else "Right"
        if len(group) < 9:
            island_fallback += len(group)
        for i in group:
            side_of[i] = side
    return side_of, island_fallback