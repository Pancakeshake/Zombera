"""Sleeve-only limb clearance for the jacket pass: push, never conform.

MEASURED REASON. After the per-band tube rebuild the armhole ring is not rebuilt and the cuff re-seat is a
translation, so selected sleeve vertices sat up to 17 mm inside the arm (Denim 19, Hi_Vis 16-18, Plaid 20/19)
while the same pass already gets the sleeve onto the arm. Conforming the whole garment fixes the inside count
but drops visible coverage to 41-61 % and shortens the sleeve to the elbow. This module moves ONLY vertices
of the selected sleeve rings, radially about their wrist->elbow->shoulder station axis, until each is a few
millimetres outside the limb. Outside vertices are not touched. Pure except the BVH Vector conversion, so
`--check` can exercise `push_out` with an injected nearest-surface function.
"""

from garment_jacket_tube import (_add, _basis, _dot, _length, _mul, _same, _sub, _unit, _xyz, bvh_origin)

LIMB_CLEAR = 0.006
PUSH_MAX = 0.060
PUSH_REACH = 0.30


def _station(p, poly):
    """Nearest point and direction on the wrist->elbow->shoulder path (the sleeve's station axis)."""
    best = None
    for a, b in zip(poly, poly[1:]):
        ab = _sub(b, a)
        t = max(0.0, min(1.0, _dot(_sub(p, a), ab) / max(1e-12, _dot(ab, ab))))
        q = _add(a, _mul(ab, t))
        d = _length(_sub(p, q))
        if best is None or d < best[0]:
            best = (d, q, _unit(ab))
    return best


def push_out(points, rings, poly, nearest, ray=None, clear=LIMB_CLEAR, say=None):
    """Push ONLY the listed sleeve vertices out about their station axis.

    `nearest(p) -> (point, normal)` classifies "inside"; `ray(station, radial) -> distance | None` measures
    how far the limb surface is along that same radial. ONE measured move per vertex, capped at `PUSH_MAX`:
    the first version re-added `clear - signed` four times and moved an armhole vertex 175 mm (it measured
    against a surface on the far side), which made the neck pass skip its 0.12 m move and Denim fail outright.
    """
    out, moved, worst, deepest, bands = list(points), 0, 0.0, 0.0, {}
    for b, members in enumerate(rings):
        for i in members:
            p = _xyz(out[i])
            loc, nor = nearest(p)
            if loc is None:
                continue
            signed = _dot(_sub(p, _xyz(loc)), _xyz(nor))
            if signed >= clear:
                continue
            bands[b] = bands.get(b, 0) + 1
            deepest, start = min(deepest, signed), p
            _d, station, axis = _station(p, poly)
            radial = _sub(p, station)
            radial = _sub(radial, _mul(axis, _dot(radial, axis)))
            radial = _unit(radial) if _length(radial) > 1e-6 else _basis(axis)[0]
            r_now = _length(_sub(p, station))
            target = ray(station, radial) if ray is not None else None
            target = (target + clear) if target is not None else r_now + clear - signed
            p = _add(station, _mul(radial, min(max(target, r_now + clear - signed), r_now + PUSH_MAX)))
            out[i] = _same(out[i], p)
            moved, worst = moved + 1, max(worst, _length(_sub(p, start)))
    if say is not None and bands:
        say("      jacket limb clear: %d verts inside by band %s (0 cuff .. %d armhole), deepest %.4f m, "
            "worst push %.4f m"
            % (moved, ",".join("%d:%d" % (b, bands[b]) for b in sorted(bands)), len(rings) - 1,
               deepest, worst))
    return out, {"moved": moved, "deepest": deepest, "worst": worst, "bands": bands}


def clear_inside(points, rings, L, sign, body_bvh, clear=LIMB_CLEAR, say=None):
    """`push_out` against the body BVH; the only Blender-typed part is the Vector conversion."""
    if body_bvh is None:
        return points, {"moved": 0, "bands": {}}
    wrist = _xyz(L["left_hand"] if sign > 0 else L["right_hand"])
    shoulder = _xyz(L["left_arm"] if sign > 0 else L["right_arm"])
    elbow = L.get("left_elbow" if sign > 0 else "right_elbow")
    elbow = _xyz(elbow) if elbow is not None else _mul(_add(wrist, shoulder), 0.5)

    def nearest(p):
        loc, nor, _idx, _dist = body_bvh.find_nearest(bvh_origin(p), 1.0)
        return loc, nor

    def ray(station, radial):
        hit = body_bvh.ray_cast(bvh_origin(station), bvh_origin(radial), PUSH_REACH)
        return hit[3] if hit[0] is not None else None

    return push_out(points, rings, (wrist, elbow, shoulder), nearest, ray, clear, say)


