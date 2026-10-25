"""DATA-DRIVEN per-ring tube rebuild for the `sleeve_fit="arm"` sleeve end.

MEASURED REASON (artifacts/sleeves-2, build 240 committed state, both bodies, 12 bands/side). The arm warp
grows a ring only where it is narrower than the measured limb + 12 mm, capped at `RADIAL_GROW_MAX` (2.0x).
The FEMALE Long_shirt source cuff is r **0.0251 m** after the 0.73 collar-basis scale, so several bands are
**still narrower than her arm after the capped growth** (measured grow x1.717); the later conform/equidistribute
passes then average a ring towards its neighbours, and the mean of a ring around a limb is the limb AXIS:
female visible coverage **7.5%**, cuff 0.016-0.020 m. On the MALE every band is already at or above the limb +
12 mm, so the capped growth is never the limiting step and his sleeve keeps 86.3% coverage.

RULE, and why it cannot touch the male. A band is NARROW iff, measured on the ring the warp ACTUALLY produced
(after the capped growth and its ramp blend), `section + cuff_clear > radius` - the growth did not carry the
ring outside the limb it sits on. Only those bands are rebuilt as a circle about their own station on
`wrist -> elbow -> the sleeve's own armhole ring` at `section + ease`, keeping vertex order round the ring and
the warp's own per-vertex ramp weight. The same rebuild is re-applied on the FINAL positions just before the
cuff re-seat, which is the protection: the conform/equidistribute passes run first and this puts the flagged
rings back on the limb afterwards. A sleeve with NO narrow band (the male case) never enters `rebuild`, and
`select` returns `[]`, so every vertex takes the committed arithmetic byte-for-byte.

Pure geometry: no bpy, no mathutils at import time, so `pipeline.py --check` imports it. Vertices only - count,
order, faces and UVs are untouched.
"""

import math

MAX_RADIUS = 0.140
DEFAULT_EASE = 0.016          # m the rebuilt ring stands off the measured limb section (jacket tube's value)
CLEAR = 0.012                 # m added where the ring faces the torso (same as the warp's CUFF_CLEAR)


def _xyz(p):
    return (float(p[0]), float(p[1]), float(p[2]))


def _sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def _add(a, b):
    return (a[0] + b[0], a[1] + b[1], a[2] + b[2])


def _mul(a, k):
    return (a[0] * k, a[1] * k, a[2] * k)


def _dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def _cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def _length(a):
    return math.sqrt(_dot(a, a))


def _unit(a):
    length = _length(a)
    return _mul(a, 1.0 / length) if length > 1e-12 else (0.0, 0.0, 0.0)


def _basis(axis):
    ref = _cross(axis, (0.0, 0.0, 1.0))
    if _length(ref) < 1e-6:
        ref = _cross(axis, (1.0, 0.0, 0.0))
    u = _unit(ref)
    return u, _unit(_cross(axis, u))


GAP_LIMIT = 190.0             # deg; a ring around a limb closes (measured male 28-177, female 205-353)


def is_narrow(section, radius, cuff_clear=CLEAR, gap_deg=None, tol=1e-4):
    """True when the ring the warp ACTUALLY produced is under the limb, or has stopped going AROUND it.

    `radius` is measured about the band's own station, so this reads geometry, never a body tag. `tol`
    keeps a ring that landed exactly on the shell out. `gap_deg` is the largest angular gap between
    neighbours as seen down the station axis: a circle leaves ~360/n, a collapsed one-sided strip leaves
    200-350 deg (measured female 205-353, male 28-177 on the final positions).
    """
    if gap_deg is not None and gap_deg > GAP_LIMIT:
        return True
    if section is None:
        return False
    return section + cuff_clear > radius + tol


