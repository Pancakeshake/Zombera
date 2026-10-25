"""Opening-based garment SIZING: scale a source authored at the wrong scale to the body.

WHY, MEASURED (`artifacts/sizing/diagnose.out`, build 231's assembled blend):
the placers size a source from its BOUNDING BOX, and a box has no idea what the garment is.
  * `place_pants` uses `(waist - ankle) / z-span`: Denim_Shorts z-span 0.893 m -> x1.120,
    Gym_Shorts 0.843 m -> x1.187. Both are already ~2x too wide (waist loops 1.719 / 1.677 m
    against the body's 1.150 m), so the placer ENLARGES them: the legs reach the calf and the
    waistband is far too big to sit on the waist. Leather_Pants (waist 0.871 m) fits at x1.051.
  * `place_shirt` uses `collar-to-hem / z-span` times the global `--garment-scale` (1.3):
    Long_shirt z-span 0.570 m -> x1.457. That over-scales the torso, then the run's hem pass
    pulls 890 of 990 vertices to the waist and collapses the shirt to a 0.383 m stub.
The body has a direct counterpart for exactly one opening per kind: the waist loop against a
horizontal body section at the waist, and the collar loop against the neck section just above
the shoulders. So the scale is a RATIO OF AN OPENING to that body section, not a box.
SHOULDER was rejected as the shirt basis: the source's X span is SLEEVE TIP TO SLEEVE TIP
(0.953 m) while the body bone width is 0.414 m, so the ratio (2.3) measures arm-span convention,
not garment size; the collar loop is a closed, classified opening with a real body section.

Pure component arithmetic (no bpy, no mathutils) so `selfcheck.py` can pin the maths.
"""

import math

import garment_openings as openings

# A factor outside this range is a measurement fault, not a garment: refuse it and keep the
# placer's old behaviour rather than shrink a shirt to a button or inflate it to a tent.
CLAMP = (0.40, 2.50)
# No ease: `Leather_Pants` (waist loop 0.871 m) fits on a body whose waist section is 1.150 m,
# so the conform supplies the give; a positive ease here would mis-size the one control we have.
EASE = 0.0
# A body section outside these is a bad slice (arms merged into the torso, or a neck slice on the
# jaw), not a body: refuse it.
BODY_RANGE = {"waist": (0.60, 1.60), "collar": (0.30, 1.00)}

LABELS = {"legwear": ("waist",), "shirt": ("collar", "neck"), "singlet": ("neck", "collar")}


def _key(point):
    return (round(point[0], 5), round(point[1], 5))


def section_loops(points, polys, z):
    """Horizontal cross-section at `z` as [(perimeter, centre_x, centre_y)], one per closed loop."""
    segs = []
    for poly in polys:
        cross = []
        for i in range(len(poly)):
            a, b = points[poly[i]], points[poly[(i + 1) % len(poly)]]
            if (a.z - z) * (b.z - z) < 0.0:
                t = (z - a.z) / (b.z - a.z)
                cross.append((a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t))
        if len(cross) == 2:
            segs.append((cross[0], cross[1]))
    adj = {}
    for seg in segs:
        adj.setdefault(_key(seg[0]), []).append(seg)
        adj.setdefault(_key(seg[1]), []).append(seg)
    used, loops = set(), []
    for seg in segs:
        if id(seg) in used:
            continue
        used.add(id(seg))
        loop = [seg[0], seg[1]]
        start, cur = _key(seg[0]), _key(seg[1])
        while cur != start:
            nxt = next((c for c in adj.get(cur, ()) if id(c) not in used), None)
            if nxt is None:
                break
            used.add(id(nxt))
            other = nxt[1] if _key(nxt[0]) == cur else nxt[0]
            loop.append(other)
            cur = _key(other)
        if len(loop) < 3:
            continue
        perimeter = sum(math.dist(loop[i], loop[(i + 1) % len(loop)]) for i in range(len(loop)))
        mx = sum(p[0] for p in loop) / len(loop)
        my = sum(p[1] for p in loop) / len(loop)
        loops.append((perimeter, mx, my))
    return loops


def central_section(points, polys, z, centre):
    """Perimeter of the loop nearest the body's centre line; None if no usable loop."""
    loops = [loop for loop in section_loops(points, polys, z) if loop[0] > 0.20]
    if not loops:
        return None
    return min(loops, key=lambda loop: math.hypot(loop[1] - centre[0], loop[2] - centre[1]))[0]


def body_girths(points, polys, waist_z, neck_z, centre=(0.0, 0.0)):
    """(waist, collar) body sections. The neck is the NARROWEST slice just above the shoulders.

    At the Neck bone's own z the plane still cuts the trapezius (measured 1.25 m on the male);
    the neck itself is the 0.578 m slice 8 cm higher, which is the figure a collar is sized on.
    """
    waist = central_section(points, polys, waist_z, centre)
    necks = [central_section(points, polys, neck_z + off, centre) for off in (0.04, 0.06, 0.08, 0.10)]
    necks = [value for value in necks if value is not None]
    return {"waist": waist, "collar": min(necks) if necks else None}


def opening_perimeters(points, polys, kind):
    """{label: largest loop perimeter} for the garment's own classified boundary loops."""
    bbox = openings.bbox_of(points)
    rows = []
    for loop in openings.walk_loops(openings.boundary_edges_from_polys(polys)):
        rows.append(openings.measure_loop([points[i] for i in loop], bbox))
    labels = openings.classify(rows, kind)
    out = {}
    for measure, label in zip(rows, labels):
        if label in ("rip", "other"):
            continue
        out[label] = max(out.get(label, 0.0), measure["perimeter_m"])
    return out


def factor(garment, body, ease=EASE):
    """(clamped scale, raw scale) for one opening-vs-body pair. The whole sizing rule, in one line."""
    raw = body * (1.0 + ease) / garment
    return max(CLAMP[0], min(CLAMP[1], raw)), raw


def scale_for(kind, points, polys, body, name="", ease=EASE, log=None):
    """Opening-derived uniform scale, or None when no opening/body counterpart is usable.

    The returned dict is what the placer uses; `applied` is False only when the factor is 1.0,
    so a garment already at body scale still reports its basis and both measurements.
    """
    basis = "waist" if kind == "legwear" else "collar"
    body_value = (body or {}).get(basis)
    if not body_value or not BODY_RANGE[basis][0] <= body_value <= BODY_RANGE[basis][1]:
        if log:
            log("      SIZE skipped: no usable body %s section" % basis)
        return None
    loops = opening_perimeters(points, polys, "legwear" if kind == "legwear" else kind)
    garment = None
    for label in LABELS.get(kind, (basis,)):
        if loops.get(label):
            garment = loops[label]
            break
    if not garment:
        if log:
            log("      SIZE skipped: no %s opening loop on the source" % basis)
        return None
    scale, raw = factor(garment, body_value, ease)
    info = {"name": name, "basis": basis, "garment": garment, "body": body_value,
            "raw": raw, "scale": scale, "applied": abs(scale - 1.0) > 0.005}
    if log:
        log(format_line(info))
    return info


def format_line(info):
    return ("SIZE|%s|basis=%s|garment=%.4f|body=%.4f|scale=%.4f|applied=%s"
            % (info["name"], info["basis"], info["garment"], info["body"], info["scale"],
               "yes" if info["applied"] else "no"))
