"""PUSH THE TROUSER SEAT BACK OUT OF THE BODY - the one fault vertex-based clearance cannot see.

WHY THIS EXISTS, MEASURED RATHER THAN GUESSED. On builds 111/112 the SWAT trousers rendered with two pink
windows on the seat. Three causes look identical in a cull-on render and need three different fixes, so all
three were counted with `AgentScripts/probe_garment_gaps.py` and `AgentScripts/probe_face_side.py`:

    boundary edges in the region      0            -> NOT a hole
    winding                         consistent     -> NOT an inside-out island
    face centres inside the body      5, worst 5.9 mm
    body vertices proud of the cloth  12, worst 11.8 mm

So the seat panel is continuous, correctly wound, and SINKING INTO the glutes: the body pokes through the
middle of faces. `clear_penetration` cannot repair it, and that is not a bug in that pass - it raises VERTICES
that are inside the body, and all 1,122 trouser vertices are OUTSIDE it. The fault lives between vertices,
which is why it survives a pass that runs twice, and why the gate (`no body through the cloth`, which samples
face centres through the posed body) reads 0 while the render shows skin.

WHY IT SUBDIVIDES FIRST. The seat's faces are 40-50 mm across and the correction is ~12 mm, so the corners
have nowhere to put the shape: moving only the existing vertices would have to lift the whole panel, not the
spot that is sunk. Only faces whose centroid carries weight are split, so the knee panels, the holsters and
the waistband keep their density and their UVs.

WHY THE ATTRACTOR IS THE NEAREST SURFACE AND NOT A RAY. `pit_conform` casts toward the spine because its
fault is cloth standing OFF the body and the ray says which surface it belongs to. Here the cloth is already
inside the body, so a ray cast from inside would leave through the far wall and target the wrong side of the
hips. The nearest surface point plus its normal is the one measurement that is well defined from inside, and
the direction it implies is outward by construction, which keeps the pass to one predictable sign.

UVs. It carries a per-loop UV list in and out exactly like `pit_conform` and `conform_chest`, and REFUSES to
run when that list is missing or the wrong length - the mesh rebuild downstream drops the whole atlas in that
case, which is how the female armour once shipped untextured.

  from seat_conform import conform_seat
  points, tris, uvs, stats = conform_seat(points, tris, body, bvh_data, L, uvs_in=uvs, say=log)
"""

from mathutils import Vector

# A group counts as LEG for the hit rejection: a seat vertex that finds a THIGH as its nearest surface would be
# pulled onto the leg and the panel would leave the hips. The glutes bind `Hips`/`LowerBack`, the thighs
# `UpLeg`, and UMA's DNA adjust bones are named `<bone>Adjust`, so the prefixes catch those too.
LEG_GROUP_PREFIXES = ("LeftUpLeg", "RightUpLeg", "LeftLeg", "RightLeg", "LeftFoot", "RightFoot")

# The band is expressed as OFFSETS from `lower_back`, in metres, so it reproduces on both rigs: the male's
# `lower_back` is 1.0732 and the female's 1.1168, and the windows measured z 0.95-1.09 and 0.99-1.13
# respectively - the same place on each body.
ABOVE = 0.030
BELOW = 0.150
STANDOFF = 0.012
LEVELS = 1
# Weight ramps: the z band fades over RAMP_M either side of its edges, and the back/front split over RAMP_Y, so
# the hip sides meet the untouched panels over 30-40 mm instead of a step.
RAMP_M = 0.035
RAMP_Y = 0.030
# A move this large is not a seat correction: it means the band caught cloth hanging beside the hip rather than
# spanning the seat. Clamped AND counted, because a silent 100 mm move is how a band overreaches unnoticed.
MAX_MOVE = 0.060
BIG_MOVE = 0.025
# Only apply where the correction is real. Below a millimetre the pass is measuring its own noise, and every
# vertex it touches costs a move in the pre-fit comparison.
MIN_MOVE = 0.0010


def _smooth(t):
    if t <= 0.0:
        return 0.0
    if t >= 1.0:
        return 1.0
    return t * t * (3.0 - 2.0 * t)


def _leg_polygons(body, bvh_data):
    """For every body polygon, is it LEG surface? `find_nearest` returns a POLYGON index."""
    weights, polys = bvh_data["weights"], bvh_data["polys"]
    leg_groups = {g.index for g in body.vertex_groups if g.name.startswith(LEG_GROUP_PREFIXES)}
    if not leg_groups:
        return [False] * len(polys)
    share = [sum(w for gi, w in v.items() if gi in leg_groups) for v in weights]
    return [(sum(share[i] for i in tri) / max(1, len(tri))) > 0.5 for tri in polys]


