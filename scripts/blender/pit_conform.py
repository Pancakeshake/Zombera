"""PULL THE SHIRT'S ARMPIT ONTO THE TORSO - the one region no other pass owned.

WHY THIS EXISTS. "The armpit needs to be closer to the body" was measured rather than guessed, on build 93 with
`AgentScripts/probe_armpit_gap.py`. In the arm's underside wedge (theta 0 = top of the arm, +90 = front of the
body, +/-180 = the armpit side), over 0.00-0.30 m down the arm:

    sleeve wrapping the arm      median 15 mm off the body     <- fine
    the deltoid pad              exactly 12 mm (its standoff)  <- fine, by construction
    THE TORSO PANEL AT THE PIT   median 60 mm                  <- this pass
                                 p90 85 mm, worst 96 mm
    female, the same region      median 83 mm, worst 133 mm

and from the body's side, of its own armpit crease:

    male    33% of crease vertices have NO cloth within 20 mm,  worst bare spot 71 mm
    female  23%,                                               worst bare spot 86 mm

WHY NOTHING ALREADY FIXED IT. `conform_chest` caps its band at `0.85 * shoulder_half_width` and only takes the
front half, with the note "so the SLEEVES and the armpit are never touched - they have their own passes". They do
cover the arm: the sleeve placer and `shoulder_pad`. Nothing covered the TORSO side of the pit. Measured band on
the male: z 1.302-1.542, half_x 0.176, y <= -0.062; of the body's armpit crease **3 of 24** torso vertices and
**0 of 24** arm-side vertices fall inside it. The worst bare spot sits at |x - centre| = 0.202 against a 0.176 cap
AND behind the front-half cut, so both clauses exclude it.

WHY THE ATTRACTOR IS A RAY, NOT A NEAREST-POINT. The obvious port of `conform_chest` - place each vertex at its
nearest body surface + standoff - is WRONG here and would break the upper arm: **52% of the male's pit panel has
the ARM as its nearest body surface** (54% right, 69%/65% female). Those vertices would be pulled onto the arm,
where the sleeve already sits 15 mm off it, and the two layers would occupy the same space. That is the documented
failure mode ("repairing the armpit by breaking the upper arm"). So each vertex is cast HORIZONTALLY toward the
spine and takes the first hit that is not on an arm bone; only if that fails does it fall back to nearest-surface,
and only when the nearest surface is not the arm.

WHY IT SUBDIVIDES FIRST. The panel's faces at the pit are about 90 mm across and have to move up to 50 mm, so the
corners have nowhere to put the shape - the same argument `conform_chest` makes for the chest. Only faces whose
centroid is in the band are split, so the collar, pouches and sleeve density are untouched.

WHY THE RADIUS RAMP. The sleeve's own wrap reaches 0.095 m from the arm axis on the male and 0.084 m on the female
(measured), i.e. 1.32x / 1.34x the measured arm radius. The weight therefore starts at 1.20x and is full at 1.75x,
so the sleeve tube itself never moves and the seam between it and the panel is a 40 mm blend instead of a step.

IT ONLY PULLS IN. A vertex whose target is further from the spine than the vertex already is gets skipped: pushing
cloth outward is `clear_penetration`'s job and it has already run. That keeps this pass to one predictable
direction, which is what makes its result measurable.

UVs. It carries a per-loop UV list in and out exactly like `conform_chest`, and REFUSES to run when that list is
missing or the wrong length - the mesh rebuild downstream drops the whole atlas in that case, which is how the
female armour once shipped untextured.

  from pit_conform import conform_pit
  points, tris, uvs, stats = conform_pit(points, tris, body, bvh_data, L, uvs_in=uvs, say=log)
"""

import math

from mathutils import Vector

# A group counts as ARM for the ray rejection. UMA's DNA adjust bones are named `<bone>Adjust`, so the prefixes
# catch them too. `LeftShoulder`/`RightShoulder` are deliberately NOT here: the clavicle is torso, and rejecting
# its hits would throw away a legitimate target at the top of the pit.
ARM_GROUP_PREFIXES = ("LeftArm", "RightArm", "LeftForeArm", "RightForeArm", "LeftHand", "RightHand")