def clear_faces(points, rings, tris, L, sign, body_bvh, clear=LIMB_CLEAR, passes=2):
    """Sleeve-only FACE clearance: move the vertices of a selected face whose centre is still inside.

    MEASURED REASON: the vertex pass leaves face centres inside at the cuff/forearm (High_Collared 19 M / 12 F
    after 6 mm vertices), because a face between two just-clear rings still cuts the limb. Only faces whose
    vertices are ALL in the selected sleeve are touched, so the torso is never conformed.
    """
    from mathutils import Vector  # noqa: E402

    selected = set(i for ring in rings for i in ring)
    wrist = _xyz(L["left_hand"] if sign > 0 else L["right_hand"])
    shoulder = _xyz(L["left_arm"] if sign > 0 else L["right_arm"])
    elbow = L.get("left_elbow" if sign > 0 else "right_elbow")
    elbow = _xyz(elbow) if elbow is not None else _mul(_add(wrist, shoulder), 0.5)
    poly = (wrist, elbow, shoulder)
    out, moved = list(points), 0
    for _ in range(passes):
        need = {}
        for face in tris:
            if len(face) < 3 or any(i not in selected for i in face):
                continue
            centre = [0.0, 0.0, 0.0]
            for i in face:
                centre = _add(centre, _xyz(out[i]))
            centre = _mul(centre, 1.0 / len(face))
            loc, nor, _idx, _dist = body_bvh.find_nearest(Vector(centre), 1.0)
            if loc is None:
                continue
            signed = _dot(_sub(centre, _xyz(loc)), _xyz(nor))
            if signed >= clear:
                continue
            for i in face:
                need[i] = max(need.get(i, 0.0), clear - signed)
        if not need:
            break
        for i, amount in need.items():
            p = _xyz(out[i])
            _d, station, axis = _station(p, poly)
            radial = _sub(p, station)
            radial = _sub(radial, _mul(axis, _dot(radial, axis)))
            radial = _unit(radial) if _length(radial) > 1e-6 else _basis(axis)[0]
            out[i] = _same(out[i], _add(station, _mul(radial, _length(_sub(p, station)) + min(amount, PUSH_MAX))))
            moved += 1
    return out, {"moved": moved}


def clear_point_faces(points, rings, tris, body_bvh, clear=LIMB_CLEAR, passes=3):
    """Targeted face-centre clearance: push the vertices of an inside selected face along the body normal.

    MEASURED REASON (jacket-adopt, committed builds): the gate counts face CENTRES, and the vertex/radial
    passes leave centres inside where the ring is small - Hi_Vis M 6 centres all at the cuff, 3-15 mm deep,
    Brown F 4 in one upper-arm band, 10-21 mm deep. A centre 0.02-0.06 m from the arm axis has no reliable
    radial direction, so this moves the face's own vertices along the body normal at the face centre, one
    bounded step per pass, and never touches a face with a vertex outside the selected sleeve (the torso is
    not conformed). The 40 mm cap and 3 passes are the measured limit: a single 15 mm step cleared the cuff.
    """
    selected = set(i for ring in rings for i in ring)
    out, moved = list(points), 0
    for _ in range(max(1, passes)):
        need = {}
        for face in tris:
            if len(face) < 3 or any(i not in selected for i in face):
                continue
            centre = [0.0, 0.0, 0.0]
            for i in face:
                centre = _add(centre, _xyz(out[i]))
            centre = _mul(centre, 1.0 / len(face))
            loc, nor, _idx, _dist = body_bvh.find_nearest(centre, 1.0)
            if loc is None:
                continue
            signed = _dot(_sub(centre, _xyz(loc)), _xyz(nor))
            if signed >= clear - 1e-9:
                continue
            move = (min(clear - signed, PUSH_MAX), _xyz(nor))
            for i in face:
                if move[0] > need.get(i, (0.0, None))[0]:
                    need[i] = move
        if not need:
            break
        for i, (amount, nor) in need.items():
            out[i] = _same(out[i], _add(_xyz(out[i]), _mul(nor, amount)))
        moved += len(need)
    return out, {"moved": moved}


def clear_sleeve(points, stats, L, body_bvh=None, say=None, clear=LIMB_CLEAR, tris=None,
                 point_clear=False):
    """Final sleeve-only clearance after the cuff re-seat / settle passes that can pull the tube back in."""
    out, moved = list(points), 0
    for row in stats.get("sides") or []:
        if not row.get("ok") or not row.get("selection"):
            continue
        out, _limb = clear_inside(out, row["selection"], L, row["sign"], body_bvh, clear=clear, say=say)
        row["limb_clear_final"] = _limb
        moved += _limb.get("moved", 0)
        if tris:
            out, _face = clear_faces(out, row["selection"], tris, L, row["sign"], body_bvh, clear=clear)
            row["limb_clear_faces"] = _face
            moved += _face.get("moved", 0)
            if say is not None and _face.get("moved"):
                say("      jacket face clear: %d vertex-moves on selected sleeve faces" % _face["moved"])
            if point_clear and body_bvh is not None:
                # OPT-IN per registry row (`jacket_point_clear="normal"`): the default committed path is
                # byte-identical, so the three adopted jackets cannot move.
                out, _pts = clear_point_faces(out, row["selection"], tris, body_bvh, clear=clear)
                row["limb_clear_points"] = _pts
                moved += _pts["moved"]
                if say is not None and _pts["moved"]:
                    say("      jacket point clear: %d vertex-moves on selected inside face centres"
                        % _pts["moved"])
    return [_same(points[i], out[i]) for i in range(len(points))], {"moved": moved}