def conform_seat(points, tris, body, bvh_data, L, standoff=STANDOFF, uvs_in=None,
                 along=(BELOW, ABOVE), levels=LEVELS, say=None):
    """`along` is (below, above) in metres RELATIVE to `lower_back.z`, both positive numbers."""
    import bmesh

    stats = {"moved": 0, "band_faces": 0, "added": 0, "worst": 0.0, "why": ""}
    loops = sum(len(face) for face in tris)
    if uvs_in is None or len(uvs_in) != loops:
        stats["why"] = "no matching UV list (%s vs %s loops)" % (
            len(uvs_in) if uvs_in is not None else "none", loops)
        if say is not None:
            say("      seat conform SKIPPED: %s - the mesh rebuild would drop the atlas" % stats["why"])
        return points, tris, uvs_in, stats
    anchor = L.get("lower_back")
    if anchor is None:
        stats["why"] = "no lower_back landmark"
        return points, tris, uvs_in, stats

    z_lo = anchor.z - float(along[0])
    z_hi = anchor.z + float(along[1])
    if z_hi <= z_lo:
        stats["why"] = "empty along range"
        return points, tris, uvs_in, stats
    y_mid = L.get("y_mid", 0.0)

    def weight_of(co):
        if co.z < z_lo or co.z > z_hi:
            return 0.0
        w_lo = _smooth((co.z - z_lo) / RAMP_M)
        w_hi = _smooth((z_hi - co.z) / RAMP_M)
        # BACK HALF ONLY. The trousers' front is `clear_penetration`'s to fix and moving it here would drag the
        # waistband and the fly off the body's own curve.
        w_back = _smooth((co.y - y_mid) / RAMP_Y)
        return w_lo * w_hi * w_back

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

    band = [face for face in bm.faces
            if weight_of(sum((v.co for v in face.verts), Vector()) / len(face.verts)) > 0.02]
    before = len(bm.verts)
    old_verts = set(bm.verts)
    if band and levels > 0:
        edges = set()
        for face in band:
            for edge in face.edges:
                edges.add(edge)
        bmesh.ops.subdivide_edges(bm, edges=list(edges), cuts=levels, use_grid_fill=True)
        bm.verts.ensure_lookup_table()
        bm.faces.ensure_lookup_table()
    stats["band_faces"] = len(band)
    stats["added"] = len(bm.verts) - before

    bvh = bvh_data["bvh"]
    leg_poly = _leg_polygons(body, bvh_data)

    moved, capped, big = 0, 0, 0
    worst = 0.0
    worst_at = None
    for vertex in bm.verts:
        w = weight_of(vertex.co)
        if w <= 1e-4:
            continue
        p = Vector(vertex.co)          # a COPY: `vertex.co` is a live proxy
        loc, nor, index, _dist = bvh.find_nearest(p, 0.35)
        if loc is None or nor is None or leg_poly[index]:
            continue
        normal = nor.normalized()
        # OUTWARD ONLY, and only where the cloth is closer to the body than the standoff. A vertex already
        # 12 mm clear is the answer, not a thing to move.
        gap = (p - loc).dot(normal)
        if gap >= standoff - MIN_MOVE:
            continue
        target = loc + normal * standoff
        delta = (target - p) * w
        if delta.length < MIN_MOVE:
            continue
        if delta.length > MAX_MOVE:
            delta = delta.normalized() * MAX_MOVE
            capped += 1
        if delta.length > BIG_MOVE:
            big += 1
        q = p + delta
        # A MOVED VERTEX CAN STILL LAND INSIDE, and nothing downstream will catch it: this pass runs after every
        # `clear_penetration` call in the fit. Same guard `pit_conform` uses.
        probe = bvh.find_nearest(q, 0.30)
        if probe[0] is not None and probe[1] is not None:
            if (q - probe[0]).dot(probe[1].normalized()) < standoff * 0.5:
                q = probe[0] + probe[1].normalized() * standoff
        vertex.co = q
        moved += 1
        if (q - p).length > worst:
            worst = (q - p).length
            worst_at = (round(p.x, 4), round(p.y, 4), round(p.z, 4))

    stats.update({"moved": moved, "worst": worst, "capped": capped, "big": big, "worst_at": worst_at,
                  "z_band": (round(z_lo, 4), round(z_hi, 4))})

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
        say("      seat conform (%s): band %d face(s) refined (%d -> %d verts) over z %.3f-%.3f, "
            "%d vert(s) pushed out to +%.4f m, worst %.4f m at %s, %d over %.0f mm, %d clamped"
            % (L.get("_suffix", "").lstrip("_")[:1].upper() or "?",
               stats["band_faces"], before, len(out_points), z_lo, z_hi,
               moved, standoff, worst, stats["worst_at"], big, BIG_MOVE * 1000.0, capped))
    if moved == 0:
        return points, tris, uvs_in, stats
    return out_points, out_tris, out_uvs, stats