START_ALONG = 0.02
END_ALONG = 0.17
WEDGE_DEG = 115.0
STANDOFF = 0.012
LEVELS = 1
RADIUS_LO = 1.35
RADIUS_HI = 1.85
RADIUS_CAP_LO = 2.80
RADIUS_CAP_HI = 3.40
RAMP_M = 0.045
RAMP_DEG = 18.0
MAX_RAY = 0.22
# A move this large is not a pit correction - it means the band caught cloth that hangs beside the ribs rather than
# spanning the hollow. It is clamped and COUNTED, because a silent 120 mm move is how a band overreaches without
# anyone noticing. Measured: the first cut of this pass (end 0.26 m, nearly the elbow) moved one vertex 0.1196 m.
MAX_MOVE = 0.080
BIG_MOVE = 0.030
# THE SLOT IS ONLY ABOUT 26 mm WIDE AND THE SLEEVE IS ALREADY IN IT. The arm-to-ribs gap measures 0.026 m on the
# male (ribs at 0.098 m from the arm axis against an arm radius of 0.072), and the rigid sleeve's underside sits
# 15 mm off the arm, so a panel placed 12 mm off the ribs has nowhere to go: it occupies the sleeve's space and the
# faces joining the two cut straight through the upper arm. Measured on build 96, that is exactly the gate that
# failed - 48 of 2719 face centres inside, deepest 0.0686 m against a 0.020 m limit. The panel is therefore held
# MIN_ARM_CLEAR off the arm AXIS beyond the arm's own radius, which keeps it outside the sleeve.
MIN_ARM_CLEAR = 0.020


def _smooth(t):
    if t <= 0.0:
        return 0.0
    if t >= 1.0:
        return 1.0
    return t * t * (3.0 - 2.0 * t)


def _segment_distance(p, a, b):
    ab = b - a
    length2 = ab.dot(ab)
    if length2 <= 1e-12:
        return (p - a).length
    t = max(0.0, min(1.0, (p - a).dot(ab) / length2))
    return (p - (a + ab * t)).length


def _frame(shoulder, wrist):
    """Same frame as `shoulder_pad._frame`, so theta means the same thing in both modules."""
    axis = (wrist - shoulder).normalized()
    hint = Vector((0.0, 0.0, 1.0))
    if abs(axis.z) > 0.9:
        hint = Vector((1.0, 0.0, 0.0))
    up = (hint - axis * hint.dot(axis)).normalized()
    side = axis.cross(up)
    # `axis` flips sign between the arms, so the cross product flips too. Pin `side` to -Y (the way this rig
    # faces) or a positive arc angle would mean FRONT on one side and BACK on the other.
    if side.y > 0.0:
        side = -side
    return axis, up, side


def _arm_polygons(body, bvh_data):
    """For every body polygon, is it ARM surface? Needed because find_nearest returns a POLYGON index."""
    weights, polys = bvh_data["weights"], bvh_data["polys"]
    arm_groups = {g.index for g in body.vertex_groups if g.name.startswith(ARM_GROUP_PREFIXES)}
    if not arm_groups:
        return [False] * len(polys)
    share = [sum(w for gi, w in v.items() if gi in arm_groups) for v in weights]
    return [(sum(share[i] for i in tri) / max(1, len(tri))) > 0.5 for tri in polys]