def select(diag, points, cuff_clear=CLEAR):
    """Narrow bands from per-band rows built by `garment_long_sleeve.fit_sleeve`; [] keeps the old path.

    A band with no usable section, or with every ramp weight zero (the armhole seam), is not rebuilt: the
    warp deliberately does not move that seam and neither does this pass.
    """
    picked = []
    for row in diag:
        weights = row.get("weights") or {}
        members = [i for i in row.get("members", []) if weights.get(i, 0.0) > 0.0]
        if not members or row.get("seam"):
            continue    # the armhole ring: never move the seam, so seam faces cannot be dragged into the body
        station, axis = _xyz(row.get("station")), _unit(_xyz(row.get("axis")))
        u, v = _basis(axis)
        rel = [_sub(_xyz(points[i]), station) for i in members]
        radius = sum(_length(q) for q in rel) / float(len(rel))
        angs = sorted(math.atan2(_dot(q, v), _dot(q, u)) for q in rel)
        gaps = [angs[k + 1] - angs[k] for k in range(len(angs) - 1)]
        gaps.append(angs[0] + 2.0 * math.pi - angs[-1])
        row["radius"], row["gap_deg"] = radius, math.degrees(max(gaps))
        if not is_narrow(row.get("section"), radius, cuff_clear, row["gap_deg"]):
            continue
        picked.append(row)
    return picked


def enclosed_share(diag):
    """Share of bands that still close around their station (gap <= GAP_LIMIT).

    The sleeve-level guard: a sleeve that is still a majority tube (measured male 12/15 closed) is never
    rebuilt at all, so its vertices cannot move; the collapsed female sleeve is 0/12.
    """
    rows = [row for row in diag if row.get("gap_deg") is not None]
    if not rows:
        return 1.0
    return sum(1.0 for row in rows if row["gap_deg"] <= GAP_LIMIT) / float(len(rows))