def conform_pit(points, tris, body, bvh_data, L, standoff=STANDOFF, uvs_in=None,
                along=(START_ALONG, END_ALONG), wedge_deg=WEDGE_DEG, levels=LEVELS,
                sides=("left", "right"), say=None):
    import bmesh

    stats = {"moved": 0, "skipped": 0, "band_faces": 0, "added": 0, "worst": 0.0, "why": ""}
    loops = sum(len(face) for face in tris)
    if uvs_in is None or len(uvs_in) != loops:
        # The rebuild downstream consumes this pass's UV list. Handing it a stale one costs the whole atlas.
        stats["why"] = "no matching UV list (%s vs %s loops)" % (
            len(uvs_in) if uvs_in is not None else "none", loops)
        if say is not None:
            say("      pit conform SKIPPED: %s - the mesh rebuild would drop the atlas" % stats["why"])
        return points, tris, uvs_in, stats

    # One tuple per arm: (shoulder, wrist, arm axis, up, side). theta is measured about the arm axis.
    frames = []
    for side in sides:
        shoulder = L.get(side + "_arm")
        wrist = L.get(side + "_hand")
        if shoulder is not None and wrist is not None:
            axis, up, side_v = _frame(shoulder, wrist)
            frames.append((shoulder, wrist, axis, up, side_v))
    if not frames:
        stats["why"] = "no arm landmarks"
        return points, tris, uvs_in, stats

    arm_radius = float(L.get("arm_radius") or 0.07)
    lo, hi = float(along[0]), float(along[1])
    if hi <= lo:
        stats["why"] = "empty along range"
        return points, tris, uvs_in, stats
    radius_lo, radius_hi = arm_radius * RADIUS_LO, arm_radius * RADIUS_HI
    cap_lo, cap_hi = arm_radius * RADIUS_CAP_LO, arm_radius * RADIUS_CAP_HI

    def weight_of(co):
        best = 0.0
        for origin, _wrist, axis, up, side_v in frames:
            rel = co - origin
            along_m = rel.dot(axis)
            radial = rel - axis * along_m
            radius = radial.length
            if radius < 1e-9:
                continue
            theta = abs(math.degrees(math.atan2(radial.dot(side_v), radial.dot(up))))
            if theta < wedge_deg:
                continue
            w_along = min(_smooth((along_m - lo) / RAMP_M), _smooth((hi - along_m) / RAMP_M))
            if w_along <= 0.0:
                continue
            w_theta = _smooth((theta - wedge_deg) / RAMP_DEG)
            w_radius = _smooth((radius - radius_lo) / (radius_hi - radius_lo))
            w_cap = 1.0 - _smooth((radius - cap_lo) / (cap_hi - cap_lo))
            best = max(best, w_along * w_theta * w_radius * w_cap)
        return best

    bm = bmesh.new()
    verts = [bm.verts.new(p) for p in points]
    bm.verts.ensure_lookup_table()
    uv_layer = bm.loops.layers.uv.new("UVMap")
    flat = 0
    for tri in tris:
        try:
            face = bm.faces.new([verts[i] for i in tri])
        except ValueError:
            flat += len(tri)
            continue
        for loop in face.loops:
            uv = uvs_in[flat]
            loop[uv_layer].uv = (uv[0], uv[1])
            flat += 1
    bm.faces.ensure_lookup_table()

    band_faces = [face for face in bm.faces
                  if weight_of(sum((v.co for v in face.verts), Vector()) / len(face.verts)) > 0.02]
    before = len(bm.verts)
    old_verts = set(bm.verts)
    if band_faces and levels > 0:
        edges = set()
        for face in band_faces:
            for edge in face.edges:
                edges.add(edge)
        bmesh.ops.subdivide_edges(bm, edges=list(edges), cuts=levels, use_grid_fill=True)
        bm.verts.ensure_lookup_table()
        bm.faces.ensure_lookup_table()
    stats["band_faces"] = len(band_faces)
    stats["added"] = len(bm.verts) - before

    bvh = bvh_data["bvh"]
    arm_poly = _arm_polygons(body, bvh_data)
    centre_x = L.get("centre_x", 0.0)
    y_mid = L.get("y_mid", 0.0)

    moved, skipped, worst = 0, 0, 0.0
    capped, big, pushed, held = 0, 0, 0, 0
    why = {"ray_miss": 0, "arm_only": 0, "outward": 0}
    worst_at = None
    for vertex in bm.verts:
        w = weight_of(vertex.co)
        if w <= 1e-4:
            continue
        p = Vector(vertex.co)          # a COPY: `vertex.co` is a live proxy and reads back the new value below
        target = None
        reason = "no_target"
        direction = Vector((centre_x, y_mid, p.z)) - p
        if direction.length > 1e-6:
            direction.normalize()
            loc, nor, index, _dist = bvh.ray_cast(p, direction, MAX_RAY)
            if loc is None or nor is None:
                reason = "ray_miss"
            elif arm_poly[index]:
                reason = "ray_arm"
            else:
                target = loc + nor.normalized() * standoff
        if target is None:
            loc, nor, index, _dist = bvh.find_nearest(p, 0.60)
            if loc is not None and nor is not None and not arm_poly[index]:
                target = loc + nor.normalized() * standoff
            elif loc is not None:
                reason = "nearest_arm"
        if target is None:
            skipped += 1
            why[reason] = why.get(reason, 0) + 1
            continue
        # ONLY PULL IN. Outward is `clear_penetration`'s job and it has already run.
        if Vector((target.x - centre_x, target.y - y_mid, 0.0)).length > \
                Vector((p.x - centre_x, p.y - y_mid, 0.0)).length:
            skipped += 1
            why["outward"] += 1
            continue
        delta = target - p
        if delta.length > MAX_MOVE:
            delta = delta.normalized() * MAX_MOVE
            capped += 1
        if delta.length > BIG_MOVE:
            big += 1
        q = p + delta * w
        # DO NOT DIVE UNDER THE SLEEVE. The arm-to-ribs slot is ~26 mm and the rigid sleeve already takes 15 of it,
        # so a panel pulled to 12 mm off the ribs shares the sleeve's space and the faces between them cut through
        # the arm - measured on build 96 as 48 of 2719 face centres inside, deepest 0.0686 m.
        nearest = None
        for shoulder, wrist, axis, _up, _sv in frames:
            seg = _segment_distance(q, shoulder, wrist)
            if nearest is None or seg < nearest[0]:
                nearest = (seg, shoulder, axis)
        if nearest is not None:
            gap = nearest[0] - arm_radius
            if gap < MIN_ARM_CLEAR:
                _seg, shoulder, axis = nearest
                radial = q - (shoulder + axis * (q - shoulder).dot(axis))
                if radial.length > 1e-9:
                    q = q + radial.normalized() * (MIN_ARM_CLEAR - gap)
                    held += 1
        # A PULLED VERTEX CAN STILL LAND INSIDE, and nothing downstream will catch it: this pass runs after every
        # `clear_penetration` call in the fit. Measured on the female - 17 vertices inside became 23 - so the
        # vertex is pushed back out to the same standoff, locally, rather than left for a gate to notice.
        probe = bvh.find_nearest(q, 0.30)
        if probe[0] is not None and probe[1] is not None:
            if (q - probe[0]).dot(probe[1].normalized()) < 0.0:
                q = probe[0] + probe[1].normalized() * standoff
                pushed += 1
        vertex.co = q
        moved += 1
        if (q - p).length > worst:
            worst = (q - p).length
            worst_at = (p.x, p.y, p.z)

    stats.update({"moved": moved, "skipped": skipped, "worst": worst, "capped": capped, "big": big,
                  "pushed": pushed, "held": held, "worst_at": worst_at, "why": dict(why)})

    # VERTICES ON THE BAND'S RING ARE NOT IN THE BAND, so the loop above never looked at them - and they are the
    # ones that land inside. Subdividing a chord that crosses a concave armpit puts its midpoint in the body:
    # measured, the male went 6 -> 10 and the female 17 -> 27 vertices more than 2 mm inside while `pushed` stayed
    # 0, because every one of those was new geometry just outside the band. Only NEW vertices are corrected here,
    # so nothing the rest of the fit placed is disturbed.
    if levels > 0:
        for vertex in bm.verts:
            if vertex in old_verts:
                continue
            q = vertex.co
            probe = bvh.find_nearest(q, 0.30)
            if probe[0] is None or probe[1] is None:
                continue
            if (q - probe[0]).dot(probe[1].normalized()) < 0.0:
                vertex.co = probe[0] + probe[1].normalized() * standoff
                pushed += 1
        stats["pushed"] = pushed

    bm.verts.index_update()
    bm.faces.index_update()
    out_points = [Vector(v.co) for v in bm.verts]
    out_tris = [tuple(v.index for v in f.verts) for f in bm.faces]
    out_uvs = []
    for f in bm.faces:
        for loop in f.loops:
            uv = loop[uv_layer].uv
            out_uvs.append((uv.x, uv.y))
    bm.free()

    if say is not None:
        say("      pit conform (%s): band %d face(s) refined (%d -> %d verts), %d vert(s) pulled onto the "
            "torso +%.4f m, worst %.4f m, %d over %.0f mm, %d clamped, %d off the arm, %d pushed out, "
            "%d skipped"
            % (L.get("_suffix", "").lstrip("_")[:1].upper() or "?", stats["band_faces"], before,
               len(out_points), moved, standoff, worst, big, BIG_MOVE * 1000.0, capped, held, pushed, skipped))
    if moved == 0:
        return points, tris, uvs_in, stats
    return out_points, out_tris, out_uvs, stats