def _section_radius(bvh, origin, axis):
    """Median body distance around the station, or nearest-surface distance when the rays cannot close."""
    if bvh is None:
        return None
    from mathutils import Vector  # noqa: E402  (Blender only; `--check` never passes a bvh)
    origin_v, axis_v = Vector(origin), Vector(axis)
    helper = (0.0, 0.0, 1.0) if abs(axis[2]) < 0.9 else (1.0, 0.0, 0.0)
    e1 = _unit(_cross(axis, helper))
    e2 = _unit(_cross(e1, axis))
    hits = []
    for s in range(24):
        ang = 2.0 * math.pi * s / 24.0
        direction = _add(_mul(e1, math.cos(ang)), _mul(e2, math.sin(ang)))
        found = bvh.ray_cast(origin_v, Vector(direction), 0.30)
        if found[0] is not None:
            hits.append(found[3])
    if len(hits) == 24:
        ordered = sorted(hits)
        median, high = ordered[len(ordered) // 2], ordered[-1]
        if high <= 2.5 * max(median, 1e-6):
            return median
    found = bvh.find_nearest(origin_v, 1.0)
    return found[3] if found[0] is not None else None


def _put(template, co):
    return type(template)(co) if hasattr(template, "x") else tuple(co)


def rebuild(points, bands, body_bvh=None, say=None, label="", ease=DEFAULT_EASE):
    """Rebuild each band as a circle at `section + ease` about its own station; returns bands moved.

    `points` is any index-addressable sequence (a list of Vector, or the warp's {index: Vector} dict).
    A vertex's own direction is ray-cast from the station against the body and opened further where the ring
    faces the torso, then the target itself is clamped outside the skin - the two failures that put rebuilt
    sleeve rings through the chest on the first attempt. Weight is the warp's own ramp weight, so a band
    blended to zero at the armhole seam stays exactly where the seam put it.
    """
    moved = 0
    for band in bands:
        weights = band.get("weights") or {}
        members = [i for i in band.get("members", []) if weights.get(i, 0.0) > 0.0]
        if len(members) < 3:
            continue
        station = _xyz(band["station"])
        axis = _unit(_xyz(band["axis"]))
        section = band.get("section")
        if body_bvh is not None:
            measured = _section_radius(body_bvh, station, axis)
            section = measured if measured is not None else section
        if section is None:
            continue
        # THE CURRENT RADIUS IS NOT A LOWER BOUND HERE. On a collapsed band it measures the DISTANCE the
        # strip has slid off the limb (female 0.09-0.13 m), and keeping it rebuilt the sleeve as a bell with
        # jagged shoulder folds. The narrow ring is replaced by the limb section + ease.
        radius = min(MAX_RADIUS, section + ease)
        u, v = _basis(axis)
        angles = {}
        for i in members:
            radial = _sub(_xyz(points[i]), station)
            angles[i] = math.atan2(_dot(radial, v), _dot(radial, u))
        # Circular mean, not a mean position: a ring's centroid is the axis, so atan2 of a mean radial is
        # noise and adjacent bands start at unrelated angles (the twist measured on the jacket tube).
        base = math.atan2(sum(math.sin(a) for a in angles.values()),
                          sum(math.cos(a) for a in angles.values()))
        ordered = sorted(members, key=lambda i: angles[i])
        for k, i in enumerate(ordered):
            w = max(0.0, min(1.0, weights.get(i, 0.0)))
            angle = base + 2.0 * math.pi * float(k) / float(len(ordered))
            direction = _add(_mul(u, math.cos(angle)), _mul(v, math.sin(angle)))
            local = radius
            if body_bvh is not None:
                hit = body_bvh.ray_cast(_vec(station), _vec(direction), MAX_RADIUS)
                if hit[0] is not None:
                    local = min(MAX_RADIUS, max(radius, hit[3] + CLEAR))
            target = _add(station, _mul(direction, local))
            if body_bvh is not None:
                # A ray from the axis can exit through a different surface than the vertex faces (the wrist
                # is not round). Clamp the target itself outside the skin before the blend.
                loc, nor, _idx, _dist = body_bvh.find_nearest(_vec(target), 1.0)
                if loc is not None and _dot(_sub(_xyz(target), _xyz(loc)), _xyz(nor)) < CLEAR:
                    target = _add(_xyz(loc), _mul(_xyz(nor), CLEAR))
            points[i] = _put(points[i], _add(_xyz(points[i]), _mul(_sub(target, _xyz(points[i])), w)))
            moved += 1
    if say is not None and moved:
        say("      arm sleeve ring rebuild %s: %d band(s), %d verts" % (label, len(bands), moved))
    return moved


def clear_centres(points, bands, tris, body_bvh, clear=CLEAR, passes=2, cap=0.035):
    """Sleeve-only FACE clearance after the rebuild: the gate counts face CENTRES, not vertices.

    MEASURED REASON: the rebuilt ring vertices are outside, but a quad between two bands can still chord
    into the shoulder (10 of 946 female face centres after the rebuild, deepest 32.6 mm, committed 1). Only
    faces whose vertices are ALL in the rebuilt bands move, along the body normal at the centre, so the
    torso and the armhole seam are never conformed.
    """
    from mathutils import Vector  # noqa: E402  (Blender only)
    selected = set(i for band in bands for i in band.get("members", []))
    moved = 0
    for _ in range(max(1, passes)):
        need = {}
        for face in tris:
            inside = [i for i in face if i in selected]
            if len(face) < 3 or len(inside) < max(1, (len(face) + 1) // 2):
                continue
            centre = Vector((0.0, 0.0, 0.0))
            for i in face:
                centre += Vector(_xyz(points[i]))
            centre /= float(len(face))
            loc, nor, _idx, _dist = body_bvh.find_nearest(centre, 1.0)
            if loc is None:
                continue
            signed = _dot(_sub(_xyz(centre), _xyz(loc)), _xyz(nor))
            if signed >= clear:
                continue
            amount = min(clear - signed, cap)
            for i in inside:
                if amount > need.get(i, (0.0, None))[0]:
                    need[i] = (amount, _xyz(nor))
        if not need:
            break
        for i, (amount, nor) in need.items():
            points[i] = _put(points[i], _add(_xyz(points[i]), _mul(nor, amount)))
            moved += 1
    return moved


def _vec(co):
    from mathutils import Vector  # noqa: E402
    return Vector(co)
